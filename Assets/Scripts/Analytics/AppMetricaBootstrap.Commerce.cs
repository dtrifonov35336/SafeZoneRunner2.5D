using System;
using System.Collections.Generic;
using Io.AppMetrica;
using UnityEngine;

/// <summary>
/// Коммерческая аналитика RuStore Pay.
///
/// Исходный purchaseId остаётся только во внутренней логике RuStore
/// (ShopManager: GrantPurchaseOnce/GetPurchase/UpdateAcknowledgement).
/// В AppMetrica он не передаётся: purchase_succeeded и Revenue.Payload не
/// содержат purchase_id. Локальный журнал идемпотентности использует
/// только стабильный SHA-256-хеш идентификатора.
///
/// Состояние выдачи товара (ShopManager) отделено от состояния отправки
/// purchase_succeeded и Revenue. Для незавершённых вызовов SDK хранится
/// минимальная запись: товар, цена в минорных единицах, валюта,
/// количество, sandbox, price_source и два флага. Сырой purchaseId и
/// платёжные реквизиты в ней не сохраняются. Повторная попытка идёт
/// только по явным триггерам жизненного цикла (активация, возврат
/// согласия, foreground, повторный callback) и использует сохранённые
/// подтверждённые данные, не инициируя новую покупку.
///
/// Сумма Revenue берётся из подтверждённого ProductPurchase.price/currency
/// (минорные единицы RuStore переводятся в micros для AppMetrica).
/// Если подтверждённая сумма недоступна, допускается официальная цена
/// каталога с явным price_source="catalog"; sandbox-платежи не попадают
/// в Revenue.
/// </summary>
public static partial class AppMetricaBootstrap
{
    private const string PurchaseSuccessKeyPrefix =
        "SafeZone_AnalyticsPurchaseSuccess_";

    private const string PurchasePendingStoreKey =
        "SafeZone_AnalyticsPurchasePending";

    private const int MaxPendingPurchaseRecords = 100;

    private static bool isFlushingPurchasePending;

    [Serializable]
    private sealed class PurchasePendingState
    {
        public string keyHash;
        public string productId;
        public int priceMinor;
        public string currency;
        public int quantity;
        public bool sandbox;
        public string priceSource;
        public bool eventSent;
        public bool revenuePending;
    }

    [Serializable]
    private sealed class PurchasePendingStore
    {
        public List<PurchasePendingState> items =
            new List<PurchasePendingState>();
    }

    private static readonly string[] PriceSources =
    {
        AnalyticsValues.PriceSourcePurchase,
        AnalyticsValues.PriceSourceCatalog,
        AnalyticsValues.PriceSourceUnavailable
    };

    private static readonly string[] PurchaseErrorTypes =
    {
        AnalyticsValues.ErrorTypePaymentError,
        AnalyticsValues.ErrorTypeCancelled,
        AnalyticsValues.ErrorTypeSdkException,
        AnalyticsValues.ErrorTypeEmptyResult,
        AnalyticsValues.ErrorTypeProductMismatch,
        AnalyticsValues.ErrorTypeProductUnknown,
        "other"
    };

    public static bool TrackPurchaseStarted(
        string productId,
        int priceMinor,
        string currency,
        int quantity)
    {
        if (!PurchaseAnalyticsLogic.IsKnownProductId(productId) ||
            quantity < 1)
        {
            return false;
        }

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(AnalyticsParams.ProductId, productId)
            .AddInt(AnalyticsParams.Quantity, quantity)
            .AddString(
                AnalyticsParams.PurchaseStatus,
                AnalyticsValues.PurchaseStatusStarted)
            .AddString(
                AnalyticsParams.PaymentProvider,
                AnalyticsValues.PaymentProviderRuStorePay);

        AddPriceFields(
            payload,
            priceMinor,
            currency,
            AnalyticsValues.PriceSourceCatalog);

        return SendGameEvent(
            AnalyticsEvents.PurchaseStarted,
            payload);
    }

