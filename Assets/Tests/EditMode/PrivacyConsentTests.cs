using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Проверки PrivacyConsent3D: независимые согласия, даты, версия
/// документов, игнорирование старого общего флага и безопасное
/// поведение при повреждённых значениях.
///
/// Assembly-CSharp не имеет asmdef, поэтому доступ через рефлексию.
/// </summary>
public class PrivacyConsentTests
{
    private const string LegacyKey = "SafeZone_PrivacyConsent";
    private const string LegacyDateKey = "SafeZone_PrivacyConsentDate";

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
        LegacyKey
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
        LegacyDateKey
    };

    private Type consentType;
    private Type sourceType;
    private MethodInfo resetStatics;
    private MethodInfo initialize;
    private MethodInfo saveDecision;
    private MethodInfo setAnalytics;
    private MethodInfo revokeAll;

    private PropertyInfo hasDecision;
    private PropertyInfo hasAnalytics;
    private PropertyInfo hasAds;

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

        const BindingFlags Flags =
            BindingFlags.Static |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        FieldInfo versionField = consentType.GetField(
            "DocumentsVersion", Flags);

        Assert.IsNotNull(
            versionField,
            "PrivacyConsent3D.DocumentsVersion не найден.");

        documentsVersion = (int)versionField.GetValue(null);

        FieldInfo termsField = consentType.GetField(
            "ConsentTermsVersion", Flags);

        Assert.IsNotNull(
            termsField,
            "PrivacyConsent3D.ConsentTermsVersion не найден.");

        termsVersion = (int)termsField.GetValue(null);

        sourceType = consentType.GetNestedType("ConsentSource");

        Assert.IsNotNull(
            sourceType,
            "PrivacyConsent3D.ConsentSource не найден.");

        resetStatics = consentType.GetMethod(
            "ResetStaticState", Flags);

        initialize = consentType.GetMethod(
            "InitializeConsentState", Flags);

        saveDecision = consentType.GetMethod(
            "SaveDecision", Flags);

        setAnalytics = consentType.GetMethod(
            "SetAnalyticsConsent", Flags);

        revokeAll = consentType.GetMethod(
            "RevokeAllConsent", Flags);

        hasDecision = consentType.GetProperty(
            "HasDecision", Flags);

        hasAnalytics = consentType.GetProperty(
            "HasAnalyticsConsent", Flags);

        hasAds = consentType.GetProperty(
            "HasAdsConsent", Flags);

        Assert.IsNotNull(resetStatics);
        Assert.IsNotNull(initialize);
        Assert.IsNotNull(saveDecision);
        Assert.IsNotNull(setAnalytics);
        Assert.IsNotNull(revokeAll);
        Assert.IsNotNull(hasDecision);
        Assert.IsNotNull(hasAnalytics);
        Assert.IsNotNull(hasAds);

        SavePrefs();

        foreach (string key in IntKeys)
            PlayerPrefs.DeleteKey(key);

        foreach (string key in StringKeys)
            PlayerPrefs.DeleteKey(key);

        /*
         * Согласия принимаются только в категории Adult:
         * для проверок согласий фиксируем её как исходное состояние.
         */
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);

        PlayerPrefs.Save();

        Reload();
    }

    [TearDown]
    public void TearDown()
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

        Reload();
    }

    // =========================================================
    // ТЕСТЫ
    // =========================================================

    [Test]
    public void NoPrefs_NoDecision_NoConsents()
    {
        Assert.IsFalse(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void LegacyCommonConsent_IsNotTreatedAsConsent()
    {
        PlayerPrefs.SetInt(LegacyKey, 1);
        PlayerPrefs.SetInt("SafeZone_PrivacyConsentVersion", 2);
        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(Decision(), "Старый флаг не должен давать решение.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());

        if (PlayerPrefs.HasKey(LegacyKey))
        {
            Assert.AreEqual(
                1,
                PlayerPrefs.GetInt(LegacyKey, 0),
                "Старое значение должно сохраняться как история.");
        }
    }

    [Test]
    public void SaveDecision_PersistsIndependentValuesAndDates()
    {
        Save(true, false, "FirstRun");

        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
        Assert.AreEqual(
            documentsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_PrivacyConsentVersion", -1));
        Assert.AreEqual(
            termsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_ConsentTermsVersion", -1));
        Assert.AreEqual(
            2,
            PlayerPrefs.GetInt(
                "SafeZone_ConsentAgeCategory", -1),
            "Решение должно быть записано для категории Adult.");
        Assert.AreEqual(
            termsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_AnalyticsConsentVersion", -1));
        Assert.AreEqual(
            termsVersion,
            PlayerPrefs.GetInt(
                "SafeZone_AdsConsentVersion", -1));

        string analyticsDate = PlayerPrefs.GetString(
            "SafeZone_AnalyticsConsentDate", string.Empty);

        string adsDate = PlayerPrefs.GetString(
            "SafeZone_AdsConsentDate", string.Empty);

        Assert.IsFalse(string.IsNullOrWhiteSpace(analyticsDate));
        Assert.IsTrue(DateTime.TryParse(analyticsDate, out _));
        Assert.IsTrue(
            string.IsNullOrWhiteSpace(adsDate),
            "Отказ не создаёт дату принятия для рекламы.");
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(
                PlayerPrefs.GetString(
                    "SafeZone_AdsConsentChangedDate")));

        Assert.AreEqual(
            "granted",
            PlayerPrefs.GetString("SafeZone_AnalyticsDecision"));
        Assert.AreEqual(
            "declined",
            PlayerPrefs.GetString("SafeZone_AdsDecision"));
        Assert.AreEqual(
            "first_run",
            PlayerPrefs.GetString(
                "SafeZone_AnalyticsConsentSource"));

        Reload();

        Assert.IsTrue(Decision());
        Assert.IsTrue(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void RevokeAnalytics_KeepsAds_RevokeAll_ResetsBoth()
    {
        Save(true, true, "Settings");

        setAnalytics.Invoke(null, new object[] { false });

        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
        Assert.IsTrue(Decision(), "Отказ — это тоже решение.");

        revokeAll.Invoke(null, null);

        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
        Assert.IsTrue(Decision());
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());
    }

    [Test]
    public void VersionMismatch_InvalidatesDecision_ButKeepsHistory()
    {
        Save(true, true, "FirstRun");

        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion - 1);

        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(Decision(), "Старая версия не действует.");
        Assert.IsFalse(Analytics());
        Assert.IsFalse(Ads());

        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1),
            "Историческое значение не должно стираться.");
        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
    }

    [Test]
    public void CorruptedValue_IsTreatedAsRefusal()
    {
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 5);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 0);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.Save();

        Reload();

        Assert.IsTrue(Decision());
        Assert.IsFalse(
            Analytics(),
            "Значение, отличное от 1, не является согласием.");
        Assert.IsFalse(Ads());
    }

    [Test]
    public void ReopenAndSameSave_DoesNotChangeDates()
    {
        Save(true, true, "FirstRun");

        string analyticsDate = PlayerPrefs.GetString(
            "SafeZone_AnalyticsConsentDate", string.Empty);

        string adsDate = PlayerPrefs.GetString(
            "SafeZone_AdsConsentDate", string.Empty);

        Assert.IsFalse(string.IsNullOrWhiteSpace(analyticsDate));
        Assert.IsFalse(string.IsNullOrWhiteSpace(adsDate));

        // Имитация повторного открытия настроек: только чтение.
        Reload();

        Assert.AreEqual(
            analyticsDate,
            PlayerPrefs.GetString(
                "SafeZone_AnalyticsConsentDate", string.Empty));

        Assert.AreEqual(
            adsDate,
            PlayerPrefs.GetString(
                "SafeZone_AdsConsentDate", string.Empty));

        // Повторное сохранение тех же значений не должно менять даты.
        Save(true, true, "Settings");

        Assert.AreEqual(
            analyticsDate,
            PlayerPrefs.GetString(
                "SafeZone_AnalyticsConsentDate", string.Empty));

        Assert.AreEqual(
            adsDate,
            PlayerPrefs.GetString(
                "SafeZone_AdsConsentDate", string.Empty));
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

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

    private void Reload()
    {
        resetStatics.Invoke(null, null);
        initialize.Invoke(null, null);
    }

    private bool Decision() => (bool)hasDecision.GetValue(null);
    private bool Analytics() => (bool)hasAnalytics.GetValue(null);
    private bool Ads() => (bool)hasAds.GetValue(null);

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
                savedStrings[key] = PlayerPrefs.GetString(key, string.Empty);
            else
                absentStrings.Add(key);
        }
    }
}
