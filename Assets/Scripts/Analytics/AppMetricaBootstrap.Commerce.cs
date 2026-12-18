using System;
using System.Collections.Generic;
using Io.AppMetrica;
using UnityEngine;

/// <summary>
/// Коммерческая аналитика RuStore Pay.
///
/// purchase_succeeded и Revenue отправляются ровно один раз на purchaseId:
/// журнал хранит только стабильный SHA-256-хеш идентификатора покупки.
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
    /// проверки соответствия товара. Повторный вызов с тем же purchaseId
    /// (callback, restore, перезапуск) ничего не отправляет.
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

        string ledgerKey = PurchaseSuccessKeyPrefix +
            PurchaseAnalyticsLogic.StablePurchaseKey(purchaseId);

        if (PlayerPrefs.GetInt(ledgerKey, 0) == 1)
            return false;

        string normalizedCurrency = null;
        PurchaseAnalyticsLogic.TryNormalizeCurrency(
            currency,
            out normalizedCurrency);

        bool hasPrice =
            priceMinor > 0 && normalizedCurrency != null;

        string safePriceSource = NormalizePriceSource(priceSource);

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(
                AnalyticsParams.ProductId,
                requestedProductId)
            .AddString(
                AnalyticsParams.PurchaseId,
                purchaseId,
                200)
            .AddString(
                AnalyticsParams.PurchaseStatus,
                AnalyticsValues.PurchaseStatusSucceeded)
            .AddString(
                AnalyticsParams.PaymentProvider,
                AnalyticsValues.PaymentProviderRuStorePay)
            .AddInt(AnalyticsParams.Quantity, quantity)
            .AddBool(AnalyticsParams.Sandbox, sandbox);

        if (hasPrice)
        {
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
                    safePriceSource,
                    PriceSources);
        }

        /*
         * Фиксируем факт обработки до отправки: при падении между
         * записью и вызовом SDK возможна потеря одного события, но не
         * дублирование выручки после повторного callback или перезапуска.
         */
        PlayerPrefs.SetInt(ledgerKey, 1);
        PlayerPrefs.Save();

        bool sent = SendGameEvent(
            AnalyticsEvents.PurchaseSucceeded,
            payload);

        if (sent && !sandbox && hasPrice)
        {
            ReportPurchaseRevenue(
                requestedProductId,
                purchaseId,
                priceMinor,
                normalizedCurrency,
                quantity,
                safePriceSource);
        }

        return sent;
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

    private static bool ReportPurchaseRevenue(
        string productId,
        string purchaseId,
        int priceMinor,
        string currency,
        int quantity,
        string priceSource)
    {
        if (!CanSendAnalytics(requireAdsConsent: false))
            return false;

        long priceMicros;

        if (!PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                priceMinor,
                currency,
                out priceMicros))
        {
            return false;
        }

        try
        {
            string revenuePayload = new AnalyticsPayload()
                .AddString(
                    AnalyticsParams.PurchaseId,
                    purchaseId,
                    200)
                .AddString(
                    AnalyticsParams.PriceSource,
                    priceSource)
                .AddBool(AnalyticsParams.Sandbox, false)
                .AddString(
                    AnalyticsParams.PaymentProvider,
                    AnalyticsValues.PaymentProviderRuStorePay)
                .AddInt(AnalyticsParams.Quantity, quantity)
                .ToJson();

            Revenue revenue = new Revenue(priceMicros, currency)
            {
                ProductID = productId,
                Quantity = quantity,
                Payload = revenuePayload
            };

#if UNITY_ANDROID && !UNITY_EDITOR
            AppMetrica.ReportRevenue(revenue);
#endif

            TrackedRevenueCount++;
            NotifyRevenueObserver(
                productId,
                purchaseId,
                priceMicros,
                currency,
                quantity,
                priceSource);

            DebugLog(
                "[Analytics] revenue " + productId + " " +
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

    private static void NotifyRevenueObserver(
        string productId,
        string purchaseId,
        long priceMicros,
        string currency,
        int quantity,
        string priceSource)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        try
        {
            Action<string> observer = TestRevenueObserver;

            if (observer == null)
                return;

            AnalyticsPayload diagnostic = new AnalyticsPayload()
                .AddString("product_id", productId)
                .AddString("purchase_id", purchaseId, 200)
                .AddLong("price_micros", priceMicros)
                .AddString("currency", currency)
                .AddInt("quantity", quantity)
                .AddString("price_source", priceSource);

            observer(diagnostic.ToJson());
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Revenue observer failed: " +
                exception.GetType().Name);
        }
#endif
    }
}