    public static bool TrackPurchaseFailed(
        string requestedProductId,
        int priceMinor,
        string currency,
        int quantity,
        string errorType)
    {
        return TrackPurchaseTerminal(
            AnalyticsEvents.PurchaseFailed,
            AnalyticsValues.PurchaseStatusFailed,
            requestedProductId,
            priceMinor,
            currency,
            quantity,
            errorType);
    }

    public static bool TrackPurchaseCancelled(
        string requestedProductId,
        int priceMinor,
        string currency,
        int quantity)
    {
        return TrackPurchaseTerminal(
            AnalyticsEvents.PurchaseCancelled,
            AnalyticsValues.PurchaseStatusCancelled,
            requestedProductId,
            priceMinor,
            currency,
            quantity,
            AnalyticsValues.ErrorTypeCancelled);
    }

    /// <summary>
    /// Фиксирует успешную покупку строго после подтверждения RuStore и
    /// проверки соответствия товара. Исходный purchaseId используется
    /// только для вычисления SHA-256-ключа и не попадает в AppMetrica.
    ///
    /// Повторный вызов с тем же purchaseId (callback, restore, перезапуск):
    ///  * не выдаёт товар повторно (это отдельный журнал ShopManager);
    ///  * не отправляет purchase_succeeded повторно, если SDK его принял;
    ///  * может безопасно повторить только незавершённую часть Revenue
    ///    или события по сохранённой записи.
    ///
    /// Возвращает true, только если в этом вызове purchase_succeeded был
    /// передан SDK без синхронного исключения. Это не подтверждение
    /// доставки на сервер AppMetrica.
    /// </summary>
    public static bool TrackPurchaseSucceeded(
        string requestedProductId,
        string resultProductId,
        string purchaseId,
        int priceMinor,
        string currency,
        int quantity,
        bool sandbox,
        bool confirmed,
        string priceSource)
    {
        if (!PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                requestedProductId,
                resultProductId,
                purchaseId,
                quantity,
                confirmed))
        {
            return false;
        }

        if (!CanSendAnalytics(requireAdsConsent: false))
            return false;

        string keyHash =
            PurchaseAnalyticsLogic.StablePurchaseKey(purchaseId);
        string successKey = PurchaseSuccessKeyPrefix + keyHash;
        bool eventAlreadySent = PlayerPrefs.GetInt(successKey, 0) == 1;

        PurchasePendingStore store = LoadPurchasePendingStore();
        PurchasePendingState state = FindPurchasePending(store, keyHash);

        if (state == null)
        {
            /*
             * Если purchase_succeeded уже был принят SDK, а незавершённой
             * записи нет — вся аналитика этой покупки завершена. Повторный
             * callback/restore/перезапуск ничего не отправляет.
             */
            if (eventAlreadySent)
                return false;

            /*
             * Очередь ограничена. Сначала пробуем отправить уже накопленные
             * незавершённые записи, чтобы освободить место. Если после этого
             * очередь всё ещё заполнена, не перезаписываем и не удаляем
             * чужие подтверждённые записи: новая запись не сохраняется,
             * SDK для неё не вызывается, пишем диагностическое
             * предупреждение и возвращаем false.
             */
            if (store.items.Count >= MaxPendingPurchaseRecords)
            {
                if (!isFlushingPurchasePending)
                {
                    isFlushingPurchasePending = true;

                    try
                    {
                        FlushPurchasePendingStore(store);
                    }
                    finally
                    {
                        isFlushingPurchasePending = false;
                    }
                }

                if (store.items.Count >= MaxPendingPurchaseRecords)
                {
                    Debug.LogWarning(
                        "[Analytics] Pending purchase queue is full (" +
                        MaxPendingPurchaseRecords + "): новая запись " +
                        "Revenue не сохранена, SDK не вызывался.");
                    return false;
                }
            }

            state = CreatePurchasePendingState(
                keyHash,
                requestedProductId,
                priceMinor,
                currency,
                quantity,
                sandbox,
                priceSource);

            store.items.Add(state);

            /*
             * Сохраняем намерение до вызова SDK: при обрыве процесса
             * незавершённая часть останется для безопасного повтора.
             */
            SavePurchasePendingStore(store);
        }
        else
        {
            if (eventAlreadySent && !state.eventSent)
                state.eventSent = true;
            else if (state.eventSent && !eventAlreadySent)
            {
                PlayerPrefs.SetInt(successKey, 1);
                PlayerPrefs.Save();
            }
        }

