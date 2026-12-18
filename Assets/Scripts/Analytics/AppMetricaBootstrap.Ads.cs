using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Io.AppMetrica;
using UnityEngine;

/// <summary>
/// Рекламные события Yandex Mobile Ads и impression-level Ad Revenue.
///
/// Все методы требуют одновременно согласия на аналитику и согласия на
/// рекламу. Ad Revenue передаётся вручную через AppMetrica.ReportAdRevenue:
/// встроенная отчётность Yandex в AppMetrica отключена в манифесте и
/// PrivacyConsent3D, а адаптер AppMetrica 1.0.0 не поддерживает Yandex,
/// поэтому дублирования нет. Если когда-либо включить авто-отчётность
/// Yandex, ручной вызов нужно убрать.
/// </summary>
public static partial class AppMetricaBootstrap
{
    private const string AdRevenuePendingStoreKey =
        "SafeZone_AnalyticsAdRevenuePending";

    private const string CompletedAdImpressionsKey =
        "SafeZone_AnalyticsAdImpressionsSent";

    private const int MaxRememberedAdImpressions = 128;

    private const int MaxPendingAdRevenueRecords = 100;

    private static readonly HashSet<string> reportedAdImpressions =
        new HashSet<string>(StringComparer.Ordinal);

    private static readonly List<string> completedAdImpressions =
        new List<string>();

    private static bool adImpressionHistoryLoaded;
    private static bool isFlushingAdPending;

    [Serializable]
    private sealed class PendingAdRevenueState
    {
        public string keyHash;
        public string placement;
        public string adUnitId;
        public string network;
        public string currency;
        public string revenueText;
        public string precision;
        public bool eventSent;
        public bool revenuePending;
    }

    [Serializable]
    private sealed class PendingAdRevenueStore
    {
        public List<PendingAdRevenueState> items =
            new List<PendingAdRevenueState>();
    }

    private static readonly string[] AdStages =
    {
        "load",
        "show",
        "unconfirmed",
        "manager_missing",
        "config",
        "show_request"
    };

    private static readonly string[] AdErrorTypes =
    {
        AnalyticsValues.ErrorTypeLoadFailed,
        AnalyticsValues.ErrorTypeShowFailed,
        AnalyticsValues.ErrorTypeShowException,
        AnalyticsValues.ErrorTypeTimeout,
        AnalyticsValues.ErrorTypeNotConfigured,
        AnalyticsValues.ErrorTypeNotLoaded,
        AnalyticsValues.ErrorTypeManagerMissing,
        AnalyticsValues.ErrorTypeSdkException,
        "other"
    };

    private static readonly string[] LoadTriggers =
    {
        AnalyticsValues.LoadTriggerStartup,
        AnalyticsValues.LoadTriggerAfterShow,
        AnalyticsValues.LoadTriggerReviveRetry,
        AnalyticsValues.LoadTriggerShopRetry,
        AnalyticsValues.LoadTriggerConsentGranted
    };

    private static void ResetAdAnalyticsState()
    {
        reportedAdImpressions.Clear();
        completedAdImpressions.Clear();
        adImpressionHistoryLoaded = false;
        isFlushingAdPending = false;
    }

    private static string NormalizePlacement(string placement)
    {
        if (string.IsNullOrWhiteSpace(placement))
            return "other";

        string value = placement.Trim();

        if (value.Length > 64)
            value = value.Substring(0, 64);

        return value;
    }

    private static string NormalizeAdUnitId(string adUnitId)
    {
        if (string.IsNullOrWhiteSpace(adUnitId))
            return null;

        string value = adUnitId.Trim();

        if (value.Length > 100)
            value = value.Substring(0, 100);

        return value;
    }

    private static AnalyticsPayload CreateAdPayload(
        string placement,
        string adUnitId = null)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(
                AnalyticsParams.AdNetwork,
                AnalyticsValues.AdNetworkYandex)
            .AddString(
                AnalyticsParams.AdFormat,
                AnalyticsValues.AdFormatRewarded)
            .AddString(
                AnalyticsParams.Placement,
                NormalizePlacement(placement),
                64);

