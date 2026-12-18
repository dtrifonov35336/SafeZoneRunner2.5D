using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// Play Mode проверки возрастного экрана и интерфейса настроек:
///  * первый запуск показывает возрастной экран до экрана согласий;
///  * Adult открывает экран согласий с выключенными переключателями;
///  * Minor не видит экран согласий, игра доступна;
///  * настройки для Minor не позволяют включить необязательные SDK;
///  * смена возраста Adult → Minor отзывает согласия;
///  * смена возраста Minor → Adult требует новых решений;
///  * ответ о возрасте сохраняется и не запрашивается повторно.
///
/// Проверяется UI-путь EventSystem (рейкаст + клик), как при нажатии
/// пальцем. Нативная реклама и сеть не участвуют.
/// </summary>
public class AgeGateUiPlayModeTests
{
    private const BindingFlags StaticFlags =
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

    private Type policyType;
    private Type consentType;
    private Type ageType;
    private Type toggleType;
    private Type managerType;

    private MethodInfo consentReset;
    private MethodInfo consentInitialize;
    private MethodInfo consentSetAge;
    private MethodInfo consentSaveDecision;
    private MethodInfo appResetStatics;
    private MethodInfo appTrackEvent;
    private Type sourceType;

    private PropertyInfo consentHasAnalytics;
    private PropertyInfo consentHasAds;
    private PropertyInfo consentHasDecision;
    private PropertyInfo currentAge;
    private PropertyInfo journalJson;
    private PropertyInfo yandexPrivacyApplied;
    private PropertyInfo appActivationCount;
    private PropertyInfo appTrackedCount;
    private PropertyInfo toggleIsOn;
    private MethodInfo mTryBeginLoad;
    private FieldInfo fAdsInitialized;
    private FieldInfo fRewardedAdLoader;

    private int documentsVersion;
    private int termsVersion;

    private GameObject eventSystemGo;
    private GameObject managerGo;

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
        policyType = Type.GetType(
            "PrivacyPolicy3D, Assembly-CSharp");
        consentType = Type.GetType(
            "PrivacyConsent3D, Assembly-CSharp");
        toggleType = Type.GetType(
            "PrivacyToggle3D, Assembly-CSharp");
        managerType = Type.GetType(
            "RewardedAdsManager3D, Assembly-CSharp");

        Assert.IsNotNull(policyType, "PrivacyPolicy3D не найден.");
        Assert.IsNotNull(consentType, "PrivacyConsent3D не найден.");
        Assert.IsNotNull(toggleType, "PrivacyToggle3D не найден.");
        Assert.IsNotNull(managerType, "RewardedAdsManager3D не найден.");

        ageType = consentType.GetNestedType("AgeCategory");
        Assert.IsNotNull(ageType, "AgeCategory не найден.");
        sourceType = consentType.GetNestedType("ConsentSource");
        Assert.IsNotNull(sourceType, "ConsentSource не найден.");

        documentsVersion = (int)consentType
            .GetField("DocumentsVersion", StaticFlags)
            .GetValue(null);
        termsVersion = (int)consentType
            .GetField("ConsentTermsVersion", StaticFlags)
            .GetValue(null);

        consentReset = consentType.GetMethod(
            "ResetStaticState", StaticFlags);
        consentInitialize = consentType.GetMethod(
            "InitializeConsentState", StaticFlags);
        consentSetAge = consentType.GetMethod(
            "SetAgeCategory", StaticFlags);
        consentSaveDecision = consentType.GetMethod(
            "SaveDecision", StaticFlags);

        Type appMetricaType = Type.GetType(
            "AppMetricaBootstrap, Assembly-CSharp");

        Assert.IsNotNull(appMetricaType);

        appResetStatics = appMetricaType.GetMethod(
            "ResetStaticState", StaticFlags);
        appTrackEvent = appMetricaType.GetMethod(
            "TrackEvent",
            StaticFlags,
            null,
            new[] { typeof(string) },
            null);
        appActivationCount = appMetricaType.GetProperty(
            "ActivationCount", StaticFlags);
        appTrackedCount = appMetricaType.GetProperty(
            "TrackedEventCount", StaticFlags);