        bool eventSentNow;
        bool done = ProcessPurchasePendingState(state, out eventSentNow);

        if (done)
            store.items.Remove(state);

        SavePurchasePendingStore(store);
        return eventSentNow;
    }

    private static bool TrackPurchaseTerminal(
        string eventName,
        string status,
        string requestedProductId,
        int priceMinor,
        string currency,
        int quantity,
        string errorType)
    {
        if (quantity < 1)
            quantity = 1;

        string safeProductId =
            PurchaseAnalyticsLogic.IsKnownProductId(requestedProductId)
                ? requestedProductId
                : "unknown";

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(AnalyticsParams.ProductId, safeProductId)
            .AddString(AnalyticsParams.PurchaseStatus, status)
            .AddString(
                AnalyticsParams.PaymentProvider,
                AnalyticsValues.PaymentProviderRuStorePay)
            .AddInt(AnalyticsParams.Quantity, quantity)
            .AddChoice(
                AnalyticsParams.ErrorType,
                string.IsNullOrWhiteSpace(errorType)
                    ? "other"
                    : errorType,
                PurchaseErrorTypes);

        AddPriceFields(
            payload,
            priceMinor,
            currency,
            AnalyticsValues.PriceSourceCatalog);

        return SendGameEvent(eventName, payload);
    }

    private static void AddPriceFields(
        AnalyticsPayload payload,
        int priceMinor,
        string currency,
        string priceSource)
    {
        string normalizedCurrency = null;

        if (priceMinor <= 0 ||
            !PurchaseAnalyticsLogic.TryNormalizeCurrency(
                currency,
                out normalizedCurrency))
        {
            return;
        }

        payload
            .AddNumber(
                AnalyticsParams.Price,
                PurchaseAnalyticsLogic.PriceMinorToMajor(
                    priceMinor,
                    normalizedCurrency))
            .AddString(
                AnalyticsParams.Currency,
                normalizedCurrency)
            .AddChoice(
                AnalyticsParams.PriceSource,
                NormalizePriceSource(priceSource),
                PriceSources);
    }

    private static string NormalizePriceSource(string value)
    {
        if (value == AnalyticsValues.PriceSourcePurchase ||
            value == AnalyticsValues.PriceSourceCatalog)
        {
            return value;
        }

        return AnalyticsValues.PriceSourceUnavailable;
    }

    private static PurchasePendingState CreatePurchasePendingState(
        string keyHash,
        string productId,
        int priceMinor,
        string currency,
        int quantity,
        bool sandbox,
        string priceSource)
    {
        string normalizedCurrency = null;
        bool hasPrice = priceMinor > 0 &&
            PurchaseAnalyticsLogic.TryNormalizeCurrency(
                currency,
                out normalizedCurrency);

        return new PurchasePendingState
        {
            keyHash = keyHash,
            productId = productId,
            priceMinor = hasPrice ? priceMinor : 0,
            currency = hasPrice ? normalizedCurrency : null,
            quantity = quantity,
            sandbox = sandbox,
            priceSource = NormalizePriceSource(priceSource),
            eventSent = false,
            revenuePending = hasPrice && !sandbox
        };
    }

    /// <summary>
    /// Выполняет только незавершённые части одной покупки. Выдача товара
    /// здесь не участвует: ею управляет отдельный журнал ShopManager.
    /// </summary>
    private static bool ProcessPurchasePendingState(
        PurchasePendingState state,
        out bool eventSentNow)
    {
        eventSentNow = false;

        if (state == null)
            return true;

        if (!state.eventSent)
        {
            if (SendPurchaseSucceededEvent(state))
            {
                state.eventSent = true;
                eventSentNow = true;
                PlayerPrefs.SetInt(
                    PurchaseSuccessKeyPrefix + state.keyHash,
                    1);
                PlayerPrefs.Save();
            }
        }

        if (state.revenuePending)
        {
            if (TrySendPurchaseRevenue(state))
                state.revenuePending = false;
        }

        return state.eventSent && !state.revenuePending;
    }

    private static bool SendPurchaseSucceededEvent(
        PurchasePendingState state)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(
                AnalyticsParams.ProductId,
                state.productId)
            .AddString(
                AnalyticsParams.PurchaseStatus,
                AnalyticsValues.PurchaseStatusSucceeded)
            .AddString(
                AnalyticsParams.PaymentProvider,
                AnalyticsValues.PaymentProviderRuStorePay)
            .AddInt(AnalyticsParams.Quantity, state.quantity)
            .AddBool(AnalyticsParams.Sandbox, state.sandbox);

        AddPriceFields(
            payload,
            state.priceMinor,
            state.currency,
            state.priceSource);

        return SendGameEvent(
            AnalyticsEvents.PurchaseSucceeded,
            payload);
    }

    private static bool TrySendPurchaseRevenue(
        PurchasePendingState state)
    {
        if (state == null)
            return false;

        if (state.sandbox ||
            state.priceMinor <= 0 ||
            string.IsNullOrEmpty(state.currency))
        {
            return true;
        }

        if (!CanSendAnalytics(requireAdsConsent: false))
            return false;

        string currency = null;

        if (!PurchaseAnalyticsLogic.TryNormalizeCurrency(
                state.currency,
                out currency))
        {
            return false;
        }

        long priceMicros;

        if (!PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                state.priceMinor,
                currency,
                out priceMicros))
        {
            return false;
        }

        try
        {
            string priceSource = NormalizePriceSource(state.priceSource);

            /*
             * Revenue.Payload не содержит purchase_id: только источник
             * цены, признак sandbox=false, провайдер и количество.
             */
            string revenuePayload = new AnalyticsPayload()
                .AddString(
                    AnalyticsParams.PriceSource,
                    priceSource)
                .AddBool(AnalyticsParams.Sandbox, false)
                .AddString(
                    AnalyticsParams.PaymentProvider,
                    AnalyticsValues.PaymentProviderRuStorePay)
                .AddInt(AnalyticsParams.Quantity, state.quantity)
                .ToJson();

            Revenue revenue = new Revenue(priceMicros, currency)
            {
                ProductID = state.productId,
                Quantity = state.quantity,
                Payload = revenuePayload
            };

            string diagnostic = BuildRevenueDiagnostic(
                revenue,
                state.productId,
                priceMicros,
                currency,
                state.quantity,
                priceSource);

            ReportRevenueToSdk(revenue, diagnostic);

            TrackedRevenueCount++;
            NotifyRevenueObserver(diagnostic);

            DebugLog(
                "[Analytics] revenue " + state.productId + " " +
                priceMicros + " micros " + currency);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] AppMetrica.ReportRevenue failed: " +
                exception.GetType().Name);
            return false;
        }
    }

    private static void ReportRevenueToSdk(
        Revenue revenue,
        string diagnostic)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        AppMetrica.ReportRevenue(revenue);