        string unitId = NormalizeAdUnitId(adUnitId);

        if (unitId != null)
        {
            payload.AddString(
                AnalyticsParams.AdUnitId,
                unitId,
                100);
        }

        return payload;
    }

    private static AnalyticsPayload AddLoadMetadata(
        AnalyticsPayload payload,
        string loadTrigger,
        int attemptNumber)
    {
        payload.AddChoice(
            AnalyticsParams.LoadTrigger,
            loadTrigger,
            LoadTriggers);

        if (attemptNumber > 0)
        {
            payload.AddInt(
                AnalyticsParams.AttemptNumber,
                attemptNumber);
        }

        return payload;
    }

    private static AnalyticsPayload AddShowMetadata(
        AnalyticsPayload payload,
        int attemptNumber)
    {
        if (attemptNumber > 0)
        {
            payload.AddInt(
                AnalyticsParams.AttemptNumber,
                attemptNumber);
        }

        return payload;
    }

    private static bool SendAdAnalyticsEvent(
        string eventName,
        AnalyticsPayload payload)
    {
        return SendPayloadEvent(
            eventName,
            payload,
            requireAdsConsent: true);
    }

    public static bool TrackRewardedAdRequested(
        string placement = AnalyticsValues.PlacementPreload)
    {
        return TrackRewardedAdRequested(
            placement,
            AnalyticsValues.LoadTriggerStartup,
            null,
            0);
    }

    public static bool TrackRewardedAdRequested(
        string placement,
        string loadTrigger,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddLoadMetadata(
            CreateAdPayload(placement, adUnitId),
            loadTrigger,
            attemptNumber);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdRequested,
            payload);
    }

    public static bool TrackRewardedAdLoaded(
        string placement = AnalyticsValues.PlacementPreload)
    {
        return TrackRewardedAdLoaded(
            placement,
            AnalyticsValues.LoadTriggerStartup,
            null,
            0);
    }

    public static bool TrackRewardedAdLoaded(
        string placement,
        string loadTrigger,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddLoadMetadata(
                CreateAdPayload(placement, adUnitId),
                loadTrigger,
                attemptNumber)
            .AddBool(AnalyticsParams.IsLoaded, true);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdLoaded,
            payload);
    }

    public static bool TrackRewardedAdLoadFailed(
        string placement,
        string loadTrigger,
        string adUnitId,
        int attemptNumber,
        int cooldownSeconds)
    {
        AnalyticsPayload payload = AddLoadMetadata(
                CreateAdPayload(placement, adUnitId),
                loadTrigger,
                attemptNumber)
            .AddBool(AnalyticsParams.IsLoaded, false)
            .AddChoice(
                AnalyticsParams.ErrorType,
                AnalyticsValues.ErrorTypeLoadFailed,
                AdErrorTypes);

        if (cooldownSeconds > 0)
        {
            payload.AddInt(
                AnalyticsParams.CooldownSeconds,
                cooldownSeconds);
        }

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdLoadFailed,
            payload);
    }

    public static bool TrackRewardedAdShowRequested(
        string placement)
    {
        return TrackRewardedAdShowRequested(placement, null, 0);
    }

    public static bool TrackRewardedAdShowRequested(
        string placement,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
                CreateAdPayload(placement, adUnitId),
                attemptNumber)
            .AddBool(AnalyticsParams.IsLoaded, true);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdShowRequested,
            payload);
    }

    public static bool TrackRewardedAdShown(string placement)
    {
        return TrackRewardedAdShown(placement, null, 0);
    }

    public static bool TrackRewardedAdShown(
        string placement,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
            CreateAdPayload(placement, adUnitId),
            attemptNumber);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdShown,
            payload);
    }

    public static bool TrackRewardedAdClicked(string placement)
    {
        return TrackRewardedAdClicked(placement, null, 0);
    }

    public static bool TrackRewardedAdClicked(
        string placement,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
            CreateAdPayload(placement, adUnitId),
            attemptNumber);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdClicked,
            payload);
    }

    public static bool TrackRewardedAdCompleted(
        string placement,
        string rewardType,
        int rewardAmount)
    {
        return TrackRewardedAdCompleted(
            placement,
            rewardType,
            rewardAmount,
            null,
            0);
    }

    public static bool TrackRewardedAdCompleted(
        string placement,
        string rewardType,
        int rewardAmount,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
            CreateAdPayload(placement, adUnitId),
            attemptNumber);

        if (!string.IsNullOrWhiteSpace(rewardType))
        {
            payload.AddString(
                AnalyticsParams.RewardType,
                rewardType,
                40);
        }

        if (rewardAmount > 0)
        {
            payload.AddInt(
                AnalyticsParams.RewardAmount,
                rewardAmount);
        }

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdCompleted,
            payload);
    }

    public static bool TrackRewardedAdDismissed(
        string placement,
        bool rewarded,
        string rewardType,
        int rewardAmount)
    {
        return TrackRewardedAdDismissed(
            placement,
            rewarded,
            rewardType,
            rewardAmount,
            null,
            0);
    }

    public static bool TrackRewardedAdDismissed(
        string placement,
        bool rewarded,
        string rewardType,
        int rewardAmount,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
                CreateAdPayload(placement, adUnitId),
                attemptNumber)
            .AddBool(AnalyticsParams.Rewarded, rewarded);

        if (rewarded)
        {
            if (!string.IsNullOrWhiteSpace(rewardType))
            {
                payload.AddString(
                    AnalyticsParams.RewardType,
                    rewardType,
                    40);
            }

            if (rewardAmount > 0)
            {
                payload.AddInt(
                    AnalyticsParams.RewardAmount,
                    rewardAmount);
            }
        }

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdDismissed,
            payload);
    }

    public static bool TrackRewardedAdFailed(
        string placement,
        string stage,
        string errorType)
    {
        return TrackRewardedAdFailed(
            placement,
            stage,
            errorType,
            null,
            0);
    }

    public static bool TrackRewardedAdFailed(
        string placement,
        string stage,
        string errorType,
        string adUnitId,
        int attemptNumber)
    {
        AnalyticsPayload payload = AddShowMetadata(
                CreateAdPayload(placement, adUnitId),
                attemptNumber)
            .AddChoice(
                AnalyticsParams.Stage,
                stage,
                AdStages)
            .AddChoice(
                AnalyticsParams.ErrorType,
                errorType,
                AdErrorTypes);

        /*
         * error_code намеренно не передаётся: Yandex Mobile Ads Unity
         * 8.3.0 отдаёт только текстовое Message/AdUnitId, а сырой текст
         * ошибки в аналитику не отправляется.
         */

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdFailed,
            payload);
    }

    public static bool TrackRewardedAdNotConfigured(
        string placement)
    {
        return TrackRewardedAdNotConfigured(placement, null);
    }

    public static bool TrackRewardedAdNotConfigured(
        string placement,
        string adUnitId)
    {
        AnalyticsPayload payload = CreateAdPayload(placement, adUnitId)
            .AddChoice(
                AnalyticsParams.Stage,
                "config",
                AdStages)
            .AddChoice(
                AnalyticsParams.ErrorType,
                AnalyticsValues.ErrorTypeNotConfigured,
                AdErrorTypes);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdNotConfigured,
            payload);
    }

    public static bool TrackRewardedAdUnavailable(
        string placement)
    {
        return TrackRewardedAdUnavailable(placement, 0, null);
    }

    public static bool TrackRewardedAdUnavailable(
        string placement,
        int cooldownSeconds,
        string adUnitId)
    {
        AnalyticsPayload payload = CreateAdPayload(placement, adUnitId)
            .AddBool(AnalyticsParams.IsLoaded, false)
            .AddChoice(
                AnalyticsParams.Stage,
                "show_request",
                AdStages)
            .AddChoice(
                AnalyticsParams.ErrorType,
                AnalyticsValues.ErrorTypeNotLoaded,
                AdErrorTypes);

        if (cooldownSeconds > 0)
        {
            payload.AddInt(
                AnalyticsParams.CooldownSeconds,
                cooldownSeconds);
        }

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdUnavailable,
            payload);
    }

    /// <summary>
    /// Обрабатывает impression, дедуплицирует его по ключу попытки показа,
    /// отправляет rewarded_ad_impression и при валидном положительном
    /// доходе — Ad Revenue в AppMetrica. Нулевой/отсутствующий доход не
    /// превращается в фиктивную сумму.
    ///
    /// Ключ попытки уникален в пределах установки (GUID показыва + номер +
    /// placement), поэтому его хеш можно безопасно использовать для
    /// восстановления после перезапуска. Незавершённая отправка сохраняет
    /// минимальные нормализованные ILRD-поля конкретного impression;
    /// успешно обработанные impression запоминаются только SHA-256-хешами
    /// (ограниченный список последних 128).
    /// </summary>
    public static bool TrackRewardedAdImpression(
        string rawData,
        string placement,
        string adUnitId,
        string attemptKey)
    {
        if (!CanSendAnalytics(requireAdsConsent: true))
            return false;

        string key = string.IsNullOrWhiteSpace(attemptKey)
            ? (placement ?? "other") + "|" + (rawData ?? string.Empty)
            : attemptKey.Trim();
        string keyHash = AnalyticsDedupe.StableKey(key);

        EnsureAdImpressionHistoryLoaded();

        PendingAdRevenueStore store = LoadAdPendingStore();
        PendingAdRevenueState state = FindAdPending(store, keyHash);

        if (state == null)
        {
            if (reportedAdImpressions.Contains(key) ||
                completedAdImpressions.Contains(keyHash))
            {
                return false;
            }

            /*
             * Очередь ограничена. При заполнении сначала пробуем отправить
             * накопленные записи. Если места всё равно нет, новую запись
             * не сохраняем (чужие pending-записи не удаляем и не
             * перезаписываем), SDK для нового impression не вызываем и
             * фиксируем предупреждение. Повторный callback с тем же ключом
             * сможет обработать impression после освобождения места.
             */
            if (store.items.Count >= MaxPendingAdRevenueRecords)
            {
                if (!isFlushingAdPending)
                {
                    isFlushingAdPending = true;

                    try
                    {
                        FlushAdPendingStore(store);
                    }
                    finally
                    {
                        isFlushingAdPending = false;
                    }
                }

                if (store.items.Count >= MaxPendingAdRevenueRecords)
                {
                    Debug.LogWarning(
                        "[Analytics] Pending ad revenue queue is full (" +
                        MaxPendingAdRevenueRecords + "): impression " +
                        "не отправлен, новая запись Ad Revenue не сохранена, " +
                        "SDK не вызывался.");
                    return false;
                }
            }

            state = CreatePendingAdState(
                keyHash,
                rawData,
                placement,
                adUnitId);
            store.items.Add(state);

            /*
             * Сохраняем нормализованные данные impression до вызова SDK:
             * при исключении/обрыве процесса повтор использует именно их,
             * а не новый callback или пересчитанный доход.
             */
            SaveAdPendingStore(store);
        }
        else if (reportedAdImpressions.Contains(key) && !state.eventSent)
        {
            state.eventSent = true;
        }

        bool eventSentNow;
        bool done = ProcessAdPendingState(state, key, out eventSentNow);

        if (done)
        {
            store.items.Remove(state);
            RememberCompletedAdImpression(keyHash);
        }

        SaveAdPendingStore(store);
        return eventSentNow;
    }

    private static PendingAdRevenueState CreatePendingAdState(
        string keyHash,
        string rawData,
        string placement,
        string adUnitId)
    {
        AdRevenueInfo info;
        bool hasRevenue =
            AdRevenueParser.TryParse(rawData, out info) &&
            info != null &&
            info.HasRevenue;

        string safePlacement = NormalizePlacement(placement);
        string effectiveUnitId = hasRevenue &&
            !string.IsNullOrWhiteSpace(info.AdUnitId)
                ? info.AdUnitId
                : adUnitId;

        return new PendingAdRevenueState
        {
            keyHash = keyHash,
            placement = safePlacement,
            adUnitId = NormalizeAdUnitId(effectiveUnitId),
            network = hasRevenue ? info.AdNetwork : null,
            currency = hasRevenue ? info.Currency : null,
            revenueText = hasRevenue
                ? info.Revenue.ToString(CultureInfo.InvariantCulture)
                : null,
            precision = hasRevenue ? info.Precision : null,
            eventSent = false,
            revenuePending = hasRevenue
        };
    }

    private static bool ProcessAdPendingState(
        PendingAdRevenueState state,
        string rawAttemptKey,
        out bool eventSentNow)
    {
        eventSentNow = false;

        if (state == null)
            return true;

        if (!state.eventSent)
        {
            bool sent = SendAdAnalyticsEvent(
                AnalyticsEvents.RewardedAdImpression,
                CreateAdPayload(state.placement, state.adUnitId));

            if (sent)
            {
                state.eventSent = true;
                eventSentNow = true;

                if (!string.IsNullOrEmpty(rawAttemptKey))
                    reportedAdImpressions.Add(rawAttemptKey);
            }
        }

        if (state.revenuePending)
        {
            if (TrySendPendingAdRevenue(state))
                state.revenuePending = false;
        }

        return state.eventSent && !state.revenuePending;
    }

    private static bool TrySendPendingAdRevenue(
        PendingAdRevenueState state)
    {
        if (state == null || !state.revenuePending)
            return true;

        if (!CanSendAnalytics(requireAdsConsent: true))
            return false;

        if (string.IsNullOrWhiteSpace(state.currency) ||
            string.IsNullOrWhiteSpace(state.revenueText))
        {
            return true;
        }

        string currency = null;

        if (!PurchaseAnalyticsLogic.TryNormalizeCurrency(
                state.currency,
                out currency))
        {
            return true;
        }

        decimal revenue;

        if (!decimal.TryParse(
                state.revenueText,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out revenue) ||
            revenue <= 0m)
        {
            return true;
        }

        AdRevenueInfo info = new AdRevenueInfo
        {
            Revenue = revenue,
            Currency = currency,
            NetworkName = state.network,
            AdUnitId = state.adUnitId,
            Precision = state.precision,
            HasRevenue = true,
            HasValidJson = true
        };

        return ReportAdRevenueInternal(
            info,
            state.placement,
            state.adUnitId);
    }

    private static bool ReportAdRevenueInternal(
        AdRevenueInfo info,
        string placement,
        string adUnitId)
    {
        if (info == null || !info.HasRevenue)
            return false;

        if (!CanSendAnalytics(requireAdsConsent: true))
            return false;

        try
        {
            string safePlacement = NormalizePlacement(placement);
            string unitId = !string.IsNullOrWhiteSpace(info.AdUnitId)
                ? info.AdUnitId
                : adUnitId;

            AdRevenue adRevenue = new AdRevenue(
                info.Revenue,
                info.Currency)
            {
                AdNetwork = info.AdNetwork,
                AdPlacementId = safePlacement,
                AdPlacementName = safePlacement,
                AdType = AdType.Rewarded,
                AdUnitId = string.IsNullOrWhiteSpace(unitId)
                    ? null
                    : unitId,
                AdUnitName = AnalyticsValues.AdFormatRewarded,
                Precision = info.Precision,
                Payload = new Dictionary<string, string>
                {
                    { "placement", safePlacement },
                    { "ad_format", AnalyticsValues.AdFormatRewarded },
                    { "source", "yandex_ilrd" }
                }
            };

            string diagnostic = BuildAdRevenueDiagnostic(
                info,
                safePlacement,
                adRevenue);

            ReportAdRevenueToSdk(adRevenue, diagnostic);

            TrackedAdRevenueCount++;
            NotifyAdRevenueObserver(diagnostic);
            DebugLog(
                "[Analytics] ad_revenue " +
                info.Revenue.ToString(
                    "0.######",
                    CultureInfo.InvariantCulture) +
                " " + info.Currency +
                " placement=" + safePlacement);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] AppMetrica.ReportAdRevenue failed: " +
                exception.GetType().Name);
            return false;
        }
    }

    private static void ReportAdRevenueToSdk(
        AdRevenue adRevenue,
        string diagnostic)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        AppMetrica.ReportAdRevenue(adRevenue);
