using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Регрессионные проверки версии документов 6 и расширенной фиксации
/// согласий: версии отдельных согласий, даты принятия/изменения,
/// источник решения, ограниченный локальный журнал и миграция
/// старого общего флага.
///
/// Тесты работают с PlayerPrefs редактора и не проверяют нативную сеть.
/// </summary>
public class PrivacyConsentV6Tests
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

    private MethodInfo resetStatics;
    private MethodInfo initialize;
    private MethodInfo saveDecision;
    private MethodInfo setAnalytics;
    private MethodInfo setAds;

    private PropertyInfo hasDecision;
    private PropertyInfo hasAnalytics;
    private PropertyInfo hasAds;
    private PropertyInfo storedVersion;
    private PropertyInfo analyticsVersion;
    private PropertyInfo adsVersion;
    private PropertyInfo analyticsChanged;
    private PropertyInfo adsChanged;
    private PropertyInfo analyticsDecision;
    private PropertyInfo adsDecision;
    private PropertyInfo analyticsSource;
    private PropertyInfo adsSource;
    private PropertyInfo journalJson;
    private PropertyInfo journalCount;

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
        consentType = Type.GetType(
            "PrivacyConsent3D, Assembly-CSharp");

        Assert.IsNotNull(
            consentType,
            "PrivacyConsent3D не найден в Assembly-CSharp.");

        FieldInfo versionField = consentType.GetField(
            "DocumentsVersion", Flags);

        Assert.IsNotNull(versionField);
        documentsVersion = (int)versionField.GetValue(null);

        FieldInfo termsField = consentType.GetField(
            "ConsentTermsVersion", Flags);
        Assert.IsNotNull(termsField);
        termsVersion = (int)termsField.GetValue(null);

        sourceType = consentType.GetNestedType("ConsentSource");
        Assert.IsNotNull(sourceType);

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

        hasDecision = Property("HasDecision");
        hasAnalytics = Property("HasAnalyticsConsent");
        hasAds = Property("HasAdsConsent");
        storedVersion = Property("StoredDocumentsVersion");
        analyticsVersion = Property("AnalyticsConsentVersion");
        adsVersion = Property("AdsConsentVersion");
        analyticsChanged = Property("AnalyticsConsentChangedDate");
        adsChanged = Property("AdsConsentChangedDate");
        analyticsDecision = Property("AnalyticsDecision");
        adsDecision = Property("AdsDecision");
        analyticsSource = Property("AnalyticsConsentSource");
        adsSource = Property("AdsConsentSource");
        journalJson = Property("ConsentJournalJson");
        journalCount = Property("ConsentJournalEntryCount");

        SavePrefs();
        ClearPrefs();

        /*
         * Согласия принимаются только в категории Adult.
         * Тесты, проверяющие иные категории, задают их явно.
         */
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.Save();

        Reload();
    }

    [TearDown]
    public void TearDown()
    {
        RestorePrefs();
        Reload();
    }

    // =========================================================
    // 1. СИНХРОНИЗАЦИЯ ВЕРСИИ 6
    // =========================================================

    [Test]
    public void DocumentsVersion_IsSix()
    {
        Assert.AreEqual(
            6,
            documentsVersion,
            "Документы имеют версию 6, код должен использовать ту же версию.");

        Assert.AreEqual(
            6,
            termsVersion,
            "Версия существенных условий также должна быть 6.");
    }

    [Test]
    public void DocumentsInResources_AreVersionSix()
    {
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

            StringAssert.Contains(
                "Версия 6.",
                asset.text,
                path + " должен содержать версию 6.");

            StringAssert.Contains(
                "14.12.2026",
                asset.text,
                path + " должен содержать дату редакции 14.12.2026.");
        }
    }

    // =========================================================
    // 2. ЧИСТАЯ УСТАНОВКА И МИГРАЦИЯ 5 -> 6
    // =========================================================

    [Test]
    public void CleanInstall_BothConsentsOff_NoJournal()
    {
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(0, (int)storedVersion.GetValue(null));
        Assert.IsEmpty((string)journalJson.GetValue(null));
    }

    [Test]
    public void VersionFiveDecision_IsNotValidForVersionSix()
    {
        SeedVersionFiveDecision(
            analytics: true,
            ads: true,
            date: "2026-01-10T10:00:00.0000000Z");

        Reload();

        Assert.IsFalse(
            Decision(),
            "Решение версии 5 не действует для версии 6.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());

        Assert.AreEqual(
            5,
            (int)storedVersion.GetValue(null),
            "Загрузка не должна переписывать версию без решения.");
    }

    [Test]
    public void Load_DoesNotCreateDecisionOrVersionAtStartup()
    {
        SeedVersionFiveDecision(
            analytics: true,
            ads: false,
            date: "2026-01-10T10:00:00.0000000Z");

        // Загрузка состояния имитирует запуск приложения.
        Reload();

        Assert.IsFalse(PlayerPrefs.HasKey(
            "SafeZone_AnalyticsConsentVersion"));
        Assert.IsFalse(PlayerPrefs.HasKey(
            "SafeZone_AdsConsentVersion"));
        Assert.IsFalse(PlayerPrefs.HasKey(
            "SafeZone_AnalyticsDecision"));
        Assert.IsFalse(PlayerPrefs.HasKey(
            "SafeZone_AdsDecision"));
        Assert.IsFalse(PlayerPrefs.HasKey(
            "SafeZone_ConsentJournal"));

        Assert.AreEqual(
            5,
            PlayerPrefs.GetInt(
                "SafeZone_PrivacyConsentVersion", -1),
            "Автоматический запуск не должен записывать версию 6.");
        Assert.IsFalse(Decision());
    }

    [Test]
    public void UpgradeFromVersionFive_NewDecisionWritesVersionSix()
    {
        SeedVersionFiveDecision(
            analytics: true,
            ads: true,
            date: "2025-01-01T00:00:00.0000000Z");

        Reload();

        Assert.IsFalse(Decision());

        Save(true, false, "FirstRun");

        Assert.AreEqual(
            documentsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_PrivacyConsentVersion", -1));
        Assert.AreEqual(
            documentsVersion,
            (int)analyticsVersion.GetValue(null));
        Assert.AreEqual(
            documentsVersion,
            (int)adsVersion.GetValue(null));

        string analyticsDate = (string)consentType
            .GetProperty("AnalyticsConsentDate", Flags)
            .GetValue(null);

        Assert.IsFalse(string.IsNullOrWhiteSpace(analyticsDate));
        Assert.AreNotEqual(
            "2025-01-01T00:00:00.0000000Z",
            analyticsDate,
            "Новое согласие версии 6 должно иметь новую дату принятия.");

        Assert.AreEqual(
            "granted",
            (string)analyticsDecision.GetValue(null));
        Assert.AreEqual(
            "declined",
            (string)adsDecision.GetValue(null));

        Reload();

        Assert.IsTrue(Decision());
        Assert.IsTrue(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void UpgradeFromVersionFive_LegacyFlagDoesNotBecomeConsent()
    {
        PlayerPrefs.SetInt("SafeZone_PrivacyConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_PrivacyConsentVersion", 5);
        PlayerPrefs.Save();

        Reload();

        Save(false, false, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt("SafeZone_PrivacyConsent", 0),
            "Исторический флаг не должен использоваться как согласие.");
    }

    // =========================================================
    // 3. ФИКСАЦИЯ РЕШЕНИЙ
    // =========================================================

    [Test]
    public void DeclineIsADecisionButNotConsent()
    {
        Save(false, false, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
        Assert.AreEqual(
            "declined",
            (string)analyticsDecision.GetValue(null));
        Assert.AreEqual(
            "declined",
            (string)adsDecision.GetValue(null));
        Assert.IsEmpty(
            (string)consentType
                .GetProperty("AnalyticsConsentDate", Flags)
                .GetValue(null),
            "Отказ не должен создавать дату принятия согласия.");
    }

    [Test]
    public void AcceptanceAndChangeTimes_AreUtcIso()
    {
        Save(true, true, "FirstRun");

        string analyticsDate = (string)consentType
            .GetProperty("AnalyticsConsentDate", Flags)
            .GetValue(null);

        string analyticsChangedValue =
            (string)analyticsChanged.GetValue(null);

        Assert.IsTrue(
            DateTime.TryParse(
                analyticsDate,
                null,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out DateTime accepted),
            "Дата принятия должна быть ISO-8601.");

        Assert.AreEqual(
            DateTimeKind.Utc,
            accepted.Kind,
            "Дата принятия должна быть в UTC.");

        Assert.IsTrue(
            DateTime.TryParse(
                analyticsChangedValue,
                null,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out DateTime changed));

        Assert.AreEqual(DateTimeKind.Utc, changed.Kind);
        Assert.AreEqual(accepted, changed);
    }

    [Test]
    public void Revoke_KeepsAcceptanceDate_AndRecordsChangeDate()
    {
        Save(true, true, "FirstRun");

        string acceptedAt = (string)consentType
            .GetProperty("AnalyticsConsentDate", Flags)
            .GetValue(null);

        Thread.Sleep(30);

        Save(false, true, "Settings");

        Assert.AreEqual(
            acceptedAt,
            (string)consentType
                .GetProperty("AnalyticsConsentDate", Flags)
                .GetValue(null),
            "Дата принятия не должна перезаписываться при отзыве.");

        string changedAt = (string)analyticsChanged.GetValue(null);

        Assert.AreEqual(
            "declined",
            (string)analyticsDecision.GetValue(null));
        Assert.Greater(
            DateTime.Parse(changedAt),
            DateTime.Parse(acceptedAt),
            "Время отзыва должно быть позже времени принятия.");
    }

    [Test]
    public void ReGrant_WritesNewAcceptanceTime()
    {
        Save(true, false, "FirstRun");

        DateTime firstAccepted = DateTime.Parse(
            (string)consentType
                .GetProperty("AnalyticsConsentDate", Flags)
                .GetValue(null));

        Save(false, false, "Settings");

        Thread.Sleep(30);

        Save(true, false, "Settings");

        DateTime secondAccepted = DateTime.Parse(
            (string)consentType
                .GetProperty("AnalyticsConsentDate", Flags)
                .GetValue(null));

        Assert.Greater(
            secondAccepted,
            firstAccepted,
            "Повторное принятие должно фиксировать новое время.");
    }

    [Test]
    public void Sources_AreRecordedPerConsent()
    {
        Save(true, false, "FirstRun");

        setAds.Invoke(null, new object[] { true });

        Assert.AreEqual(
            PrivacySource("FirstRun"),
            analyticsSource.GetValue(null));
        Assert.AreEqual(
            PrivacySource("Settings"),
            adsSource.GetValue(null));
    }

    [Test]
    public void ConsentsRemainIndependent()
    {
        Save(true, false, "FirstRun");

        Assert.IsTrue(Analytics());
        Assert.IsFalse(Ads());

        setAds.Invoke(null, new object[] { true });
        setAnalytics.Invoke(null, new object[] { false });

        Assert.IsFalse(Analytics());
        Assert.IsTrue(Ads());
        Assert.IsTrue(Decision());
    }

    // =========================================================
    // 4. ЛОКАЛЬНЫЙ ЖУРНАЛ
    // =========================================================

    [Test]
    public void Journal_RecordsChangesOnly()
    {
        Save(true, true, "FirstRun");

        int afterFirst = (int)journalCount.GetValue(null);

        Assert.AreEqual(2, afterFirst);

        Save(true, true, "Settings");

        Assert.AreEqual(
            afterFirst,
            (int)journalCount.GetValue(null),
            "Повторное сохранение без изменений не должно писать журнал.");

        Save(false, true, "Settings");

        Assert.AreEqual(
            afterFirst + 1,
            (int)journalCount.GetValue(null),
            "Отзыв аналитики должен добавить одну запись.");
    }

    [Test]
    public void Journal_IsBounded()
    {
        for (int i = 0; i < 40; i++)
        {
            setAnalytics.Invoke(
                null,
                new object[] { i % 2 == 0 });
        }

        int count = (int)journalCount.GetValue(null);

        Assert.LessOrEqual(
            count,
            (int)consentType
                .GetField("MaxJournalEntries", Flags)
                .GetValue(null),
            "Журнал не должен расти бесконечно.");

        string json = (string)journalJson.GetValue(null);

        Assert.Less(
            json.Length,
            6000,
            "Размер журнала в PlayerPrefs должен оставаться разумным.");
    }

    [Test]
    public void Journal_ContainsNoPersonalData()
    {
        Save(true, true, "FirstRun");
        Save(false, false, "Settings");

        string json = (string)journalJson.GetValue(null);

        Assert.IsNotEmpty(json);

        StringAssert.DoesNotContain("@", json);
        StringAssert.DoesNotContain("Трифонов", json);
        StringAssert.DoesNotContain("ИНН", json);
        StringAssert.DoesNotContain("ОГРНИП", json);
        StringAssert.DoesNotContain("телефон", json);
    }

    [Test]
    public void Journal_CorruptedValueDoesNotBreakConsent()
    {
        PlayerPrefs.SetString(
            "SafeZone_ConsentJournal",
            "not-a-json-value");
        PlayerPrefs.Save();

        Reload();

        Save(true, true, "FirstRun");

        Assert.IsTrue(Decision());
        Assert.IsTrue(Analytics());

        string json = (string)journalJson.GetValue(null);

        Assert.IsNotEmpty(json);
        StringAssert.Contains("\"entries\"", json);
        StringAssert.DoesNotContain("not-a-json-value", json);
    }

    // =========================================================
    // 5. ЗАЩИТА ОТ ПРОТИВОРЕЧИВЫХ ДАННЫХ
    // =========================================================

    [Test]
    public void DecisionMetadataContradiction_InvalidatesDecision()
    {
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 1);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision", "granted");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision", "declined");
        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(
            Decision(),
            "Противоречивые метаданные должны обнулять решение.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void PerConsentVersionMismatch_InvalidatesDecision()
    {
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 1);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsentVersion",
            termsVersion - 1);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsentVersion",
            termsVersion);
        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(
            Decision(),
            "Версия отдельного согласия должна совпадать с версией документов.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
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

    private object PrivacySource(string name)
    {
        return Enum.Parse(sourceType, name);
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
                PrivacySource(source)
            });
    }

    private void Reload()
    {
        resetStatics.Invoke(null, null);
        initialize.Invoke(null, null);
    }

    private bool Decision() => (bool)hasDecision.GetValue(null);
    private bool Analytics() => (bool)hasAnalytics.GetValue(null);
    private bool Ads() => (bool)hasAds.GetValue(null);

    private void SeedVersionFiveDecision(
        bool analytics,
        bool ads,
        string date)
    {
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent",
            analytics ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsent",
            ads ? 1 : 0);
        PlayerPrefs.SetInt("SafeZone_PrivacyConsentVersion", 5);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsConsentDate", date);
        PlayerPrefs.SetString(
            "SafeZone_AdsConsentDate", date);
        PlayerPrefs.Save();
    }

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