#elif UNITY_EDITOR || DEVELOPMENT_BUILD
        /*
         * В Editor/Development-тестах вызов SDK подменяется швом:
         * делегат получает диагностические данные и может бросить
         * исключение, как это сделал бы SDK. Если тестовый sender не
         * установлен, вызов не считается успешным: Revenue остаётся
         * в pending и получит повторную попытку.
         */
        Action<string> sender = TestReportRevenueSender;

        if (sender == null)
        {
            throw new InvalidOperationException(
                "TestReportRevenueSender is not configured");
        }

        sender(diagnostic);
#else
        throw new NotSupportedException(
            "AppMetrica.ReportRevenue is unavailable on this platform");
#endif
    }

    private static string BuildRevenueDiagnostic(
        Revenue revenue,
        string productId,
        long priceMicros,
        string currency,
        int quantity,
        string priceSource)
    {
        return new AnalyticsPayload()
            .AddString("product_id", productId)
            .AddLong("price_micros", priceMicros)
            .AddString("currency", currency)
            .AddInt("quantity", quantity)
            .AddString("price_source", priceSource)
            .AddString(
                "payload",
                revenue != null ? revenue.Payload : null)
            .ToJson();
    }

    private static void NotifyRevenueObserver(string diagnosticJson)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        try
        {
            Action<string> observer = TestRevenueObserver;

            if (observer != null)
                observer(diagnosticJson);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Revenue observer failed: " +
                exception.GetType().Name);
        }
