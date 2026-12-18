using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Интеграционные EditMode-проверки типизированных методов
/// AppMetricaBootstrap: согласия, payload'ы, Revenue/Ad Revenue,
/// идемпотентность покупок и ручной жизненный цикл штатных сессий.
/// В Editor AppMetrica — заглушка; события перехватываются тестовыми
/// наблюдателями, реальный сетевой трафик не проверяется.
/// </summary>
public class AppMetricaAnalyticsIntegrationTests
{
    private const BindingFlags Flags =
        BindingFlags.Static |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private static readonly string[] IntPrefKeys =
    {
        "SafeZone_AnalyticsConsent",
        "SafeZone_AdsConsent",
        "SafeZone_PrivacyConsentVersion",
        "SafeZone_ConsentTermsVersion",
        "SafeZone_AnalyticsConsentVersion",
        "SafeZone_AdsConsentVersion",
        "SafeZone_AgeCategory",
        "SafeZone_ConsentAgeCategory",
        "SafeZone_PrivacyConsent",
        "SafeZone_AnalyticsSessionNumber",
        "RunMode_Infinite",
        "SafeZoneUpgradeTutorialPending"
    };

    private static readonly string[] StringPrefKeys =
    {
        "SafeZone_AnalyticsConsentDate",
        "SafeZone_AdsConsentDate",
        "SafeZone_AnalyticsDecision",
        "SafeZone_AdsDecision",
        "SafeZone_AnalyticsConsentSource",
        "SafeZone_AdsConsentSource",
        "SafeZone_AnalyticsConsentChangedDate",
        "SafeZone_AdsConsentChangedDate",
        "SafeZone_ConsentJournal",
        "SafeZone_PrivacyConsentDate"
    };

    private static readonly string[] PurchaseIds =
    {
        "analytics-test-purchase-1",
        "analytics-test-purchase-2",
        "analytics-test-purchase-3",
        "analytics-test-purchase-4",
        "analytics-test-purchase-5",
        "analytics-test-purchase-6",
        "analytics-test-purchase-7",
        "analytics-test-purchase-8",
        "analytics-test-purchase-9",
        "analytics-test-purchase-10",
        "analytics-test-purchase-11",
        "analytics-test-purchase-12",
        "analytics-test-purchase-13",
        "analytics-test-purchase-14",
        "analytics-test-purchase-15",
        "analytics-test-purchase-16",
        "analytics-test-purchase-17",
        "analytics-test-purchase-18",
        "analytics-test-purchase-19",
        "analytics-test-purchase-20"
    };

    private const string LedgerPrefix =
        "SafeZone_AnalyticsPurchaseSuccess_";

    private const string PurchasePendingStoreKey =
        "SafeZone_AnalyticsPurchasePending";

    private const string AdRevenuePendingStoreKey =
        "SafeZone_AnalyticsAdRevenuePending";

    private const string CompletedAdImpressionsKey =
        "SafeZone_AnalyticsAdImpressionsSent";

    private Type appType;
    private Type consentType;
    private Type trackerType;

    private MethodInfo consentReset;
    private MethodInfo consentInitialize;
    private MethodInfo consentSetAnalytics;
    private MethodInfo consentSetAds;
    private MethodInfo appReset;
    private MethodInfo appActivate;

    private int documentsVersion;
    private int termsVersion;

    private FieldInfo eventObserverField;
    private FieldInfo revenueObserverField;
    private FieldInfo adRevenueObserverField;
    private FieldInfo reportEventSenderField;
    private FieldInfo reportRevenueSenderField;
    private FieldInfo reportAdRevenueSenderField;

    private readonly List<KeyValuePair<string, string>> events =
        new List<KeyValuePair<string, string>>();

    private readonly List<string> revenues = new List<string>();
    private readonly List<string> adRevenues = new List<string>();
    private readonly List<string> revenueRequests = new List<string>();
    private readonly List<string> adRevenueRequests = new List<string>();

    private readonly Dictionary<string, int> savedInts =
        new Dictionary<string, int>();

    private readonly Dictionary<string, string> savedStrings =
        new Dictionary<string, string>();

    private readonly HashSet<string> absentInts =
        new HashSet<string>();

    private readonly HashSet<string> absentStrings =
        new HashSet<string>();

    [SetUp]
    public void SetUp()
    {
        appType = Type.GetType("AppMetricaBootstrap, Assembly-CSharp");
        consentType = Type.GetType("PrivacyConsent3D, Assembly-CSharp");
        trackerType = Type.GetType("RunAnalyticsTracker, Assembly-CSharp");

        Assert.IsNotNull(appType);
        Assert.IsNotNull(consentType);
        Assert.IsNotNull(trackerType);

        documentsVersion = (int)consentType
            .GetField("DocumentsVersion", Flags)
            .GetValue(null);
        termsVersion = (int)consentType
            .GetField("ConsentTermsVersion", Flags)
            .GetValue(null);

        consentReset = consentType.GetMethod("ResetStaticState", Flags);
        consentInitialize =
            consentType.GetMethod("InitializeConsentState", Flags);
        consentSetAnalytics =
            consentType.GetMethod("SetAnalyticsConsent", Flags);
        consentSetAds = consentType.GetMethod("SetAdsConsent", Flags);
        appReset = appType.GetMethod("ResetStaticState", Flags);
        appActivate = appType.GetMethod("Activate", Flags);

        Assert.IsNotNull(consentReset);
        Assert.IsNotNull(consentInitialize);
        Assert.IsNotNull(consentSetAnalytics);
        Assert.IsNotNull(consentSetAds);
        Assert.IsNotNull(appReset);
        Assert.IsNotNull(appActivate);

        eventObserverField = appType.GetField("TestEventObserver", Flags);
        revenueObserverField = appType.GetField("TestRevenueObserver", Flags);
        adRevenueObserverField =
            appType.GetField("TestAdRevenueObserver", Flags);
        reportEventSenderField =
            appType.GetField("TestReportEventSender", Flags);
        reportRevenueSenderField =
            appType.GetField("TestReportRevenueSender", Flags);
        reportAdRevenueSenderField =
            appType.GetField("TestReportAdRevenueSender", Flags);

        Assert.IsNotNull(eventObserverField);
        Assert.IsNotNull(revenueObserverField);
        Assert.IsNotNull(adRevenueObserverField);
        Assert.IsNotNull(reportEventSenderField);
        Assert.IsNotNull(reportRevenueSenderField);
        Assert.IsNotNull(reportAdRevenueSenderField);

        SavePrefs();
        ClearTestLedger();

        SetConsent(true, true);
    }

    [TearDown]
    public void TearDown()
    {
        RestorePrefs();
        ClearTestLedger();
        ResetStatics();
    }

    // =========================================================
    // ПОКУПКИ И REVENUE
    // =========================================================