#elif UNITY_EDITOR || DEVELOPMENT_BUILD
        /*
         * Без тестового sender вызов не считается успешным: Ad Revenue
         * остаётся в pending и может быть повторён.
         */
        Action<string> sender = TestReportAdRevenueSender;

        if (sender == null)
        {
            throw new InvalidOperationException(
                "TestReportAdRevenueSender is not configured");
        }

        sender(diagnostic);
#else
        throw new NotSupportedException(
            "AppMetrica.ReportAdRevenue is unavailable on this platform");
#endif
    }

    private static string BuildAdRevenueDiagnostic(
        AdRevenueInfo info,
        string placement,
        AdRevenue adRevenue)
    {
        StringBuilder payload = new StringBuilder();

        if (adRevenue != null && adRevenue.Payload != null)
        {
            payload.Append("{");
            bool first = true;

            foreach (KeyValuePair<string, string> pair in
                     adRevenue.Payload)
            {
                if (!first)
                    payload.Append(",");

                first = false;
                payload.Append("\"")
                    .Append(pair.Key)
                    .Append("\":\"")
                    .Append(pair.Value)
                    .Append("\"");
            }

            payload.Append("}");
        }

        return new AnalyticsPayload()
            .AddString(
                "revenue",
                info.Revenue.ToString(
                    "0.######",
                    CultureInfo.InvariantCulture))
            .AddString("currency", info.Currency)
            .AddString("ad_network", info.AdNetwork)
            .AddString("placement", placement)
            .AddString("precision", info.Precision)
            .AddString("ad_unit_id", info.AdUnitId)
            .AddString("revenue_value", adRevenue.AdRevenueValue)
            .AddString("payload", payload.ToString())
            .ToJson();
    }

    private static void NotifyAdRevenueObserver(string diagnosticJson)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        try
        {
            Action<string> observer = TestAdRevenueObserver;

            if (observer != null)
                observer(diagnosticJson);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Ad revenue observer failed: " +
                exception.GetType().Name);
        }