#endif
    }

    private static PurchasePendingStore LoadPurchasePendingStore()
    {
        PurchasePendingStore store = null;
        string json = PlayerPrefs.GetString(
            PurchasePendingStoreKey,
            string.Empty);

        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                store = JsonUtility.FromJson<PurchasePendingStore>(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[Analytics] Pending purchase store is corrupted: " +
                    exception.GetType().Name);
            }
        }

        if (store == null || store.items == null)
            store = new PurchasePendingStore();

        for (int i = store.items.Count - 1; i >= 0; i--)
        {
            PurchasePendingState item = store.items[i];
            bool valid =
                item != null &&
                !string.IsNullOrEmpty(item.keyHash) &&
                item.keyHash.Length == 32 &&
                PurchaseAnalyticsLogic.IsKnownProductId(item.productId) &&
                item.quantity >= 1 &&
                item.priceMinor >= 0;

            if (valid && item.priceMinor > 0)
            {
                string normalized = null;
                valid = PurchaseAnalyticsLogic.TryNormalizeCurrency(
                    item.currency,
                    out normalized);
                if (valid)
                    item.currency = normalized;
            }

            if (valid && item.sandbox && item.revenuePending)
                valid = false;

            if (valid)
                item.priceSource =
                    NormalizePriceSource(item.priceSource);

            if (!valid)
                store.items.RemoveAt(i);
        }

        return store;
    }

    private static void SavePurchasePendingStore(
        PurchasePendingStore store)
    {
        try
        {
            if (store == null ||
                store.items == null ||
                store.items.Count == 0)
            {
                PlayerPrefs.DeleteKey(PurchasePendingStoreKey);
            }
            else
            {
                PlayerPrefs.SetString(
                    PurchasePendingStoreKey,
                    JsonUtility.ToJson(store));
            }

            PlayerPrefs.Save();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Failed to persist pending purchase state: " +
                exception.GetType().Name);
        }
    }

    private static PurchasePendingState FindPurchasePending(
        PurchasePendingStore store,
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
    /// Безопасные повторные попытки только для незавершённых частей
    /// подтверждённых покупок. Вызывается на явных триггерах жизненного
    /// цикла; не содержит таймеров, потоков и бесконечных циклов.
    /// </summary>
    private static void RetryPendingPurchaseAnalytics()
    {
        if (isFlushingPurchasePending ||
            !CanSendAnalytics(requireAdsConsent: false))
        {
            return;
        }

        isFlushingPurchasePending = true;

        try
        {
            PurchasePendingStore store = LoadPurchasePendingStore();
            FlushPurchasePendingStore(store);
        }
        finally
        {
            isFlushingPurchasePending = false;
        }
    }

    /// <summary>
    /// Один проход по накопленным pending-покупкам без создания новых
    /// записей и без бесконечных повторов. Вызывающий код удерживает
    /// guard isFlushingPurchasePending.
    /// </summary>
    private static bool FlushPurchasePendingStore(
        PurchasePendingStore store)
    {
        bool madeProgress = false;

        try
        {
            if (store == null || store.items == null)
                return false;

            for (int i = store.items.Count - 1; i >= 0; i--)
            {
                if (!CanSendAnalytics(requireAdsConsent: false))
                    break;

                PurchasePendingState state = store.items[i];
                bool done = ProcessPurchasePendingState(
                    state,
                    out _);

                if (done)
                {
                    store.items.RemoveAt(i);
                    madeProgress = true;
                }

                SavePurchasePendingStore(store);
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Pending purchase retry failed: " +
                exception.GetType().Name);
        }

        return madeProgress;
    }

    private static void ResetCommerceAnalyticsState()
    {
        isFlushingPurchasePending = false;
    }
}
