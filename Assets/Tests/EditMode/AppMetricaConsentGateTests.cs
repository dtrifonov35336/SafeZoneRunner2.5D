using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Регрессионные проверки гейта AppMetrica: SDK не активируется и
/// события не отправляются без действующего согласия на аналитику;
/// смена согласий не активирует SDK повторно; отзыв отключает отправку.
///
/// В редакторе AppMetrica Unity SDK использует DUMMY-реализацию,
/// поэтому тесты проверяют только логику приложения (диагностические
/// счётчики ActivationCount / TrackedEventCount / IsSendingEnabled),
/// а не реальный сетевой трафик.
/// </summary>
public class AppMetricaConsentGateTests
{
    private const BindingFlags Flags =
        BindingFlags.Static |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private static readonly string[] IntKeys =
    {
        "SafeZone_AnalyticsConsent",
        "SafeZone_AdsConsent",
        "SafeZone_PrivacyConsentVersion",
        "SafeZone_ConsentTermsVersion",
        "SafeZone_AnalyticsConsentVersion",
        "SafeZone_AdsConsentVersion",
        "SafeZone_AgeCategory",
        "SafeZone_ConsentAgeCategory",
        "SafeZone_PrivacyConsent"
    };

    private static readonly string[] StringKeys =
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

    private Type appMetricaType;
    private Type consentType;
    private Type sourceType;

    private MethodInfo appResetStatics;
    private MethodInfo appActivate;
    private MethodInfo appApplyConsent;
    private MethodInfo appTrackEvent;
    private MethodInfo consentResetStatics;
    private MethodInfo consentInitialize;
    private MethodInfo consentSetAnalytics;

    private PropertyInfo appActivationCount;
    private PropertyInfo appTrackedCount;
    private PropertyInfo appIsActivated;
    private PropertyInfo appIsSendingEnabled;
    private FieldInfo appEventSenderField;

    private PropertyInfo consentHasAnalytics;
    private PropertyInfo consentHasAds;

    private int documentsVersion;
    private int termsVersion;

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
        appMetricaType = Type.GetType(
            "AppMetricaBootstrap, Assembly-CSharp");

        consentType = Type.GetType(
            "PrivacyConsent3D, Assembly-CSharp");

        Assert.IsNotNull(appMetricaType);
        Assert.IsNotNull(consentType);

        sourceType = consentType.GetNestedType("ConsentSource");

        Assert.IsNotNull(sourceType);

        documentsVersion = (int)consentType
            .GetField("DocumentsVersion", Flags)
            .GetValue(null);

        termsVersion = (int)consentType
            .GetField("ConsentTermsVersion", Flags)
            .GetValue(null);

        appResetStatics = appMetricaType.GetMethod(
            "ResetStaticState", Flags);

        appActivate = appMetricaType.GetMethod(
            "Activate", Flags);

        appApplyConsent = appMetricaType.GetMethod(
            "ApplyAnalyticsConsent", Flags);

        appTrackEvent = appMetricaType.GetMethod(
            "TrackEvent",
            Flags,
            null,
            new[] { typeof(string) },
            null);

        consentResetStatics = consentType.GetMethod(
            "ResetStaticState", Flags);

        consentInitialize = consentType.GetMethod(
            "InitializeConsentState", Flags);

        consentSetAnalytics = consentType.GetMethod(
            "SetAnalyticsConsent", Flags);

        appActivationCount = appMetricaType.GetProperty(
            "ActivationCount", Flags);

        appTrackedCount = appMetricaType.GetProperty(
            "TrackedEventCount", Flags);

        appIsActivated = appMetricaType.GetProperty(
            "IsActivated", Flags);

        appIsSendingEnabled = appMetricaType.GetProperty(
            "IsSendingEnabled", Flags);

        appEventSenderField = appMetricaType.GetField(
            "TestReportEventSender", Flags);

        consentHasAnalytics = consentType.GetProperty(
            "HasAnalyticsConsent", Flags);

        consentHasAds = consentType.GetProperty(
            "HasAdsConsent", Flags);

