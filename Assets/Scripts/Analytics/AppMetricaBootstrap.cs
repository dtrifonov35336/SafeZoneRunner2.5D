using System;
using System.Collections.Generic;
using Io.AppMetrica;
using UnityEngine;

/// <summary>
/// Единая точка инициализации и отправки аналитики Safe Zone Runner.
///
/// Согласие на аналитику — обязательное условие активации SDK и любой
/// отправки. Рекламные события и Ad Revenue дополнительно требуют
/// действующего согласия на рекламу. События не накапливаются в
/// приложении при отказе: они просто не отправляются.
///
/// Автоматические сессии AppMetrica (SessionsAutoTrackingEnabled=false)
/// отключены из-за невозможности деактивировать SDK и очистить его буфер
/// при отзыве согласия. Вместо этого жизненным циклом сессий управляет
/// приложение через официальные AppMetrica.ResumeSession()/PauseSession()
/// (см. AppMetricaSessionController): это штатные сессии AppMetrica, без
/// дублирования собственными session_* событиями.
/// </summary>
public static partial class AppMetricaBootstrap
{
    private const string ApiKey =
        "4b392429-d750-41c3-9f1d-7c6cf00e4561";

    private const string SessionNumberKey =
        "SafeZone_AnalyticsSessionNumber";

    private static bool isInitialized;

    /*
     * true, пока приложение находится на этапе запуска (до загрузки
     * первой сцены). Нужно, чтобы отличить активацию SDK на старте
     * от активации после выдачи согласия внутри сессии.
     */
    private static bool startupPhase = true;

    private static bool sessionActive;
    private static bool applicationInForeground = true;
    private static int currentSessionNumber;

    /// <summary>Диагностический счётчик успешных активаций AppMetrica.</summary>
    public static int ActivationCount { get; private set; }

    /// <summary>
    /// Диагностический признак намерения приложения отправлять данные.
    /// Отражает только решение приложения, а не сетевое поведение SDK.
    /// </summary>
    public static bool IsSendingEnabled { get; private set; } = true;

    /// <summary>true, если AppMetrica уже активирована в этом запуске.</summary>
    public static bool IsActivated
    {
        get { return isInitialized; }
    }

    /// <summary>
    /// Диагностический счётчик событий, прошедших проверки согласия.
    /// Не является доказательством сетевой доставки.
    /// </summary>
    public static int TrackedEventCount { get; private set; }

    /// <summary>Диагностический счётчик успешно переданных Revenue.</summary>
    public static int TrackedRevenueCount { get; private set; }

    /// <summary>Диагностический счётчик успешно переданных Ad Revenue.</summary>
    public static int TrackedAdRevenueCount { get; private set; }

    /// <summary>Сколько раз приложение запросило старт штатной сессии SDK.</summary>
    public static int SessionResumeCount { get; private set; }

    /// <summary>Сколько раз приложение запросило паузу штатной сессии SDK.</summary>
    public static int SessionPauseCount { get; private set; }

    /// <summary>Порядковый номер текущей сессии в пределах установки.</summary>
    public static int CurrentSessionNumber
    {
        get { return currentSessionNumber; }
    }

    /// <summary>
    /// Диагностические перехватчики для EditMode/PlayMode тестов и
    /// Development Build. В Release-сборке не существуют. Значения —
    /// только факт прохождения гейта и сформированный payload без PII.
    /// </summary>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public static Action<string, string> TestEventObserver;
    public static Action<string> TestRevenueObserver;
    public static Action<string> TestAdRevenueObserver;

