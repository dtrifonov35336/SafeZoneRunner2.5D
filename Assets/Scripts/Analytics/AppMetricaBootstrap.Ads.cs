using System;
using System.Collections.Generic;
using System.Globalization;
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
    private static readonly HashSet<string> reportedAdImpressions =
        new HashSet<string>(StringComparer.Ordinal);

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

    private static void ResetAdAnalyticsState()
    {
        reportedAdImpressions.Clear();
    }

    private static AnalyticsPayload CreateAdPayload(string placement)
    {
        return new AnalyticsPayload()
            .AddString(
                AnalyticsParams.AdNetwork,
                AnalyticsValues.AdNetworkYandex)
            .AddString(
                AnalyticsParams.AdFormat,
                AnalyticsValues.AdFormatRewarded)
            .AddString(
                AnalyticsParams.Placement,
                string.IsNullOrWhiteSpace(placement)
                    ? "other"
                    : placement,
                64);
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
        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdRequested,
            CreateAdPayload(placement));
    }

    public static bool TrackRewardedAdLoaded(
        string placement = AnalyticsValues.PlacementPreload)
    {
        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdLoaded,
            CreateAdPayload(placement));
    }

    public static bool TrackRewardedAdShowRequested(
        string placement)
    {
        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdShowRequested,
            CreateAdPayload(placement));
    }

    public static bool TrackRewardedAdShown(string placement)
    {
        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdShown,
            CreateAdPayload(placement));
    }

    public static bool TrackRewardedAdClicked(string placement)
    {
        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdClicked,
            CreateAdPayload(placement));
    }

    public static bool TrackRewardedAdCompleted(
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
            AnalyticsEvents.RewardedAdCompleted,
            payload);
    }

    public static bool TrackRewardedAdDismissed(
        string placement,
        bool rewarded,
        string rewardType,
        int rewardAmount)
    {
        AnalyticsPayload payload = CreateAdPayload(placement)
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
        AnalyticsPayload payload = CreateAdPayload(placement)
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
        AnalyticsPayload payload = CreateAdPayload(placement)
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
        AnalyticsPayload payload = CreateAdPayload(placement)
            .AddChoice(
                AnalyticsParams.Stage,
                "show_request",
                AdStages)
            .AddChoice(
                AnalyticsParams.ErrorType,
                AnalyticsValues.ErrorTypeNotLoaded,
                AdErrorTypes);

        return SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdUnavailable,
            payload);
    }

    /// <summary>
    /// Обрабатывает impression, дедуплицирует его по ключу попытки показа,
    /// отправляет rewarded_ad_impression и при валидном положительном
    /// доходе — Ad Revenue в AppMetrica. Нулевой/отсутствующий доход не
    /// превращается в фиктивную сумму.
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

        if (reportedAdImpressions.Contains(key))
            return false;

        reportedAdImpressions.Add(key);

        SendAdAnalyticsEvent(
            AnalyticsEvents.RewardedAdImpression,
            CreateAdPayload(placement));

        AdRevenueInfo info;

        if (AdRevenueParser.TryParse(rawData, out info) &&
            info.HasRevenue)
        {
            ReportAdRevenueInternal(info, placement, adUnitId);
        }

        return true;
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
            string unitId = !string.IsNullOrWhiteSpace(info.AdUnitId)
                ? info.AdUnitId
                : adUnitId;

            AdRevenue adRevenue = new AdRevenue(
                info.Revenue,
                info.Currency)
            {
                AdNetwork = info.AdNetwork,
                AdPlacementId = placement,
                AdPlacementName = placement,
                AdType = AdType.Rewarded,
                AdUnitId = string.IsNullOrWhiteSpace(unitId)
                    ? null
                    : unitId,
                AdUnitName = AnalyticsValues.AdFormatRewarded,
                Precision = info.Precision,
                Payload = new Dictionary<string, string>
                {
                    { "placement", placement ?? "other" },
                    { "ad_format", AnalyticsValues.AdFormatRewarded },
                    { "source", "yandex_ilrd" }
                }
            };

#if UNITY_ANDROID && !UNITY_EDITOR
            AppMetrica.ReportAdRevenue(adRevenue);
#endif

            TrackedAdRevenueCount++;
            NotifyAdRevenueObserver(info, placement, adRevenue);
            DebugLog(
                "[Analytics] ad_revenue " +
                info.Revenue.ToString(
                    "0.######",
                    CultureInfo.InvariantCulture) +
                " " + info.Currency +
                " placement=" + placement);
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

    private static void NotifyAdRevenueObserver(
        AdRevenueInfo info,
        string placement,
        AdRevenue adRevenue)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        try
        {
            Action<string> observer = TestAdRevenueObserver;

            if (observer == null)
                return;

            AnalyticsPayload diagnostic = new AnalyticsPayload()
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
                .AddString(
                    "revenue_value",
                    adRevenue.AdRevenueValue);

            observer(diagnostic.ToJson());
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Ad revenue observer failed: " +
                exception.GetType().Name);
        }
#endif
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
