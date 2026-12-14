using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Проверки privacy-гейта Yandex Mobile Ads и версионирования согласий:
///  * приложение не передаёт privacy-настройки рекламному SDK до
///    действующего рекламного согласия Adult;
///  * Unknown, Minor и Adult без рекламного согласия не трогают SDK;
///  * одновременно проверяется, что AppMetrica приложения управляется
///    отдельно и не включается рекламным согласием;
///  * техническая версия документов не сбрасывает согласие;
///  * версия существенных условий сбрасывает согласие;
///  * неполные/противоречивые метаданные не дают действующего согласия.
///
/// В редакторе нативного Yandex SDK нет: проверяется логика приложения
/// и диагностический флаг IsYandexAdsPrivacyApplied. Нативная
/// инициализация/сеть проверяются только на Android-устройстве.
/// </summary>
public class YandexAdsPrivacyGateTests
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
    private MethodInfo setAge;
    private MethodInfo saveDecision;
    private MethodInfo prepareYandex;

    private PropertyInfo hasDecision;
    private PropertyInfo hasAnalytics;
    private PropertyInfo hasAds;
    private PropertyInfo yandexPrivacyApplied;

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

        sourceType = consentType.GetNestedType("ConsentSource");
        ageType = consentType.GetNestedType("AgeCategory");

        Assert.IsNotNull(sourceType);
        Assert.IsNotNull(ageType);

        documentsVersion = (int)consentType
            .GetField("DocumentsVersion", Flags)
            .GetValue(null);
        termsVersion = (int)consentType
            .GetField("ConsentTermsVersion", Flags)
            .GetValue(null);

        resetStatics = consentType.GetMethod(
            "ResetStaticState", Flags);
        initialize = consentType.GetMethod(
            "InitializeConsentState", Flags);
        setAge = consentType.GetMethod(
            "SetAgeCategory", Flags);
        saveDecision = consentType.GetMethod(
            "SaveDecision", Flags);
        prepareYandex = consentType.GetMethod(
            "PrepareYandexAdsSdkForUse", Flags);

        hasDecision = Property("HasDecision");
        hasAnalytics = Property("HasAnalyticsConsent");
        hasAds = Property("HasAdsConsent");
        yandexPrivacyApplied = Property(
            "IsYandexAdsPrivacyApplied");

        Assert.IsNotNull(resetStatics);
        Assert.IsNotNull(initialize);
        Assert.IsNotNull(setAge);
        Assert.IsNotNull(saveDecision);
        Assert.IsNotNull(prepareYandex);
        Assert.IsNotNull(hasDecision);
        Assert.IsNotNull(hasAnalytics);
        Assert.IsNotNull(hasAds);
        Assert.IsNotNull(yandexPrivacyApplied);

        SavePrefs();
        ClearPrefs();
        Reload();
    }

    [TearDown]
    public void TearDown()
    {
        RestorePrefs();
        Reload();
    }

    // =========================================================
    // 1. ДО СОГЛАСИЯ SDK НЕ ТРОГАЕТСЯ
    // =========================================================

    [Test]
    public void CleanInstall_YandexPrivacyNotApplied()
    {
        Assert.AreEqual(
            Age("Unknown"),
            CurrentAge());

        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null),
            "На чистой установке privacy-настройки Yandex не передаются.");
    }

    [Test]
    public void Minor_YandexPrivacyNotApplied()
    {
        SetAgeValue("Minor");
        Reload();

        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null));
        Assert.IsFalse((bool)hasAds.GetValue(null));

        prepareYandex.Invoke(null, null);

        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null),
            "Minor не должен готовить рекламный SDK.");
    }

    [Test]
    public void AdultWithoutConsent_YandexPrivacyNotApplied()
    {
        SetAgeValue("Adult");
        Reload();

        Assert.IsFalse((bool)hasDecision.GetValue(null));
        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null));

        prepareYandex.Invoke(null, null);

        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null),
            "Без рекламного согласия SDK не готовится.");
    }

    [Test]
    public void AdultAnalyticsOnly_DoesNotApplyYandexPrivacy()
    {
        SetAgeValue("Adult");
        Save(true, false, "Settings");

        Assert.IsTrue((bool)hasAnalytics.GetValue(null));
        Assert.IsFalse((bool)hasAds.GetValue(null));

        Assert.IsFalse(
            (bool)yandexPrivacyApplied.GetValue(null),
            "Согласие на аналитику не должно включать рекламный SDK.");
    }

    [Test]
    public void AdultAdsConsent_AppliesYandexPrivacy()
    {
        SetAgeValue("Adult");
        Save(false, true, "Settings");

        Assert.IsTrue((bool)hasAds.GetValue(null));
        Assert.IsTrue(
            (bool)yandexPrivacyApplied.GetValue(null),
            "Перед использованием рекламы privacy-настройки должны быть переданы.");

        Assert.IsFalse(
            (bool)hasAnalytics.GetValue(null),
            "Рекламное согласие не включает AppMetrica приложения.");
    }

    [Test]
    public void RevokeAds_KeepsSdkEngagedButDisablesAdsConsent()
    {
        SetAgeValue("Adult");
        Save(true, true, "Settings");

        Assert.IsTrue((bool)hasAds.GetValue(null));
        Assert.IsTrue(
            (bool)yandexPrivacyApplied.GetValue(null));

        Save(false, false, "Settings");

        Assert.IsFalse((bool)hasAds.GetValue(null));
        Assert.IsTrue(
            (bool)yandexPrivacyApplied.GetValue(null),
            "Флаг означает, что SDK уже использовался; отзыв лишь обновляет consent.");
    }

    // =========================================================
    // 2. ВЕРСИОНИРОВАНИЕ
    // =========================================================

    [Test]
    public void TechnicalDocumentVersionMismatch_DoesNotInvalidateConsent()
    {
        SeedDecision(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            policyVersion: documentsVersion - 1,
            decisionAge: 2);

        Reload();

        Assert.IsTrue(
            (bool)hasDecision.GetValue(null),
            "Техническая версия документов не управляет действительностью согласия.");
        Assert.IsTrue((bool)hasAnalytics.GetValue(null));
        Assert.IsTrue((bool)hasAds.GetValue(null));
    }

    [Test]
    public void TermsVersionMismatch_InvalidatesConsent()
    {
        SeedDecision(
            analytics: true,
            ads: true,
            termsVersion: termsVersion - 1,
            policyVersion: documentsVersion,
            decisionAge: 2);

        Reload();

        Assert.IsFalse(
            (bool)hasDecision.GetValue(null),
            "Несовпадение существенных условий требует нового согласия.");
        Assert.IsFalse((bool)hasAnalytics.GetValue(null));
        Assert.IsFalse((bool)hasAds.GetValue(null));
    }

    [Test]
    public void MissingDecisionAge_InvalidatesConsent()
    {
        SeedDecision(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            policyVersion: documentsVersion,
            decisionAge: 0);

        Reload();

        Assert.IsFalse((bool)hasDecision.GetValue(null));
        Assert.IsFalse((bool)hasAnalytics.GetValue(null));
    }

    [Test]
    public void MissingConsentKey_InvalidatesDecision()
    {
        SeedDecision(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            policyVersion: documentsVersion,
            decisionAge: 2);

        PlayerPrefs.DeleteKey("SafeZone_AdsConsent");
        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(
            (bool)hasDecision.GetValue(null),
            "Нужны оба значения решения.");
        Assert.IsFalse((bool)hasAnalytics.GetValue(null));
    }

    [Test]
    public void ContradictoryDecision_InvalidatesConsent()
    {
        SeedDecision(
            analytics: true,
            ads: true,
            termsVersion: termsVersion,
            policyVersion: documentsVersion,
            decisionAge: 2);

        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision", "declined");
        PlayerPrefs.Save();

        Reload();

        Assert.IsFalse(
            (bool)hasDecision.GetValue(null),
            "Противоречие decision/value обнуляет решение.");
        Assert.IsFalse((bool)hasAnalytics.GetValue(null));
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

    private object CurrentAge()
    {
        return consentType.GetProperty(
            "CurrentAgeCategory", Flags).GetValue(null);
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

    private void SeedDecision(
        bool analytics,
        bool ads,
        int termsVersion,
        int policyVersion,
        int decisionAge)
    {
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);

        if (decisionAge != 0)
        {
            PlayerPrefs.SetInt(
                "SafeZone_ConsentAgeCategory", decisionAge);
        }

        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent",
            analytics ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsent", ads ? 1 : 0);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision",
            analytics ? "granted" : "declined");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision",
            ads ? "granted" : "declined");
        PlayerPrefs.SetInt(
            "SafeZone_PrivacyConsentVersion", policyVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion", termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsentVersion", termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsentVersion", termsVersion);
        PlayerPrefs.Save();
    }

    private void Reload()
    {
        resetStatics.Invoke(null, null);
        initialize.Invoke(null, null);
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