        consentHasAnalytics = consentType.GetProperty(
            "HasAnalyticsConsent", StaticFlags);
        consentHasAds = consentType.GetProperty(
            "HasAdsConsent", StaticFlags);
        consentHasDecision = consentType.GetProperty(
            "HasDecision", StaticFlags);
        currentAge = consentType.GetProperty(
            "CurrentAgeCategory", StaticFlags);
        journalJson = consentType.GetProperty(
            "ConsentJournalJson", StaticFlags);
        yandexPrivacyApplied = consentType.GetProperty(
            "IsYandexAdsPrivacyApplied", StaticFlags);

        toggleIsOn = toggleType.GetProperty("IsOn");

        mTryBeginLoad = managerType.GetMethod(
            "TryBeginLoad",
            BindingFlags.Instance |
            BindingFlags.NonPublic);

        fAdsInitialized = managerType.GetField(
            "adsInitialized",
            BindingFlags.Instance |
            BindingFlags.NonPublic);

        fRewardedAdLoader = managerType.GetField(
            "rewardedAdLoader",
            BindingFlags.Instance |
            BindingFlags.NonPublic);

        Assert.IsNotNull(consentReset);
        Assert.IsNotNull(consentInitialize);
        Assert.IsNotNull(consentSetAge);
        Assert.IsNotNull(consentSaveDecision);
        Assert.IsNotNull(appResetStatics);
        Assert.IsNotNull(appTrackEvent);
        Assert.IsNotNull(appActivationCount);
        Assert.IsNotNull(appTrackedCount);
        Assert.IsNotNull(consentHasAnalytics);
        Assert.IsNotNull(consentHasAds);
        Assert.IsNotNull(consentHasDecision);
        Assert.IsNotNull(currentAge);
        Assert.IsNotNull(journalJson);
        Assert.IsNotNull(yandexPrivacyApplied);
        Assert.IsNotNull(toggleIsOn);
        Assert.IsNotNull(mTryBeginLoad);
        Assert.IsNotNull(fAdsInitialized);
        Assert.IsNotNull(fRewardedAdLoader);

        SavePrefs();
        DestroyOverlays();
        DestroyManager();

        /*
         * Изолируем тест от сохранённого в Editor согласия: иначе
         * consentInitialize в SetUp активирует AppMetrica до того, как
         * тест выберет Minor, и счётчик активаций станет 1. TearDown
         * восстановит исходные PlayerPrefs.
         */
        ClearPrefs();

        if (EventSystem.current == null)
        {
            eventSystemGo = new GameObject("EventSystem_AgeTest");
            eventSystemGo.AddComponent<EventSystem>();
        }