    /*
     * Тестовые швы вместо синхронного вызова SDK в Editor/Development-
     * тестах. null — штатная editor-заглушка (успешный вызов);
     * установленный делегат может бросить исключение или сохранить
     * диагностические данные. В Android-сборке эти швы не используются.
     */
    public static Action<string, string> TestReportEventSender;
    public static Action<string> TestReportRevenueSender;
    public static Action<string> TestReportAdRevenueSender;
#endif

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        isInitialized = false;
        ActivationCount = 0;
        TrackedEventCount = 0;
        TrackedRevenueCount = 0;
        TrackedAdRevenueCount = 0;
        SessionResumeCount = 0;
        SessionPauseCount = 0;
        IsSendingEnabled = true;
        startupPhase = true;
        sessionActive = false;
        applicationInForeground = true;
        currentSessionNumber = 0;
        ResetAdAnalyticsState();
        ResetCommerceAnalyticsState();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        TestEventObserver = null;
        TestRevenueObserver = null;
        TestAdRevenueObserver = null;
        TestReportEventSender = null;
        TestReportRevenueSender = null;
        TestReportAdRevenueSender = null;
#endif
    }

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EndStartupPhase()
    {
        startupPhase = false;
    }

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Activate()
    {
        PrivacyConsent3D.InitializeConsentState();

        if (!PrivacyConsent3D.HasAnalyticsConsent)
        {
            Debug.Log("[Privacy] AppMetrica initialization blocked");
            return;
        }

        ActivateInternal(duringStartup: true);
    }

    /// <summary>
    /// Применяет изменение согласия на аналитику.
    ///
    /// ВАЖНО (AppMetrica Unity SDK 6.10.0):
    ///  * SetDataSendingEnabled(false) отключает только отправку на сервер;
    ///    активированный SDK продолжает локальный сбор/буферизацию данных;
    ///  * API полной деактивации и очистки буфера событий в SDK нет;
    ///  * после повторного включения накопленные события могут быть отправлены.
    /// Это ограничение SDK. Поэтому при отказе приложение сразу ставит
    /// текущую сессию на паузу (PauseSession) и блокирует свои события.
    /// </summary>
    public static void ApplyAnalyticsConsent(bool consent)
    {
        if (!consent)
        {
            IsSendingEnabled = false;
            PauseSessionIfActive();

            if (!isInitialized)
                return;

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                AppMetrica.SetDataSendingEnabled(false);
                Debug.Log(
                    "[Privacy] AppMetrica sending disabled; SDK remains " +
                    "activated and may keep collecting locally (SDK limitation)");
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[Privacy] Failed to disable AppMetrica sending: " +
                    exception);
            }
#else
            Debug.Log(
                "[Privacy] AppMetrica sending disabled; SDK remains " +
                "activated and may keep collecting locally (editor stub)");
#endif
            return;
        }

        IsSendingEnabled = true;

        if (!isInitialized)
        {
            /*
             * Согласие выдано уже после запуска приложения. SDK
             * активируется один раз; стартовое событие game_started
             * не отправляется, потому что запуск начался без согласия.
             */
            ActivateInternal(duringStartup: startupPhase);
            return;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            AppMetrica.SetDataSendingEnabled(true);
            Debug.Log(
                "[Privacy] AppMetrica sending enabled; buffered events " +
                "collected by the SDK may be sent");
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[Privacy] Failed to enable AppMetrica sending: " +
                exception);
        }
#else
        Debug.Log(
            "[Privacy] AppMetrica sending enabled; buffered events " +
            "may be sent (editor stub)");
