using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Проверки возрастной модели и её связи с согласиями:
///  * категории Adult / Minor / Unknown и их локальное хранение;
///  * запрет необязательных SDK для Minor и Unknown;
///  * изменение возраста и отзыв согласий;
///  * независимость хранения возраста и согласий;
///  * отсутствие возрастной категории в аналитических и рекламных событиях;
///  * независимость RuStore Pay от согласий и возраста.
///
/// Тесты работают с PlayerPrefs редактора. Нативная сеть и Android
/// SDK здесь не проверяются.
/// </summary>
public class AgeGateConsentTests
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

    private Type consentType;
    private Type sourceType;
    private Type ageType;

    private MethodInfo resetStatics;
    private MethodInfo initialize;
    private MethodInfo saveDecision;
    private MethodInfo setAnalytics;
    private MethodInfo setAds;
    private MethodInfo setAge;
    private MethodInfo appResetStatics;
    private MethodInfo appTrackEvent;

    private PropertyInfo hasDecision;
    private PropertyInfo hasAnalytics;
    private PropertyInfo hasAds;
    private PropertyInfo currentAge;
    private PropertyInfo hasAgeDecision;
    private PropertyInfo storedConsentAge;
    private PropertyInfo storedTermsVersion;
    private PropertyInfo journalJson;
    private PropertyInfo journalCount;
    private PropertyInfo analyticsDate;
    private PropertyInfo analyticsChangedDate;
    private PropertyInfo analyticsDecision;
    private PropertyInfo appActivationCount;
    private PropertyInfo appTrackedCount;
    private FieldInfo appEventSenderField;
    private PropertyInfo appIsActivated;
    private PropertyInfo appIsSendingEnabled;

    private int documentsVersion;
    private int termsVersion;
    private int maxJournalEntries;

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
        consentType = Type.GetType(
            "PrivacyConsent3D, Assembly-CSharp");

        Assert.IsNotNull(
            consentType,
            "PrivacyConsent3D не найден в Assembly-CSharp.");

        sourceType = consentType.GetNestedType("ConsentSource");
        ageType = consentType.GetNestedType("AgeCategory");

        Assert.IsNotNull(sourceType, "ConsentSource не найден.");
        Assert.IsNotNull(ageType, "AgeCategory не найден.");

        documentsVersion = (int)consentType
            .GetField("DocumentsVersion", Flags)
            .GetValue(null);

        termsVersion = (int)consentType
            .GetField("ConsentTermsVersion", Flags)
            .GetValue(null);

        maxJournalEntries = (int)consentType
            .GetField("MaxJournalEntries", Flags)
            .GetValue(null);

        resetStatics = consentType.GetMethod(
            "ResetStaticState", Flags);
        initialize = consentType.GetMethod(
            "InitializeConsentState", Flags);
        saveDecision = consentType.GetMethod(
            "SaveDecision", Flags);
        setAnalytics = consentType.GetMethod(
            "SetAnalyticsConsent", Flags);
        setAds = consentType.GetMethod(
            "SetAdsConsent", Flags);
        setAge = consentType.GetMethod(
            "SetAgeCategory", Flags);

        hasDecision = Property("HasDecision");
        hasAnalytics = Property("HasAnalyticsConsent");
        hasAds = Property("HasAdsConsent");
        currentAge = Property("CurrentAgeCategory");
        hasAgeDecision = Property("HasAgeDecision");
        storedConsentAge = Property("StoredConsentAgeCategory");
        storedTermsVersion = Property("StoredConsentTermsVersion");
        journalJson = Property("ConsentJournalJson");
        journalCount = Property("ConsentJournalEntryCount");
        analyticsDate = Property("AnalyticsConsentDate");
        analyticsChangedDate =
            Property("AnalyticsConsentChangedDate");
        analyticsDecision = Property("AnalyticsDecision");

        Type appMetricaType = Type.GetType(
            "AppMetricaBootstrap, Assembly-CSharp");

        Assert.IsNotNull(appMetricaType);

        appResetStatics = appMetricaType.GetMethod(
            "ResetStaticState", Flags);
        appTrackEvent = appMetricaType.GetMethod(
            "TrackEvent",
            Flags,
            null,
            new[] { typeof(string) },
            null);
        appActivationCount = appMetricaType.GetProperty(
            "ActivationCount", Flags);
        appTrackedCount = appMetricaType.GetProperty(
            "TrackedEventCount", Flags);
        appEventSenderField = appMetricaType.GetField(
            "TestReportEventSender", Flags);
        appIsActivated = appMetricaType.GetProperty(
            "IsActivated", Flags);
        appIsSendingEnabled = appMetricaType.GetProperty(
            "IsSendingEnabled", Flags);

        Assert.IsNotNull(resetStatics);
        Assert.IsNotNull(initialize);
        Assert.IsNotNull(saveDecision);
        Assert.IsNotNull(setAnalytics);
        Assert.IsNotNull(setAds);
        Assert.IsNotNull(setAge);
        Assert.IsNotNull(appResetStatics);
        Assert.IsNotNull(appTrackEvent);
        Assert.IsNotNull(appActivationCount);
        Assert.IsNotNull(appTrackedCount);
        Assert.IsNotNull(appEventSenderField);
        Assert.IsNotNull(appIsActivated);
        Assert.IsNotNull(appIsSendingEnabled);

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
    // 1. КАТЕГОРИИ ВОЗРАСТА
    // =========================================================

    [Test]
    public void CleanInstall_AgeUnknown_NoOptionalConsent()
    {
        Assert.AreEqual(
            Age("Unknown"),
            AgeValue(),
            "Без ответа возрастная категория должна быть Unknown.");
        Assert.IsFalse(HasAgeDecision());
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.IsEmpty(
            (string)journalJson.GetValue(null));
    }

    [Test]
    public void SetAdult_PersistsAcrossRestart()
    {
        SetAgeValue("Adult");

        Assert.AreEqual(Age("Adult"), AgeValue());
        Assert.IsTrue(HasAgeDecision());

        Reload();

        Assert.AreEqual(Age("Adult"), AgeValue());
        Assert.IsTrue(HasAgeDecision());
        Assert.AreEqual(
            2,
            PlayerPrefs.GetInt("SafeZone_AgeCategory", -1));
    }

    [Test]
    public void SetMinor_PersistsAcrossRestart()
    {
        SetAgeValue("Minor");

        Reload();

        Assert.AreEqual(Age("Minor"), AgeValue());
        Assert.IsTrue(HasAgeDecision());
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void InvalidAgeValue_IsTreatedAsUnknown()
    {
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 7);
        PlayerPrefs.Save();

        Reload();

        Assert.AreEqual(Age("Unknown"), AgeValue());
        Assert.IsFalse(HasAgeDecision());
        Assert.IsFalse(Decision());
    }

    [Test]
    public void ClearData_ResetsAgeAndConsents()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");
        Assert.IsTrue(Decision());

        ClearPrefs();
        Reload();

        Assert.AreEqual(Age("Unknown"), AgeValue());
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    // =========================================================
    // 2. СОГЛАСИЯ ТОЛЬКО ДЛЯ ADULT
    // =========================================================

    [Test]
    public void Adult_CanGrantAnalyticsOnly()
    {
        SetAgeValue("Adult");
        Save(true, false, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsTrue(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(Age("Adult"), StoredConsentAgeValue());
    }

    [Test]
    public void Adult_CanGrantAdsOnly()
    {
        SetAgeValue("Adult");
        Save(false, true, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsTrue(Ads());
    }

    [Test]
    public void Minor_CannotSaveDecision()
    {
        SetAgeValue("Minor");

        Save(true, true, "Settings");

        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsent", 0));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AdsConsent", 0));
    }

    [Test]
    public void Unknown_CannotSaveDecision()
    {
        Save(true, true, "FirstRun");

        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void MinorSetAnalyticsConsent_IsIgnored()
    {
        SetAgeValue("Minor");

        setAnalytics.Invoke(null, new object[] { true });
        setAds.Invoke(null, new object[] { true });

        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsent", 0));
    }

    [Test]
    public void StoredConsentWithoutAgeRecord_IsNotValid()
    {
        SeedRawConsent(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            age: "Adult",
            stampDecisionAge: false);

        Reload();

        Assert.IsFalse(
            Decision(),
            "Без записи возраста решения согласие не действует.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void StoredConsentUnderMinor_IsNotValid()
    {
        SeedRawConsent(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            age: "Minor",
            stampDecisionAge: true);

        Reload();

        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void DocumentsVersionMismatch_DoesNotRestoreConsent()
    {
        SeedRawConsent(
            analytics: true,
            ads: true,
            termsVersion: termsVersion - 1,
            age: "Adult",
            stampDecisionAge: true);

        Reload();

        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    // =========================================================
    // 3. ИЗМЕНЕНИЕ ВОЗРАСТА
    // =========================================================

    [Test]
    public void SameAgeSelection_DoesNotInvalidateDecision()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");

        SetAgeValue("Adult");

        Assert.IsTrue(Decision());
        Assert.IsTrue(Analytics());
        Assert.IsTrue(Ads());
    }

    [Test]
    public void AdultToMinor_RevokesBothConsents()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");

        string acceptedAt =
            (string)analyticsDate.GetValue(null);

        Assert.IsFalse(string.IsNullOrWhiteSpace(acceptedAt));

        int journalBefore = (int)journalCount.GetValue(null);

        SetAgeValue("Minor");

        Assert.AreEqual(Age("Minor"), AgeValue());
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AdsConsent", -1));

        Assert.AreEqual(
            journalBefore + 2,
            (int)journalCount.GetValue(null),
            "Отзыв обоих согласий должен попасть в журнал.");

        string json = (string)journalJson.GetValue(null);

        StringAssert.Contains("\"source\":\"age_change\"", json);
        StringAssert.Contains("\"decision\":\"declined\"", json);

        Assert.IsFalse(
            string.IsNullOrWhiteSpace(
                (string)analyticsChangedDate.GetValue(null)),
            "Время отзыва должно быть зафиксировано.");

        Assert.AreEqual(
            acceptedAt,
            (string)analyticsDate.GetValue(null),
            "Дата последнего принятия сохраняется как история.");
    }

    [Test]
    public void AdultToMinor_DisablesSendingWithoutReactivation()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");

        ResetAppMetrica();
        Reload();

        Assert.AreEqual(1, ActivationCount);
        Assert.IsTrue(IsSendingEnabled);

        Track("game_test_event");

        int trackedBefore = TrackedCount;

        SetAgeValue("Minor");

        Assert.AreEqual(
            1,
            ActivationCount,
            "Изменение возраста не должно активировать SDK повторно.");
        Assert.IsFalse(IsSendingEnabled);
        Assert.IsTrue(IsActivated);

        Track("game_test_event");

        Assert.AreEqual(
            trackedBefore,
            TrackedCount,
            "После перехода в Minor события не отправляются.");
    }

    [Test]
    public void MinorToAdult_RequiresNewDecision()
    {
        SetAgeValue("Minor");
        SetAgeValue("Adult");

        Assert.AreEqual(Age("Adult"), AgeValue());
        Assert.IsFalse(
            Decision(),
            "Смена категории не восстанавливает согласия.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            Age("Unknown"),
            StoredConsentAgeValue());

        Save(false, false, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());

        Save(true, false, "Settings");

        Assert.IsTrue(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void AdultToMinorToAdult_DoesNotRestoreConsents()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");

        SetAgeValue("Minor");
        SetAgeValue("Adult");

        Reload();

        Assert.AreEqual(Age("Adult"), AgeValue());
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(
                "SafeZone_AdsConsent", -1));
    }

    [Test]
    public void MinorWithGrantedValues_DoesNotActivateAppMetrica()
    {
        SeedRawConsent(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            age: "Minor",
            stampDecisionAge: true);

        ResetAppMetrica();
        Reload();

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);

        Track("game_test_event");

        Assert.AreEqual(0, TrackedCount);
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void UnknownWithGrantedValues_DoesNotActivateAppMetrica()
    {
        SeedRawConsent(
            analytics: true,
            ads: false,
            termsVersion: termsVersion,
            age: "Unknown",
            stampDecisionAge: false);

        ResetAppMetrica();
        Reload();

        Assert.AreEqual(0, ActivationCount);
        Assert.IsFalse(IsActivated);

        Track("game_test_event");

        Assert.AreEqual(0, TrackedCount);
    }

    // =========================================================
    // 4. ВЕРСИИ ДОКУМЕНТОВ
    // =========================================================

    [Test]
    public void DocumentsVersionMatchesResources()
    {
        Assert.AreEqual(6, documentsVersion);
        Assert.AreEqual(6, termsVersion);

        string[] paths =
        {
            "Privacy/privacy_policy",
            "Privacy/consent_analytics",
            "Privacy/consent_ads"
        };

        foreach (string path in paths)
        {
            TextAsset asset = Resources.Load<TextAsset>(path);

            Assert.IsNotNull(
                asset,
                "Не найден документ Resources/" + path);

            Match match = Regex.Match(
                asset.text,
                @"Версия\s+(\d+)\.");

            Assert.IsTrue(
                match.Success,
                path + ": не найдена версия документа.");

            Assert.AreEqual(
                documentsVersion.ToString(),
                match.Groups[1].Value,
                path + ": версия в тексте должна совпадать с кодом.");

            StringAssert.Contains(
                "14.12.2026",
                asset.text,
                path + ": проверьте дату редакции.");
        }
    }

    [Test]
    public void TermsVersionIsRecordedWithDecision()
    {
        SetAgeValue("Adult");
        Save(true, true, "FirstRun");

        Assert.AreEqual(
            termsVersion,
            (int)storedTermsVersion.GetValue(null),
            "Версия существенных условий должна фиксироваться.");
        Assert.AreEqual(
            termsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsentVersion", -1));
        Assert.AreEqual(
            termsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_AdsConsentVersion", -1));
    }

    // =========================================================
    // 5. ЖУРНАЛ
    // =========================================================

    [Test]
    public void Journal_ContainsSourceAndIsBounded()
    {
        SetAgeValue("Adult");

        for (int i = 0; i < 40; i++)
            setAnalytics.Invoke(
                null, new object[] { i % 2 == 0 });

        int count = (int)journalCount.GetValue(null);

        Assert.LessOrEqual(count, maxJournalEntries);

        string json = (string)journalJson.GetValue(null);

        StringAssert.Contains("\"consent\":\"analytics\"", json);
        StringAssert.Contains("\"version\":", json);
        StringAssert.Contains("\"timestamp\":", json);
        StringAssert.Contains("\"source\":", json);
    }

    // =========================================================
    // 6. ВОЗРАСТ НЕ УХОДИТ В СБОРОДАННЫЕ
    // =========================================================

    [Test]
    public void AgeCategoryIsNotUsedInAnalyticsOrAdsCode()
    {
        string[] files =
        {
            "Assets/Scripts/Analytics/AppMetricaBootstrap.cs",
            "Assets/Scripts/3D/UI/RewardedAdsManager3D.cs",
            "Assets/Scripts/Shop/ShopManager.cs"
        };

        foreach (string file in files)
        {
            string fullPath = Path.Combine(
                Directory.GetCurrentDirectory(),
                file);

            Assert.IsTrue(File.Exists(fullPath), file);

            string source = File.ReadAllText(fullPath);

            StringAssert.DoesNotContain(
                "AgeCategory",
                source,
                file + ": возрастная категория не должна использоваться.");

            StringAssert.DoesNotContain(
                "SafeZone_AgeCategory",
                source,
                file + ": возрастная категория не должна передаваться.");

            StringAssert.DoesNotContain(
                "\"age\"",
                source,
                file + ": возраст не должен попадать в события.");
        }
    }

    [Test]
    public void NoEventPayloadContainsAgeKey()
    {
        string scriptsRoot = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts");

        string[] files = Directory.GetFiles(
            scriptsRoot,
            "*.cs",
            SearchOption.AllDirectories);

        Assert.IsNotEmpty(files);

        foreach (string file in files)
        {
            string source = File.ReadAllText(file);

            StringAssert.DoesNotContain(
                "\\\"age\\\"",
                source,
                Path.GetFileName(file) +
                ": возраст не должен включаться в JSON событий.");

            StringAssert.DoesNotContain(
                "\"age\":",
                source,
                Path.GetFileName(file) +
                ": возраст не должен включаться в JSON событий.");
        }
    }

    // =========================================================
    // 7. RUSTORE PAY НЕ ЗАВИСИТ ОТ СОГЛАСИЙ
    // =========================================================

    [Test]
    public void RuStorePay_DoesNotDependOnConsentOrAge()
    {
        string shopPath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "Shop",
            "ShopManager.cs");

        Assert.IsTrue(File.Exists(shopPath));

        string shop = File.ReadAllText(shopPath);

        StringAssert.Contains("RuStore", shop);

        StringAssert.DoesNotContain(
            "PrivacyConsent3D", shop,
            "Оплата не должна зависеть от согласий.");
        StringAssert.DoesNotContain(
            "HasAnalyticsConsent", shop);
        StringAssert.DoesNotContain(
            "HasAdsConsent", shop);
        StringAssert.DoesNotContain(
            "AgeCategory", shop);
        StringAssert.DoesNotContain(
            "SafeZone_AgeCategory", shop);
    }

    [Test]
    public void PrivacySystemDoesNotReferenceRuStore()
    {
        string consentPath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "3D",
            "UI",
            "PrivacyConsent3D.cs");

        Assert.IsTrue(File.Exists(consentPath));

        string consent = File.ReadAllText(consentPath);

        StringAssert.DoesNotContain(
            "RuStore", consent,
            "Система согласий не должна управлять платежами.");
        StringAssert.DoesNotContain(
            "Purchase", consent);
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private PropertyInfo Property(string name)
    {
        PropertyInfo property = consentType.GetProperty(name, Flags);

        Assert.IsNotNull(
            property,
            "PrivacyConsent3D." + name + " не найден.");

        return property;
    }

    private object Age(string name)
    {
        return Enum.Parse(ageType, name);
    }

    private object AgeValue()
    {
        return currentAge.GetValue(null);
    }

    private object StoredConsentAgeValue()
    {
        return storedConsentAge.GetValue(null);
    }

    private bool HasAgeDecision()
    {
        return (bool)hasAgeDecision.GetValue(null);
    }

    private bool Decision()
    {
        return (bool)hasDecision.GetValue(null);
    }

    private bool Analytics()
    {
        return (bool)hasAnalytics.GetValue(null);
    }

    private bool Ads()
    {
        return (bool)hasAds.GetValue(null);
    }

    private void SetAgeValue(string name)
    {
        setAge.Invoke(null, new object[] { Age(name) });
    }

    private void Save(
        bool analytics,
        bool ads,
        string source)
    {
        saveDecision.Invoke(
            null,
            new object[]
            {
                analytics,
                ads,
                Enum.Parse(sourceType, source)
            });
    }

    private void SeedRawConsent(
        bool analytics,
        bool ads,
        int termsVersion,
        string age,
        bool stampDecisionAge)
    {
        ClearPrefs();

        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent", analytics ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsent", ads ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_PrivacyConsentVersion",
            documentsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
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
        PlayerPrefs.SetInt(
            "SafeZone_AgeCategory",
            (int)Age(age));

        if (stampDecisionAge)
        {
            PlayerPrefs.SetInt(
                "SafeZone_ConsentAgeCategory",
                (int)Age(age));
        }

        PlayerPrefs.Save();

        Reload();
    }

    private void ResetAll()
    {
        resetStatics.Invoke(null, null);
        appResetStatics.Invoke(null, null);
        initialize.Invoke(null, null);
    }

    private void Reload()
    {
        resetStatics.Invoke(null, null);
        initialize.Invoke(null, null);
    }

    private void ResetAppMetrica()
    {
        appResetStatics.Invoke(null, null);
        appEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) => { }));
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