        appResetStatics.Invoke(null, null);
        consentReset.Invoke(null, null);
        consentInitialize.Invoke(null, null);
    }

    [TearDown]
    public void TearDown()
    {
        DestroyOverlays();
        DestroyManager();

        if (eventSystemGo != null)
            UnityEngine.Object.DestroyImmediate(eventSystemGo);

        eventSystemGo = null;

        RestorePrefs();

        consentReset.Invoke(null, null);
        consentInitialize.Invoke(null, null);
    }

    // =========================================================
    // 1. ПЕРВЫЙ ЗАПУСК
    // =========================================================

    [UnityTest]
    public IEnumerator FirstRun_ShowsAgeScreenBeforeConsent()
    {
        ClearPrefs();
        SyncConsent();

        InvokeStatic("EvaluateStartupPrivacyFlow");

        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        GameObject age = GameObject.Find("PrivacyAge");

        Assert.IsNotNull(age, "Должен появиться возрастной экран.");
        Assert.IsNull(
            GameObject.Find("PrivacyConsent"),
            "Экран согласий не должен открываться до ответа о возрасте.");

        Assert.IsTrue(HasText(age, "Перед продолжением"));
        Assert.IsTrue(HasText(age, "исполнилось ли вам 18 лет"));
        Assert.IsTrue(HasText(age, "Игра доступна независимо"));
        Assert.IsNotNull(
            FindByName(age.transform, "Мне уже исполнилось 18 лет"));
        Assert.IsNotNull(
            FindByName(age.transform, "Мне нет 18 лет"));

        Assert.AreEqual(
            Age("Unknown"),
            currentAge.GetValue(null));
    }

    [UnityTest]
    public IEnumerator AdultChoice_OpensConsentScreenWithBothOff()
    {
        ClearPrefs();
        SyncConsent();

        InvokeStatic("EvaluateStartupPrivacyFlow");
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject age = GameObject.Find("PrivacyAge");
        Assert.IsNotNull(age);

        Click(FindByName(
            age.transform,
            "Мне уже исполнилось 18 лет").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        Assert.AreEqual(Age("Adult"), currentAge.GetValue(null));
        Assert.IsNull(GameObject.Find("PrivacyAge"));

        GameObject consent = GameObject.Find("PrivacyConsent");

        Assert.IsNotNull(
            consent,
            "После выбора Adult должен открыться экран согласий.");

        Assert.IsFalse(
            ToggleOn(consent, "Toggle_Разрешить аналитику"));
        Assert.IsFalse(
            ToggleOn(consent, "Toggle_Разрешить рекламу"));

        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
    }

    [UnityTest]
    public IEnumerator MinorChoice_SkipsConsentAndIsNotAskedAgain()
    {
        ClearPrefs();
        SyncConsent();

        InvokeStatic("EvaluateStartupPrivacyFlow");
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject age = GameObject.Find("PrivacyAge");
        Assert.IsNotNull(age);

        Click(FindByName(age.transform, "Мне нет 18 лет").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        Assert.AreEqual(Age("Minor"), currentAge.GetValue(null));
        Assert.IsNull(
            GameObject.Find("PrivacyConsent"),
            "Для Minor экран согласий не показывается.");
        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));

        DestroyOverlays();
        SyncConsent();

        InvokeStatic("EvaluateStartupPrivacyFlow");
        yield return null;
        Canvas.ForceUpdateCanvases();

        Assert.IsNull(
            GameObject.Find("PrivacyAge"),
            "Повторный вопрос о возрасте не показывается.");
        Assert.IsNull(GameObject.Find("PrivacyConsent"));
    }

    [UnityTest]
    public IEnumerator MinorChoice_BlocksAppMetricaAndAdLoading()
    {
        SetAgePrefs("Minor");
        SyncConsent();

        Assert.IsFalse((bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
        Assert.AreEqual(0, (int)appActivationCount.GetValue(null));

        appTrackEvent.Invoke(
            null, new object[] { "game_test_event" });

        Assert.AreEqual(
            0,
            (int)appTrackedCount.GetValue(null),
            "Для Minor игровые события не отправляются.");

        managerGo = new GameObject("RewardedAdsManager_AgeTest");
        Component manager = managerGo.AddComponent(managerType);

        object[] args = { null };
        bool canLoad = (bool)mTryBeginLoad.Invoke(manager, args);

        Assert.IsFalse(
            canLoad,
            "Для Minor рекламный менеджер не должен начинать загрузку.");

        Assert.IsFalse(
            (bool)fAdsInitialized.GetValue(manager),
            "Для Minor рекламный SDK не должен инициализироваться.");
        Assert.IsNull(
            fRewardedAdLoader.GetValue(manager),
            "Для Minor загрузчик рекламы не должен создаваться.");

        yield return null;
    }

    // =========================================================
    // 1.1. PRIVACY-ГЕЙТ YANDEX MOBILE ADS
    // =========================================================

    [UnityTest]
    public IEnumerator Unknown_DoesNotPrepareYandexAdsOrManager()
    {
        ClearPrefs();
        SyncConsent();

        Assert.IsFalse(YandexApplied);

        Component manager = CreateManager();

        Assert.IsFalse(
            (bool)fAdsInitialized.GetValue(manager),
            "Для Unknown рекламный SDK не должен инициализироваться.");
        Assert.IsNull(
            fRewardedAdLoader.GetValue(manager),
            "Для Unknown загрузчик создаваться не должен.");
        Assert.IsFalse(TryBeginLoad(manager));

        yield return null;
    }

    [UnityTest]
    public IEnumerator Minor_DoesNotPrepareYandexAds()
    {
        ClearPrefs();
        SetAgeValue("Minor");
        SyncConsent();

        Assert.IsFalse(YandexApplied);
        Assert.IsFalse((bool)consentHasAds.GetValue(null));

        Component manager = CreateManager();

        Assert.IsFalse((bool)fAdsInitialized.GetValue(manager));
        Assert.IsFalse(TryBeginLoad(manager));

        yield return null;
    }

    [UnityTest]
    public IEnumerator AdultWithoutAdsConsent_DoesNotPrepareYandexAds()
    {
        ClearPrefs();
        SetAgeValue("Adult");
        SyncConsent();

        Assert.IsFalse(YandexApplied);

        Component manager = CreateManager();

        Assert.IsFalse((bool)fAdsInitialized.GetValue(manager));
        Assert.IsFalse(TryBeginLoad(manager));
        Assert.IsFalse(YandexApplied);

        yield return null;
    }

    [UnityTest]
    public IEnumerator AdultAnalyticsOnly_DoesNotPrepareYandexAds()
    {
        ClearPrefs();
        SetAgeValue("Adult");
        SeedDecision(analytics: true, ads: false);

        Assert.IsTrue(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse(
            (bool)consentHasAds.GetValue(null));
        Assert.IsFalse(
            YandexApplied,
            "Аналитическое согласие не должно включать рекламный SDK.");

        yield return null;
    }

    [UnityTest]
    public IEnumerator AdultAdsConsent_PreparesYandexPrivacyAndAllowsGate()
    {
        ClearPrefs();
        SetAgeValue("Adult");
        SeedDecision(analytics: false, ads: true);

        Assert.IsTrue(
            (bool)consentHasAds.GetValue(null));
        Assert.IsTrue(
            YandexApplied,
            "Перед использованием рекламы privacy-настройки должны быть переданы.");

        Component manager = CreateManager();

        Assert.IsTrue(TryBeginLoad(manager));

        yield return null;
    }

    [UnityTest]
    public IEnumerator RevokeAds_BlocksGateButPrivacyRemainsApplied()
    {
        ClearPrefs();
        SetAgeValue("Adult");
        SeedDecision(analytics: true, ads: true);

        Component manager = CreateManager();
        Assert.IsTrue(TryBeginLoad(manager));

        SaveDecision(false, false);

        Assert.IsFalse((bool)consentHasAds.GetValue(null));
        Assert.IsTrue(
            YandexApplied,
            "Флаг показывает, что SDK уже использовался в сессии.");
        Assert.IsFalse(
            TryBeginLoad(manager),
            "После отзыва новые загрузки запрещены.");

        yield return null;
    }

    // =========================================================
    // 2. НАСТРОЙКИ
    // =========================================================

    [UnityTest]
    public IEnumerator MinorSettings_ShowsUnavailableToggles()
    {
        SetAgePrefs("Minor");
        SyncConsent();

        InvokeStatic("ShowConsentFromSettings");
        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        GameObject overlay = GameObject.Find("PrivacySettings");

        Assert.IsNotNull(overlay);

        Assert.IsTrue(
            HasText(overlay, "младше 18 лет"),
            "Настройки должны показывать возрастную категорию.");

        Assert.AreEqual(
            0,
            overlay.GetComponentsInChildren(toggleType, true).Length,
            "Для Minor переключатели должны быть недоступны.");

        Assert.IsNotNull(
            FindByName(overlay.transform, "ЗАКРЫТЬ"));

        Assert.IsNull(
            FindByName(
                overlay.transform,
                "СОХРАНИТЬ ИЗМЕНЕНИЯ"),
            "Кнопки сохранения согласий для Minor быть не должно.");

        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
    }

    [UnityTest]
    public IEnumerator AdultSettings_ShowsAgeAndToggles()
    {
        SetAgePrefs("Adult");
        SyncConsent();

        InvokeStatic("ShowConsentFromSettings");
        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        GameObject overlay = GameObject.Find("PrivacySettings");

        Assert.IsNotNull(overlay);

        Assert.IsTrue(
            HasText(overlay, "18 лет и старше"),
            "Настройки должны показывать возрастную категорию.");

        Assert.AreEqual(
            2,
            overlay.GetComponentsInChildren(toggleType, true).Length,
            "Для Adult оба переключателя должны быть доступны.");

        Assert.IsNotNull(
            FindByName(
                overlay.transform,
                "СОХРАНИТЬ ИЗМЕНЕНИЯ"));

        Assert.IsNotNull(
            FindByName(
                overlay.transform,
                "Link_Изменить ответ о возрасте"));
    }

    [UnityTest]
    public IEnumerator AdultSettings_AgeChangeHasCancel()
    {
        SetAgePrefs("Adult");
        SyncConsent();

        InvokeStatic("ShowConsentFromSettings");
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject overlay = GameObject.Find("PrivacySettings");
        ScrollToBottom(overlay);
        yield return null;
        Canvas.ForceUpdateCanvases();

        Click(FindByName(
            overlay.transform,
            "Link_Изменить ответ о возрасте").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject age = GameObject.Find("PrivacyAge");

        Assert.IsNotNull(age);
        Assert.IsNotNull(
            FindByName(age.transform, "ОТМЕНА"),
            "При изменении возраста из настроек должна быть отмена.");

        Click(FindByName(age.transform, "ОТМЕНА").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();

        Assert.IsNull(GameObject.Find("PrivacyAge"));
        Assert.AreEqual(Age("Adult"), currentAge.GetValue(null));
        Assert.IsNotNull(GameObject.Find("PrivacySettings"));
    }

    [UnityTest]
    public IEnumerator AdultToMinor_RevokesConsentsAndRebuildsSettings()
    {
        SetAgePrefs("Adult");
        SeedGrantedDecision();
        SyncConsent();

        Assert.IsTrue((bool)consentHasAnalytics.GetValue(null));
        Assert.IsTrue((bool)consentHasAds.GetValue(null));

        InvokeStatic("ShowConsentFromSettings");
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject overlay = GameObject.Find("PrivacySettings");
        ScrollToBottom(overlay);
        yield return null;
        Canvas.ForceUpdateCanvases();

        Click(FindByName(
            overlay.transform,
            "Link_Изменить ответ о возрасте").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject age = GameObject.Find("PrivacyAge");
        Assert.IsNotNull(age);

        Click(FindByName(age.transform, "Мне нет 18 лет").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        Assert.AreEqual(Age("Minor"), currentAge.GetValue(null));
        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null),
            "Переход в Minor должен отозвать аналитику.");
        Assert.IsFalse(
            (bool)consentHasAds.GetValue(null),
            "Переход в Minor должен отозвать рекламу.");
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AnalyticsConsent", -1));
        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt("SafeZone_AdsConsent", -1));

        StringAssert.Contains(
            "\"source\":\"age_change\"",
            (string)journalJson.GetValue(null));

        GameObject rebuilt = GameObject.Find("PrivacySettings");

        Assert.IsNotNull(
            rebuilt,
            "Настройки должны перестроиться под новую категорию.");

        Assert.AreEqual(
            0,
            rebuilt.GetComponentsInChildren(toggleType, true).Length,
            "После перехода в Minor переключатели недоступны.");
    }

    [UnityTest]
    public IEnumerator MinorToAdult_OpensConsentScreenWithBothOff()
    {
        SetAgePrefs("Minor");
        SyncConsent();

        InvokeStatic("ShowConsentFromSettings");
        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject overlay = GameObject.Find("PrivacySettings");
        ScrollToBottom(overlay);
        yield return null;
        Canvas.ForceUpdateCanvases();

        Click(FindByName(
            overlay.transform,
            "Link_Изменить ответ о возрасте").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();

        GameObject age = GameObject.Find("PrivacyAge");
        Assert.IsNotNull(age);

        Click(FindByName(
            age.transform,
            "Мне уже исполнилось 18 лет").gameObject);

        yield return null;
        Canvas.ForceUpdateCanvases();
        yield return null;

        Assert.AreEqual(Age("Adult"), currentAge.GetValue(null));
        Assert.IsFalse(
            (bool)consentHasDecision.GetValue(null),
            "После смены категории требуется новое решение.");

        GameObject consent = GameObject.Find("PrivacyConsent");

        Assert.IsNotNull(
            consent,
            "Должен открыться экран независимых согласий.");

        Assert.IsFalse(
            ToggleOn(consent, "Toggle_Разрешить аналитику"));
        Assert.IsFalse(
            ToggleOn(consent, "Toggle_Разрешить рекламу"));

        Assert.IsFalse(
            (bool)consentHasAnalytics.GetValue(null));
        Assert.IsFalse((bool)consentHasAds.GetValue(null));
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private bool YandexApplied =>
        (bool)yandexPrivacyApplied.GetValue(null);

    private void SetAgeValue(string category)
    {
        consentSetAge.Invoke(
            null,
            new object[] { Age(category) });
    }

    private void SaveDecision(bool analytics, bool ads)
    {
        consentSaveDecision.Invoke(
            null,
            new object[]
            {
                analytics,
                ads,
                Enum.Parse(sourceType, "Settings")
            });
    }

    private void SeedDecision(bool analytics, bool ads)
    {
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.SetInt("SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt(
            "SafeZone_AnalyticsConsent",
            analytics ? 1 : 0);
        PlayerPrefs.SetInt(
            "SafeZone_AdsConsent",
            ads ? 1 : 0);
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision",
            analytics ? "granted" : "declined");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision",
            ads ? "granted" : "declined");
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
        PlayerPrefs.Save();

        SyncConsent();
    }

    private Component CreateManager()
    {
        managerGo = new GameObject("RewardedAdsManager_AgeTest");

        return managerGo.AddComponent(managerType);
    }

    private bool TryBeginLoad(Component manager)
    {
        object[] args = { null };

        return (bool)mTryBeginLoad.Invoke(manager, args);
    }

    private static void InvokeStatic(string methodName)
    {
        MethodInfo method = Type
            .GetType("PrivacyPolicy3D, Assembly-CSharp")
            .GetMethod(methodName, StaticFlags);

        Assert.IsNotNull(
            method,
            "Метод PrivacyPolicy3D." + methodName + " не найден.");

        method.Invoke(null, null);
    }

    private object Age(string name)
    {
        return Enum.Parse(ageType, name);
    }

    private void SyncConsent()
    {
        consentReset.Invoke(null, null);
        consentInitialize.Invoke(null, null);
    }

    private void SetAgePrefs(string category)
    {
        PlayerPrefs.SetInt(
            "SafeZone_AgeCategory",
            (int)Age(category));

        PlayerPrefs.Save();
    }

    private void SeedGrantedDecision()
    {
        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 1);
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
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory",
            (int)Age("Adult"));
        PlayerPrefs.SetString(
            "SafeZone_AnalyticsDecision", "granted");
        PlayerPrefs.SetString(
            "SafeZone_AdsDecision", "granted");
        PlayerPrefs.Save();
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

    private static void ScrollToBottom(GameObject overlay)
    {
        ScrollRect scroll =
            overlay.GetComponentInChildren<ScrollRect>(true);

        if (scroll != null)
            scroll.verticalNormalizedPosition = 0f;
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

    private static bool HasText(GameObject root, string value)
    {
        foreach (TextMeshProUGUI text
            in root.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (text.text != null && text.text.Contains(value))
                return true;
        }

        return false;
    }

    private static void Click(GameObject target)
    {
        RectTransform rect = target.transform as RectTransform;

        Assert.IsNotNull(rect, "У цели клика нет RectTransform.");

        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);

        Vector2 probe = (new Vector2(
            corners[0].x,
            corners[0].y) + new Vector2(
            corners[2].x,
            corners[2].y)) * 0.5f;

        EventSystem system = EventSystem.current;

        Assert.IsNotNull(system, "EventSystem не найден.");

        PointerEventData eventData =
            new PointerEventData(system);

        eventData.position = probe;
        eventData.button = PointerEventData.InputButton.Left;
        eventData.clickCount = 1;

        List<RaycastResult> results =
            new List<RaycastResult>();

        system.RaycastAll(eventData, results);

        Assert.Greater(
            results.Count,
            0,
            "Под точкой клика нет UI: " + target.name);

        GameObject handler =
            ExecuteEvents.GetEventHandler<IPointerClickHandler>(
                results[0].gameObject);

        Assert.IsNotNull(
            handler,
            "Нет обработчика клика под " + target.name);

        ExecuteEvents.Execute(
            handler,
            eventData,
            ExecuteEvents.pointerClickHandler);
    }

    private static void DestroyOverlays()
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

    private void DestroyManager()
    {
        if (managerGo != null)
            UnityEngine.Object.DestroyImmediate(managerGo);

        managerGo = null;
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
