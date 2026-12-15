using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

/// <summary>
/// Play Mode проверки внешних ссылок на опубликованные документы:
///  * на первом запуске и в настройках есть три внешние кнопки;
///  * каждая кнопка открывает строго свой GitHub Pages URL;
///  * клик по ссылке не меняет согласия, возраст или draft-состояние;
///  * ошибка открытия браузера не блокирует игру;
///  * внутренний просмотр документов продолжает работать.
///
/// В тестах callback Application.OpenURL подменяется через
/// PrivacyPolicy3D.externalUrlOpener, чтобы не запускать браузер.
/// </summary>
public class PrivacyExternalLinksPlayModeTests
{
    private const BindingFlags StaticFlags =
        BindingFlags.Static |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private const string PolicyUrl =
        "https://dtrifonov35336.github.io/SafeZoneRunner2.5D/privacy_policy.html";

    private const string AnalyticsUrl =
        "https://dtrifonov35336.github.io/SafeZoneRunner2.5D/consent_analytics.html";

    private const string AdsUrl =
        "https://dtrifonov35336.github.io/SafeZoneRunner2.5D/consent_ads.html";

    private static readonly string[] FirstRunExternalButtons =
    {
        "ExternalLink_Открыть полную версию политики конфиденциальности",
        "ExternalLink_Открыть полную версию согласия на аналитику",
        "ExternalLink_Открыть полную версию согласия на рекламу"
    };

    private static readonly string[] SettingsExternalButtons =
    {
        "ExternalLink_Политика конфиденциальности",
        "ExternalLink_Согласие на обработку аналитики",
        "ExternalLink_Согласие на рекламные технологии"
    };

    private static readonly string[] PrefIntKeys =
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

    private static readonly string[] PrefStringKeys =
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

    private Type policyType;
    private Type consentType;
    private Type toggleType;

    private FieldInfo externalUrlOpenerField;
    private MethodInfo getPublishedUrl;
    private MethodInfo isPublishedUrl;
    private MethodInfo openExternalUrl;
    private MethodInfo showConsent;
    private MethodInfo showConsentFromSettings;
    private MethodInfo consentReset;
    private MethodInfo consentInitialize;
    private Type documentKindType;

    private PropertyInfo consentHasDecision;
    private PropertyInfo consentHasAnalytics;
    private PropertyInfo consentHasAds;
    private PropertyInfo toggleIsOn;

    private GameObject eventSystemGo;
    private Action<string> originalUrlOpener;

    private readonly Dictionary<string, int> savedInts =
        new Dictionary<string, int>();
    private readonly Dictionary<string, string> savedStrings =
        new Dictionary<string, string>();
    private readonly HashSet<string> absentInts = new HashSet<string>();
    private readonly HashSet<string> absentStrings =
        new HashSet<string>();

    [SetUp]
    public void SetUp()
    {
        policyType = Type.GetType("PrivacyPolicy3D, Assembly-CSharp");
        consentType = Type.GetType("PrivacyConsent3D, Assembly-CSharp");
        toggleType = Type.GetType("PrivacyToggle3D, Assembly-CSharp");

        Assert.IsNotNull(policyType);
        Assert.IsNotNull(consentType);
        Assert.IsNotNull(toggleType);

        externalUrlOpenerField = policyType.GetField(
            "externalUrlOpener", StaticFlags);
        getPublishedUrl = policyType.GetMethod(
            "GetPublishedDocumentUrl", StaticFlags);
        isPublishedUrl = policyType.GetMethod(
            "IsPublishedDocumentUrl", StaticFlags);
        openExternalUrl = policyType.GetMethod(
            "OpenExternalUrl", StaticFlags);
        showConsent = policyType.GetMethod("ShowConsent", StaticFlags);
        showConsentFromSettings = policyType.GetMethod(
            "ShowConsentFromSettings", StaticFlags);
        consentReset = consentType.GetMethod(
            "ResetStaticState", StaticFlags);
        consentInitialize = consentType.GetMethod(
            "InitializeConsentState", StaticFlags);
        documentKindType = policyType.GetNestedType(
            "DocumentKind", BindingFlags.Public | BindingFlags.NonPublic);

        consentHasDecision = consentType.GetProperty(
            "HasDecision", StaticFlags);
        consentHasAnalytics = consentType.GetProperty(
            "HasAnalyticsConsent", StaticFlags);
        consentHasAds = consentType.GetProperty(
            "HasAdsConsent", StaticFlags);
        toggleIsOn = toggleType.GetProperty("IsOn");

        Assert.IsNotNull(externalUrlOpenerField);
        Assert.IsNotNull(getPublishedUrl);
        Assert.IsNotNull(isPublishedUrl);
        Assert.IsNotNull(openExternalUrl);
        Assert.IsNotNull(showConsent);
        Assert.IsNotNull(showConsentFromSettings);
        Assert.IsNotNull(consentReset);
        Assert.IsNotNull(consentInitialize);
        Assert.IsNotNull(documentKindType);
        Assert.IsNotNull(consentHasDecision);
        Assert.IsNotNull(consentHasAnalytics);
        Assert.IsNotNull(consentHasAds);
        Assert.IsNotNull(toggleIsOn);

        originalUrlOpener =
            (Action<string>)externalUrlOpenerField.GetValue(null);

        SavePrefs();
        ClearConsentPrefs();
        DestroyOverlays();

        if (EventSystem.current == null)
        {
            eventSystemGo = new GameObject("EventSystem_PrivacyLinksTest");
            eventSystemGo.AddComponent<EventSystem>();
        }

        SyncConsent();
    }

