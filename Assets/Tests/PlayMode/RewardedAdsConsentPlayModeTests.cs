using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Play Mode проверки состояния RewardedAdsManager3D при отзыве
/// согласия: отзыв до показа, во время показа, после OnRewarded,
/// повторное разрешение до закрытия, поздние события SDK и
/// аварийное состояние без событий.
///
/// Проверяется логика менеджера на заглушках SDK (в редакторе
/// Yandex Mobile Ads использует Dummy-клиенты). Реальная выдача
/// рекламы и поведение нативной сети здесь не проверяются.
/// </summary>
public class RewardedAdsConsentPlayModeTests
{
    private const BindingFlags InstanceFlags =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic;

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
        "SafeZone_PrivacyConsentDate",
        /*
         * Дедупликация impression переживает перезапуск. Тест не должен
         * оставлять свой хеш в общем Editor PlayerPrefs, иначе повторный
         * запуск с тем же детерминированным токеном попытки будет
         * справедливо отброшен как уже учтённый.
         */
        "SafeZone_AnalyticsAdImpressionsSent"
    };

    private Type managerType;
    private Type consentType;

    private int documentsVersion;
    private int termsVersion;

    private Component manager;
    private GameObject managerGo;

    private FieldInfo fIsShowing;
    private FieldInfo fShowUnresolved;
    private FieldInfo fAttemptNotified;
    private FieldInfo fRewardEarned;
    private FieldInfo fRewardBlocked;
    private FieldInfo fRewardCallback;
    private FieldInfo fFailureCallback;
    private FieldInfo fWatchdogSeconds;
    private FieldInfo fLoadGeneration;
    private FieldInfo fRewardedAd;
    private FieldInfo fLoadClock;
    private FieldInfo fRewardedAdLoader;
    private FieldInfo fAdsInitialized;
    private FieldInfo fEditorEmulateNativeLoad;
    private FieldInfo fEditorInitializeAdsSystemHook;
    private FieldInfo fEditorStartLoadHook;

    private MethodInfo mOnConsent;
    private MethodInfo mHandleRewarded;
    private MethodInfo mHandleDismissed;
    private MethodInfo mHandleFailedToShow;
    private MethodInfo mHandleAdLoaded;
    private MethodInfo mHandleAdFailedToLoad;
    private MethodInfo mTryBeginLoad;
    private MethodInfo mTrackAdEvent;
    private MethodInfo mShowRewardedAd;
    private MethodInfo mLoadRewardedAd;

    private Type appMetricaType;
    private MethodInfo appTrackEvent;
    private MethodInfo appResetStatics;
    private PropertyInfo appTrackedCount;
    private PropertyInfo appActivationCount;
    private FieldInfo appIsInitialized;
    private FieldInfo appEventObserverField;
    private FieldInfo appAdRevenueObserverField;
    private FieldInfo appEventSenderField;
    private FieldInfo appRevenueSenderField;
    private FieldInfo appAdRevenueSenderField;

    private List<KeyValuePair<string, string>> analyticsEvents;
    private List<string> analyticsAdRevenues;
    private PropertyInfo consentHasAnalytics;
    private PropertyInfo consentHasAds;
    private MethodInfo consentSetAdsConsent;

    private MethodInfo consentReset;
    private MethodInfo consentInitialize;

    private int successCalls;
    private int failureCalls;
    private string lastFailure;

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
        managerType = Type.GetType(
            "RewardedAdsManager3D, Assembly-CSharp");

        consentType = Type.GetType(
            "PrivacyConsent3D, Assembly-CSharp");

        Assert.IsNotNull(
            managerType,
            "RewardedAdsManager3D не найден в Assembly-CSharp.");

        Assert.IsNotNull(
            consentType,
            "PrivacyConsent3D не найден в Assembly-CSharp.");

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

        Assert.IsNotNull(consentReset);
        Assert.IsNotNull(consentInitialize);

        fIsShowing = Field("isShowing");
        fShowUnresolved = Field("showUnresolved");
        fAttemptNotified = Field("attemptNotified");
        fRewardEarned = Field("rewardEarned");
        fRewardBlocked = Field("rewardBlockedByConsent");
        fRewardCallback = Field("rewardCallback");
        fFailureCallback = Field("failureCallback");
        fWatchdogSeconds = Field("revokeWatchdogSeconds");
        fLoadGeneration = Field("loadGeneration");
        fRewardedAd = Field("rewardedAd");
        fLoadClock = Field("loadClock");
        fRewardedAdLoader = Field("rewardedAdLoader");
        fAdsInitialized = Field("adsInitialized");
        fEditorEmulateNativeLoad = Field("editorEmulateNativeLoad");
        fEditorInitializeAdsSystemHook =
            Field("editorInitializeAdsSystemHook");
        fEditorStartLoadHook = Field("editorStartLoadHook");

        Assert.IsNotNull(fIsShowing);
        Assert.IsNotNull(fShowUnresolved);
        Assert.IsNotNull(fAttemptNotified);
        Assert.IsNotNull(fRewardEarned);
        Assert.IsNotNull(fRewardBlocked);
        Assert.IsNotNull(fWatchdogSeconds);
        Assert.IsNotNull(fLoadGeneration);
        Assert.IsNotNull(fRewardedAd);
        Assert.IsNotNull(fLoadClock);
        Assert.IsNotNull(fRewardedAdLoader);
        Assert.IsNotNull(fAdsInitialized);
        Assert.IsNotNull(fEditorEmulateNativeLoad);
        Assert.IsNotNull(fEditorInitializeAdsSystemHook);
        Assert.IsNotNull(fEditorStartLoadHook);

        mOnConsent = managerType.GetMethod(
            "OnAdsConsentChanged", InstanceFlags);

        mHandleRewarded = managerType.GetMethod(
            "HandleRewarded", InstanceFlags);

        mHandleDismissed = managerType.GetMethod(
            "HandleAdDismissed", InstanceFlags);

        mHandleFailedToShow = managerType.GetMethod(
            "HandleAdFailedToShow", InstanceFlags);

        mHandleAdLoaded = managerType.GetMethod(
            "HandleAdLoaded", InstanceFlags);

        mHandleAdFailedToLoad = managerType.GetMethod(
            "HandleAdFailedToLoad", InstanceFlags);

        mTryBeginLoad = managerType.GetMethod(
            "TryBeginLoad", InstanceFlags);

        mTrackAdEvent = managerType.GetMethod(
            "TrackAdEvent",
            BindingFlags.Static |
            BindingFlags.NonPublic,
            null,
            new[] { typeof(string), typeof(string) },
            null);

        appMetricaType = Type.GetType(
            "AppMetricaBootstrap, Assembly-CSharp");

        Assert.IsNotNull(
            appMetricaType,
            "AppMetricaBootstrap не найден в Assembly-CSharp.");

        appTrackEvent = appMetricaType.GetMethod(
            "TrackEvent",
            BindingFlags.Static |
            BindingFlags.Public,
            null,
            new[] { typeof(string) },
            null);

        appResetStatics = appMetricaType.GetMethod(
            "ResetStaticState", StaticFlags);

        appTrackedCount = appMetricaType.GetProperty(
            "TrackedEventCount",
            BindingFlags.Static |
            BindingFlags.Public);

        consentHasAnalytics = consentType.GetProperty(
            "HasAnalyticsConsent", StaticFlags);

        consentHasAds = consentType.GetProperty(
            "HasAdsConsent", StaticFlags);

        consentSetAdsConsent = consentType.GetMethod(
            "SetAdsConsent", StaticFlags);

        appActivationCount = appMetricaType.GetProperty(
            "ActivationCount",
            BindingFlags.Static |
            BindingFlags.Public);

        appIsInitialized = appMetricaType.GetField(
            "isInitialized",
            BindingFlags.Static |
            BindingFlags.NonPublic);

        appEventObserverField = appMetricaType.GetField(
            "TestEventObserver",
            StaticFlags);

        appAdRevenueObserverField = appMetricaType.GetField(
            "TestAdRevenueObserver",
            StaticFlags);

        appEventSenderField = appMetricaType.GetField(
            "TestReportEventSender",
            StaticFlags);

        appRevenueSenderField = appMetricaType.GetField(
            "TestReportRevenueSender",
            StaticFlags);

        appAdRevenueSenderField = appMetricaType.GetField(
            "TestReportAdRevenueSender",
            StaticFlags);

        mShowRewardedAd = managerType.GetMethod(
            "ShowRewardedAd",
            InstanceFlags,
            null,
            new[]
            {
                typeof(Action),
                typeof(Action<string>),
                typeof(string)
            },
            null);

        mLoadRewardedAd = managerType.GetMethod(
            "LoadRewardedAd",
            InstanceFlags,
            null,
            new[] { typeof(string), typeof(string) },
            null);

        Assert.IsNotNull(mOnConsent);
        Assert.IsNotNull(mHandleRewarded);
        Assert.IsNotNull(mHandleDismissed);
        Assert.IsNotNull(mHandleFailedToShow);
        Assert.IsNotNull(mHandleAdLoaded);
        Assert.IsNotNull(mHandleAdFailedToLoad);
        Assert.IsNotNull(mTryBeginLoad);
        Assert.IsNotNull(mTrackAdEvent);
        Assert.IsNotNull(appTrackEvent);
        Assert.IsNotNull(appResetStatics);
        Assert.IsNotNull(appTrackedCount);
        Assert.IsNotNull(consentHasAnalytics);
        Assert.IsNotNull(consentHasAds);
        Assert.IsNotNull(consentSetAdsConsent);
        Assert.IsNotNull(appActivationCount);
        Assert.IsNotNull(appIsInitialized);
        Assert.IsNotNull(appEventObserverField);
        Assert.IsNotNull(appAdRevenueObserverField);
        Assert.IsNotNull(appEventSenderField);
        Assert.IsNotNull(appRevenueSenderField);
        Assert.IsNotNull(appAdRevenueSenderField);
        Assert.IsNotNull(mShowRewardedAd);
        Assert.IsNotNull(mLoadRewardedAd);

        SavePrefs();

        PlayerPrefs.SetInt("SafeZone_AnalyticsConsent", 1);
        PlayerPrefs.SetInt("SafeZone_AdsConsent", 1);
        PlayerPrefs.SetInt(
            "SafeZone_PrivacyConsentVersion",
            documentsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentTermsVersion",
            termsVersion);
        PlayerPrefs.SetInt(
            "SafeZone_ConsentAgeCategory", 2);
        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);
        PlayerPrefs.Save();

        ReloadConsent();

        /*
         * В Editor реальный SDK не вызывается. Явные успешные тестовые
         * sender-ы нужны для проверок положительных сценариев: отсутствие
         * sender теперь не считается успешной отправкой.
         */
        appEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) => { }));
        appRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));
        appAdRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));

        successCalls = 0;
        failureCalls = 0;
        lastFailure = null;

        managerGo = new GameObject("RewardedAdsManager_Test");
        manager = managerGo.AddComponent(managerType);

        fWatchdogSeconds.SetValue(manager, 0.15f);
    }

    [TearDown]
    public void TearDown()
    {
        if (managerGo != null)
            UnityEngine.Object.DestroyImmediate(managerGo);

        manager = null;
        managerGo = null;

        EndAnalyticsCapture();

        if (appEventSenderField != null)
            appEventSenderField.SetValue(null, null);
        if (appRevenueSenderField != null)
            appRevenueSenderField.SetValue(null, null);
        if (appAdRevenueSenderField != null)
            appAdRevenueSenderField.SetValue(null, null);

        RestorePrefs();
        ReloadConsent();
    }

    // =========================================================
    // 1. ОТЗЫВ ДО НАЧАЛА ПОКАЗА
    // =========================================================

    [Test]
    public void RevokeBeforeShow_BlocksRequests_NoCallbacks()
    {
        SetField("isShowing", false);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        Assert.IsFalse(Bool("isShowing"));
        Assert.IsFalse(Bool("showUnresolved"));
        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(0, failureCalls);

        int blockedCalls = 0;
        bool result = Show(
            () => { },
            _ => blockedCalls++,
            "test");

        Assert.IsFalse(result, "Без согласия показ запрещён.");
        Assert.AreEqual(1, blockedCalls);
    }

    // =========================================================
    // 2. ОТЗЫВ ВО ВРЕМЯ ПОКАЗА ДО НАГРАДЫ
    // =========================================================

    [UnityTest]
    public IEnumerator RevokeDuringShow_BeforeReward_LateDismissFailsOnce()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        Assert.IsTrue(
            Bool("rewardBlockedByConsent"),
            "Награда должна блокироваться сразу.");
        Assert.IsTrue(
            Bool("isShowing"),
            "Показ не должен считаться завершённым до события SDK.");

        InvokeRewarded();

        Assert.IsFalse(Bool("rewardEarned"));

        InvokeDismissed();
        yield return null;

        Assert.IsFalse(Bool("isShowing"));
        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(1, failureCalls);
        StringAssert.Contains("Согласие", lastFailure);

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(
            1,
            failureCalls,
            "Повторное позднее событие не должно вызывать callback.");
    }

    // =========================================================
    // 3. ОТЗЫВ ПОСЛЕ ONREWARDED, ДО ЗАКРЫТИЯ
    // =========================================================

    [UnityTest]
    public IEnumerator RevokeAfterReward_BeforeClose_NoRewardGranted()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", true);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        Assert.IsFalse(
            Bool("rewardEarned"),
            "После отзыва награда аннулируется.");

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(1, failureCalls);
        Assert.IsFalse(Bool("isShowing"));
    }

    // =========================================================
    // 4. ПОВТОРНОЕ РАЗРЕШЕНИЕ ДО ЗАКРЫТИЯ СТАРОГО ОБЪЯВЛЕНИЯ
    // =========================================================

    [UnityTest]
    public IEnumerator ReAllowBeforeClose_PostponesNewShow_OldAttemptFails()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", true);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        SetAdsConsent(true);
        CallConsent(true);

        Assert.IsTrue(
            Bool("isShowing"),
            "Показ не завершён, новое окно пересекать нельзя.");

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(1, failureCalls);
        Assert.IsFalse(Bool("isShowing"));
    }

    // =========================================================
    // 5. ПОЗДНИЙ ONADDISMISSED ПОСЛЕ ТАЙМАУТА
    // =========================================================

    [UnityTest]
    public IEnumerator Watchdog_LateDismiss_CleansUpWithoutDoubleCallback()
    {
        yield return EnterEmergencyState();

        Assert.IsTrue(Bool("isShowing"));
        Assert.IsTrue(Bool("showUnresolved"));
        Assert.AreEqual(1, failureCalls);
        Assert.AreEqual(0, successCalls);

        int blockedCalls = 0;
        bool result = Show(
            () => { },
            _ => blockedCalls++,
            "test");

        Assert.IsFalse(
            result,
            "В аварийном состоянии новые показы запрещены.");
        Assert.AreEqual(1, blockedCalls);

        InvokeDismissed();
        yield return null;

        Assert.IsFalse(Bool("isShowing"));
        Assert.IsFalse(Bool("showUnresolved"));
        Assert.AreEqual(
            1,
            failureCalls,
            "Позднее событие не должно повторять callback.");
        Assert.AreEqual(0, successCalls);
    }

    // =========================================================
    // 6. ПОЗДНИЙ ONADFAILEDTOSHOW ПОСЛЕ ТАЙМАУТА
    // =========================================================

    [UnityTest]
    public IEnumerator Watchdog_LateFailedToShow_CleansUpOnce()
    {
        yield return EnterEmergencyState();

        InvokeFailedToShow("late failure");
        yield return null;

        Assert.IsFalse(Bool("isShowing"));
        Assert.IsFalse(Bool("showUnresolved"));
        Assert.AreEqual(1, failureCalls);
        Assert.AreEqual(0, successCalls);
    }

    // =========================================================
    // 7. СОБЫТИЙ SDK НЕТ ВООБЩЕ
    // =========================================================

    [UnityTest]
    public IEnumerator NoEventsAfterRevoke_StaysInSafeEmergencyState()
    {
        yield return EnterEmergencyState();

        yield return new WaitForSecondsRealtime(0.25f);

        Assert.IsTrue(
            Bool("isShowing"),
            "Без подтверждения показ не считается завершённым.");
        Assert.IsTrue(
            Bool("showUnresolved"),
            "Менеджер должен оставаться в явном аварийном состоянии.");
        Assert.AreEqual(1, failureCalls);
        Assert.AreEqual(0, successCalls);

        int blockedCalls = 0;
        bool result = Show(
            () => { },
            _ => blockedCalls++,
            "test");

        Assert.IsFalse(result);
        Assert.AreEqual(1, blockedCalls);
    }

    // =========================================================
    // 8. ПОЗДНИЙ CALLBACK ЗАГРУЗКИ ПОСЛЕ ОТЗЫВА И ПОВТОРНОГО РАЗРЕШЕНИЯ
    // =========================================================

    [Test]
    public void StaleAdLoaded_DestroysAdAndKeepsCurrentState()
    {
        object staleAd = CreateFakeAd();
        object currentAd = CreateFakeAd();

        SetAdShownHandler(staleAd);

        Assert.IsNotNull(
            GetAdShownField(staleAd).GetValue(staleAd),
            "Тестовое событие объявления должно быть установлено.");

        SetField("isLoading", true);
        fLoadGeneration.SetValue(manager, 10);
        fRewardedAd.SetValue(manager, currentAd);

        mHandleAdLoaded.Invoke(
            manager,
            new[] { staleAd, (object)9 });

        Assert.IsNull(
            GetAdShownField(staleAd).GetValue(staleAd),
            "Старое объявление должно быть уничтожено (Destroy обнуляет события).");

        Assert.AreSame(
            currentAd,
            fRewardedAd.GetValue(manager),
            "Старый callback не должен перезаписывать rewardedAd.");

        Assert.IsTrue(
            Bool("isLoading"),
            "Старый callback не должен сбрасывать isLoading.");

        Assert.AreEqual(
            10,
            (int)fLoadGeneration.GetValue(manager));
    }

    [Test]
    public void StaleAdFailedToLoad_DoesNotResetCurrentLoad()
    {
        SetField("isLoading", true);
        fLoadGeneration.SetValue(manager, 7);

        Type argsType =
            mHandleAdFailedToLoad.GetParameters()[0].ParameterType;

        object args = Activator.CreateInstance(argsType);

        argsType
            .GetProperty("Message")
            .SetValue(args, "late failure");

        mHandleAdFailedToLoad.Invoke(
            manager,
            new[] { args, (object)6 });

        Assert.IsTrue(
            Bool("isLoading"),
            "Старая ошибка не должна сбрасывать isLoading новой загрузки.");

        Assert.AreEqual(
            7,
            (int)fLoadGeneration.GetValue(manager));
        Assert.AreEqual(
            0,
            IntManagerProperty("ConsecutiveLoadFailures"),
            "Старая ошибка не должна запускать backoff текущей попытки.");
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
    }

    [Test]
    public void ReAllow_RunsOnlyOneActiveLoad()
    {
        SetField("isLoading", false);
        SetField("isShowing", false);
        SetField("showUnresolved", false);
        fRewardedAd.SetValue(manager, null);

        bool first = TryBeginLoad(out int firstGeneration);

        Assert.IsTrue(first);
        Assert.IsTrue(Bool("isLoading"));

        bool second = TryBeginLoad(out int secondGeneration);

        Assert.IsFalse(
            second,
            "Параллельная актуальная загрузка запрещена.");
        Assert.AreEqual(firstGeneration, secondGeneration);
        Assert.IsTrue(Bool("isLoading"));

        SetAdsConsent(false);
        CallConsent(false);

        Assert.IsFalse(
            Bool("isLoading"),
            "Отзыв согласия отменяет текущую загрузку.");

        SetAdsConsent(true);
        CallConsent(true);

        bool third = TryBeginLoad(out int thirdGeneration);

        Assert.IsTrue(
            third,
            "После повторного разрешения загрузка должна начинаться.");
        Assert.Greater(thirdGeneration, firstGeneration);
        Assert.IsTrue(Bool("isLoading"));

        bool fourth = TryBeginLoad(out int fourthGeneration);

        Assert.IsFalse(
            fourth,
            "Повторное разрешение не должно запускать вторую загрузку.");
        Assert.AreEqual(thirdGeneration, fourthGeneration);
    }

    // =========================================================
    // 9. РЕКЛАМНЫЕ И ИГРОВЫЕ СОБЫТИЯ APPMETRICA
    // =========================================================

    [Test]
    public void AdEvents_Blocked_WhenAdsConsentFalse_AnalyticsTrue()
    {
        SetAdsConsent(false);

        Assert.IsTrue(
            (bool)consentHasAnalytics.GetValue(null),
            "Для теста аналитика должна быть разрешена.");

        int before = (int)appTrackedCount.GetValue(null);

        string[] adEvents =
        {
            "rewarded_ad_shown",
            "rewarded_ad_clicked",
            "rewarded_ad_impression",
            "rewarded_ad_completed",
            "rewarded_ad_failed",
            "rewarded_ad_loaded",
            "rewarded_ad_show_requested"
        };

        foreach (string eventName in adEvents)
        {
            bool forwarded = (bool)mTrackAdEvent.Invoke(
                null,
                new object[] { eventName, "{}" });

            Assert.IsFalse(
                forwarded,
                eventName + " не должен уходить без согласия на рекламу.");
        }

        Assert.AreEqual(
            before,
            (int)appTrackedCount.GetValue(null),
            "Счётчик AppMetrica не должен меняться.");

        SetAdsConsent(true);

        int afterReAllow = (int)appTrackedCount.GetValue(null);

        bool forwardedAfterReAllow = (bool)mTrackAdEvent.Invoke(
            null,
            new object[] { "rewarded_ad_shown", "{}" });

        Assert.IsTrue(forwardedAfterReAllow);
        Assert.AreEqual(
            afterReAllow + 1,
            (int)appTrackedCount.GetValue(null),
            "После повторного разрешения событие снова проходит гейт.");
    }

    [Test]
    public void GameEvents_NotBlocked_WhenAnalyticsTrue_AdsFalse()
    {
        SetConsentPrefs(true, false);

        Assert.IsTrue(
            (bool)consentHasAnalytics.GetValue(null));

        int before = (int)appTrackedCount.GetValue(null);

        appTrackEvent.Invoke(
            null,
            new object[] { "game_test_event" });

        Assert.AreEqual(
            before + 1,
            (int)appTrackedCount.GetValue(null),
            "Игровое событие не должно блокироваться отказом от рекламы.");

        SetConsentPrefs(false, false);

        int afterAnalyticsRevoke =
            (int)appTrackedCount.GetValue(null);

        appTrackEvent.Invoke(
            null,
            new object[] { "game_test_event" });

        Assert.AreEqual(
            afterAnalyticsRevoke,
            (int)appTrackedCount.GetValue(null),
            "Без согласия на аналитику игровое событие не проходит гейт.");
    }

    // =========================================================
    // 10. АКТИВАЦИЯ APPMETRICA И НЕЗАВИСИМОСТЬ СОГЛАСИЙ
    // =========================================================

    [Test]
    public void ConsentChanges_DoNotReactivateAppMetrica()
    {
        SetConsentPrefs(true, true);

        int activationBefore =
            (int)appActivationCount.GetValue(null);

        Assert.AreEqual(1, activationBefore);

        consentSetAdsConsent.Invoke(
            null, new object[] { false });

        consentSetAdsConsent.Invoke(
            null, new object[] { true });

        Assert.AreEqual(
            activationBefore,
            (int)appActivationCount.GetValue(null),
            "Смена согласия не должна повторно активировать SDK.");

        Assert.IsTrue((bool)appIsInitialized.GetValue(null));
    }

    [Test]
    public void NoConsent_DoesNotActivateAppMetricaOrSendEvents()
    {
        // Имитируем чистый запуск приложения без согласий.
        appResetStatics.Invoke(null, null);
        SetConsentPrefs(false, false);

        Assert.AreEqual(
            0,
            (int)appActivationCount.GetValue(null));

        Assert.IsFalse((bool)appIsInitialized.GetValue(null));

        int before = (int)appTrackedCount.GetValue(null);

        appTrackEvent.Invoke(
            null,
            new object[] { "game_test_event" });

        Assert.AreEqual(
            before,
            (int)appTrackedCount.GetValue(null));
    }

    [Test]
    public void AdsAllowedWhenAnalyticsDenied_AdEventsStillBlocked()
    {
        SetConsentPrefs(false, true);

        Assert.IsTrue((bool)consentHasAds.GetValue(null));
        Assert.IsFalse((bool)consentHasAnalytics.GetValue(null));

        SetField("isLoading", false);
        SetField("isShowing", false);
        SetField("showUnresolved", false);
        fRewardedAd.SetValue(manager, null);

        Assert.IsTrue(
            TryBeginLoad(out _),
            "Реклама должна проходить гейт по AdsConsent.");

        int before = (int)appTrackedCount.GetValue(null);

        bool forwarded = (bool)mTrackAdEvent.Invoke(
            null,
            new object[] { "rewarded_ad_shown", "{}" });

        Assert.IsTrue(
            forwarded,
            "Рекламный гейт должен пропустить событие.");

        Assert.AreEqual(
            before,
            (int)appTrackedCount.GetValue(null),
            "Без согласия на аналитику событие не должно доходить до AppMetrica.");
    }

    [Test]
    public void ReConsent_OnlyAllowedDirectionSendsEvents()
    {
        SetConsentPrefs(false, false);

        int none = (int)appTrackedCount.GetValue(null);

        appTrackEvent.Invoke(
            null,
            new object[] { "game_test_event" });

        Assert.AreEqual(
            none,
            (int)appTrackedCount.GetValue(null));

        SetConsentPrefs(true, false);

        int analyticsOnly = (int)appTrackedCount.GetValue(null);

        appTrackEvent.Invoke(
            null,
            new object[] { "game_test_event" });

        Assert.AreEqual(
            analyticsOnly + 1,
            (int)appTrackedCount.GetValue(null));

        bool adForwardedBeforeAds = (bool)mTrackAdEvent.Invoke(
            null,
            new object[] { "rewarded_ad_shown", "{}" });

        Assert.IsFalse(adForwardedBeforeAds);
        Assert.AreEqual(
            analyticsOnly + 1,
            (int)appTrackedCount.GetValue(null));

        SetConsentPrefs(true, true);

        int both = (int)appTrackedCount.GetValue(null);

        bool adForwarded = (bool)mTrackAdEvent.Invoke(
            null,
            new object[] { "rewarded_ad_shown", "{}" });

        Assert.IsTrue(adForwarded);
        Assert.AreEqual(
            both + 1,
            (int)appTrackedCount.GetValue(null));
    }

    [Test]
    public void Load_BlockedWhenAdsConsentFalse()
    {
        SetConsentPrefs(true, false);

        SetField("isLoading", false);
        SetField("isShowing", false);
        SetField("showUnresolved", false);
        fRewardedAd.SetValue(manager, null);

        Assert.IsFalse(TryBeginLoad(out _));
        Assert.IsFalse(Bool("isLoading"));
    }

    // =========================================================
    // 11. НАГРАДА НЕ ВЫДАЁТСЯ ПОВТОРНО
    // =========================================================

    [UnityTest]
    public IEnumerator Reward_GrantedAtMostOncePerShow()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeRewarded();
        InvokeRewarded();

        Assert.IsTrue(Bool("rewardEarned"));

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(
            1,
            successCalls,
            "Награда за один показ выдаётся не более одного раза.");
        Assert.AreEqual(0, failureCalls);
    }

    [UnityTest]
    public IEnumerator Reward_AfterRevokeAndReAllow_StillBlockedForOldShow()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        SetAdsConsent(true);
        CallConsent(true);

        InvokeRewarded();

        Assert.IsFalse(
            Bool("rewardEarned"),
            "Поздняя награда после отзыва не должна начисляться.");

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(1, failureCalls);
    }

    // =========================================================
    // 12. ЗАКРЫТИЕ БЕЗ НАГРАДЫ, ОШИБКИ И ПОВТОРНЫЙ ЗАПУСК
    // =========================================================

    [UnityTest]
    public IEnumerator DismissWithoutReward_NoSuccess_OneFailure()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(
            0,
            successCalls,
            "Закрытие без OnRewarded не должно выдавать награду.");
        Assert.AreEqual(1, failureCalls);
        StringAssert.Contains(
            "закрыта до получения награды", lastFailure);
        Assert.IsFalse(Bool("isShowing"));
        Assert.IsFalse(Bool("rewardEarned"));

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(
            1,
            failureCalls,
            "Повторное событие закрытия не должно вызывать callback.");
    }

    [UnityTest]
    public IEnumerator FailedToShow_NoReward_OneFailure()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeFailedToShow("no fill");
        yield return null;

        Assert.AreEqual(
            0,
            successCalls,
            "Ошибка показа не должна выдавать награду.");
        Assert.AreEqual(1, failureCalls);
        StringAssert.Contains("Не удалось показать", lastFailure);
        Assert.IsFalse(Bool("isShowing"));
        Assert.IsFalse(Bool("rewardEarned"));
    }

    [UnityTest]
    public IEnumerator FailedToShow_AfterReward_StillNoReward()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeRewarded();
        Assert.IsTrue(Bool("rewardEarned"));

        InvokeFailedToShow("show error");
        yield return null;

        Assert.AreEqual(
            0,
            successCalls,
            "Ошибка показа должна отменять даже ранее пришедший OnRewarded.");
        Assert.AreEqual(1, failureCalls);
        Assert.IsFalse(Bool("rewardEarned"));
        Assert.IsFalse(Bool("isShowing"));
    }

    [UnityTest]
    public IEnumerator ShowWhileShowing_Rejected_FirstAttemptStillSucceeds()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", false);
        AssignCallbacks();

        int blockedCandidates = 0;
        bool secondResult = Show(
            () => successCalls += 100,
            _ => blockedCandidates++,
            "shop_coins");

        Assert.IsFalse(
            secondResult,
            "Второй одновременный показ запускаться не должен.");
        Assert.AreEqual(1, blockedCandidates);
        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(0, failureCalls);

        InvokeRewarded();
        InvokeDismissed();
        yield return null;

        Assert.AreEqual(1, successCalls);
        Assert.AreEqual(0, failureCalls);
        Assert.IsFalse(Bool("isShowing"));
    }

    [Test]
    public void CurrentLoadFailure_ResetsLoading_AllowsRetry_NoReward()
    {
        double now = 100d;
        SetLoadClock(() => now);
        SetField("isShowing", false);
        SetField("isLoading", true);
        fLoadGeneration.SetValue(manager, 5);
        fRewardedAd.SetValue(manager, null);

        InvokeFailedToLoad("no fill", generation: 5);

        Assert.IsFalse(
            Bool("isLoading"),
            "Ошибка загрузки должна снимать состояние загрузки.");
        Assert.AreEqual(5, (int)fLoadGeneration.GetValue(manager));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(0, failureCalls);
        Assert.IsFalse(Bool("rewardEarned"));

        Assert.IsFalse(
            TryBeginLoad(out _),
            "Во время кулдауна новая загрузка запрещена.");

        now += 30d;

        Assert.IsTrue(
            TryBeginLoad(out int retryGeneration),
            "После окончания кулдауна повторная попытка должна быть возможна.");
        Assert.Greater(retryGeneration, 5);
    }

    // =========================================================
    // 12. НОВАЯ РЕКЛАМНАЯ АНАЛИТИКА (Play Mode, через callback-и)
    // =========================================================

    [UnityTest]
    public IEnumerator Analytics_DismissWithoutReward_EmitsDismissedOnly()
    {
        StartAnalyticsCapture();
        SetField("isShowing", true);
        SetField("currentPlacement", "shop_coins");
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeDismissed();
        yield return null;

        Assert.AreEqual(0, successCalls);
        Assert.AreEqual(1, failureCalls);

        List<string> dismissed = Analytics("rewarded_ad_dismissed");
        Assert.AreEqual(1, dismissed.Count);
        StringAssert.Contains("\"rewarded\":false", dismissed[0]);
        StringAssert.Contains(
            "\"placement\":\"shop_coins\"",
            dismissed[0]);
        StringAssert.Contains("\"ad_network\":\"yandex\"", dismissed[0]);
        StringAssert.Contains("\"ad_format\":\"rewarded\"", dismissed[0]);

        Assert.AreEqual(0, Analytics("rewarded_ad_completed").Count);
        Assert.AreEqual(
            0,
            Analytics("rewarded_ad_failed").Count,
            "Обычное закрытие без награды — не ошибка показа.");

        EndAnalyticsCapture();
    }

    [UnityTest]
    public IEnumerator Analytics_RewardAndDismiss_EmitsCompletedAndRewardedDismissedOnce()
    {
        StartAnalyticsCapture();
        SetField("isShowing", true);
        SetField("currentPlacement", "revive");
        SetField("rewardEarned", false);
        AssignCallbacks();

        InvokeRewarded();
        InvokeRewarded();
        InvokeDismissed();
        yield return null;

        Assert.AreEqual(1, successCalls);
        Assert.AreEqual(0, failureCalls);

        List<string> completed = Analytics("rewarded_ad_completed");
        Assert.AreEqual(1, completed.Count);
        StringAssert.Contains("\"reward_type\":\"coins\"", completed[0]);
        StringAssert.Contains("\"reward_amount\":1", completed[0]);
        StringAssert.Contains("\"placement\":\"revive\"", completed[0]);

        List<string> dismissed = Analytics("rewarded_ad_dismissed");
        Assert.AreEqual(1, dismissed.Count);
        StringAssert.Contains("\"rewarded\":true", dismissed[0]);
        StringAssert.Contains("\"reward_type\":\"coins\"", dismissed[0]);
        StringAssert.Contains("\"reward_amount\":1", dismissed[0]);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        EndAnalyticsCapture();
    }

    [UnityTest]
    public IEnumerator Analytics_Impression_EmitsAdRevenueOncePerAttempt()
    {
        StartAnalyticsCapture();
        SetField("isShowing", true);
        SetField("currentPlacement", "revive");

        string raw =
            "{\"ad_unit_id\":\"R-M-20283523-1\"," +
            "\"adType\":\"rewarded\",\"currency\":\"RUB\"," +
            "\"revenue\":\"0.123456\",\"revenueUSD\":\"0.0013\"," +
            "\"precision\":\"estimated\"," +
            "\"network\":{\"name\":\"yandex\",\"ad_unit_id\":\"net-1\"}}";

        InvokeImpression(raw);
        InvokeImpression(raw);
        yield return null;

        Assert.AreEqual(1, Analytics("rewarded_ad_impression").Count);
        Assert.AreEqual(1, analyticsAdRevenues.Count);
        StringAssert.Contains(
            "\"revenue\":\"0.123456\"",
            analyticsAdRevenues[0]);
        StringAssert.Contains(
            "\"currency\":\"RUB\"",
            analyticsAdRevenues[0]);
        StringAssert.Contains(
            "\"ad_network\":\"yandex\"",
            analyticsAdRevenues[0]);
        StringAssert.Contains(
            "\"placement\":\"revive\"",
            analyticsAdRevenues[0]);
        StringAssert.Contains(
            "\"precision\":\"estimated\"",
            analyticsAdRevenues[0]);

        EndAnalyticsCapture();
    }

    [UnityTest]
    public IEnumerator Analytics_Impression_BlockedAfterAdsConsentRevoke()
    {
        StartAnalyticsCapture();
        SetField("isShowing", true);
        SetField("currentPlacement", "revive");

        SetAdsConsent(false);
        CallConsent(false);

        int before = (int)appTrackedCount.GetValue(null);

        string raw =
            "{\"currency\":\"RUB\",\"revenue\":\"1.0\"," +
            "\"precision\":\"publisher_defined\"}";

        InvokeImpression(raw);
        yield return null;

        Assert.AreEqual(0, Analytics("rewarded_ad_impression").Count);
        Assert.AreEqual(0, analyticsAdRevenues.Count);
        Assert.AreEqual(
            before,
            (int)appTrackedCount.GetValue(null),
            "Без согласия на рекламу счётчик событий не меняется.");

        EndAnalyticsCapture();
    }

    [Test]
    public void Analytics_LoadFailure_IsSanitizedAndHasErrorType()
    {
        StartAnalyticsCapture();
        SetField("isShowing", false);
        SetField("isLoading", true);
        fLoadGeneration.SetValue(manager, 5);
        SetField("currentLoadPlacement", "preload");
        SetField("currentLoadTrigger", "startup");
        SetField("loadAttemptNumber", 0);

        InvokeFailedToLoad(
            "secret-contact user@example.com raw SDK message",
            5);

        Assert.AreEqual(
            0,
            Analytics("rewarded_ad_failed").Count,
            "Ошибка загрузки не должна маскироваться под ошибку показа.");

        List<string> failed = Analytics("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        StringAssert.Contains("\"placement\":\"preload\"", failed[0]);
        StringAssert.Contains("\"load_trigger\":\"startup\"", failed[0]);
        StringAssert.Contains("\"is_loaded\":false", failed[0]);
        StringAssert.Contains("\"cooldown_seconds\":30", failed[0]);
        StringAssert.Contains(
            "\"error_type\":\"load_failed\"",
            failed[0]);
        StringAssert.Contains("\"ad_network\":\"yandex\"", failed[0]);
        StringAssert.Contains("\"ad_format\":\"rewarded\"", failed[0]);
        StringAssert.DoesNotContain("secret-contact", failed[0]);
        StringAssert.DoesNotContain("user@example.com", failed[0]);
        StringAssert.DoesNotContain("error_code", failed[0]);
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));

        EndAnalyticsCapture();
    }

    // =========================================================
    // 13. BACKOFF ЗАГРУЗКИ, КУЛДАУН И LOAD_TRIGGER
    // =========================================================

    [UnityTest]
    public IEnumerator Analytics_Impression_DoesNotExposeRawAttemptIdentifiers()
    {
        StartAnalyticsCapture();
        string rawAttemptToken = Guid.NewGuid().ToString("N");
        SetField("isShowing", true);
        SetField("showAttemptId", 42);
        SetField("showAttemptToken", rawAttemptToken);
        SetField("currentPlacement", "revive");

        string raw =
            "{\"ad_unit_id\":\"R-M-20283523-1\"," +
            "\"adType\":\"rewarded\",\"currency\":\"RUB\"," +
            "\"revenue\":\"0.123456\",\"precision\":\"estimated\"}";

        InvokeImpression(raw);
        yield return null;

        Assert.AreEqual(1, Analytics("rewarded_ad_impression").Count);
        Assert.AreEqual(1, analyticsAdRevenues.Count);

        foreach (KeyValuePair<string, string> item in analyticsEvents)
        {
            StringAssert.DoesNotContain(
                rawAttemptToken,
                item.Value,
                "Сырой токен попытки не должен попадать в аналитику.");
            StringAssert.DoesNotContain(
                "42:" + rawAttemptToken,
                item.Value);
            StringAssert.DoesNotContain("show_attempt_id", item.Value);
        }

        StringAssert.DoesNotContain(
            rawAttemptToken,
            analyticsAdRevenues[0]);
        StringAssert.DoesNotContain(
            "42:" + rawAttemptToken,
            analyticsAdRevenues[0]);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            Analytics("rewarded_ad_impression")[0]);

        EndAnalyticsCapture();
    }

    [Test]
    public void Backoff_LoadRetry_BlockedDuringCooldown_AllowedAfter()
    {
        double now = 100d;
        SetLoadClock(() => now);
        StartAnalyticsCapture();

        Load("startup", "preload");

        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        string firstRequest = Analytics("rewarded_ad_requested")[0];
        StringAssert.Contains("\"placement\":\"preload\"", firstRequest);
        StringAssert.Contains("\"load_trigger\":\"startup\"", firstRequest);
        StringAssert.Contains("\"attempt_number\":1", firstRequest);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            firstRequest);

        Load("startup", "preload");
        Assert.AreEqual(
            1,
            Analytics("rewarded_ad_requested").Count,
            "Повторный вызов во время загрузки не создаёт второй запрос.");
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));

        int firstGeneration = (int)fLoadGeneration.GetValue(manager);
        InvokeFailedToLoad("no fill", firstGeneration);

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);
        string firstFailure = Analytics("rewarded_ad_load_failed")[0];
        StringAssert.Contains("\"cooldown_seconds\":30", firstFailure);
        StringAssert.Contains("\"load_trigger\":\"startup\"", firstFailure);
        StringAssert.Contains("\"placement\":\"preload\"", firstFailure);
        StringAssert.Contains("\"attempt_number\":1", firstFailure);

        Load("revive_retry", "revive");
        Assert.IsFalse(
            Bool("isLoading"),
            "Во время кулдауна загрузка не начинается.");
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        now += 29.9d;
        Load("revive_retry", "revive");
        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        now += 0.1d;
        Load("revive_retry", "revive");
        Assert.IsTrue(
            Bool("isLoading"),
            "После окончания паузы повторная загрузка разрешена.");
        Assert.AreEqual(2, Analytics("rewarded_ad_requested").Count);
        string secondRequest = Analytics("rewarded_ad_requested")[1];
        StringAssert.Contains("\"placement\":\"revive\"", secondRequest);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            secondRequest);
        StringAssert.Contains("\"attempt_number\":2", secondRequest);

        int secondGeneration = (int)fLoadGeneration.GetValue(manager);
        InvokeFailedToLoad("no fill again", secondGeneration);
        Assert.AreEqual(2, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(60, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(2, Analytics("rewarded_ad_load_failed").Count);
        StringAssert.Contains(
            "\"cooldown_seconds\":60",
            Analytics("rewarded_ad_load_failed")[1]);

        now += 60d;
        Load("shop_retry", "shop_coins");
        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(3, Analytics("rewarded_ad_requested").Count);
        string thirdRequest = Analytics("rewarded_ad_requested")[2];
        StringAssert.Contains("\"placement\":\"shop_coins\"", thirdRequest);
        StringAssert.Contains("\"load_trigger\":\"shop_retry\"", thirdRequest);
        StringAssert.Contains("\"attempt_number\":3", thirdRequest);

        int thirdGeneration = (int)fLoadGeneration.GetValue(manager);
        object ad = CreateFakeAd();
        mHandleAdLoaded.Invoke(
            manager,
            new[] { ad, (object)thirdGeneration });

        Assert.IsFalse(Bool("isLoading"));
        Assert.IsNotNull(fRewardedAd.GetValue(manager));
        Assert.AreEqual(
            0,
            IntManagerProperty("ConsecutiveLoadFailures"),
            "Успешная загрузка сбрасывает счётчик ошибок.");
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_loaded").Count);
        string loaded = Analytics("rewarded_ad_loaded")[0];
        StringAssert.Contains("\"load_trigger\":\"shop_retry\"", loaded);
        StringAssert.Contains("\"placement\":\"shop_coins\"", loaded);
        StringAssert.Contains("\"attempt_number\":3", loaded);
        StringAssert.Contains("\"is_loaded\":true", loaded);

        EndAnalyticsCapture();
    }

    [Test]
    public void Backoff_ShowFlow_SharedCooldown_Schedule_AfterShowPreload_AndSuccessReset()
    {
        double now = 0d;
        SetLoadClock(() => now);
        StartAnalyticsCapture();

        string lastMessage = null;
        bool shown = Show(
            () => { },
            message => lastMessage = message,
            AnalyticsValues.PlacementRevive);

        Assert.IsFalse(shown);
        StringAssert.Contains(
            "загружается",
            lastMessage,
            "При отсутствии объявления показ запускает загрузку и просит подождать.");
        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            Analytics("rewarded_ad_requested")[0]);

        lastMessage = null;
        Assert.IsFalse(
            Show(
                () => { },
                message => lastMessage = message,
                AnalyticsValues.PlacementShopCoins));
        StringAssert.Contains("загружается", lastMessage);
        Assert.AreEqual(
            1,
            Analytics("rewarded_ad_requested").Count,
            "Нажатие во время загрузки не создаёт параллельный запрос.");

        int firstGeneration = (int)fLoadGeneration.GetValue(manager);
        InvokeFailedToLoad("no fill", firstGeneration);

        lastMessage = null;
        Assert.IsFalse(
            Show(
                () => { },
                message => lastMessage = message,
                AnalyticsValues.PlacementShopCoins));
        StringAssert.Contains(
            "временно недоступна",
            lastMessage,
            "Магазин не может обойти общий кулдаун после ошибки возрождения.");
        StringAssert.Contains("30", lastMessage);
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        List<string> unavailableEvents =
            Analytics("rewarded_ad_unavailable");
        string unavailable = unavailableEvents[
            unavailableEvents.Count - 1];
        StringAssert.Contains("\"placement\":\"shop_coins\"", unavailable);
        StringAssert.Contains("\"is_loaded\":false", unavailable);
        StringAssert.Contains("\"cooldown_seconds\":30", unavailable);

        now += 30d;
        lastMessage = null;
        Assert.IsFalse(
            Show(
                () => { },
                message => lastMessage = message,
                AnalyticsValues.PlacementRevive));
        StringAssert.Contains("загружается", lastMessage);
        Assert.AreEqual(2, Analytics("rewarded_ad_requested").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            Analytics("rewarded_ad_requested")[1]);
        InvokeFailedToLoad(
            "second failure",
            (int)fLoadGeneration.GetValue(manager));

        now += 60d;
        lastMessage = null;
        Show(
            () => { },
            message => lastMessage = message,
            AnalyticsValues.PlacementShopCoins);
        Assert.AreEqual(3, Analytics("rewarded_ad_requested").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"shop_retry\"",
            Analytics("rewarded_ad_requested")[2]);
        InvokeFailedToLoad(
            "third failure",
            (int)fLoadGeneration.GetValue(manager));
        StringAssert.Contains(
            "\"cooldown_seconds\":120",
            Analytics("rewarded_ad_load_failed")[2]);

        now += 120d;
        Show(
            () => { },
            message => lastMessage = message,
            AnalyticsValues.PlacementRevive);
        Assert.AreEqual(4, Analytics("rewarded_ad_requested").Count);
        InvokeFailedToLoad(
            "fourth failure",
            (int)fLoadGeneration.GetValue(manager));
        Assert.AreEqual(4, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(300, IntManagerProperty("RemainingLoadCooldownSeconds"));
        StringAssert.Contains(
            "\"cooldown_seconds\":300",
            Analytics("rewarded_ad_load_failed")[3]);

        now += 299d;
        lastMessage = null;
        Assert.IsFalse(
            Show(
                () => { },
                message => lastMessage = message,
                AnalyticsValues.PlacementRevive));
        StringAssert.Contains("временно недоступна", lastMessage);
        StringAssert.Contains("1", lastMessage);
        Assert.AreEqual(4, Analytics("rewarded_ad_requested").Count);

        now += 1d;
        Assert.IsFalse(
            Show(
                () => { },
                message => lastMessage = message,
                AnalyticsValues.PlacementRevive));
        Assert.AreEqual(5, Analytics("rewarded_ad_requested").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            Analytics("rewarded_ad_requested")[4]);

        int fifthGeneration = (int)fLoadGeneration.GetValue(manager);
        object ad = CreateFakeAd();
        mHandleAdLoaded.Invoke(
            manager,
            new[] { ad, (object)fifthGeneration });
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));

        /*
         * Успешный показ и закрытие не запускают кулдаун; после закрытия
         * менеджер штатно предзагружает следующее объявление (after_show).
         */
        SetField("isShowing", true);
        SetField("currentPlacement", AnalyticsValues.PlacementRevive);
        SetField("rewardEarned", false);
        AssignCallbacks();
        InvokeRewarded();
        InvokeDismissed();

        Assert.AreEqual(1, successCalls);
        Assert.AreEqual(0, failureCalls);
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(6, Analytics("rewarded_ad_requested").Count);
        string afterShowRequest = Analytics("rewarded_ad_requested")[5];
        StringAssert.Contains(
            "\"load_trigger\":\"after_show\"",
            afterShowRequest);
        StringAssert.Contains("\"placement\":\"preload\"", afterShowRequest);
        StringAssert.Contains("\"attempt_number\":6", afterShowRequest);
        Assert.AreEqual(4, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void DestroyedManager_OldCallbackAndLaterLoadDoNotRetryOrTrack()
    {
        double now = 0d;
        SetLoadClock(() => now);
        StartAnalyticsCapture();

        Load("startup", "preload");
        int generation = (int)fLoadGeneration.GetValue(manager);
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        UnityEngine.Object.DestroyImmediate(managerGo);
        managerGo = null;

        /*
         * Старый callback приходит уже после OnDestroy: поколение
         * изменилось, поэтому он не должен запускать backoff или новую
         * загрузку.
         */
        InvokeFailedToLoad("late failure from destroyed manager", generation);
        Load("startup", "preload");

        Assert.AreEqual(0, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
    }

    // =========================================================
    // 14. ОШИБКИ ЗАПУСКА ЗАГРУЗКИ (LOADER/ID/INIT/СИНХРОННОЕ ИСКЛЮЧЕНИЕ)
    // =========================================================

    [Test]
    public void NativeLoad_MissingLoaderAfterInitialize_RegistersFailureOnce()
    {
        double now = 100d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        SetEditorInitializeHook(() =>
        {
            /*
             * Имитируем инициализацию, которая завершилась без создания
             * загрузчика: это должно стать ошибкой текущей попытки.
             */
            SetField("adsInitialized", true);
        });
        StartAnalyticsCapture();

        Load("startup", "preload");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);

        List<string> failed = Analytics("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        StringAssert.Contains("\"placement\":\"preload\"", failed[0]);
        StringAssert.Contains("\"load_trigger\":\"startup\"", failed[0]);
        StringAssert.Contains("\"attempt_number\":1", failed[0]);
        StringAssert.Contains("\"cooldown_seconds\":30", failed[0]);
        StringAssert.Contains("\"is_loaded\":false", failed[0]);
        StringAssert.Contains("\"error_type\":\"load_failed\"", failed[0]);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            failed[0]);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        /*
         * Повторное нажатие во время кулдауна не запускает новую
         * попытку и не регистрирует ещё одну ошибку/событие.
         */
        Load("revive_retry", "revive");
        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);

        now += 29.9d;
        Load("revive_retry", "revive");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(1, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_InitializeThrows_RegistersFailureOnce()
    {
        double now = 50d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        SetEditorInitializeHook(() =>
            throw new InvalidOperationException("init boom"));
        StartAnalyticsCapture();

        LogAssert.Expect(
            LogType.Error,
            "[RewardedAds] Не удалось инициализировать рекламный SDK: " +
            "InvalidOperationException");

        Load("consent_granted", "preload");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);

        List<string> failed = Analytics("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        StringAssert.Contains("\"placement\":\"preload\"", failed[0]);
        StringAssert.Contains(
            "\"load_trigger\":\"consent_granted\"",
            failed[0]);
        StringAssert.Contains("\"attempt_number\":1", failed[0]);
        StringAssert.Contains("\"cooldown_seconds\":30", failed[0]);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        EndAnalyticsCapture();
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("invalid")]
    [TestCase("bad id")]
    public void NativeLoad_InvalidAdUnitId_RegistersFailureOnce(
        string invalidAdUnitId)
    {
        double now = 70d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        SetField("rewardedAdUnitId", invalidAdUnitId);
        StartAnalyticsCapture();

        LogAssert.Expect(
            LogType.Error,
            "[RewardedAds] Не задан или некорректен ID рекламного блока.");

        Load("shop_retry", "shop_coins");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);

        List<string> failed = Analytics("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        StringAssert.Contains("\"placement\":\"shop_coins\"", failed[0]);
        StringAssert.Contains("\"load_trigger\":\"shop_retry\"", failed[0]);
        StringAssert.Contains("\"attempt_number\":1", failed[0]);
        StringAssert.Contains("\"cooldown_seconds\":30", failed[0]);
        StringAssert.Contains("\"is_loaded\":false", failed[0]);
        StringAssert.DoesNotContain("\"ad_unit_id\"", failed[0]);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        Load("shop_retry", "shop_coins");
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_SynchronousLoadException_RegistersFailureOnce()
    {
        double now = 10d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        SetEditorStartLoadHook(() =>
            throw new InvalidOperationException("sync load boom"));
        StartAnalyticsCapture();

        LogAssert.Expect(
            LogType.Error,
            "[RewardedAds] Синхронная ошибка запуска загрузки рекламы: " +
            "InvalidOperationException");

        Load("revive_retry", "revive");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        List<string> failed = Analytics("rewarded_ad_load_failed");
        Assert.AreEqual(1, failed.Count);
        StringAssert.Contains("\"placement\":\"revive\"", failed[0]);
        StringAssert.Contains("\"load_trigger\":\"revive_retry\"", failed[0]);
        StringAssert.Contains("\"attempt_number\":1", failed[0]);
        StringAssert.Contains("\"cooldown_seconds\":30", failed[0]);
        StringAssert.Contains(
            "\"ad_unit_id\":\"R-M-20283523-1\"",
            failed[0]);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_loaded").Count);

        Load("shop_retry", "shop_coins");
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        /*
         * Поздний callback того же поколения после синхронного
         * исключения не регистрирует вторую ошибку.
         */
        InvokeFailedToLoad(
            "late callback after sync exception",
            (int)fLoadGeneration.GetValue(manager));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_SynchronousCallbackThenException_DoesNotDoubleRegister()
    {
        double now = 20d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        StartAnalyticsCapture();

        SetEditorStartLoadHook(() =>
        {
            /*
             * SDK успел синхронно вызвать onFailed, а затем LoadAd бросил
             * исключение. Вторая регистрация той же ошибки недопустима.
             */
            InvokeFailedToLoad(
                "sync callback failure",
                (int)fLoadGeneration.GetValue(manager));
            throw new InvalidOperationException("after sync callback");
        });

        Load("startup", "preload");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_DuplicateFailureCallbacks_RegisterOnce()
    {
        double now = 30d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        SetEditorStartLoadHook(() => { });
        StartAnalyticsCapture();

        Load("startup", "preload");
        int generation = (int)fLoadGeneration.GetValue(manager);

        InvokeFailedToLoad("first failure", generation);
        InvokeFailedToLoad("second failure", generation);

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(0, Analytics("rewarded_ad_failed").Count);

        /*
         * Поздний OnAdLoaded того же поколения после ошибки тоже
         * игнорируется и не заменяет состояние на «готово».
         */
        object lateAd = CreateFakeAd();
        mHandleAdLoaded.Invoke(
            manager,
            new[] { lateAd, (object)generation });

        Assert.IsNull(fRewardedAd.GetValue(manager));
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, Analytics("rewarded_ad_loaded").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_RepeatWhileActiveAndConsentRevoke_NoBackoff()
    {
        double now = 40d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        SetEditorStartLoadHook(() => { });
        StartAnalyticsCapture();

        Load("startup", "preload");
        int generation = (int)fLoadGeneration.GetValue(manager);

        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        Load("revive_retry", "revive");
        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, Analytics("rewarded_ad_load_failed").Count);

        SetAdsConsent(false);
        CallConsent(false);

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_load_failed").Count);

        /*
         * Поздний callback отменённой загрузки не должен превращать
         * отзыв согласия в ошибку загрузки или backoff.
         */
        InvokeFailedToLoad("late failure after revoke", generation);
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, Analytics("rewarded_ad_load_failed").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_SynchronousExceptionAfterConsentRevoke_NoBackoff()
    {
        double now = 45d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        InstallInitializedFakeLoader();
        StartAnalyticsCapture();

        SetEditorStartLoadHook(() =>
        {
            SetAdsConsent(false);
            CallConsent(false);
            throw new InvalidOperationException("cancelled by revoke");
        });

        Load("revive_retry", "revive");

        Assert.IsFalse(Bool("isLoading"));
        Assert.AreEqual(0, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_load_failed").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);

        EndAnalyticsCapture();
    }

    [Test]
    public void NativeLoad_SuccessAfterFailure_ResetsBackoffAndCooldown()
    {
        double now = 100d;
        SetLoadClock(() => now);
        EnableNativeLoadEmulation();
        SetField("adsInitialized", true);
        SetField("rewardedAdLoader", null);
        StartAnalyticsCapture();

        Load("startup", "preload");
        Assert.AreEqual(1, IntManagerProperty("ConsecutiveLoadFailures"));
        Assert.AreEqual(30, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(0, Analytics("rewarded_ad_requested").Count);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        now += 30d;
        InstallInitializedFakeLoader();
        SetEditorStartLoadHook(() => { });
        Load("revive_retry", "revive");

        Assert.IsTrue(Bool("isLoading"));
        Assert.AreEqual(1, Analytics("rewarded_ad_requested").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            Analytics("rewarded_ad_requested")[0]);
        StringAssert.Contains(
            "\"attempt_number\":2",
            Analytics("rewarded_ad_requested")[0]);

        int generation = (int)fLoadGeneration.GetValue(manager);
        object ad = CreateFakeAd();
        mHandleAdLoaded.Invoke(
            manager,
            new[] { ad, (object)generation });

        Assert.IsFalse(Bool("isLoading"));
        Assert.IsNotNull(fRewardedAd.GetValue(manager));
        Assert.AreEqual(
            0,
            IntManagerProperty("ConsecutiveLoadFailures"),
            "Успешная загрузка должна сбрасывать счётчик ошибок.");
        Assert.AreEqual(0, IntManagerProperty("RemainingLoadCooldownSeconds"));
        Assert.AreEqual(1, Analytics("rewarded_ad_loaded").Count);
        StringAssert.Contains(
            "\"load_trigger\":\"revive_retry\"",
            Analytics("rewarded_ad_loaded")[0]);
        StringAssert.Contains(
            "\"placement\":\"revive\"",
            Analytics("rewarded_ad_loaded")[0]);
        StringAssert.Contains(
            "\"attempt_number\":2",
            Analytics("rewarded_ad_loaded")[0]);
        Assert.AreEqual(1, Analytics("rewarded_ad_load_failed").Count);

        EndAnalyticsCapture();
    }

    // =========================================================
    // ВСПОМОГАТЕЛЬНОЕ
    // =========================================================

    private IEnumerator EnterEmergencyState()
    {
        SetField("isShowing", true);
        SetField("rewardEarned", true);
        AssignCallbacks();

        SetAdsConsent(false);
        CallConsent(false);

        yield return new WaitForSecondsRealtime(0.4f);
    }

    private void AssignCallbacks()
    {
        Action success = () => successCalls++;

        Action<string> failure = message =>
        {
            failureCalls++;
            lastFailure = message;
        };

        fRewardCallback.SetValue(manager, success);
        fFailureCallback.SetValue(manager, failure);
    }

    private void InvokeRewarded()
    {
        Type rewardType =
            mHandleRewarded.GetParameters()[1].ParameterType;

        object reward = Activator.CreateInstance(
            rewardType,
            new object[] { 1, "coins" });

        mHandleRewarded.Invoke(
            manager,
            new[] { (object)null, reward });
    }

    private void InvokeImpression(string rawData)
    {
        MethodInfo method = managerType.GetMethod(
            "HandleAdImpression",
            InstanceFlags);

        Assert.IsNotNull(method);

        Type dataType = method.GetParameters()[1].ParameterType;
        object data = Activator.CreateInstance(
            dataType,
            new object[] { rawData });

        method.Invoke(
            manager,
            new object[] { null, data });
    }

    private void StartAnalyticsCapture()
    {
        analyticsEvents =
            new List<KeyValuePair<string, string>>();
        analyticsAdRevenues = new List<string>();

        appEventObserverField.SetValue(
            null,
            (Action<string, string>)((name, json) =>
                analyticsEvents.Add(
                    new KeyValuePair<string, string>(name, json))));

        appAdRevenueObserverField.SetValue(
            null,
            (Action<string>)(json =>
                analyticsAdRevenues.Add(json)));

        /*
         * В Editor реальный SDK не вызывается. Тестовые shim-ы заменяют
         * синхронный вызов SDK и позволяют проверить успешную отправку.
         */
        appEventSenderField.SetValue(
            null,
            (Action<string, string>)((name, json) => { }));
        appRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));
        appAdRevenueSenderField.SetValue(
            null,
            (Action<string>)(json => { }));
    }

    private void EndAnalyticsCapture()
    {
        if (appEventObserverField != null)
            appEventObserverField.SetValue(null, null);

        if (appAdRevenueObserverField != null)
            appAdRevenueObserverField.SetValue(null, null);

        if (appEventSenderField != null)
            appEventSenderField.SetValue(null, null);

        if (appRevenueSenderField != null)
            appRevenueSenderField.SetValue(null, null);

        if (appAdRevenueSenderField != null)
            appAdRevenueSenderField.SetValue(null, null);

        analyticsEvents = null;
        analyticsAdRevenues = null;
    }

    private void SetLoadClock(Func<double> clock)
    {
        fLoadClock.SetValue(manager, clock);
    }

    private void EnableNativeLoadEmulation()
    {
        SetField("editorEmulateNativeLoad", true);
        SetField("adsInitialized", false);
        SetField("rewardedAdLoader", null);
        SetField("rewardedAdUnitId", "R-M-20283523-1");
        fEditorInitializeAdsSystemHook.SetValue(manager, null);
        fEditorStartLoadHook.SetValue(manager, null);
    }

    private void SetEditorInitializeHook(Action hook)
    {
        fEditorInitializeAdsSystemHook.SetValue(manager, hook);
    }

    private void SetEditorStartLoadHook(Action hook)
    {
        fEditorStartLoadHook.SetValue(manager, hook);
    }

    private void InstallInitializedFakeLoader()
    {
        object loader =
            System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(fRewardedAdLoader.FieldType);

        SetField("adsInitialized", true);
        fRewardedAdLoader.SetValue(manager, loader);
    }

    private int IntManagerProperty(string name)
    {
        PropertyInfo property = managerType.GetProperty(
            name,
            BindingFlags.Instance | BindingFlags.Public);

        Assert.IsNotNull(property, name);
        return (int)property.GetValue(manager);
    }

    private List<string> Analytics(string name)
    {
        List<string> result = new List<string>();

        if (analyticsEvents == null)
            return result;

        for (int i = 0; i < analyticsEvents.Count; i++)
        {
            if (analyticsEvents[i].Key == name)
                result.Add(analyticsEvents[i].Value);
        }

        return result;
    }

    private void InvokeDismissed()
    {
        mHandleDismissed.Invoke(
            manager,
            new object[] { null, EventArgs.Empty });
    }

    private void InvokeFailedToShow(string message)
    {
        Type argsType =
            mHandleFailedToShow.GetParameters()[1].ParameterType;

        object args = Activator.CreateInstance(argsType);

        argsType
            .GetProperty("Message")
            .SetValue(args, message);

        mHandleFailedToShow.Invoke(
            manager,
            new[] { (object)null, args });
    }

    private void InvokeFailedToLoad(string message, int generation)
    {
        Type argsType =
            mHandleAdFailedToLoad.GetParameters()[0].ParameterType;

        object args = Activator.CreateInstance(argsType);

        argsType
            .GetProperty("Message")
            .SetValue(args, message);

        mHandleAdFailedToLoad.Invoke(
            manager,
            new[] { args, (object)generation });
    }

    private bool Show(
        Action onRewarded,
        Action<string> onFailed,
        string placement)
    {
        return (bool)mShowRewardedAd.Invoke(
            manager,
            new object[] { onRewarded, onFailed, placement });
    }

    private void Load(string trigger, string placement)
    {
        mLoadRewardedAd.Invoke(
            manager,
            new object[] { trigger, placement });
    }

    private void CallConsent(bool granted)
    {
        mOnConsent.Invoke(
            manager,
            new object[] { granted });
    }

    private bool TryBeginLoad(out int generation)
    {
        object[] args = { null };

        bool result = (bool)mTryBeginLoad.Invoke(
            manager,
            args);

        generation = (int)args[0];

        return result;
    }

    private object CreateFakeAd()
    {
        Type adType =
            mHandleAdLoaded.GetParameters()[0].ParameterType;

        return Activator.CreateInstance(
            adType,
            BindingFlags.Instance |
            BindingFlags.NonPublic,
            null,
            new object[] { null },
            null);
    }

    private static FieldInfo GetAdShownField(object ad)
    {
        return ad.GetType().GetField(
            "OnAdShown",
            BindingFlags.Instance |
            BindingFlags.NonPublic);
    }

    private static void SetAdShownHandler(object ad)
    {
        EventHandler<EventArgs> handler = (sender, args) => { };

        GetAdShownField(ad).SetValue(ad, handler);
    }

    private void SetConsentPrefs(bool analytics, bool ads)
    {
        /*
         * Действующее решение в категории Adult. Расширенные поля
         * очищаем, чтобы тест не смешивал их с прошлым тестом
         * (противоречивые метаданные обнуляют решение).
         */
        ClearConsentMetadata();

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

        PlayerPrefs.SetInt("SafeZone_AgeCategory", 2);

        PlayerPrefs.Save();

        ReloadConsent();
    }

    private static void ClearConsentMetadata()
    {
        PlayerPrefs.DeleteKey("SafeZone_AnalyticsConsentVersion");
        PlayerPrefs.DeleteKey("SafeZone_AdsConsentVersion");
        PlayerPrefs.DeleteKey("SafeZone_AnalyticsDecision");
        PlayerPrefs.DeleteKey("SafeZone_AdsDecision");
        PlayerPrefs.DeleteKey("SafeZone_AnalyticsConsentSource");
        PlayerPrefs.DeleteKey("SafeZone_AdsConsentSource");
        PlayerPrefs.DeleteKey("SafeZone_AnalyticsConsentChangedDate");
        PlayerPrefs.DeleteKey("SafeZone_AdsConsentChangedDate");
        PlayerPrefs.DeleteKey("SafeZone_ConsentJournal");
    }

    private void SetAdsConsent(bool allowed)
    {
        SetConsentPrefs(true, allowed);
    }

    private void ReloadConsent()
    {
        consentReset.Invoke(null, null);
        consentInitialize.Invoke(null, null);
    }

    private FieldInfo Field(string name)
    {
        return managerType.GetField(name, InstanceFlags);
    }

    private void SetField(string name, object value)
    {
        Field(name).SetValue(manager, value);
    }

    private bool Bool(string name)
    {
        return (bool)Field(name).GetValue(manager);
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