#endif
    }

    private static void EnsureAdImpressionHistoryLoaded()
    {
        if (adImpressionHistoryLoaded)
            return;

        adImpressionHistoryLoaded = true;
        completedAdImpressions.Clear();

        try
        {
            string raw = PlayerPrefs.GetString(
                CompletedAdImpressionsKey,
                string.Empty);

            if (string.IsNullOrEmpty(raw))
                return;

            string[] parts = raw.Split(
                new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();

                if (part.Length == 32 &&
                    !completedAdImpressions.Contains(part))
                {
                    completedAdImpressions.Add(part);
                }
            }

            while (completedAdImpressions.Count >
                   MaxRememberedAdImpressions)
            {
                completedAdImpressions.RemoveAt(0);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Ad impression history load failed: " +
                exception.GetType().Name);
        }
    }

    private static void RememberCompletedAdImpression(string keyHash)
    {
        if (string.IsNullOrEmpty(keyHash))
            return;

        EnsureAdImpressionHistoryLoaded();

        if (!completedAdImpressions.Contains(keyHash))
            completedAdImpressions.Add(keyHash);

        while (completedAdImpressions.Count >
               MaxRememberedAdImpressions)
        {
            completedAdImpressions.RemoveAt(0);
        }

        try
        {
            PlayerPrefs.SetString(
                CompletedAdImpressionsKey,
                string.Join(
                    ",",
                    completedAdImpressions.ToArray()));
            PlayerPrefs.Save();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Ad impression history save failed: " +
                exception.GetType().Name);
        }
    }

    private static PendingAdRevenueStore LoadAdPendingStore()
    {
        PendingAdRevenueStore store = null;
        string json = PlayerPrefs.GetString(
            AdRevenuePendingStoreKey,
            string.Empty);

        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                store = JsonUtility.FromJson<PendingAdRevenueStore>(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[Analytics] Pending ad revenue store is corrupted: " +
                    exception.GetType().Name);
            }
        }

        if (store == null || store.items == null)
            store = new PendingAdRevenueStore();

        for (int i = store.items.Count - 1; i >= 0; i--)
        {
            PendingAdRevenueState item = store.items[i];
            bool valid =
                item != null &&
                !string.IsNullOrEmpty(item.keyHash) &&
                item.keyHash.Length == 32 &&
                item.placement != null &&
                item.placement.Length <= 64;

            if (valid && item.revenuePending)
            {
                string normalized = null;
                decimal revenue;
                valid =
                    PurchaseAnalyticsLogic.TryNormalizeCurrency(
                        item.currency,
                        out normalized) &&
                    item.currency == normalized &&
                    decimal.TryParse(
                        item.revenueText,
                        NumberStyles.Number,
                        CultureInfo.InvariantCulture,
                        out revenue) &&
                    revenue > 0m;
            }

            if (!valid)
                store.items.RemoveAt(i);
        }

        return store;
    }

    private static void SaveAdPendingStore(
        PendingAdRevenueStore store)
    {
        try
        {
            if (store == null ||
                store.items == null ||
                store.items.Count == 0)
            {
                PlayerPrefs.DeleteKey(AdRevenuePendingStoreKey);
            }
            else
            {
                PlayerPrefs.SetString(
                    AdRevenuePendingStoreKey,
                    JsonUtility.ToJson(store));
            }

            PlayerPrefs.Save();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Failed to persist pending ad revenue: " +
                exception.GetType().Name);
        }
    }

    private static PendingAdRevenueState FindAdPending(
        PendingAdRevenueStore store,
        string keyHash)
    {
        if (store == null ||
            store.items == null ||
            string.IsNullOrEmpty(keyHash))
        {
            return null;
        }

        for (int i = 0; i < store.items.Count; i++)
        {
            if (store.items[i] != null &&
                store.items[i].keyHash == keyHash)
            {
                return store.items[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Повторные попытки только для незавершённых impression/Ad Revenue.
    /// Использует сохранённые исходные данные impression; не пересчитывает
    /// доход, не создаёт запись для нулевого/невалидного ILRD, не работает
    /// без обоих согласий. Вызывается на явных триггерах жизненного цикла
    /// без таймеров и бесконечных циклов.
    /// </summary>
    private static void RetryPendingAdRevenue()
    {
        if (isFlushingAdPending ||
            !CanSendAnalytics(requireAdsConsent: true))
        {
            return;
        }

        isFlushingAdPending = true;

        try
        {
            EnsureAdImpressionHistoryLoaded();
            PendingAdRevenueStore store = LoadAdPendingStore();
            FlushAdPendingStore(store);
        }
        finally
        {
            isFlushingAdPending = false;
        }
    }

    /// <summary>
    /// Один проход по накопленным pending-impression/Ad Revenue без
    /// создания новых записей и без бесконечных повторов. Вызывающий код
    /// удерживает guard isFlushingAdPending.
    /// </summary>
    private static bool FlushAdPendingStore(
        PendingAdRevenueStore store)
    {
        bool madeProgress = false;

        try
        {
            if (store == null || store.items == null)
                return false;

            for (int i = store.items.Count - 1; i >= 0; i--)
            {
                if (!CanSendAnalytics(requireAdsConsent: true))
                    break;

                PendingAdRevenueState state = store.items[i];
                bool done = ProcessAdPendingState(
                    state,
                    null,
                    out _);

                if (done)
                {
                    store.items.RemoveAt(i);
                    madeProgress = true;
                    RememberCompletedAdImpression(state.keyHash);
                }

                SaveAdPendingStore(store);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Pending ad revenue retry failed: " +
                exception.GetType().Name);
        }

        return madeProgress;
    }

    // =========================================================
    // ВОЗРОЖДЕНИЕ И ВЫДАЧА НАГРАДЫ
    // =========================================================

    private static readonly string[] ReviveMethods =
    {
        AnalyticsValues.ReviveMethodAd,
        AnalyticsValues.ReviveMethodCrystals
    };

    private static readonly string[] ReviveFailReasons =
    {
        AnalyticsValues.ErrorTypeInsufficientBalance,
        "ad_not_available",
        "other"
    };

    public static bool TrackReviveAttempted(
        string method,
        int cost,
        int reviveIndex,
        string gameMode)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddChoice(
                AnalyticsParams.Method,
                method,
                ReviveMethods)
            .AddString(
                AnalyticsParams.Placement,
                AnalyticsValues.PlacementRevive)
            .AddChoice(
                AnalyticsParams.GameMode,
                gameMode,
                GameModes);

        if (reviveIndex > 0)
            payload.AddInt(AnalyticsParams.ReviveIndex, reviveIndex);

        if (method == AnalyticsValues.ReviveMethodCrystals)
            payload.AddInt(AnalyticsParams.Cost, cost);

        if (method == AnalyticsValues.ReviveMethodAd)
        {
            return SendAdAnalyticsEvent(
                AnalyticsEvents.ReviveAttempted,
                payload);
        }

        return SendGameEvent(AnalyticsEvents.ReviveAttempted, payload);
    }

    public static bool TrackReviveCompleted(
        string method,
        int crystalsSpent,
        int reviveIndex,
        string gameMode)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddChoice(
                AnalyticsParams.Method,
                method,
                ReviveMethods)
            .AddString(
                AnalyticsParams.Placement,
                AnalyticsValues.PlacementRevive)
            .AddInt(
                AnalyticsParams.CrystalsSpent,
                crystalsSpent)
            .AddChoice(
                AnalyticsParams.GameMode,
                gameMode,
                GameModes);

        if (reviveIndex > 0)
            payload.AddInt(AnalyticsParams.ReviveIndex, reviveIndex);

        if (method == AnalyticsValues.ReviveMethodAd)
        {
            return SendAdAnalyticsEvent(
                AnalyticsEvents.ReviveCompleted,
                payload);
        }

        return SendGameEvent(AnalyticsEvents.ReviveCompleted, payload);
    }

    public static bool TrackReviveFailed(
        string method,
        string reason,
        int cost,
        int reviveIndex,
        string gameMode)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddChoice(
                AnalyticsParams.Method,
                method,
                ReviveMethods)
            .AddString(
                AnalyticsParams.Placement,
                AnalyticsValues.PlacementRevive)
            .AddChoice(
                AnalyticsParams.Reason,
                reason,
                ReviveFailReasons)
            .AddChoice(
                AnalyticsParams.GameMode,
                gameMode,
                GameModes);

        if (reviveIndex > 0)
            payload.AddInt(AnalyticsParams.ReviveIndex, reviveIndex);

        if (cost > 0)
            payload.AddInt(AnalyticsParams.Cost, cost);

        return SendGameEvent(AnalyticsEvents.ReviveFailed, payload);
    }

    public static bool TrackRewardGranted(
        string placement,
        string rewardType,
        int rewardAmount)
    {
        AnalyticsPayload payload = CreateAdPayload(placement);

        if (!string.IsNullOrWhiteSpace(rewardType))
        {
            payload.AddString(
                AnalyticsParams.RewardType,
                rewardType,
                40);
        }

        if (rewardAmount > 0)
        {
            payload.AddInt(
                AnalyticsParams.RewardAmount,
                rewardAmount);
        }

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardGranted,
            payload);
    }

    public static bool TrackRewardedCoinsGranted(
        int amount,
        string placement)
    {
        AnalyticsPayload payload = CreateAdPayload(placement)
            .AddInt(AnalyticsParams.Amount, amount)
            .AddString(
                AnalyticsParams.RewardType,
                AnalyticsValues.RewardTypeCoins)
            .AddInt(AnalyticsParams.RewardAmount, amount);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedCoinsGranted,
            payload);
    }
}