    [TearDown]
    public void TearDown()
    {
        externalUrlOpenerField.SetValue(null, originalUrlOpener);

        DestroyOverlays();

        if (eventSystemGo != null)
        {
            UnityEngine.Object.DestroyImmediate(eventSystemGo);
            eventSystemGo = null;
        }

        RestorePrefs();
        SyncConsent();
    }

    // =========================================================
    // 1. URL
    // =========================================================

    [Test]
    public void PublishedUrls_MatchRequiredExactly()
    {
        Assert.AreEqual(
            PolicyUrl, UrlFor("Policy"));
        Assert.AreEqual(
            AnalyticsUrl, UrlFor("AnalyticsConsent"));
        Assert.AreEqual(
            AdsUrl, UrlFor("AdsConsent"));
    }

    [Test]
    public void UnknownUrl_IsRejected_WithoutCallingOpener()
    {
        var opened = new List<string>();

        externalUrlOpenerField.SetValue(
            null, (Action<string>)(url => opened.Add(url)));

        bool result = (bool)openExternalUrl.Invoke(
            null, new object[] { "https://example.com/privacy" });

        Assert.IsFalse(result);
        Assert.AreEqual(0, opened.Count);
    }

    // =========================================================
    // 2. ПЕРВЫЙ ЗАПУСК
    // =========================================================