#endif

        // Возобновляем штатную сессию, только если приложение на переднем плане.
        StartSessionIfAllowed();
        RetryPendingRevenueAfterLifecycleChange();
    }

    /// <summary>
    /// Конфигурация активации AppMetrica.
    ///
    /// Все auto-флаги намеренно выключены. Причина не только в минимизации
    /// автосбора: у SDK 6.10.0 нет публичной деактивации и очистки буфера,
    /// поэтому автоматические сессии/автотрекинг продолжали бы собираться
    /// после отзыва согласия. Штатные сессии при этом ведутся вручную через
    /// ResumeSession()/PauseSession(), а Revenue и Ad Revenue передаются
    /// явными вызовами только после соответствующих подтверждений.
    /// </summary>
    private static AppMetricaConfig BuildConfig()
    {
        return new AppMetricaConfig(ApiKey)
        {
            DataSendingEnabled = true,
            SessionsAutoTrackingEnabled = false,
            AppOpenTrackingEnabled = false,
            CrashReporting = false,
            NativeCrashReporting = false,
            RevenueAutoTrackingEnabled = false,
            AdvIdentifiersTracking = false,
            LocationTracking = false
        };
    }

    private static void ActivateInternal(bool duringStartup)
    {
        if (isInitialized)
            return;

        if (!PrivacyConsent3D.HasAnalyticsConsent)
        {
            Debug.Log("[Privacy] AppMetrica initialization blocked");
            return;
        }

#if UNITY_ANDROID && !UNITY_EDITOR

        if (string.IsNullOrWhiteSpace(ApiKey) ||
            ApiKey == "PASTE_YOUR_APP_METRICA_API_KEY_HERE")
        {
            Debug.LogError(
                "[Privacy] AppMetrica API key is not configured.");
            return;
        }

        try
        {
            AppMetrica.Activate(BuildConfig());

            isInitialized = true;
            ActivationCount++;
            IsSendingEnabled = true;

            if (duringStartup)
            {
                AppMetrica.ReportEvent(AnalyticsEvents.GameStarted);
            }
            else
            {
                Debug.Log(
                    "[Privacy] AppMetrica activated after consent in the " +
                    "current session; game_started is not reported");
            }

            StartSessionIfAllowed();
            RetryPendingRevenueAfterLifecycleChange();

#if DEVELOPMENT_BUILD
            AppMetrica.SendEventsBuffer();
#endif

            Debug.Log(
                "[Privacy] AppMetrica initialized with minimal " +
                "auto-collection. SDK: " +
                AppMetrica.GetLibraryVersion());
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[Privacy] AppMetrica initialization failed: " +
                exception);
        }

#else

        isInitialized = true;
        ActivationCount++;
        IsSendingEnabled = true;
        StartSessionIfAllowed();
        RetryPendingRevenueAfterLifecycleChange();

        Debug.Log(
            "[Privacy] AppMetrica initialized with minimal " +
            "auto-collection (" +
            (duringStartup ? "startup" : "after consent") +
            ", editor stub)");

#endif
    }

    // =========================================================
    // ШТАТНЫЕ СЕССИИ APPMETRICA (РУЧНОЙ ЖИЗНЕННЫЙ ЦИКЛ)
    // =========================================================

    /// <summary>
    /// Вызывается Android-контроллером жизненного цикла при уходе в фон
    /// или возврате в приложение. В Editor доступен тестам напрямую.
    /// </summary>
    public static void HandleApplicationPause(bool paused)
    {
        applicationInForeground = !paused;

        if (paused)
            PauseSessionIfActive();
        else
        {
            StartSessionIfAllowed();
            RetryPendingRevenueAfterLifecycleChange();
        }
    }

    /// <summary>Завершение приложения: закрываем штатную сессию SDK.</summary>
    public static void HandleApplicationQuit()
    {
        PauseSessionIfActive();
    }

    private static bool StartSessionIfAllowed()
    {
        if (sessionActive ||
            !isInitialized ||
            !IsSendingEnabled ||
            !applicationInForeground ||
            !PrivacyConsent3D.HasAnalyticsConsent)
        {
            return false;
        }

        int nextNumber =
            Math.Max(
                0,
                PlayerPrefs.GetInt(SessionNumberKey, 0)) + 1;

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            AppMetrica.ResumeSession();
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[Privacy] Failed to resume AppMetrica session: " +
                exception);
            return false;
        }
#endif

        sessionActive = true;
        currentSessionNumber = nextNumber;
        SessionResumeCount++;

        PlayerPrefs.SetInt(SessionNumberKey, nextNumber);
        PlayerPrefs.Save();

        DebugLog("[Analytics] session resumed (#" + nextNumber + ")");
        return true;
    }

    private static bool PauseSessionIfActive()
    {
        if (!sessionActive)
            return false;

        sessionActive = false;

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            AppMetrica.PauseSession();
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[Privacy] Failed to pause AppMetrica session: " +
                exception);
        }