        Assert.IsNotNull(appResetStatics);
        Assert.IsNotNull(appActivate);
        Assert.IsNotNull(appApplyConsent);
        Assert.IsNotNull(appTrackEvent);
        Assert.IsNotNull(consentResetStatics);
        Assert.IsNotNull(consentInitialize);
        Assert.IsNotNull(consentSetAnalytics);
        Assert.IsNotNull(appActivationCount);
        Assert.IsNotNull(appTrackedCount);
        Assert.IsNotNull(appIsActivated);
        Assert.IsNotNull(appIsSendingEnabled);
        Assert.IsNotNull(appEventSenderField);
        Assert.IsNotNull(consentHasAnalytics);
        Assert.IsNotNull(consentHasAds);

        SavePrefs();
        ClearPrefs();

        ResetAll();
    }

    [TearDown]
    public void TearDown()
    {
        RestorePrefs();
        ResetAll();
    }

    // =========================================================
    // 1. ЗАПУСК БЕЗ СОГЛАСИЯ
    // =========================================================

    [Test]
    public void NoConsent_StartupDoesNotActivateOrSend()
    {
        appActivate.Invoke(null, null);

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);
        Assert.AreEqual(0, TrackedCount);

        Track("game_test_event");

        Assert.AreEqual(
            0,
            TrackedCount,
            "Без согласия событие не должно проходить гейт.");
    }

    [Test]
    public void AnalyticsDeniedAdsAllowed_DoesNotActivateAnalytics()
    {
        SeedDecision(analytics: false, ads: true);

        ResetAll();
        appActivate.Invoke(null, null);

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);
        Assert.IsTrue(
            (bool)consentHasAds.GetValue(null),
            "Рекламное согласие не должно зависеть от аналитики.");

        Track("game_test_event");

        Assert.AreEqual(0, TrackedCount);
    }

    [Test]
    public void MinorWithStoredConsent_DoesNotActivateOrSend()
    {
        SeedDecision(analytics: true, ads: true);

        /*
         * Имитируем некорректное/устаревшее состояние: значения
         * согласий сохранены, но категория — Minor. Валидация должна
         * отключить необязательную обработку.
         */
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 1);
        PlayerPrefs.Save();

        ResetAll();
        appActivate.Invoke(null, null);

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);
        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));

        Track("game_test_event");

        Assert.AreEqual(0, TrackedCount);
    }

    [Test]
    public void UnknownAgeWithStoredConsent_DoesNotActivateOrSend()
    {
        SeedDecision(analytics: true, ads: false);

        PlayerPrefs.DeleteKey("SafeZone_AgeCategory");
        PlayerPrefs.Save();

        ResetAll();
        appActivate.Invoke(null, null);

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);

        Track("game_test_event");

        Assert.AreEqual(0, TrackedCount);
    }

    [Test]
    public void MinorSettingsCannotGrantAnalytics()
    {
        SeedDecision(analytics: false, ads: false);

        PlayerPrefs.SetInt("SafeZone_AgeCategory", 1);
        PlayerPrefs.Save();

        ResetAll();

        consentSetAnalytics.Invoke(null, new object[] { true });

        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsent", -1),
            "Категория Minor не позволяет включить аналитику.");
        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.AreEqual(0, ActivationCount);
    }

    // =========================================================
    // 2. АКТИВАЦИЯ ПРИ СОГЛАСИИ
    // =========================================================

    [Test]
    public void AnalyticsConsent_ActivatesExactlyOnce()
    {
        SeedDecision(analytics: true, ads: false);

        ResetAll();
        appActivate.Invoke(null, null);

        Assert.AreEqual(1, ActivationCount);
        Assert.IsTrue(IsActivated);
        Assert.IsTrue(IsSendingEnabled);

        appActivate.Invoke(null, null);
        appApplyConsent.Invoke(null, new object[] { true });

        Assert.AreEqual(
            1,
            ActivationCount,
            "Повторная активация SDK недопустима.");
    }

    [Test]
    public void AnalyticsConsent_AllowsApplicationEvents()
    {
        SeedDecision(analytics: true, ads: false);

        ResetAll();
        appActivate.Invoke(null, null);

        int before = TrackedCount;

        Track("game_test_event");

        Assert.AreEqual(
            before + 1,
            TrackedCount,
            "При действующем согласии событие проходит гейт.");
    }

    // =========================================================
    // 3. ОТЗЫВ И ПОВТОРНОЕ СОГЛАСИЕ
    // =========================================================

    [Test]
    public void Revoke_DisablesSendingAndBlocksEvents()
    {
        SeedDecision(analytics: true, ads: false);

        ResetAll();
        appActivate.Invoke(null, null);

        Track("game_test_event");

        int afterGrant = TrackedCount;

        consentSetAnalytics.Invoke(null, new object[] { false });

        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse(
            IsSendingEnabled,
            "После отзыва согласия приложение должно отключить отправку.");

        Track("game_test_event");

        Assert.AreEqual(
            afterGrant,
            TrackedCount,
            "После отзыва события не должны отправляться.");

        Assert.AreEqual(
            1,
            ActivationCount,
            "Отзыв согласия не должен переактивировать SDK.");
    }

    [Test]
    public void ReGrant_DoesNotReactivate_AndResumesEvents()
    {
        SeedDecision(analytics: true, ads: false);

        ResetAll();
        appActivate.Invoke(null, null);

        consentSetAnalytics.Invoke(null, new object[] { false });

        int blocked = TrackedCount;

        consentSetAnalytics.Invoke(null, new object[] { true });

        Assert.IsTrue(IsSendingEnabled);
        Assert.AreEqual(
            1,
            ActivationCount,
            "Повторное согласие не должно активировать SDK второй раз.");

        Track("game_test_event");

        Assert.AreEqual(blocked + 1, TrackedCount);
    }

    // =========================================================
    // 4. СТАТИЧЕСКИЙ АУДИТ ИСТОЧНИКОВ
    // =========================================================

    [Test]
    public void RevenueApis_AreCalledOnlyFromConsentGatedBootstrap()
    {
        string scriptsRoot = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts");

        Assert.IsTrue(Directory.Exists(scriptsRoot));

        string[] files = Directory.GetFiles(
            scriptsRoot,
            "*.cs",
            SearchOption.AllDirectories);

        Assert.IsNotEmpty(files);

        string commerceBootstrap = Path.Combine(
            scriptsRoot,
            "Analytics",
            "AppMetricaBootstrap.Commerce.cs");

        string adsBootstrap = Path.Combine(
            scriptsRoot,
            "Analytics",
            "AppMetricaBootstrap.Ads.cs");

        Assert.IsTrue(File.Exists(commerceBootstrap));
        Assert.IsTrue(File.Exists(adsBootstrap));

        foreach (string file in files)
        {
            string source = File.ReadAllText(file);
            string name = Path.GetFileName(file);

            if (!string.Equals(
                    file,
                    commerceBootstrap,
                    StringComparison.OrdinalIgnoreCase))
            {
                StringAssert.DoesNotContain(
                    "AppMetrica.ReportRevenue",
                    source,
                    name + ": Revenue допустим только в " +
                    "AppMetricaBootstrap.Commerce.cs.");
            }

            if (!string.Equals(
                    file,
                    adsBootstrap,
                    StringComparison.OrdinalIgnoreCase))
            {
                StringAssert.DoesNotContain(
                    "AppMetrica.ReportAdRevenue",
                    source,
                    name + ": Ad Revenue допустим только в " +
                    "AppMetricaBootstrap.Ads.cs.");
            }

            StringAssert.DoesNotContain(
                "AppMetrica.ReportECommerce",
                source,
                name + ": e-commerce события не отправляются.");

            StringAssert.DoesNotContain(
                "ReportECommerce(",
                source,
                name + ": e-commerce события не отправляются.");
        }

        string commerce = File.ReadAllText(commerceBootstrap);

        StringAssert.Contains(
            "AppMetrica.ReportRevenue",
            commerce,
            "Коммерческая аналитика должна использовать официальный Revenue API.");
        StringAssert.Contains(
            "CanSendAnalytics",
            commerce,
            "Revenue должен проходить общий гейт согласия.");
        StringAssert.Contains(
            "SafeZone_AnalyticsPurchaseSuccess_",
            commerce,
            "Успешная покупка и Revenue должны иметь журнал идемпотентности.");
        StringAssert.Contains(
            "sandbox",
            commerce,
            "Sandbox-платежи должны исключаться из реальной выручки.");

        string ads = File.ReadAllText(adsBootstrap);

        StringAssert.Contains(
            "AppMetrica.ReportAdRevenue",
            ads,
            "Ad Revenue должен использовать официальный Ad Revenue API.");
        StringAssert.Contains(
            "requireAdsConsent: true",
            ads,
            "Рекламная аналитика должна требовать согласие на рекламу.");
    }

    [Test]
    public void ShopManager_PurchaseAnalytics_UsesConsentGatedBootstrapOnly()
    {
        string path = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "Shop",
            "ShopManager.cs");

        Assert.IsTrue(File.Exists(path));

        string source = File.ReadAllText(path);

        /*
         * Новая политика: события покупок обязательны, но ShopManager
         * не может обращаться к AppMetrica/Revenue напрямую и обходить
         * единый гейт согласия. Он вызывает только типизированные методы
         * AppMetricaBootstrap.
         */
        StringAssert.DoesNotContain(
            "AppMetrica.ReportRevenue",
            source,
            "ShopManager не должен вызывать Revenue API напрямую.");
        StringAssert.DoesNotContain(
            "AppMetrica.ReportAdRevenue",
            source);
        StringAssert.DoesNotContain(
            "AppMetrica.ReportEvent",
            source);
        StringAssert.DoesNotContain(
            "AppMetricaBootstrap.TrackEvent",
            source,
            "Покупки должны идти через типизированные методы Bootstrap.");

        StringAssert.Contains(
            "AppMetricaBootstrap.TrackPurchaseStarted",
            source);
        StringAssert.Contains(
            "AppMetricaBootstrap.TrackPurchaseSucceeded",
            source);
        StringAssert.Contains(
            "AppMetricaBootstrap.TrackPurchaseFailed",
            source);
        StringAssert.Contains(
            "AppMetricaBootstrap.TrackPurchaseCancelled",
            source);
        StringAssert.Contains(
            "GetPurchase",
            source,
            "Подтверждённая сумма должна запрашиваться у RuStore.");
        StringAssert.Contains(
            "PriceSourcePurchase",
            source);
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private void SeedDecision(bool analytics, bool ads)
    {
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent",
            analytics ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsent",
            ads ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_PrivacyConsentVersion",
            documentsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsentVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsentVersion",
            termsVersion);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision",
            analytics ? "granted" : "declined");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision",
            ads ? "granted" : "declined");
        PlayerPrefs.Save();
    }

    private void ResetAll()
    {
        consentResetStatics.Invoke(null, null);
        appResetStatics.Invoke(null, null);
        /*
         * В Editor реальный SDK не вызывается; для проверки успешного
         * прохождения гейта устанавливаем явный успешный тестовый sender.
         * Отсутствие sender теперь не считается успешной отправкой.
         */
        appEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) => { }));
        consentInitialize.Invoke(null, null);
    }

    private void Track(string eventName)
    {
        appTrackEvent.Invoke(null, new object[] { eventName });
    }

    private int ActivationCount =>
        (int)appActivationCount.GetValue(null);

    private int TrackedCount =>
        (int)appTrackedCount.GetValue(null);

    private bool IsActivated =>
        (bool)appIsActivated.GetValue(null);

    private bool IsSendingEnabled =>
        (bool)appIsSendingEnabled.GetValue(null);

    private void ClearPrefs()
    {
        foreach (string key in IntKeys)
            PlayerPrefs.DeleteKey(key);

        foreach (string key in StringKeys)
            PlayerPrefs.DeleteKey(key);

        PlayerPrefs.Save();
    }

    private void SavePrefs()
    {
        savedInts.Clear();
        savedStrings.Clear();
        absentInts.Clear();
        absentStrings.Clear();

        foreach (string key in IntKeys)
        {
            if (PlayerPrefs.HasKey(key))
                savedInts[key] = PlayerPrefs.GetInt(key, 0);
            else
                absentInts.Add(key);
        }

        foreach (string key in StringKeys)
        {
            if (PlayerPrefs.HasKey(key))
                savedStrings[key] = PlayerPrefs.GetString(
                    key, string.Empty);
            else
                absentStrings.Add(key);
        }
    }

    private void RestorePrefs()
    {
        foreach (string key in IntKeys)
        {
            if (absentInts.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetInt(key, savedInts[key]);
        }

        foreach (string key in StringKeys)
        {
            if (absentStrings.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetString(key, savedStrings[key]);
        }

        PlayerPrefs.Save();
    }
}