    [UnityTest]
    public IEnumerator FirstRun_ExternalButtons_OpenUrls_WithoutConsentChange()
    {
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.Save();
        SyncConsent();

        showConsent.Invoke(null, null);
        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        GameObject consent = GameObject.Find("PrivacyConsent");
        Assert.IsNotNull(consent);

        AssertButtonsExist(consent);
        Assert.IsFalse((bool)consentHasDecision.GetValue(null));

        var opened = new List<string>();
        Action<string> previous =
            (Action<string>)externalUrlOpenerField.GetValue(null);
        externalUrlOpenerField.SetValue(
            null, (Action<string>)(url => opened.Add(url)));

        try
        {
            foreach (string buttonName in FirstRunExternalButtons)
            {
                Transform button = FindByName(
                    consent.transform, buttonName);
                Assert.IsNotNull(button, "Нет кнопки " + buttonName);
                ClickDirect(button.gameObject);
                yield return null;
            }
        }
        finally
        {
            externalUrlOpenerField.SetValue(null, previous);
        }

        CollectionAssert.AreEqual(
            new[] { PolicyUrl, AnalyticsUrl, AdsUrl }, opened);

        Assert.IsFalse(
            (bool)consentHasDecision.GetValue(null),
            "Открытие ссылки не должно сохранять согласие.");
        Assert.IsFalse((bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
        Assert.IsFalse(PlayerPrefs.HasKey("SafeZone_AnalyticsConsent"));
        Assert.IsFalse(PlayerPrefs.HasKey("SafeZone_AdsConsent"));
        Assert.IsFalse(
            PlayerPrefs.HasKey("SafeZone_ConsentTermsVersion"));
        Assert.IsNull(
            GameObject.Find("PrivacyDocument"),
            "Внешняя ссылка не должна открывать внутренний документ.");
        Assert.IsNotNull(
            GameObject.Find("PrivacyConsent"),
            "После возвращения из браузера экран согласий остаётся.");

        // Внутренний просмотр документа не сломан.
        Transform internalLink = FindByName(
            consent.transform,
            "Link_Политика конфиденциальности");
        Assert.IsNotNull(internalLink);
        ClickDirect(internalLink.gameObject);
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject document = GameObject.Find("PrivacyDocument");
        Assert.IsNotNull(document);
        StringAssert.Contains(
            "ПОЛИТИКА КОНФИДЕНЦИАЛЬНОСТИ",
            document.GetComponentInChildren<TextMeshProUGUI>(true).text);

        ClickDirect(
            FindByName(document.transform, "ЗАКРЫТЬ").gameObject);
        yield return null;
        yield return null;

        Assert.IsNull(GameObject.Find("PrivacyDocument"));
        Assert.IsNotNull(GameObject.Find("PrivacyConsent"));
    }

    // =========================================================
    // 3. НАСТРОЙКИ → КОНФИДЕНЦИАЛЬНОСТЬ
    // =========================================================

    [UnityTest]
    public IEnumerator Settings_ExternalButtons_OpenUrls_WithoutConsentChange()
    {
        SetAdultDecision(analytics: true, ads: false);

        showConsentFromSettings.Invoke(null, null);
        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        GameObject settings = GameObject.Find("PrivacySettings");
        Assert.IsNotNull(settings);

        AssertButtonsExist(settings);
        AssertButtonLabel(
            settings, SettingsExternalButtons[0],
            "Политика конфиденциальности");
        AssertButtonLabel(
            settings, SettingsExternalButtons[1],
            "Согласие на обработку аналитики");
        AssertButtonLabel(
            settings, SettingsExternalButtons[2],
            "Согласие на рекламные технологии");

        // Старые внутренние ссылки и кнопка политики сохранены.
        Assert.IsNotNull(FindByName(
            settings.transform, "ПОЛИТИКА КОНФИДЕНЦИАЛЬНОСТИ"));
        Assert.IsNotNull(FindByName(
            settings.transform,
            "Link_Прочитать согласие на обработку данных для аналитики"));
        Assert.IsNotNull(FindByName(
            settings.transform,
            "Link_Прочитать согласие на обработку данных для рекламы"));

        var opened = new List<string>();
        Action<string> previous =
            (Action<string>)externalUrlOpenerField.GetValue(null);
        externalUrlOpenerField.SetValue(
            null, (Action<string>)(url => opened.Add(url)));

        try
        {
            foreach (string buttonName in SettingsExternalButtons)
            {
                Transform button = FindByName(
                    settings.transform, buttonName);
                Assert.IsNotNull(button, "Нет кнопки " + buttonName);
                ClickDirect(button.gameObject);
                yield return null;
            }
        }
        finally
        {
            externalUrlOpenerField.SetValue(null, previous);
        }

        CollectionAssert.AreEqual(
            new[] { PolicyUrl, AnalyticsUrl, AdsUrl }, opened);

        Assert.AreEqual(
            1, PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0, PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
        Assert.IsTrue((bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
        Assert.IsTrue(ToggleOn(settings, "Toggle_Разрешить аналитику"));
        Assert.IsFalse(ToggleOn(settings, "Toggle_Разрешить рекламу"));
        Assert.IsNull(GameObject.Find("PrivacyDocument"));
        Assert.IsNotNull(GameObject.Find("PrivacySettings"));

        // Внутренний просмотр документа из настроек тоже работает.
        Transform internalLink = FindByName(
            settings.transform,
            "Link_Прочитать согласие на обработку данных для аналитики");
        ClickDirect(internalLink.gameObject);
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject document = GameObject.Find("PrivacyDocument");
        Assert.IsNotNull(document);
        StringAssert.Contains(
            "СОГЛАСИЕ НА АНАЛИТИКУ",
            document.GetComponentInChildren<TextMeshProUGUI>(true).text);
    }

    // =========================================================
    // 4. ОШИБКА ОТКРЫТИЯ БРАУЗЕРА
    // =========================================================

    [UnityTest]
    public IEnumerator ExternalLinkFailure_IsCaught_GameStaysUsable()
    {
        SetAdultDecision(analytics: false, ads: false);

        showConsentFromSettings.Invoke(null, null);
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject settings = GameObject.Find("PrivacySettings");
        Assert.IsNotNull(settings);

        bool decisionBefore =
            (bool)consentHasDecision.GetValue(null);

        Action<string> previous =
            (Action<string>)externalUrlOpenerField.GetValue(null);
        externalUrlOpenerField.SetValue(
            null,
            (Action<string>)(url =>
            {
                throw new InvalidOperationException("no browser");
            }));

        try
        {
            Transform external = FindByName(
                settings.transform,
                SettingsExternalButtons[0]);
            Assert.IsNotNull(external);
            ClickDirect(external.gameObject);
            yield return null;
        }
        finally
        {
            externalUrlOpenerField.SetValue(null, previous);
        }

        Assert.IsNotNull(
            GameObject.Find("PrivacySettings"),
            "Ошибка ссылки не должна закрывать настройки.");
        Assert.AreEqual(
            decisionBefore,
            (bool)consentHasDecision.GetValue(null));
        Assert.AreEqual(
            0, PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0, PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));
        Assert.IsFalse((bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));

        // Внутренний просмотр остаётся доступен после ошибки ссылки.
        Transform internalLink = FindByName(
            settings.transform,
            "Link_Прочитать согласие на обработку данных для рекламы");
        Assert.IsNotNull(internalLink);
        ClickDirect(internalLink.gameObject);
        yield return null;
        Canvas.ForceUpdateCanvases();

        Assert.IsNotNull(GameObject.Find("PrivacyDocument"));
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private string UrlFor(string documentKindName)
    {
        object kind = Enum.Parse(documentKindType, documentKindName);

        return (string)getPublishedUrl.Invoke(null, new[] { kind });
    }

    private void AssertButtonsExist(GameObject overlay)
    {
        Transform[] all = overlay.GetComponentsInChildren<Transform>(true);
        int found = 0;

        foreach (Transform child in all)
        {
            if (child.name.StartsWith("ExternalLink_"))
                found++;
        }

        Assert.AreEqual(
            3, found,
            "На экране должно быть ровно три внешние ссылки.");

        foreach (string name in overlay == GameObject.Find("PrivacyConsent")
                     ? FirstRunExternalButtons
                     : SettingsExternalButtons)
        {
            Assert.IsNotNull(
                FindByName(overlay.transform, name),
                "Не найдена кнопка " + name);
        }
    }

    private void AssertButtonLabel(
        GameObject overlay,
        string buttonName,
        string expectedLabel)
    {
        Transform button = FindByName(
            overlay.transform, buttonName);
        Assert.IsNotNull(button);

        TextMeshProUGUI text =
            button.GetComponentInChildren<TextMeshProUGUI>(true);
        Assert.IsNotNull(text);
        Assert.AreEqual(expectedLabel, text.text);
    }

    private bool ToggleOn(GameObject overlay, string name)
    {
        foreach (Component component
            in overlay.GetComponentsInChildren(toggleType, true))
        {
            if (component.gameObject.name == name)
                return (bool)toggleIsOn.GetValue(component);
        }

        Assert.Fail("Не найден переключатель " + name);
        return false;
    }

    private void SyncConsent()
    {
        consentReset.Invoke(null, null);
        consentInitialize.Invoke(null, null);
    }

    private void SetAdultDecision(bool analytics, bool ads)
    {
        ClearConsentPrefs();

        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.SetInt("SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent", analytics ? 1 : 0);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", ads ? 1 : 0);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision",
            analytics ? "granted" : "declined");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision", ads ? "granted" : "declined");
        PlayerPrefs.SetInt("SafeZone_PrivacyConsentVersion", 6);
        PlayerPrefs.SetInt("SafeZone_ConsentTermsVersion", 6);
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsentVersion", 6);
        PlayerPrefs.SetInt("SafeZone_AdsConsentVersion", 6);
        PlayerPrefs.Save();

        SyncConsent();
    }

    private void ClearConsentPrefs()
    {
        foreach (string key in PrefIntKeys)
            PlayerPrefs.DeleteKey(key);

        foreach (string key in PrefStringKeys)
            PlayerPrefs.DeleteKey(key);
    }

    private void DestroyOverlays()
    {
        foreach (string name in new[]
        {
            "PrivacyAge",
            "PrivacyConsent",
            "PrivacySettings",
            "PrivacyDocument"
        })
        {
            GameObject overlay = GameObject.Find(name);

            if (overlay != null)
                UnityEngine.Object.DestroyImmediate(overlay);
        }
    }

    private static Transform FindByName(
        Transform root,
        string name)
    {
        foreach (Transform child
            in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == name)
                return child;
        }

        return null;
    }

    /*
     * Клик напрямую по обработчику кнопки. Для проверки логики ссылки
     * не требуется, чтобы кнопка была в видимой области ScrollRect:
     * визуальная проверка выполняется отдельно в Editor/на устройстве.
     */
    private static void ClickDirect(GameObject target)
    {
        Assert.IsNotNull(EventSystem.current);

        PointerEventData eventData =
            new PointerEventData(EventSystem.current);

        ExecuteEvents.Execute(
            target,
            eventData,
            ExecuteEvents.pointerClickHandler);
    }

    private void SavePrefs()
    {
        savedInts.Clear();
        savedStrings.Clear();
        absentInts.Clear();
        absentStrings.Clear();

        foreach (string key in PrefIntKeys)
        {
            if (PlayerPrefs.HasKey(key))
                savedInts[key] = PlayerPrefs.GetInt(key, 0);
            else
                absentInts.Add(key);
        }

        foreach (string key in PrefStringKeys)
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
        foreach (string key in PrefIntKeys)
        {
            if (absentInts.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetInt(key, savedInts[key]);
        }

        foreach (string key in PrefStringKeys)
        {
            if (absentStrings.Contains(key))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetString(key, savedStrings[key]);
        }

        PlayerPrefs.Save();
    }
}