#endif

        SessionPauseCount++;
        DebugLog("[Analytics] session paused");
        return true;
    }

    // =========================================================
    // ЕДИНАЯ ТОЧКА ОТПРАВКИ
    // =========================================================

    public static void TrackEvent(string eventName)
    {
        SendRawEvent(eventName, null, requireAdsConsent: false);
    }

    public static void TrackEvent(
        string eventName,
        string jsonValue)
    {
        SendRawEvent(eventName, jsonValue, requireAdsConsent: false);
    }

    /// <summary>
    /// Отправляет типизированное игровое событие. Требует только согласие
    /// на аналитику.
    /// </summary>
    public static bool SendGameEvent(
        string eventName,
        AnalyticsPayload payload)
    {
        return SendPayloadEvent(
            eventName,
            payload,
            requireAdsConsent: false);
    }

    /// <summary>Общий гейт: аналитика + (для рекламных событий) реклама.</summary>
    public static bool CanSendAnalytics(bool requireAdsConsent)
    {
        return isInitialized &&
            IsSendingEnabled &&
            PrivacyConsent3D.HasAnalyticsConsent &&
            (!requireAdsConsent || PrivacyConsent3D.HasAdsConsent);
    }

    private static bool SendPayloadEvent(
        string eventName,
        AnalyticsPayload payload,
        bool requireAdsConsent)
    {
        string json = null;

        if (payload != null)
        {
            try
            {
                json = payload.ToJson();
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[Analytics] Event payload serialization failed for " +
                    eventName + ": " + exception.GetType().Name);
                return false;
            }
        }

        return SendRawEvent(eventName, json, requireAdsConsent);
    }

    private static bool SendRawEvent(
        string eventName,
        string jsonValue,
        bool requireAdsConsent)
    {
        if (!CanSendAnalytics(requireAdsConsent))
            return false;

        if (!IsValidEventName(eventName))
            return false;

        string payload = string.IsNullOrWhiteSpace(jsonValue)
            ? null
            : jsonValue;

        try
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (payload == null)
                AppMetrica.ReportEvent(eventName);
            else
                AppMetrica.ReportEvent(eventName, payload);
#elif UNITY_EDITOR || DEVELOPMENT_BUILD
            Action<string, string> sender = TestReportEventSender;

            if (sender == null)
            {
                Debug.LogWarning(
                    "[Analytics] TestReportEventSender не задан: " +
                    eventName + " не передан ни тестовому sender, ни SDK.");
                return false;
            }

            sender(eventName, payload);
#else
            /*
             * В Release-сборке вне Android нативный SDK AppMetrica
             * недоступен. Возвращать true без фактической передачи нельзя.
             */
            Debug.LogWarning(
                "[Analytics] AppMetrica.ReportEvent недоступен на этой " +
                "платформе: " + eventName);
            return false;
#endif
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] AppMetrica.ReportEvent failed for " +
                eventName + ": " + exception.GetType().Name);
            return false;
        }

        TrackedEventCount++;
        NotifyEventObserver(eventName, payload ?? "{}");
        DebugLog(
            "[Analytics] " + eventName + " " + (payload ?? "{}"));
        return true;
    }

    /// <summary>
    /// Повторные попытки для незавершённых Revenue/Ad Revenue. Вызывается
    /// только на явных точках жизненного цикла (активация, возврат согласия,
    /// foreground) и никогда не запускает цикл/таймер. Каждая попытка —
    /// синхронный вызов SDK в главном потоке; серверного подтверждения нет.
    /// </summary>
    private static void RetryPendingRevenueAfterLifecycleChange()
    {
        try
        {
            RetryPendingPurchaseAnalytics();
            RetryPendingAdRevenue();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Pending revenue retry failed: " +
                exception.GetType().Name);
        }
    }

    private static bool IsValidEventName(string eventName)
    {
        if (string.IsNullOrEmpty(eventName) || eventName.Length > 80)
            return false;

        for (int i = 0; i < eventName.Length; i++)
        {
            char c = eventName[i];
            bool valid =
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c == '_';

            if (!valid)
                return false;
        }

        return true;
    }

    private static void NotifyEventObserver(
        string eventName,
        string json)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        try
        {
            Action<string, string> observer = TestEventObserver;

            if (observer != null)
                observer(eventName, json);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Analytics] Event observer failed: " +
                exception.GetType().Name);
        }
#endif
    }

    private static void DebugLog(string message)
    {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        Debug.Log(message);
#endif
    }
}