    [Test]
    public void PurchaseSucceeded_Confirmed_EmitsOnceAndReportsRevenueOnce()
    {
        bool first = PurchaseSucceeded(
            "pack_coins",
            "pack_coins",
            PurchaseIds[0],
            19900,
            "RUB",
            1,
            false,
            true,
            AnalyticsValues.PriceSourcePurchase);

        Assert.IsTrue(first);

        bool second = PurchaseSucceeded(
            "pack_coins",
            "pack_coins",
            PurchaseIds[0],
            19900,
            "RUB",
            1,
            false,
            true,
            AnalyticsValues.PriceSourcePurchase);

        Assert.IsFalse(second, "Повторный purchaseId не должен проходить.");

        List<string> payloads = Events("purchase_succeeded");
        Assert.AreEqual(1, payloads.Count);

        StringAssert.Contains("\"product_id\":\"pack_coins\"", payloads[0]);
        StringAssert.DoesNotContain("purchase_id", payloads[0]);
        StringAssert.DoesNotContain(PurchaseIds[0], payloads[0]);
        StringAssert.Contains("\"price\":199", payloads[0]);
        StringAssert.Contains("\"currency\":\"RUB\"", payloads[0]);
        StringAssert.Contains("\"quantity\":1", payloads[0]);
        StringAssert.Contains(
            "\"purchase_status\":\"succeeded\"",
            payloads[0]);
        StringAssert.Contains(
            "\"payment_provider\":\"rustore_pay\"",
            payloads[0]);
        StringAssert.Contains("\"sandbox\":false", payloads[0]);
        StringAssert.Contains(
            "\"price_source\":\"purchase\"",
            payloads[0]);

        Assert.AreEqual(1, revenues.Count);
        StringAssert.Contains("\"price_micros\":199000000", revenues[0]);
        StringAssert.Contains("\"currency\":\"RUB\"", revenues[0]);
        StringAssert.Contains("\"product_id\":\"pack_coins\"", revenues[0]);
        StringAssert.DoesNotContain("purchase_id", revenues[0]);
        StringAssert.DoesNotContain(PurchaseIds[0], revenues[0]);
        StringAssert.Contains(
            "\"price_source\":\"purchase\"",
            revenues[0]);
        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt(
                LedgerPrefix +
                PurchaseAnalyticsLogic.StablePurchaseKey(
                    PurchaseIds[0]),
                0),
            "Ledger должен хранить SHA-256-хеш purchaseId.");
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
        Assert.AreEqual(0, IntProperty("TrackedAdRevenueCount"));
    }

    [Test]
    public void PurchaseSucceeded_NeedsAnalyticsButNotAdsConsent()
    {
        SetConsent(true, false);

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_survivor",
                "pack_survivor",
                PurchaseIds[1],
                19900,
                "RUB",
                1,
                false,
                true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
    }

    [Test]
    public void PurchaseSucceeded_WithoutAnalytics_IsBlockedWithoutRevenue()
    {
        SetConsent(false, true);

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins",
                "pack_coins",
                PurchaseIds[2],
                19900,
                "RUB",
                1,
                false,
                true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
    }

    [Test]
    public void PurchaseSucceeded_InvalidOrUnconfirmed_IsRejected()
    {
        string id = PurchaseIds[3];

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", id,
                19900, "RUB", 1, false, false,
                AnalyticsValues.PriceSourcePurchase),
            "confirmed=false должен отклоняться.");
        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "big_pack_coin", id,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase),
            "Несовпадение товара должно отклоняться.");
        Assert.IsFalse(
            PurchaseSucceeded(
                "unknown_goods", "unknown_goods", id,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase),
            "Неизвестный товар должен отклоняться.");
        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", "",
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));
        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", id,
                19900, "RUB", 0, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, revenues.Count);

        /*
         * Неуспешные вызовы не должны «съедать» purchaseId: корректное
         * подтверждение с тем же ID затем проходит ровно один раз.
         */
        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", id,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));
        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
    }

    [Test]
    public void PurchaseSucceeded_Sandbox_EmitsEventWithoutRevenue()
    {
        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_weapons",
                "pack_weapons",
                PurchaseIds[4],
                29900,
                "RUB",
                1,
                true,
                true,
                AnalyticsValues.PriceSourcePurchase));

        List<string> payloads = Events("purchase_succeeded");
        Assert.AreEqual(1, payloads.Count);
        StringAssert.Contains("\"sandbox\":true", payloads[0]);
        StringAssert.Contains("\"price\":299", payloads[0]);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
    }

    [Test]
    public void PurchaseSucceeded_CatalogFallback_IsExplicitlyMarked()
    {
        Assert.IsTrue(
            PurchaseSucceeded(
                "big_pack_coin",
                "big_pack_coin",
                PurchaseIds[5],
                39900,
                "RUB",
                1,
                false,
                true,
                AnalyticsValues.PriceSourceCatalog));

        StringAssert.Contains(
            "\"price_source\":\"catalog\"",
            Events("purchase_succeeded")[0]);
        Assert.AreEqual(1, revenues.Count);
        StringAssert.Contains("\"price_micros\":399000000", revenues[0]);
        StringAssert.Contains(
            "\"price_source\":\"catalog\"",
            revenues[0]);
    }

    [Test]
    public void PurchaseSucceeded_WithoutPrice_DoesNotReportRevenue()
    {
        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_crystals",
                "pack_crystals",
                PurchaseIds[6],
                0,
                null,
                1,
                false,
                true,
                AnalyticsValues.PriceSourceUnavailable));

        List<string> payloads = Events("purchase_succeeded");
        Assert.AreEqual(1, payloads.Count);
        StringAssert.DoesNotContain("\"price\":", payloads[0]);
        StringAssert.DoesNotContain("\"currency\":", payloads[0]);
        Assert.AreEqual(0, revenues.Count);
    }

    [Test]
    public void PurchaseStartedFailedCancelled_NeverReportRevenue()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackPurchaseStarted",
                "pack_coins", 9900, "rub", 1));

        Assert.IsTrue(
            (bool)Call(
                "TrackPurchaseFailed",
                "pack_coins", 9900, "RUB", 1, "payment_error"));

        Assert.IsTrue(
            (bool)Call(
                "TrackPurchaseCancelled",
                "pack_coins", 9900, "RUB", 1));

        Assert.AreEqual(1, Events("purchase_started").Count);
        Assert.AreEqual(1, Events("purchase_failed").Count);
        Assert.AreEqual(1, Events("purchase_cancelled").Count);

        string started = Events("purchase_started")[0];
        StringAssert.Contains("\"purchase_status\":\"started\"", started);
        StringAssert.Contains("\"price\":99", started);
        StringAssert.Contains("\"currency\":\"RUB\"", started);
        StringAssert.Contains("\"price_source\":\"catalog\"", started);
        StringAssert.Contains(
            "\"payment_provider\":\"rustore_pay\"",
            started);

        StringAssert.Contains(
            "\"purchase_status\":\"failed\"",
            Events("purchase_failed")[0]);
        StringAssert.Contains(
            "\"purchase_status\":\"cancelled\"",
            Events("purchase_cancelled")[0]);

        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
    }

    [Test]
    public void PurchaseFailed_UnknownProduct_IsSanitized()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackPurchaseFailed",
                "raw/email@example.com", 0, null, 1, "product_mismatch"));

        string payload = Events("purchase_failed")[0];
        StringAssert.Contains("\"product_id\":\"unknown\"", payload);
        StringAssert.DoesNotContain("email", payload);
        StringAssert.Contains(
            "\"error_type\":\"product_mismatch\"",
            payload);
    }

    [Test]
    public void PurchaseSucceeded_DeduplicatedAcrossStaticReset()
    {
        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins",
                "pack_coins",
                PurchaseIds[7],
                19900,
                "RUB",
                1,
                false,
                true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);

        // Имитируем повторный запуск приложения: состояние статики
        // сбрасывается, но журнал purchaseId сохраняется.
        SetConsent(true, true);

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins",
                "pack_coins",
                PurchaseIds[7],
                19900,
                "RUB",
                1,
                false,
                true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
    }

    [Test]
    public void PurchaseSucceeded_DoesNotSendPurchaseId_ButKeepsHashLedger()
    {
        string rawId = PurchaseIds[9];
        string hash = PurchaseAnalyticsLogic.StablePurchaseKey(rawId);

        Assert.AreEqual(32, hash.Length);
        Assert.AreNotEqual(rawId, hash);

        SetRevenueSender(json => revenueRequests.Add(json));

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        string eventPayload = Events("purchase_succeeded")[0];
        Assert.AreEqual(1, revenueRequests.Count);

        StringAssert.DoesNotContain("purchase_id", eventPayload);
        StringAssert.DoesNotContain(rawId, eventPayload);
        StringAssert.DoesNotContain("purchase_id", revenueRequests[0]);
        StringAssert.DoesNotContain(rawId, revenueRequests[0]);
        StringAssert.DoesNotContain(rawId, revenues[0]);

        StringAssert.Contains(
            "\"price_micros\":199000000", revenueRequests[0]);
        StringAssert.Contains(
            "\"currency\":\"RUB\"", revenueRequests[0]);
        StringAssert.Contains(
            "\"payload\":", revenueRequests[0]);

        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt(LedgerPrefix + hash, 0),
            "Локальный ledger продолжает использовать SHA-256-хеш.");
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
    }

    [Test]
    public void PurchaseSucceeded_RevenueSdkException_RetriesOnlyRevenue()
    {
        string rawId = PurchaseIds[10];
        string hash = PurchaseAnalyticsLogic.StablePurchaseKey(rawId);

        SetRevenueSender(_ =>
            throw new InvalidOperationException("sdk revenue boom"));

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
        Assert.IsTrue(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        SetRevenueSender(json => revenueRequests.Add(json));

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase),
            "Повторный callback не должен отправлять purchase_succeeded ещё раз.");

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
        Assert.AreEqual(1, revenueRequests.Count);
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
        Assert.IsTrue(PlayerPrefs.GetInt(LedgerPrefix + hash, 0) == 1);
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
    }

    [Test]
    public void PurchaseSucceeded_MissingRevenueSender_KeepsPendingForRetry()
    {
        string rawId = PurchaseIds[15];

        SetRevenueSender(null);

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
        Assert.IsTrue(
            PlayerPrefs.HasKey(PurchasePendingStoreKey),
            "Без тестового sender Revenue не считается отправленным.");

        SetRevenueSender(json => revenueRequests.Add(json));

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));
        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
        Assert.AreEqual(1, revenueRequests.Count);
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
    }

    [Test]
    public void PurchaseSucceeded_EventSdkException_DoesNotBlockRevenueRetry()
    {
        string rawId = PurchaseIds[11];

        reportEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
                throw new InvalidOperationException("sdk event boom")));
        SetRevenueSender(json => revenueRequests.Add(json));

        Assert.IsFalse(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(0, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
        Assert.AreEqual(1, revenueRequests.Count);
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
        Assert.IsTrue(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        SetEventSender((name, json) => { });

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
        Assert.AreEqual(1, revenueRequests.Count);
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
    }

    [Test]
    public void PurchaseSucceeded_RevenueRetryAfterRestart_UsesStoredConfirmedData()
    {
        string rawId = PurchaseIds[12];

        SetRevenueSender(_ =>
            throw new InvalidOperationException("sdk revenue boom"));

        Assert.IsTrue(
            PurchaseSucceeded(
                "big_pack_coin", "big_pack_coin", rawId,
                39900, "rub", 1, false, true,
                AnalyticsValues.PriceSourceCatalog));

        Assert.AreEqual(0, revenues.Count);
        Assert.IsTrue(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        string pendingJson = PlayerPrefs.GetString(
            PurchasePendingStoreKey,
            string.Empty);

        StringAssert.DoesNotContain(rawId, pendingJson);
        StringAssert.DoesNotContain("purchase_id", pendingJson);

        RestartAppKeepPending();

        Assert.AreEqual(0, Events("purchase_succeeded").Count);
        Assert.AreEqual(1, revenues.Count);
        StringAssert.Contains(
            "\"price_micros\":399000000", revenues[0]);
        StringAssert.Contains("\"currency\":\"RUB\"", revenues[0]);
        StringAssert.Contains("\"product_id\":\"big_pack_coin\"", revenues[0]);
        StringAssert.Contains(
            "\"price_source\":\"catalog\"", revenues[0]);
        StringAssert.DoesNotContain(rawId, revenues[0]);
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        Assert.IsFalse(
            PurchaseSucceeded(
                "big_pack_coin", "big_pack_coin", rawId,
                39900, "rub", 1, false, true,
                AnalyticsValues.PriceSourceCatalog));

        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(
            1,
            revenues.Count,
            "Повторный callback не должен добавлять ещё один Revenue.");
        Assert.AreEqual(1, IntProperty("TrackedRevenueCount"));
    }

    [Test]
    public void PurchaseRevenue_PendingRetry_BlockedByConsentRevokeUntilRegrant()
    {
        string rawId = PurchaseIds[13];

        SetRevenueSender(_ =>
            throw new InvalidOperationException("sdk revenue boom"));

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_crystals", "pack_crystals", rawId,
                14900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));

        Assert.AreEqual(0, revenues.Count);
        Assert.IsTrue(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        SetRevenueSender(json => revenueRequests.Add(json));

        consentSetAnalytics.Invoke(null, new object[] { false });
        Call("HandleApplicationPause", false);

        Assert.IsFalse((bool)Property("IsSendingEnabled"));
        Assert.AreEqual(
            0,
            revenues.Count,
            "После отзыва согласия pending Revenue не должен отправляться.");
        Assert.IsTrue(PlayerPrefs.HasKey(PurchasePendingStoreKey));

        consentSetAnalytics.Invoke(null, new object[] { true });

        Assert.IsTrue((bool)Property("IsSendingEnabled"));
        Assert.AreEqual(1, revenues.Count);
        Assert.AreEqual(1, revenueRequests.Count);
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
    }

    // =========================================================
    // РЕКЛАМА, AD REVENUE И СОГЛАСИЯ
    // =========================================================

    [Test]
    public void RewardedAdEvents_RequireBothAnalyticsAndAdsConsent()
    {
        SetConsent(true, false);

        Assert.IsFalse((bool)Call("TrackRewardedAdLoaded", "preload"));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdRequested",
                AnalyticsValues.PlacementRevive,
                AnalyticsValues.LoadTriggerReviveRetry,
                "R-M-20283523-1",
                1));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdLoadFailed",
                AnalyticsValues.PlacementPreload,
                AnalyticsValues.LoadTriggerStartup,
                "R-M-20283523-1",
                1,
                30));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("RUB", "0.5"),
                "revive",
                "R-M-20283523-1",
                "1:revive"));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, adRevenues.Count);

        SetConsent(false, true);

        Assert.IsFalse((bool)Call("TrackRewardedAdLoaded", "preload"));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdRequested",
                AnalyticsValues.PlacementPreload,
                AnalyticsValues.LoadTriggerStartup,
                "R-M-20283523-1",
                1));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdLoadFailed",
                AnalyticsValues.PlacementPreload,
                AnalyticsValues.LoadTriggerStartup,
                "R-M-20283523-1",
                1,
                30));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, adRevenues.Count);
    }

    [Test]
    public void AdRevenue_ValidImpression_IsDeduplicatedByAttempt()
    {
        string raw = ValidImpression("RUB", "0.123456");

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "revive", "R-M-20283523-1", "1:revive"));
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "revive", "R-M-20283523-1", "1:revive"),
            "Повторный impression той же попытки не должен дублироваться.");

        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(1, adRevenues.Count);
        StringAssert.Contains("\"revenue\":\"0.123456\"", adRevenues[0]);
        StringAssert.Contains("\"currency\":\"RUB\"", adRevenues[0]);
        StringAssert.Contains("\"ad_network\":\"yandex\"", adRevenues[0]);
        StringAssert.Contains("\"placement\":\"revive\"", adRevenues[0]);
        StringAssert.Contains("\"precision\":\"estimated\"", adRevenues[0]);
        Assert.AreEqual(1, IntProperty("TrackedAdRevenueCount"));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("USD", "0.01"),
                "shop_coins",
                "R-M-20283523-1",
                "2:shop_coins"));

        Assert.AreEqual(2, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(2, adRevenues.Count);
        StringAssert.Contains("\"currency\":\"USD\"", adRevenues[1]);
        Assert.AreEqual(2, IntProperty("TrackedAdRevenueCount"));
    }

    [Test]
    public void ZeroOrInvalidAdRevenue_EmitsImpressionButNoRevenue()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("RUB", "0"),
                "revive",
                "R-M-20283523-1",
                "1:revive"));
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                "not-json",
                "revive",
                "R-M-20283523-1",
                "2:revive"));
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("R1B", "1.0"),
                "revive",
                "R-M-20283523-1",
                "3:revive"));

        Assert.AreEqual(3, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(0, adRevenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedAdRevenueCount"));
    }

    [Test]
    public void AdRevenue_StopsImmediatelyAfterConsentRevoke()
    {
        consentSetAds.Invoke(null, new object[] { false });

        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("RUB", "1.0"),
                "revive",
                "R-M-20283523-1",
                "1:revive"));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, adRevenues.Count);

        consentSetAds.Invoke(null, new object[] { true });

        // Ключ не был зарезервирован, пока согласие отсутствовало;
        // новый реальный callback после согласия обрабатывается.
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("RUB", "1.0"),
                "revive",
                "R-M-20283523-1",
                "1:revive"));
        Assert.AreEqual(1, adRevenues.Count);
    }

    [Test]
    public void AdEvents_HaveOnlyTaxonomyParametersAndNoRawErrorMessage()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdFailed",
                "revive",
                "show",
                "show_failed"));

        string payload = Events("rewarded_ad_failed")[0];
        StringAssert.Contains("\"ad_network\":\"yandex\"", payload);
        StringAssert.Contains("\"ad_format\":\"rewarded\"", payload);
        StringAssert.Contains("\"placement\":\"revive\"", payload);
        StringAssert.Contains("\"stage\":\"show\"", payload);
        StringAssert.Contains("\"error_type\":\"show_failed\"", payload);
        StringAssert.DoesNotContain("error_code", payload);
        StringAssert.DoesNotContain("Message", payload);
    }

    [Test]
    public void RewardedAdLoadEvents_CarryLoadTriggerPlacementAttemptAndUnit()
    {
        string unit = "R-M-20283523-1";
        string[] triggers =
        {
            AnalyticsValues.LoadTriggerStartup,
            AnalyticsValues.LoadTriggerAfterShow,
            AnalyticsValues.LoadTriggerReviveRetry,
            AnalyticsValues.LoadTriggerShopRetry,
            AnalyticsValues.LoadTriggerConsentGranted
        };
        string[] placements =
        {
            AnalyticsValues.PlacementPreload,
            AnalyticsValues.PlacementPreload,
            AnalyticsValues.PlacementRevive,
            AnalyticsValues.PlacementShopCoins,
            AnalyticsValues.PlacementPreload
        };

        for (int i = 0; i < triggers.Length; i++)
        {
            int attempt = i + 1;

            Assert.IsTrue(
                (bool)Call(
                    "TrackRewardedAdRequested",
                    placements[i],
                    triggers[i],
                    unit,
                    attempt));
            Assert.IsTrue(
                (bool)Call(
                    "TrackRewardedAdLoaded",
                    placements[i],
                    triggers[i],
                    unit,
                    attempt));
        }

        List<string> requested = Events("rewarded_ad_requested");
        List<string> loaded = Events("rewarded_ad_loaded");
        Assert.AreEqual(triggers.Length, requested.Count);
        Assert.AreEqual(triggers.Length, loaded.Count);

        for (int i = 0; i < triggers.Length; i++)
        {
            string request = requested[i];
            string success = loaded[i];

            StringAssert.Contains(
                "\"placement\":\"" + placements[i] + "\"",
                request);
            StringAssert.Contains(
                "\"load_trigger\":\"" + triggers[i] + "\"",
                request);
            StringAssert.Contains(
                "\"ad_unit_id\":\"" + unit + "\"",
                request);
            StringAssert.Contains(
                "\"attempt_number\":" + (i + 1),
                request);
            StringAssert.Contains("\"ad_network\":\"yandex\"", request);
            StringAssert.Contains("\"ad_format\":\"rewarded\"", request);

            StringAssert.Contains(
                "\"load_trigger\":\"" + triggers[i] + "\"",
                success);
            StringAssert.Contains("\"is_loaded\":true", success);
            StringAssert.Contains(
                "\"ad_unit_id\":\"" + unit + "\"",
                success);
            StringAssert.Contains(
                "\"attempt_number\":" + (i + 1),
                success);
        }
    }

    [Test]
    public void RewardedAdLoadFailed_IsSeparateEventWithCooldownAndNoRawError()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdLoadFailed",
                AnalyticsValues.PlacementRevive,
                AnalyticsValues.LoadTriggerReviveRetry,
                "R-M-20283523-1",
                3,
                120));

        Assert.AreEqual(0, Events("rewarded_ad_failed").Count);
        List<string> failed = Events("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        string payload = failed[0];

        StringAssert.Contains("\"placement\":\"revive\"", payload);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            payload);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            payload);
        StringAssert.Contains("\"attempt_number\":3", payload);
        StringAssert.Contains("\"cooldown_seconds\":120", payload);
        StringAssert.Contains("\"is_loaded\":false", payload);
        StringAssert.Contains("\"error_type\":\"load_failed\"", payload);
        StringAssert.DoesNotContain("error_code", payload);
        StringAssert.DoesNotContain("Message", payload);
    }

    [Test]
    public void RewardedAdUnavailableAndShowEvents_CarryDiagnosticContext()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdUnavailable",
                AnalyticsValues.PlacementRevive,
                45,
                "R-M-20283523-1"));
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdShowRequested",
                AnalyticsValues.PlacementShopCoins,
                "R-M-20283523-1",
                4));
        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdFailed",
                AnalyticsValues.PlacementShopCoins,
                "show",
                "show_failed",
                "R-M-20283523-1",
                4));

        string unavailable = Events("rewarded_ad_unavailable")[0];
        StringAssert.Contains("\"placement\":\"revive\"", unavailable);
        StringAssert.Contains("\"is_loaded\":false", unavailable);
        StringAssert.Contains("\"cooldown_seconds\":45", unavailable);
        StringAssert.Contains("\"stage\":\"show_request\"", unavailable);
        StringAssert.Contains("\"error_type\":\"not_loaded\"", unavailable);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            unavailable);

        string showRequested = Events("rewarded_ad_show_requested")[0];
        StringAssert.Contains("\"placement\":\"shop_coins\"", showRequested);
        StringAssert.Contains("\"is_loaded\":true", showRequested);
        StringAssert.Contains("\"attempt_number\":4", showRequested);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            showRequested);

        string showFailed = Events("rewarded_ad_failed")[0];
        StringAssert.Contains("\"placement\":\"shop_coins\"", showFailed);
        StringAssert.Contains("\"stage\":\"show\"", showFailed);
        StringAssert.Contains("\"error_type\":\"show_failed\"", showFailed);
        StringAssert.Contains("\"attempt_number\":4", showFailed);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            showFailed);
    }

    [Test]
    public void AdRevenue_SdkException_RetriedFromStoredImpression()
    {
        string raw = ValidImpression("RUB", "0.123456");
        string attempt = "retry-attempt-1:revive";

        SetAdRevenueSender(_ =>
            throw new InvalidOperationException("sdk ad revenue boom"));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "revive", "R-M-20283523-1", attempt));

        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(0, adRevenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedAdRevenueCount"));
        Assert.IsTrue(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));

        string pendingJson = PlayerPrefs.GetString(
            AdRevenuePendingStoreKey,
            string.Empty);

        StringAssert.Contains("0.123456", pendingJson);
        StringAssert.DoesNotContain(attempt, pendingJson);

        SetAdRevenueSender(json => adRevenueRequests.Add(json));

        /*
         * Повторный callback с тем же attemptKey, но другими raw-данными:
         * должна использоваться сохранённая сумма конкретного impression,
         * а impression-событие не должно отправляться второй раз.
         */
        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("USD", "9.99"),
                "revive",
                "R-M-20283523-1",
                attempt));

        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(1, adRevenues.Count);
        Assert.AreEqual(1, adRevenueRequests.Count);
        StringAssert.Contains("\"revenue\":\"0.123456\"", adRevenues[0]);
        StringAssert.Contains("\"currency\":\"RUB\"", adRevenues[0]);
        StringAssert.Contains("\"ad_network\":\"yandex\"", adRevenues[0]);
        StringAssert.Contains("\"placement\":\"revive\"", adRevenues[0]);
        StringAssert.Contains("\"precision\":\"estimated\"", adRevenues[0]);
        StringAssert.DoesNotContain("9.99", adRevenues[0]);
        Assert.AreEqual(1, IntProperty("TrackedAdRevenueCount"));
        Assert.IsFalse(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));
    }

    [Test]
    public void AdRevenue_RetryAfterRestart_EmitsOnceAndDeduplicatesRepeatedImpression()
    {
        string raw = ValidImpression("USD", "0.25");
        string attempt = "restart-attempt-1:shop_coins";

        SetAdRevenueSender(_ =>
            throw new InvalidOperationException("sdk ad revenue boom"));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "shop_coins", "R-M-20283523-1", attempt));

        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(0, adRevenues.Count);
        Assert.IsTrue(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));

        RestartAppKeepPending();

        Assert.AreEqual(
            0,
            Events("rewarded_ad_impression").Count,
            "Impression-событие уже было передано SDK до перезапуска.");
        Assert.AreEqual(1, adRevenues.Count);
        StringAssert.Contains("\"currency\":\"USD\"", adRevenues[0]);
        StringAssert.Contains("\"revenue\":\"0.25\"", adRevenues[0]);
        StringAssert.Contains("\"placement\":\"shop_coins\"", adRevenues[0]);
        Assert.AreEqual(1, IntProperty("TrackedAdRevenueCount"));
        Assert.IsFalse(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));

        Assert.IsFalse(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "shop_coins", "R-M-20283523-1", attempt),
            "Повторный callback того же impression после перезапуска не должен дублировать Ad Revenue.");

        Assert.AreEqual(0, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(
            1,
            adRevenues.Count,
            "Повторный callback не должен добавлять ещё один Ad Revenue.");
        Assert.AreEqual(1, IntProperty("TrackedAdRevenueCount"));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                ValidImpression("USD", "0.30"),
                "shop_coins",
                "R-M-20283523-1",
                "restart-attempt-2:shop_coins"),
            "Новый impression с новым attemptKey должен отправляться.");

        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(2, adRevenues.Count);
    }

    [Test]
    public void AdRevenue_PendingRetry_BlockedByAdsConsentRevokeUntilRegrant()
    {
        string raw = ValidImpression("RUB", "0.5");
        string attempt = "consent-ad-attempt-1:revive";

        SetAdRevenueSender(_ =>
            throw new InvalidOperationException("sdk ad revenue boom"));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw, "revive", "R-M-20283523-1", attempt));

        Assert.AreEqual(0, adRevenues.Count);
        Assert.IsTrue(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));

        SetAdRevenueSender(json => adRevenueRequests.Add(json));

        consentSetAds.Invoke(null, new object[] { false });
        Call("HandleApplicationPause", false);

        Assert.AreEqual(
            0,
            adRevenues.Count,
            "При отзыве согласия на рекламу pending Ad Revenue не отправляется.");
        Assert.IsTrue(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));

        consentSetAds.Invoke(null, new object[] { true });

        Assert.AreEqual(1, adRevenues.Count);
        Assert.AreEqual(1, adRevenueRequests.Count);
        Assert.IsFalse(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));
    }

    [Test]
    public void PendingPurchaseQueue_IsBoundedAt100_FlushesBeforeOverflow()
    {
        const int limit = 100;
        string rawId = PurchaseIds[14];
        string hash = PurchaseAnalyticsLogic.StablePurchaseKey(rawId);
        string seeded = BuildPurchasePendingJson(limit);

        PlayerPrefs.SetString(PurchasePendingStoreKey, seeded);
        PlayerPrefs.Save();

        SetRevenueSender(_ =>
            throw new InvalidOperationException("queue sdk revenue failure"));

        List<string> warnings = new List<string>();
        Application.LogCallback logHandler =
            (condition, stackTrace, type) =>
            {
                if (type == LogType.Warning)
                    warnings.Add(condition);
            };

        bool overflowResult;
        Application.logMessageReceived += logHandler;

        try
        {
            overflowResult = PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase);
        }
        finally
        {
            Application.logMessageReceived -= logHandler;
        }

        Assert.IsFalse(
            overflowResult,
            "Переполненная очередь не должна считаться успешной отправкой.");
        Assert.IsTrue(
            warnings.Exists(w =>
                w.Contains("Pending purchase queue is full")),
            "Переполнение должно сопровождаться диагностическим предупреждением.");
        Assert.AreEqual(
            seeded,
            PlayerPrefs.GetString(PurchasePendingStoreKey, string.Empty),
            "Существующие pending-записи не должны перезаписываться или удаляться.");
        Assert.AreEqual(
            limit,
            CountJsonItems(PlayerPrefs.GetString(
                PurchasePendingStoreKey, string.Empty)));
        Assert.AreEqual(0, Events("purchase_succeeded").Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedRevenueCount"));
        Assert.IsFalse(PlayerPrefs.GetInt(LedgerPrefix + hash, 0) == 1);

        /*
         * После освобождения очереди (SDK снова отвечает успешно) та же
         * покупка проходит штатно: сначала отправляются накопленные
         * записи, затем новая. Событие новой покупки отправляется один раз.
         */
        SetRevenueSender(json => revenueRequests.Add(json));

        Assert.IsTrue(
            PurchaseSucceeded(
                "pack_coins", "pack_coins", rawId,
                19900, "RUB", 1, false, true,
                AnalyticsValues.PriceSourcePurchase));
        Assert.IsFalse(PlayerPrefs.HasKey(PurchasePendingStoreKey));
        Assert.AreEqual(1, Events("purchase_succeeded").Count);
        Assert.AreEqual(limit + 1, revenues.Count);
        Assert.AreEqual(limit + 1, revenueRequests.Count);
        Assert.AreEqual(limit + 1, IntProperty("TrackedRevenueCount"));
        Assert.AreEqual(1, PlayerPrefs.GetInt(LedgerPrefix + hash, 0));
    }

    [Test]
    public void PendingAdRevenueQueue_IsBoundedAt100_FlushesBeforeOverflow()
    {
        const int limit = 100;
        string raw = ValidImpression("RUB", "0.5");
        string attempt = "queue-ad-attempt-101:revive";
        string seeded = BuildAdPendingJson(limit);

        PlayerPrefs.SetString(AdRevenuePendingStoreKey, seeded);
        PlayerPrefs.Save();

        SetAdRevenueSender(_ =>
            throw new InvalidOperationException("queue sdk ad failure"));

        List<string> warnings = new List<string>();
        Application.LogCallback logHandler =
            (condition, stackTrace, type) =>
            {
                if (type == LogType.Warning)
                    warnings.Add(condition);
            };

        bool overflowResult;
        Application.logMessageReceived += logHandler;

        try
        {
            overflowResult = (bool)Call(
                "TrackRewardedAdImpression",
                raw,
                "revive",
                "R-M-20283523-1",
                attempt);
        }
        finally
        {
            Application.logMessageReceived -= logHandler;
        }

        Assert.IsFalse(overflowResult);
        Assert.IsTrue(
            warnings.Exists(w =>
                w.Contains("Pending ad revenue queue is full")),
            "Переполнение должно сопровождаться предупреждением.");
        Assert.AreEqual(
            seeded,
            PlayerPrefs.GetString(AdRevenuePendingStoreKey, string.Empty),
            "Накопленные Ad Revenue записи должны сохраняться без изменений.");
        Assert.AreEqual(
            limit,
            CountJsonItems(PlayerPrefs.GetString(
                AdRevenuePendingStoreKey, string.Empty)));
        Assert.AreEqual(0, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(0, adRevenues.Count);
        Assert.AreEqual(0, IntProperty("TrackedAdRevenueCount"));
        Assert.IsFalse(PlayerPrefs.HasKey(CompletedAdImpressionsKey));

        SetAdRevenueSender(json => adRevenueRequests.Add(json));

        Assert.IsTrue(
            (bool)Call(
                "TrackRewardedAdImpression",
                raw,
                "revive",
                "R-M-20283523-1",
                attempt),
            "После освобождения места impression обрабатывается штатно.");
        Assert.IsFalse(PlayerPrefs.HasKey(AdRevenuePendingStoreKey));
        Assert.AreEqual(1, Events("rewarded_ad_impression").Count);
        Assert.AreEqual(limit + 1, adRevenues.Count);
        Assert.AreEqual(limit + 1, adRevenueRequests.Count);
        Assert.AreEqual(limit + 1, IntProperty("TrackedAdRevenueCount"));

        string completed = PlayerPrefs.GetString(
            CompletedAdImpressionsKey,
            string.Empty);
        StringAssert.Contains(
            AnalyticsDedupe.StableKey(attempt),
            completed);
        Assert.AreEqual(
            limit + 1,
            completed.Split(
                new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries).Length);
    }

    // =========================================================
    // ИГРОВЫЕ ТИПИЗИРОВАННЫЕ СОБЫТИЯ
    // =========================================================

    [Test]
    public void UpgradeEvent_ContainsNewAndLegacyParameters()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackUpgradePurchased",
                "hangar",
                "speed",
                "max",
                2,
                11,
                "coins",
                250,
                "shelter",
                "tutorial"));

        string payload = Events("upgrade_purchased")[0];
        StringAssert.Contains("\"upgrade_type\":\"hangar\"", payload);
        StringAssert.Contains("\"upgrade_id\":\"speed\"", payload);
        StringAssert.Contains("\"upgrade_level\":2", payload);
        StringAssert.Contains("\"upgrade_stage\":11", payload);
        StringAssert.Contains("\"currency_type\":\"coins\"", payload);
        StringAssert.Contains("\"currency_spent\":250", payload);
        StringAssert.Contains("\"game_mode\":\"shelter\"", payload);
        StringAssert.Contains("\"purchase_source\":\"tutorial\"", payload);
        StringAssert.Contains("\"level\":2", payload);
        StringAssert.Contains("\"stage\":11", payload);
        StringAssert.Contains("\"coins_spent\":250", payload);
        StringAssert.DoesNotContain("Revenue", payload);
    }

    [Test]
    public void AchievementEvents_UseTechnicalIdsAndRewardFields()
    {
        Assert.IsTrue(
            (bool)Call(
                "TrackAchievementUnlocked",
                "shelter_first",
                "shelter",
                "coins",
                100));
        Assert.IsTrue(
            (bool)Call(
                "TrackAchievementClaimed",
                "shelter_first",
                "shelter",
                "coins",
                100));

        string unlocked = Events("achievement_unlocked")[0];
        string claimed = Events("achievement_claimed")[0];

        StringAssert.Contains(
            "\"achievement_id\":\"shelter_first\"",
            unlocked);
        StringAssert.Contains(
            "\"achievement_category\":\"shelter\"",
            unlocked);
        StringAssert.Contains("\"reward_type\":\"coins\"", unlocked);
        StringAssert.Contains("\"reward_amount\":100", unlocked);
        StringAssert.Contains(
            "\"achievement_id\":\"shelter_first\"",
            claimed);
        StringAssert.DoesNotContain("ПЕРВЫЙ", unlocked);
    }

    [Test]
    public void TutorialAndDailyEvents_HaveStatusAndRewardParameters()
    {
        Assert.IsTrue(
            (bool)Call("TrackTutorialCompleted", "run"));
        Assert.IsTrue(
            (bool)Call("TrackTutorialSkipped", "main_menu"));
        Assert.IsTrue(
            (bool)Call("TrackTutorialCompleted", "upgrade"));
        Assert.IsTrue(
            (bool)Call("TrackDailyRewardClaimed", 150, 5));

        List<string> completed = Events("tutorial_completed");
        Assert.AreEqual(2, completed.Count);

        StringAssert.Contains("\"tutorial_type\":\"run\"", completed[0]);
        StringAssert.Contains("\"tutorial_id\":\"run\"", completed[0]);
        StringAssert.Contains("\"tutorial_version\":1", completed[0]);
        StringAssert.Contains(
            "\"completion_status\":\"completed\"",
            completed[0]);
        StringAssert.Contains(
            "\"tutorial_type\":\"upgrade\"",
            completed[1]);

        string skipped = Events("tutorial_skipped")[0];
        StringAssert.Contains(
            "\"completion_status\":\"skipped\"",
            skipped);
        StringAssert.Contains("\"tutorial_type\":\"main_menu\"", skipped);

        string daily = Events("daily_reward_claimed")[0];
        StringAssert.Contains("\"reward_type\":\"coins\"", daily);
        StringAssert.Contains("\"reward_amount\":150", daily);
        StringAssert.Contains("\"streak_day\":5", daily);
        StringAssert.Contains("\"day\":5", daily);
    }

    [Test]
    public void GameEvents_DoNotContainAgeOrPersonalData()
    {
        Call("TrackTutorialCompleted", "run");
        Call(
            "TrackUpgradePurchased",
            "equipment", "medkit", "max", 1, 5,
            "coins", 50, "shelter", "main_menu");
        Call(
            "TrackAchievementUnlocked",
            "shelter_first", "shelter", "coins", 100);

        foreach (KeyValuePair<string, string> item in events)
        {
            StringAssert.DoesNotContain("\"age\"", item.Value);
            StringAssert.DoesNotContain(
                "AgeCategory",
                item.Value);
            StringAssert.DoesNotContain("email", item.Value);
            StringAssert.DoesNotContain("phone", item.Value);
        }
    }

    // =========================================================
    // СЕССИИ
    // =========================================================

    [Test]
    public void Sessions_AreManagedBySdkLifecycle_NoDuplicateCustomEvents()
    {
        Assert.AreEqual(1, IntProperty("CurrentSessionNumber"));
        Assert.AreEqual(1, IntProperty("SessionResumeCount"));
        Assert.AreEqual(1, IntProperty("ActivationCount"));
        Assert.AreEqual(0, events.Count);

        Call("HandleApplicationPause", true);
        Assert.AreEqual(1, IntProperty("SessionPauseCount"));

        Call("HandleApplicationPause", true);
        Assert.AreEqual(
            1,
            IntProperty("SessionPauseCount"),
            "Повторная пауза не должна слать лишний PauseSession.");

        Call("HandleApplicationPause", false);
        Assert.AreEqual(2, IntProperty("SessionResumeCount"));
        Assert.AreEqual(2, IntProperty("CurrentSessionNumber"));

        consentSetAnalytics.Invoke(null, new object[] { false });

        Assert.IsFalse((bool)Property("IsSendingEnabled"));
        Assert.AreEqual(2, IntProperty("SessionPauseCount"));
        Assert.AreEqual(1, IntProperty("ActivationCount"));

        Track("game_test_event");
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));

        Call("HandleApplicationPause", false);
        Assert.AreEqual(
            2,
            IntProperty("SessionResumeCount"),
            "Без согласия сессия не возобновляется.");

        consentSetAnalytics.Invoke(null, new object[] { true });

        Assert.IsTrue((bool)Property("IsSendingEnabled"));
        Assert.AreEqual(3, IntProperty("SessionResumeCount"));
        Assert.AreEqual(3, IntProperty("CurrentSessionNumber"));
        Assert.AreEqual(
            1,
            IntProperty("ActivationCount"),
            "Повторное согласие не активирует SDK заново.");

        Track("game_test_event");
        Assert.AreEqual(1, IntProperty("TrackedEventCount"));

        /*
         * Штатные сессии ведёт сам SDK (ResumeSession/PauseSession).
         * Мы не отправляем свои session_started/session_ended, поэтому
         * среди событий приложения только явно отправленное игровое.
         */
        Assert.AreEqual(1, events.Count);
        Assert.AreEqual("game_test_event", events[0].Key);
    }

    [Test]
    public void Pause_WithoutConsent_DoesNotStartSession()
    {
        SetConsent(false, false);

        Assert.AreEqual(0, IntProperty("CurrentSessionNumber"));
        Assert.AreEqual(0, IntProperty("SessionResumeCount"));
        Assert.AreEqual(0, IntProperty("ActivationCount"));

        Call("HandleApplicationPause", false);
        Assert.AreEqual(0, IntProperty("SessionResumeCount"));
    }

    // =========================================================
    // ОБРАБОТКА ОШИБОК И ГЕЙТ ДО ИНИЦИАЛИЗАЦИИ
    // =========================================================

    [Test]
    public void BeforeInitialization_TypedEventsDoNothing()
    {
        /*
         * Согласие уже действует (SetUp), но SDK в этом запуске ещё
         * не активирован: сбрасываем только статическое состояние
         * AppMetricaBootstrap, не переинициализируя согласие (иначе
         * ApplyToSdks сам активирует SDK).
         */
        appReset.Invoke(null, null);
        InstallObservers();

        Assert.IsFalse((bool)Property("IsActivated"));

        Track("game_test_event");
        Call("TrackPurchaseStarted", "pack_coins", 19900, "RUB", 1);
        Call("TrackPurchaseSucceeded", "pack_coins", "pack_coins",
            PurchaseIds[8], 19900, "RUB", 1, false, true,
            AnalyticsValues.PriceSourcePurchase);
        Call("TrackRewardedAdLoaded", "preload");
        Call("TrackTutorialCompleted", "run");

        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, revenues.Count);
        Assert.AreEqual(0, adRevenues.Count);
    }

    [Test]
    public void ThrowingObserver_DoesNotBreakEventSending()
    {
        eventObserverField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
            {
                throw new InvalidOperationException("observer boom");
            }));

        Assert.DoesNotThrow(() => Track("game_test_event"));
        Assert.AreEqual(1, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_AcceptedBySdk_ReturnsTrueAndNotifiesObserver()
    {
        Assert.IsTrue(
            InvokeSendRawEvent("game_test_event", null, false));
        Assert.AreEqual(1, events.Count);
        Assert.AreEqual("game_test_event", events[0].Key);
        Assert.AreEqual(1, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_SdkException_ReturnsFalseAndRecoversAfterSdk()
    {
        reportEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
                throw new InvalidOperationException("sdk event boom")));

        bool result = true;

        Assert.DoesNotThrow(() =>
        {
            result = InvokeSendRawEvent(
                "game_test_event",
                "{\"value\":1}",
                false);
        });

        Assert.IsFalse(result);
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));

        SetEventSender((name, json) => { });

        Assert.IsTrue(
            InvokeSendRawEvent("game_test_event", null, false));
        Assert.AreEqual(1, events.Count);
        Assert.AreEqual(1, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_WithoutConsent_ReturnsFalse()
    {
        consentSetAnalytics.Invoke(null, new object[] { false });

        Assert.IsFalse(
            InvokeSendRawEvent("game_test_event", null, false));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_WithoutTestSender_ReturnsFalse()
    {
        SetEventSender(null);

        Assert.IsFalse(
            InvokeSendRawEvent("game_test_event", null, false),
            "Отсутствие тестового sender не является успешной отправкой.");
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_WithSuccessfulTestSender_ReturnsTrue()
    {
        int senderCalls = 0;
        string sentName = null;
        string sentPayload = null;

        SetEventSender((name, json) =>
        {
            senderCalls++;
            sentName = name;
            sentPayload = json;
        });

        Assert.IsTrue(
            InvokeSendRawEvent(
                "game_test_event",
                "{\"value\":1}",
                false));
        Assert.AreEqual(1, senderCalls);
        Assert.AreEqual("game_test_event", sentName);
        Assert.AreEqual("{\"value\":1}", sentPayload);
        Assert.AreEqual(1, events.Count);
        Assert.AreEqual(1, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_BeforeSdkActivation_ReturnsFalse()
    {
        appReset.Invoke(null, null);

        Assert.IsFalse((bool)Property("IsActivated"));
        Assert.IsFalse(
            InvokeSendRawEvent("game_test_event", null, false));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void SendRawEvent_InvalidEventName_ReturnsFalse()
    {
        Assert.IsFalse(
            InvokeSendRawEvent("Bad-Event", null, false));
        Assert.AreEqual(0, events.Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));
    }

    [Test]
    public void TrackEvent_SdkException_DoesNotEscapeToGameScripts()
    {
        reportEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
                throw new InvalidOperationException("sdk event boom")));

        Assert.DoesNotThrow(() => Track("game_test_event"));
        Assert.AreEqual(0, Events("game_test_event").Count);
        Assert.AreEqual(0, IntProperty("TrackedEventCount"));
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private void SetConsent(bool analytics, bool ads)
    {
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", analytics ? 1 : 0);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", ads ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_PrivacyConsentVersion",
            documentsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt("SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsentVersion",
            termsVersion);
        PlayerPrefs.SetInt("SafeZone_AdsConsentVersion", termsVersion);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision",
            analytics ? "granted" : "declined");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision",
            ads ? "granted" : "declined");
        PlayerPrefs.DeleteKey("SafeZone_AnalyticsSessionNumber");
        PlayerPrefs.Save();

        ResetStatics();
        InstallObservers();

        consentInitialize.Invoke(null, null);
        appActivate.Invoke(null, null);

        events.Clear();
        revenues.Clear();
        adRevenues.Clear();
        revenueRequests.Clear();
        adRevenueRequests.Clear();
    }

    private void ResetStatics()
    {
        consentReset.Invoke(null, null);
        appReset.Invoke(null, null);
        trackerType.GetMethod("ResetForTests", Flags).Invoke(null, null);
    }

    private void InstallObservers()
    {
        eventObserverField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
                events.Add(
                    new KeyValuePair<string, string>(name, json))));

        revenueObserverField.SetValue(
            null,
            (Action<string>)(json => revenues.Add(json)));

        adRevenueObserverField.SetValue(
            null,
                (Action<string>)(json => adRevenues.Add(json)));

        /*
         * Реальный SDK в Editor не вызывается. Явные успешные тестовые
         * sender-ы заменяют SDK; без них AppMetricaBootstrap честно
         * возвращает false и не увеличивает счётчики/не вызывает observer.
         */
        reportEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) => { }));
        reportRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));
        reportAdRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));
    }

    private void SetEventSender(Action<string, string> sender)
    {
        reportEventSenderField.SetValue(null, sender);
    }

    private void SetRevenueSender(Action<string> sender)
    {
        reportRevenueSenderField.SetValue(null, sender);
    }

    private void SetAdRevenueSender(Action<string> sender)
    {
        reportAdRevenueSenderField.SetValue(null, sender);
    }

    private bool InvokeSendRawEvent(
        string eventName,
        string jsonValue,
        bool requireAdsConsent)
    {
        MethodInfo method = appType.GetMethod(
            "SendRawEvent",
            BindingFlags.Static | BindingFlags.NonPublic);

        Assert.IsNotNull(method, "AppMetricaBootstrap.SendRawEvent не найден.");

        return (bool)method.Invoke(
            null,
            new object[]
            {
                eventName,
                jsonValue,
                requireAdsConsent
            });
    }

    /// <summary>
    /// Имитирует перезапуск приложения: статика и наблюдатели сбрасываются,
    /// согласие и pending-журналы сохраняются, затем выполняется активация.
    /// </summary>
    private void RestartAppKeepPending()
    {
        events.Clear();
        revenues.Clear();
        adRevenues.Clear();
        revenueRequests.Clear();
        adRevenueRequests.Clear();

        consentReset.Invoke(null, null);
        appReset.Invoke(null, null);
        InstallObservers();
        consentInitialize.Invoke(null, null);
        appActivate.Invoke(null, null);
    }

    private bool PurchaseSucceeded(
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
        return (bool)Call(
            "TrackPurchaseSucceeded",
            requestedProductId,
            resultProductId,
            purchaseId,
            priceMinor,
            currency,
            quantity,
            sandbox,
            confirmed,
            priceSource);
    }

    private void Track(string eventName)
    {
        appType.GetMethod(
            "TrackEvent",
            BindingFlags.Static |
            BindingFlags.Public,
            null,
            new[] { typeof(string) },
            null).Invoke(null, new object[] { eventName });
    }

    private object Call(string methodName, params object[] args)
    {
        MethodInfo[] methods = appType.GetMethods(
            BindingFlags.Static |
            BindingFlags.Public);

        for (int i = 0; i < methods.Length; i++)
        {
            if (methods[i].Name != methodName)
                continue;

            ParameterInfo[] parameters = methods[i].GetParameters();

            if (parameters.Length != args.Length)
                continue;

            try
            {
                return methods[i].Invoke(null, args);
            }
            catch (TargetInvocationException exception)
            {
                Assert.Fail(
                    methodName + " выбросил исключение: " +
                    exception.InnerException);
            }
        }

        Assert.Fail(
            "Не найден метод AppMetricaBootstrap." +
            methodName + " с " + args.Length + " аргументами.");
        return null;
    }

    private object Property(string name)
    {
        PropertyInfo property = appType.GetProperty(
            name,
            BindingFlags.Static |
            BindingFlags.Public);

        Assert.IsNotNull(property, name);
        return property.GetValue(null);
    }

    private int IntProperty(string name)
    {
        return (int)Property(name);
    }

    private List<string> Events(string name)
    {
        List<string> result = new List<string>();

        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].Key == name)
                result.Add(events[i].Value);
        }

        return result;
    }

    private static string ValidImpression(
        string currency,
        string revenue)
    {
        return "{\"ad_unit_id\":\"R-M-20283523-1\"," +
            "\"adType\":\"rewarded\",\"currency\":\"" + currency +
            "\",\"revenue\":\"" + revenue +
            "\",\"revenueUSD\":\"0.001\",\"precision\":\"estimated\"," +
            "\"network\":{\"name\":\"yandex\",\"ad_unit_id\":\"net-1\"}}";
    }

    private static string SeedHash(char prefix, int index)
    {
        return new string(prefix, 24) +
            index.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int CountJsonItems(string json)
    {
        if (string.IsNullOrEmpty(json))
            return 0;

        return json.Split(
            new[] { "\"keyHash\":" },
            StringSplitOptions.RemoveEmptyEntries).Length - 1;
    }

    private static string BuildPurchasePendingJson(int count)
    {
        StringBuilder builder = new StringBuilder();
        builder.Append("{\"items\":[");

        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                builder.Append(',');

            builder.Append("{\"keyHash\":\"")
                .Append(SeedHash('a', i))
                .Append("\",\"productId\":\"pack_coins\"")
                .Append(",\"priceMinor\":19900")
                .Append(",\"currency\":\"RUB\"")
                .Append(",\"quantity\":1")
                .Append(",\"sandbox\":false")
                .Append(",\"priceSource\":\"purchase\"")
                .Append(",\"eventSent\":true")
                .Append(",\"revenuePending\":true}");
        }

        builder.Append("]}");
        return builder.ToString();
    }

    private static string BuildAdPendingJson(int count)
    {
        StringBuilder builder = new StringBuilder();
        builder.Append("{\"items\":[");

        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                builder.Append(',');

            builder.Append("{\"keyHash\":\"")
                .Append(SeedHash('b', i))
                .Append("\",\"placement\":\"revive\"")
                .Append(",\"adUnitId\":\"R-M-20283523-1\"")
                .Append(",\"network\":\"yandex\"")
                .Append(",\"currency\":\"RUB\"")
                .Append(",\"revenueText\":\"0.25\"")
                .Append(",\"precision\":\"estimated\"")
                .Append(",\"eventSent\":true")
                .Append(",\"revenuePending\":true}");
        }

        builder.Append("]}");
        return builder.ToString();
    }

    private void ClearTestLedger()
    {
        for (int i = 0; i < PurchaseIds.Length; i++)
        {
            PlayerPrefs.DeleteKey(
                LedgerPrefix +
                PurchaseAnalyticsLogic.StablePurchaseKey(PurchaseIds[i]));
        }

        PlayerPrefs.DeleteKey(PurchasePendingStoreKey);
        PlayerPrefs.DeleteKey(AdRevenuePendingStoreKey);
        PlayerPrefs.DeleteKey(CompletedAdImpressionsKey);
        PlayerPrefs.Save();
    }

    private void SavePrefs()
    {
        savedInts.Clear();
        savedStrings.Clear();
        absentInts.Clear();
        absentStrings.Clear();

        foreach (string key in IntPrefKeys)
        {
            if (PlayerPrefs.HasKey(key))
                savedInts[key] = PlayerPrefs.GetInt(key, 0);
            else
                absentInts.Add(key);
        }

        foreach (string key in StringPrefKeys)
        {
            if (PlayerPrefs.HasKey(key))
                savedStrings[key] = PlayerPrefs.GetString(key, string.Empty);
            else
                absentStrings.Add(key);
        }
    }

    private void RestorePrefs()
    {
        foreach (string key in IntPrefKeys)
        {
            if (absentInts.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetInt(key, savedInts[key]);
        }

        foreach (string key in StringPrefKeys)
        {
            if (absentStrings.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetString(key, savedStrings[key]);
        }

        PlayerPrefs.Save();
    }
}
