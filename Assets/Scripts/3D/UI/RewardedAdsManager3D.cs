using System;
using System.Collections;
using UnityEngine;
using YandexMobileAds;
using YandexMobileAds.Base;

/// <summary>
/// Вознаграждаемая реклама Яндекс Рекламы.
///
/// Рекламный SDK и загрузчик создаются только при действующем согласии
/// на рекламу. До согласия не создаётся RewardedAdLoader, не выполняются
/// запросы и не запускается предзагрузка. При отзыве согласия загрузка
/// отменяется, загруженное объявление уничтожается, награда не выдаётся.
/// </summary>
public class RewardedAdsManager3D : MonoBehaviour
{
    public static RewardedAdsManager3D Instance { get; private set; }

    #pragma warning disable 0414
    [Header("Настройки рекламы")]
    [SerializeField]
    private string rewardedAdUnitId = "R-M-20283523-1";
    #pragma warning restore 0414

    /*
     * Yandex Mobile Ads Unity 8.3.0 не предоставляет публичного
     * Destroy/Dispose для RewardedAdLoader (в исходниках есть только
     * LoadAd и CancelLoading). Поэтому загрузчик создаётся один раз и
     * переиспользуется; при отзыве согласия блокируются все запросы.
     */
    private RewardedAdLoader rewardedAdLoader;
    private RewardedAd rewardedAd;

    private bool adsInitialized;

    /*
     * Поколение загрузки. Каждый реальный запрос получает новый номер;
     * отзыв согласия тоже увеличивает поколение. Callback-и старого
     * запроса не имеют права менять состояние актуальной загрузки.
     */
    private int loadGeneration;

    /*
     * Номер реального запроса загрузки (attempt_number для аналитики) и
     * причина/placement текущего запроса. Поколение и эти поля меняются
     * только в TryBeginLoadFor, поэтому старый callback не может
     * приписать свой результат новой попытке.
     */
    private int loadAttemptNumber;
    private string currentLoadTrigger = AnalyticsValues.LoadTriggerStartup;
    private string currentLoadPlacement = AnalyticsValues.PlacementPreload;

    /*
     * Backoff после последовательных ошибок загрузки. Время читается из
     * Time.realtimeSinceStartupAsDouble; тесты могут подменить часы через
     * loadClock, чтобы не ждать реальные 30/60/120/300 секунд.
     * Таймеров, потоков и корутин для кулдауна нет: состояние проверяется
     * только в момент попытки загрузки/показа.
     */
    private readonly RewardedAdBackoff loadBackoff =
        new RewardedAdBackoff();

    private Func<double> loadClock;
    private bool isDestroyed;
    private bool isLoadAttemptResolved;

#if UNITY_EDITOR
    /*
     * Тестовые швы Editor для нативной ветки запуска загрузки. В
     * Android-сборке они не компилируются, поэтому не влияют на реальный
     * поток. Позволяют воспроизвести отсутствие загрузчика, ошибку
     * инициализации и синхронное исключение LoadAd без нативного SDK.
     */
    private bool editorEmulateNativeLoad;
    private Action editorInitializeAdsSystemHook;
    private Action editorStartLoadHook;
#endif

    #pragma warning disable 0414
    private bool isLoading;
    #pragma warning restore 0414

    /*
     * isShowing — рекламное окно открыто и ещё не подтверждено, что оно
     * закрыто. showUnresolved — аварийное состояние: SDK не прислал
     * событие завершения, новые запросы запрещены до позднего события
     * или перезапуска приложения.
     */
    private bool isShowing;
    private bool showUnresolved;
    private bool attemptNotified;
    private bool rewardEarned;
    private bool rewardBlockedByConsent;

    /*
     * Идентификатор попытки показа для дедупликации impression/Ad Revenue.
     * Номер увеличивается только перед реальным Show(); вместе с
     * уникальным токеном показа он даёт ключ, не повторяющийся между
     * запусками приложения (нужно для восстановления pending Ad Revenue).
     */
    private int showAttemptId;
    private string showAttemptToken;

    // Последние подтверждённые SDK параметры награды для dismissed/rewarded.
    private string lastRewardType;
    private int lastRewardAmount;

    /*
     * Сколько ждать подтверждения закрытия рекламы после отзыва согласия.
     * По истечении срока показ НЕ считается завершённым: менеджер
     * переходит в безопасное аварийное состояние.
     */
    [SerializeField]
    private float revokeWatchdogSeconds = 6f;

    private Coroutine revokeWatchdog;

    private string currentPlacement = "revive";

    private Action rewardCallback;
    private Action<string> failureCallback;

    private bool HasConfiguredAdUnit =>
        RewardedAdLoadRules.IsValidAdUnitId(rewardedAdUnitId);

    public bool IsRewardedAdLoading => isLoading;
    public bool IsRewardedAdReady => rewardedAd != null;
    public int ConsecutiveLoadFailures =>
        loadBackoff.ConsecutiveFailures;
    public int RemainingLoadCooldownSeconds =>
        loadBackoff.RemainingSecondsCeil(GetLoadTime());

    /*
     * Yandex SDK supports its own demo ad unit IDs (the demo- prefix):
     * the SDK's bundled RewardedAdComponent uses such an ID by default.
     * They return test ads and are intended for integration checks, so they
     * must not be rejected by the app. Production still needs a real ad unit
     * ID from the Yandex Advertising console.
     */
    private bool IsDemoAdUnit =>
        rewardedAdUnitId != null &&
        rewardedAdUnitId.StartsWith(
            "demo-",
            StringComparison.OrdinalIgnoreCase);

    private double GetLoadTime()
    {
        return loadClock != null
            ? loadClock()
            : Time.realtimeSinceStartupAsDouble;
    }

    private static string NormalizeLoadTrigger(string trigger)
    {
        switch (trigger)
        {
            case AnalyticsValues.LoadTriggerAfterShow:
            case AnalyticsValues.LoadTriggerReviveRetry:
            case AnalyticsValues.LoadTriggerShopRetry:
            case AnalyticsValues.LoadTriggerConsentGranted:
                return trigger;
            default:
                return AnalyticsValues.LoadTriggerStartup;
        }
    }

    private static string ResolveLoadPlacement(
        string loadTrigger,
        string requestedPlacement)
    {
        if (loadTrigger == AnalyticsValues.LoadTriggerStartup ||
            loadTrigger == AnalyticsValues.LoadTriggerAfterShow ||
            loadTrigger == AnalyticsValues.LoadTriggerConsentGranted)
        {
            return AnalyticsValues.PlacementPreload;
        }

        return string.IsNullOrWhiteSpace(requestedPlacement)
            ? AnalyticsValues.PlacementRevive
            : requestedPlacement.Trim();
    }

    private static string RetryLoadTriggerForPlacement(
        string placement)
    {
        return placement == AnalyticsValues.PlacementShopCoins
            ? AnalyticsValues.LoadTriggerShopRetry
            : AnalyticsValues.LoadTriggerReviveRetry;
    }

    // =========================================================
    // UNITY
    // =========================================================

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            isDestroyed = true;
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        /*
         * Защита от нулевого значения в старых сериализованных данных:
         * слишком короткий таймаут превращал бы любой отзыв во время
         * показа в мгновенное аварийное состояние.
         */
        if (revokeWatchdogSeconds <= 0.1f)
            revokeWatchdogSeconds = 6f;

        /*
         * Состояние согласия уже загружено на этапе BeforeSceneLoad.
         * Дополнительный вызов идемпотентен и страхует порядок
         * инициализации на всех платформах.
         */
        PrivacyConsent3D.InitializeConsentState();

#if UNITY_ANDROID && !UNITY_EDITOR
        if (HasConfiguredAdUnit && IsDemoAdUnit)
        {
            Debug.LogWarning(
                "[RewardedAds] Используется демо-блок Yandex " +
                "(" + rewardedAdUnitId + "). Это тестовая реклама; " +
                "для релиза укажите реальный ID из консоли Яндекс Рекламы."
            );
        }

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            Debug.Log(
                "[Privacy] Yandex Ads initialization blocked");
            return;
        }

        /*
         * Инициализация и проверка ID выполняются внутри LoadRewardedAd:
         * ошибка инициализации или отсутствие загрузчика должны стать
         * ошибкой текущей попытки загрузки, а не исключением из Awake.
         */
        LoadRewardedAd(
            AnalyticsValues.LoadTriggerStartup,
            AnalyticsValues.PlacementPreload);

#else

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            Debug.Log(
                "[Privacy] Yandex Ads initialization blocked");
        }
        else
        {
            Debug.Log(
                "[Privacy] Ads system initialized (editor stub)");
        }

        Debug.Log(
            "[RewardedAds] Рекламу проверяем в Android-сборке."
        );

#endif
    }

    // =========================================================
    // СОГЛАСИЕ
    // =========================================================

    /// <summary>
    /// Вызывается при изменении согласия на рекламу во время работы игры.
    /// </summary>
    public void OnAdsConsentChanged(bool granted)
    {
        if (granted)
        {
            Debug.Log(
                "[Privacy] Ads consent granted; enabling ads");

            /*
             * Пока старое рекламное окно не закрыто достоверно,
             * новые загрузки и показы запрещены.
             */
            if (isShowing || showUnresolved)
            {
                Debug.Log(
                    "[RewardedAds] Previous ad show is not finished; " +
                    "new requests postponed");

                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            /*
             * ID и инициализация проверяются в LoadRewardedAd, чтобы
             * некорректная конфигурация была учтена как ошибка этой
             * попытки с общим backoff.
             */
            LoadRewardedAd(
                AnalyticsValues.LoadTriggerConsentGranted,
                AnalyticsValues.PlacementPreload);
#endif
        }
        else
        {
            Debug.Log(
                "[Privacy] Ads consent revoked; disabling ads");

            DisableAds();
        }
    }

    private void InitializeAdsSystem()
    {
        if (adsInitialized)
            return;

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            Debug.Log(
                "[Privacy] Yandex Ads initialization blocked");
            return;
        }

        try
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            /*
             * Privacy-настройки рекламного SDK выставляются до создания
             * загрузчика и первого рекламного запроса. Автоматическая
             * инициализация Yandex SDK отключена в AndroidManifest.xml,
             * поэтому SDK инициализируется только здесь или при первом
             * LoadAd.
             */
            if (rewardedAdLoader == null)
            {
                PrivacyConsent3D.PrepareYandexAdsSdkForUse();

                rewardedAdLoader = new RewardedAdLoader();
            }

            adsInitialized = true;

            Debug.Log("[Privacy] Ads system initialized");
#else

#if UNITY_EDITOR
            if (editorInitializeAdsSystemHook != null)
            {
                editorInitializeAdsSystemHook();
                return;
            }
#endif

            Debug.Log(
                "[Privacy] Ads system initialized (editor stub)");
#endif
        }
        catch (Exception exception)
        {
            /*
             * Не оставляем полуинициализированное состояние: следующая
             * попытка после кулдауна повторит инициализацию с нуля, а
             * текущая будет зарегистрирована как ошибка загрузки.
             */
            adsInitialized = false;
            rewardedAdLoader = null;

            Debug.LogError(
                "[RewardedAds] Не удалось инициализировать рекламный SDK: " +
                exception.GetType().Name);
        }
    }

    private void DisableAds()
    {
        /*
         * Инвалидируем все незавершённые callback-и загрузки: даже если
         * SDK пришлёт ответ старого запроса после повторного разрешения,
         * он не должен приниматься за текущую загрузку.
         */
        loadGeneration++;
        isLoadAttemptResolved = true;

        if (isShowing)
        {
            /*
             * Прервать уже открытое рекламное окно средствами SDK нельзя.
             * Немедленно блокируем награду, но показ НЕ считаем
             * завершённым: ждём событие SDK, а по таймауту переходим
             * в аварийное состояние, не освобождая попытку.
             */
            rewardBlockedByConsent = true;
            rewardEarned = false;

            Debug.Log(
                "[Privacy] Reward blocked: consent revoked during ad show");

            StartRevokeWatchdog();

            return;
        }

        if (isLoading)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (rewardedAdLoader != null)
            {
                try
                {
                    rewardedAdLoader.CancelLoading();
                }
                catch (Exception exception)
                {
                    Debug.LogWarning(
                        "[RewardedAds] CancelLoading failed: " +
                        exception.GetType().Name);
                }
            }
#endif

            isLoading = false;

            Debug.Log(
                "[RewardedAds] Ad loading cancelled after consent revoke");
        }

        UnsubscribeFromAdEvents();

        if (rewardedAd != null)
        {
            rewardedAd.Destroy();
            rewardedAd = null;

            Debug.Log(
                "[RewardedAds] Loaded ad destroyed after consent revoke");
        }

        isShowing = false;
        showUnresolved = false;
        attemptNotified = false;
        rewardEarned = false;
        rewardBlockedByConsent = false;
        rewardCallback = null;
        failureCallback = null;

#if UNITY_ANDROID && !UNITY_EDITOR
        /*
         * RewardedAdLoader в Yandex Mobile Ads Unity 8.3.0 не имеет
         * публичного Destroy: освободить его нельзя. Оставляем экземпляр,
         * но все запросы блокируются проверками согласия до повторного
         * разрешения.
         */
        if (rewardedAdLoader != null)
        {
            Debug.Log(
                "[Privacy] RewardedAdLoader retained: Yandex SDK 8.3.0 " +
                "has no public loader disposal; requests blocked");
        }
#endif
    }

    private void StartRevokeWatchdog()
    {
        if (attemptNotified)
            return;

        if (revokeWatchdog != null)
            return;

        revokeWatchdog = StartCoroutine(
            RevokeWatchdogRoutine());
    }

    private IEnumerator RevokeWatchdogRoutine()
    {
        yield return new WaitForSecondsRealtime(
            Mathf.Max(0.1f, revokeWatchdogSeconds));

        revokeWatchdog = null;

        if (!isShowing || attemptNotified)
            yield break;

        /*
         * Показ не подтверждён, но и не завершён. НЕ уничтожаем
         * объявление и НЕ сбрасываем isShowing: иначе поздние события
         * SDK потеряются, а новый показ мог бы пересечься с открытым
         * рекламным окном.
         *
         * Переходим в аварийное состояние: вызывающий получает отказ
         * один раз, новые запросы блокируются до позднего события
         * завершения или перезапуска приложения.
         */
        attemptNotified = true;
        showUnresolved = true;
        rewardEarned = false;

        Action<string> failure = failureCallback;

        rewardCallback = null;
        failureCallback = null;

        AppMetricaBootstrap.TrackRewardedAdFailed(
            currentPlacement,
            "unconfirmed",
            AnalyticsValues.ErrorTypeTimeout,
            rewardedAdUnitId,
            showAttemptId);

        Debug.LogWarning(
            "[RewardedAds] Ad close not confirmed; emergency state: " +
            "new ad requests are blocked until the SDK reports " +
            "completion or the app restarts");

        failure?.Invoke(
            "Не удалось подтвердить завершение показа рекламы. " +
            "Новые показы временно недоступны.");
    }

    // =========================================================
    // ЗАГРУЗКА
    // =========================================================

    public void LoadRewardedAd()
    {
        LoadRewardedAd(
            AnalyticsValues.LoadTriggerStartup,
            AnalyticsValues.PlacementPreload);
    }

    /// <summary>
    /// Запускает один запрос загрузки с указанной причиной. В Editor
    /// реальный Yandex SDK не вызывается, но состояние загрузки и
    /// аналитическое событие запроса формируются так же — это позволяет
    /// проверять триггеры и backoff без нативного рекламного трафика.
    /// </summary>
    public void LoadRewardedAd(
        string loadTrigger,
        string placement = null)
    {
        if (isDestroyed)
            return;

        string normalizedTrigger =
            NormalizeLoadTrigger(loadTrigger);
        string loadPlacement = ResolveLoadPlacement(
            normalizedTrigger,
            placement);

        if (!TryBeginLoadFor(
                normalizedTrigger,
                loadPlacement,
                out int generation))
        {
            return;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        StartNativeLoadAttempt(generation);
#else
#if UNITY_EDITOR
        /*
         * В Editor реальный SDK не вызывается. Шов включается только
         * тестами, чтобы проверить нативные ветки запуска без Android.
         */
        if (editorEmulateNativeLoad)
        {
            StartNativeLoadAttempt(generation);
            return;
        }
#endif

        Debug.Log(
            "[RewardedAds] Editor stub: запрос загрузки " +
            normalizedTrigger + " (" + loadPlacement + "), generation " +
            generation);
        AnnounceLoadRequested(generation);
#endif
    }

    /// <summary>
    /// Переводит менеджер в состояние загрузки и выдаёт новое поколение.
    /// Не содержит вызовов SDK, поэтому проверяется тестами в редакторе.
    /// </summary>
    private bool TryBeginLoad(out int generation)
    {
        return TryBeginLoadFor(
            AnalyticsValues.LoadTriggerStartup,
            AnalyticsValues.PlacementPreload,
            out generation);
    }

    private bool TryBeginLoadFor(
        string loadTrigger,
        string placement,
        out int generation)
    {
        // При отказе новое поколение не выдаётся — возвращаем текущее.
        generation = loadGeneration;

        if (!PrivacyConsent3D.HasAdsConsent)
            return false;

        if (isLoading || isShowing || showUnresolved || rewardedAd != null)
            return false;

        /*
         * Кулдаун общий для revive/shop и проверяется в момент попытки.
         * Никакой отложенной корутины, которая могла бы пережить
         * уничтожение объекта, здесь нет.
         */
        if (loadBackoff.IsInCooldown(GetLoadTime()))
            return false;

        generation = ++loadGeneration;
        loadAttemptNumber++;
        currentLoadTrigger = NormalizeLoadTrigger(loadTrigger);
        currentLoadPlacement = ResolveLoadPlacement(
            currentLoadTrigger,
            placement);
        isLoadAttemptResolved = false;
        isLoading = true;

        return true;
    }

    private bool IsCurrentLoadAttemptPending(int generation)
    {
        return !isDestroyed &&
               generation == loadGeneration &&
               isLoading &&
               !isLoadAttemptResolved;
    }

    private void CancelCurrentLoadAttempt(int generation)
    {
        if (isDestroyed ||
            generation != loadGeneration ||
            !isLoading)
        {
            return;
        }

        isLoadAttemptResolved = true;
        isLoading = false;

        Debug.Log(
            "[RewardedAds] Load attempt cancelled without backoff " +
            "(generation " + generation + ").");
    }

    /// <summary>
    /// Единая точка регистрации ошибки текущей попытки. Повторный вызов
    /// для того же поколения (после успеха, уже обработанной ошибки или
    /// отмены) не увеличивает backoff и не отправляет событие повторно.
    /// </summary>
    private void FailCurrentLoadAttempt(int generation, string sdkMessage)
    {
        if (!IsCurrentLoadAttemptPending(generation))
        {
            Debug.Log(
                "[RewardedAds] Load failure ignored: attempt is not " +
                "active (generation " + generation + ", current " +
                loadGeneration + ").");
            return;
        }

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            CancelCurrentLoadAttempt(generation);
            Debug.Log(
                "[Privacy] Load failure ignored: ads consent revoked.");
            return;
        }

        isLoadAttemptResolved = true;
        isLoading = false;

        HandleCurrentLoadFailure(sdkMessage);
    }

    private void AnnounceLoadRequested(int generation)
    {
        Debug.Log(
            "[Privacy] Rewarded ad loading started (generation " +
            generation + ", trigger " + currentLoadTrigger + ")");
        Debug.Log("[RewardedAds] Начинаем загрузку рекламы.");
        Debug.Log(
            "[RewardedAds] ID рекламного блока: " + rewardedAdUnitId);

        AppMetricaBootstrap.TrackRewardedAdRequested(
            currentLoadPlacement,
            currentLoadTrigger,
            rewardedAdUnitId,
            loadAttemptNumber);
    }

    /// <summary>
    /// Нативный запуск загрузки. Все синхронные сбои до вызова SDK или
    /// внутри LoadAd завершают текущую попытку через
    /// FailCurrentLoadAttempt: ровно одна ошибка, один backoff и одно
    /// событие rewarded_ad_load_failed без автоматического retry.
    /// </summary>
    private void StartNativeLoadAttempt(int generation)
    {
        if (!IsCurrentLoadAttemptPending(generation))
            return;

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            CancelCurrentLoadAttempt(generation);
            return;
        }

        /*
         * Некорректный/пустой блок — ошибка конфигурации текущей попытки,
         * а не отсутствие согласия. Проверяем до инициализации SDK, чтобы
         * не создавать загрузчик с заведомо неверным ID.
         */
        if (!HasConfiguredAdUnit)
        {
            Debug.LogError(
                "[RewardedAds] Не задан или некорректен ID " +
                "рекламного блока.");
            FailCurrentLoadAttempt(
                generation,
                "ID рекламного блока не задан или некорректен.");
            return;
        }

        try
        {
            if (!adsInitialized)
                InitializeAdsSystem();
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[RewardedAds] Не удалось инициализировать рекламный SDK: " +
                exception.GetType().Name);
            FailCurrentLoadAttempt(
                generation,
                "Ошибка инициализации рекламного SDK.");
            return;
        }

        if (!IsCurrentLoadAttemptPending(generation))
            return;

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            CancelCurrentLoadAttempt(generation);
            return;
        }

        if (rewardedAdLoader == null)
        {
            FailCurrentLoadAttempt(
                generation,
                "Загрузчик рекламы недоступен после инициализации.");
            return;
        }

        try
        {
            AdRequest request = new AdRequest(rewardedAdUnitId);
            AnnounceLoadRequested(generation);

            Action<RewardedAd> onLoaded =
                ad => HandleAdLoaded(ad, generation);
            Action<AdFailedToLoadEventArgs> onFailed =
                args => HandleAdFailedToLoad(args, generation);

#if UNITY_EDITOR
            if (editorStartLoadHook != null)
            {
                editorStartLoadHook();
            }
            else
#endif
            {
                /*
                 * В callback передаётся номер поколения. Поздний ответ
                 * старого запроса не должен приниматься за текущий.
                 */
                rewardedAdLoader.LoadAd(request, onLoaded, onFailed);
            }
        }
        catch (Exception exception)
        {
            /*
             * Если синхронный callback уже завершил попытку (или согласие
             * отозвано), это не новая ошибка: backoff и событие не
             * дублируются.
             */
            if (IsCurrentLoadAttemptPending(generation) &&
                PrivacyConsent3D.HasAdsConsent)
            {
                Debug.LogError(
                    "[RewardedAds] Синхронная ошибка запуска загрузки " +
                    "рекламы: " + exception.GetType().Name);
                FailCurrentLoadAttempt(
                    generation,
                    "Синхронная ошибка запуска загрузки рекламы.");
            }
            else
            {
                Debug.Log(
                    "[RewardedAds] Synchronous load exception ignored: " +
                    "attempt is not active (" +
                    exception.GetType().Name + ").");
            }
        }
    }

    // =========================================================
    // ПОКАЗ
    // =========================================================

    public bool ShowRewardedAd(
        Action onRewarded,
        Action<string> onFailed)
    {
        return ShowRewardedAd(
            onRewarded,
            onFailed,
            "revive"
        );
    }

    public bool ShowRewardedAd(
        Action onRewarded,
        Action<string> onFailed,
        string placement)
    {
        if (isDestroyed)
        {
            onFailed?.Invoke("Реклама временно недоступна.");
            return false;
        }

        if (showUnresolved)
        {
            onFailed?.Invoke(
                "Предыдущий показ рекламы ещё не завершён. " +
                "Попробуйте позже.");
            return false;
        }

        if (isShowing)
        {
            onFailed?.Invoke(
                "Показ рекламы уже выполняется.");
            return false;
        }

        currentPlacement = string.IsNullOrWhiteSpace(placement)
            ? "other"
            : placement;

        if (!PrivacyConsent3D.HasAdsConsent)
        {
            onFailed?.Invoke(
                "Реклама доступна после согласия на обработку данных."
            );

            return false;
        }

        if (!HasConfiguredAdUnit)
        {
            AppMetricaBootstrap.TrackRewardedAdNotConfigured(
                currentPlacement,
                rewardedAdUnitId);

            onFailed?.Invoke(
                "Реклама временно недоступна."
            );

            return false;
        }

        if (rewardedAd == null)
        {
            if (!isLoading)
            {
                double now = GetLoadTime();

                if (loadBackoff.IsInCooldown(now))
                {
                    int remaining =
                        loadBackoff.RemainingSecondsCeil(now);

                    AppMetricaBootstrap.TrackRewardedAdUnavailable(
                        currentPlacement,
                        remaining,
                        rewardedAdUnitId);

                    onFailed?.Invoke(
                        "Реклама временно недоступна. " +
                        "Попробуйте снова через " +
                        remaining + " сек.");
                    return false;
                }
            }

            AppMetricaBootstrap.TrackRewardedAdUnavailable(
                currentPlacement,
                0,
                rewardedAdUnitId);

            if (isLoading)
            {
                /*
                 * Загрузка уже идёт: не создаём параллельный запрос,
                 * сообщаем пользователю, что нужно немного подождать.
                 */
                onFailed?.Invoke(
                    "Реклама ещё загружается. " +
                    "Попробуйте снова через несколько секунд.");
                return false;
            }

            string retryTrigger =
                RetryLoadTriggerForPlacement(currentPlacement);

            onFailed?.Invoke(
                "Реклама загружается. " +
                "Попробуйте снова через несколько секунд.");

            /*
             * On-demand запрос после отсутствия объявления/ошибки.
             * Кулдаун уже проверен выше, а LoadRewardedAd повторно
             * проверит его в TryBeginLoadFor (защита от гонок).
             */
            LoadRewardedAd(retryTrigger, currentPlacement);
            return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR

        if (!adsInitialized)
            InitializeAdsSystem();

        rewardCallback = onRewarded;
        failureCallback = onFailed;

        rewardEarned = false;
        rewardBlockedByConsent = false;
        showUnresolved = false;
        attemptNotified = false;
        isShowing = true;
        showAttemptId++;
        showAttemptToken = Guid.NewGuid().ToString("N");
        lastRewardType = null;
        lastRewardAmount = 0;

        SubscribeToAdEvents();

        AppMetricaBootstrap.TrackRewardedAdShowRequested(
            currentPlacement,
            rewardedAdUnitId,
            showAttemptId);

        try
        {
            rewardedAd.Show();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[RewardedAds] Ошибка показа: " + exception
            );

            // Исключение показа не даёт права на награду.
            rewardEarned = false;

            FinishAdAttempt(
                "Не удалось показать рекламу.",
                AnalyticsValues.ErrorTypeShowException
            );

            return false;
        }

#else

        onFailed?.Invoke(
            "Реклама доступна только в Android-сборке."
        );

        return false;

#endif
    }

    // =========================================================
    // СОБЫТИЯ SDK
    // =========================================================

    private void HandleAdLoaded(
        RewardedAd ad,
        int generation)
    {
        if (generation != loadGeneration)
        {
            /*
             * Ответ отменённого запроса. Уничтожаем объявление и
             * не трогаем isLoading/rewardedAd актуальной загрузки.
             */
            if (ad != null)
                ad.Destroy();

            Debug.Log(
                "[RewardedAds] Stale ad load ignored (generation " +
                generation + ", current " + loadGeneration + ")");

            return;
        }

        /*
         * Повторный callback после уже обработанного успеха/ошибки или
         * отмены не должен менять состояние и регистрировать вторую
         * ошибку. Непустое позднее объявление уничтожаем.
         */
        if (!IsCurrentLoadAttemptPending(generation))
        {
            if (ad != null)
                ad.Destroy();

            Debug.Log(
                "[RewardedAds] Late or duplicate ad load ignored " +
                "(generation " + generation + ").");

            return;
        }

        isLoadAttemptResolved = true;
        isLoading = false;

        if (ad == null)
        {
            if (!PrivacyConsent3D.HasAdsConsent || showUnresolved)
            {
                Debug.Log(
                    "[Privacy] Empty ad ignored: ads consent revoked " +
                    "or show unresolved");
                return;
            }

            HandleCurrentLoadFailure("SDK вернул пустое объявление.");
            return;
        }

        if (!PrivacyConsent3D.HasAdsConsent || showUnresolved)
        {
            /*
             * Согласие отозвали, пока шла загрузка, либо менеджер
             * находится в аварийном состоянии.
             * Объявление уничтожаем и не используем.
             */
            ad.Destroy();

            Debug.Log(
                "[Privacy] Loaded ad discarded: ads consent revoked");

            return;
        }

        if (rewardedAd != null)
            rewardedAd.Destroy();

        /*
         * Успешная загрузка — единственное событие, сбрасывающее
         * последовательные ошибки и кулдаун. Показ и закрытие рекламы
         * backoff не трогают.
         */
        loadBackoff.RegisterSuccess();
        rewardedAd = ad;

        Debug.Log(
            "[RewardedAds] Реклама загружена (trigger " +
            currentLoadTrigger + ", attempt " + loadAttemptNumber + ").");

        AppMetricaBootstrap.TrackRewardedAdLoaded(
            currentLoadPlacement,
            currentLoadTrigger,
            rewardedAdUnitId,
            loadAttemptNumber);
    }

    private void HandleAdFailedToLoad(
        AdFailedToLoadEventArgs args,
        int generation)
    {
        if (generation != loadGeneration)
        {
            Debug.Log(
                "[RewardedAds] Stale load failure ignored (generation " +
                generation + ", current " + loadGeneration + ")");

            return;
        }

        FailCurrentLoadAttempt(
            generation,
            args != null ? args.Message : "unknown");
    }

    private void HandleCurrentLoadFailure(string sdkMessage)
    {
        int cooldownSeconds =
            loadBackoff.RegisterFailure(GetLoadTime());

        Debug.LogWarning(
            "[RewardedAds] Не удалось загрузить рекламу: " +
            (string.IsNullOrWhiteSpace(sdkMessage)
                ? "unknown"
                : sdkMessage) +
            ". Повторная загрузка возможна через " +
            cooldownSeconds + " с."
        );

        AppMetricaBootstrap.TrackRewardedAdLoadFailed(
            currentLoadPlacement,
            currentLoadTrigger,
            HasConfiguredAdUnit ? rewardedAdUnitId : null,
            loadAttemptNumber,
            cooldownSeconds);

        /*
         * Автоматического retry здесь нет: следующая попытка будет
         * запущена только явным действием/триггером после окончания
         * кулдауна. Поэтому очередь запросов не растёт сама по себе.
         */
    }

    private void SubscribeToAdEvents()
    {
        if (rewardedAd == null)
            return;

        rewardedAd.OnAdShown += HandleAdShown;
        rewardedAd.OnAdClicked += HandleAdClicked;
        rewardedAd.OnAdImpression += HandleAdImpression;
        rewardedAd.OnRewarded += HandleRewarded;
        rewardedAd.OnAdDismissed += HandleAdDismissed;
        rewardedAd.OnAdFailedToShow += HandleAdFailedToShow;
    }

    private void UnsubscribeFromAdEvents()
    {
        if (rewardedAd == null)
            return;

        rewardedAd.OnAdShown -= HandleAdShown;
        rewardedAd.OnAdClicked -= HandleAdClicked;
        rewardedAd.OnAdImpression -= HandleAdImpression;
        rewardedAd.OnRewarded -= HandleRewarded;
        rewardedAd.OnAdDismissed -= HandleAdDismissed;
        rewardedAd.OnAdFailedToShow -= HandleAdFailedToShow;
    }

    private void HandleAdShown(object sender, EventArgs args)
    {
        Debug.Log("[RewardedAds] Реклама показана.");

        AppMetricaBootstrap.TrackRewardedAdShown(
            currentPlacement,
            rewardedAdUnitId,
            showAttemptId);
    }

    private void HandleAdClicked(object sender, EventArgs args)
    {
        AppMetricaBootstrap.TrackRewardedAdClicked(
            currentPlacement,
            rewardedAdUnitId,
            showAttemptId);
    }

    private void HandleAdImpression(
        object sender,
        ImpressionData impressionData)
    {
        string rawData = impressionData != null
            ? impressionData.rawData
            : null;

        if (string.IsNullOrEmpty(showAttemptToken))
            showAttemptToken = Guid.NewGuid().ToString("N");

        string attemptKey =
            showAttemptId + ":" + showAttemptToken + ":" +
            currentPlacement;

        AppMetricaBootstrap.TrackRewardedAdImpression(
            rawData,
            currentPlacement,
            rewardedAdUnitId,
            attemptKey);
    }

    private void HandleRewarded(object sender, Reward args)
    {
        if (rewardEarned)
            return;

        /*
         * Награда запрещена, если согласие отозвано, показ попал
         * в аварийное состояние или вызывающий уже получил отказ.
         * Проверка выполняется и для поздних событий SDK.
         */
        if (rewardBlockedByConsent ||
            showUnresolved ||
            attemptNotified ||
            !PrivacyConsent3D.HasAdsConsent)
        {
            rewardBlockedByConsent = true;
            rewardEarned = false;

            Debug.Log(
                "[Privacy] Reward blocked: ads consent revoked");

            return;
        }

        rewardEarned = true;
        lastRewardType = args != null ? args.type : null;
        lastRewardAmount = args != null ? args.amount : 0;

        Debug.Log(
            "[RewardedAds] SDK подтвердил награду: " +
            lastRewardType + ", количество: " + lastRewardAmount
        );

        AppMetricaBootstrap.TrackRewardedAdCompleted(
            currentPlacement,
            lastRewardType,
            lastRewardAmount,
            rewardedAdUnitId,
            showAttemptId);
    }

    private void HandleAdDismissed(object sender, EventArgs args)
    {
        string failureMessage;

        bool rewardedForAnalytics =
            isShowing &&
            rewardEarned &&
            !rewardBlockedByConsent &&
            !showUnresolved &&
            !attemptNotified &&
            PrivacyConsent3D.HasAdsConsent;

        if (isShowing)
        {
            AppMetricaBootstrap.TrackRewardedAdDismissed(
                currentPlacement,
                rewardedForAnalytics,
                lastRewardType,
                lastRewardAmount,
                rewardedAdUnitId,
                showAttemptId);
        }

        if (rewardBlockedByConsent ||
            !PrivacyConsent3D.HasAdsConsent)
        {
            failureMessage =
                "Согласие на обработку данных отозвано.";
        }
        else if (showUnresolved || attemptNotified)
        {
            failureMessage =
                "Завершение показа рекламы не было подтверждено.";
        }
        else
        {
            failureMessage =
                "Реклама закрыта до получения награды.";
        }

        FinishAdAttempt(failureMessage);
    }

    private void HandleAdFailedToShow(
        object sender,
        AdFailureEventArgs args)
    {
        Debug.LogWarning(
            "[RewardedAds] Ошибка показа: " +
            (args != null ? args.Message : "unknown")
        );

        /*
         * Ошибка показа не должна выдавать награду, даже если SDK
         * успел прислать OnRewarded перед ошибкой.
         */
        rewardEarned = false;

        FinishAdAttempt(
            "Не удалось показать рекламу.",
            AnalyticsValues.ErrorTypeShowFailed);
    }

    private void FinishAdAttempt(
        string failureMessage,
        string errorType = null)
    {
        if (!isShowing)
            return;

        if (revokeWatchdog != null)
        {
            StopCoroutine(revokeWatchdog);
            revokeWatchdog = null;
        }

        bool alreadyNotified = attemptNotified;

        /*
         * Награда возможна только в том случае, если показ завершился,
         * согласие ни разу не отзывалось во время показа и вызывающий
         * ещё не получил результат по таймауту.
         */
        bool succeeded =
            !alreadyNotified &&
            !showUnresolved &&
            rewardEarned &&
            !rewardBlockedByConsent &&
            PrivacyConsent3D.HasAdsConsent;

        Action success = alreadyNotified
            ? null
            : rewardCallback;

        Action<string> failure = alreadyNotified
            ? null
            : failureCallback;

        isShowing = false;
        showUnresolved = false;
        attemptNotified = false;
        rewardEarned = false;
        rewardBlockedByConsent = false;

        rewardCallback = null;
        failureCallback = null;

        UnsubscribeFromAdEvents();

        if (rewardedAd != null)
        {
            rewardedAd.Destroy();
            rewardedAd = null;
        }

        if (succeeded)
        {
            success?.Invoke();
        }
        else if (!alreadyNotified)
        {
            /*
             * Обычное закрытие без reward — это rewarded_ad_dismissed
             * с rewarded=false, а не ошибка показа. rewarded_ad_failed
             * отправляется только при настоящей ошибке (errorType != null).
             */
            if (!string.IsNullOrWhiteSpace(errorType))
            {
                AppMetricaBootstrap.TrackRewardedAdFailed(
                    currentPlacement,
                    "show",
                    errorType,
                    rewardedAdUnitId,
                    showAttemptId);
            }

            failure?.Invoke(
                string.IsNullOrWhiteSpace(failureMessage)
                    ? "Не удалось получить награду."
                    : failureMessage
            );
        }

        /*
         * Следующее объявление загружаем только при действующем
         * согласии на рекламу.
         */
        if (!isDestroyed && PrivacyConsent3D.HasAdsConsent)
        {
            LoadRewardedAd(
                AnalyticsValues.LoadTriggerAfterShow,
                AnalyticsValues.PlacementPreload);
        }
    }

    private void OnDestroy()
    {
        if (Instance != this)
            return;

        isDestroyed = true;

        if (revokeWatchdog != null)
        {
            StopCoroutine(revokeWatchdog);
            revokeWatchdog = null;
        }

        loadGeneration++;
        isLoadAttemptResolved = true;

#if UNITY_ANDROID && !UNITY_EDITOR
        if (isLoading && rewardedAdLoader != null)
        {
            try
            {
                rewardedAdLoader.CancelLoading();
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[RewardedAds] CancelLoading on destroy failed: " +
                    exception.GetType().Name);
            }
        }
#endif

        isLoading = false;
        isShowing = false;
        showUnresolved = false;
        attemptNotified = false;
        rewardEarned = false;
        rewardBlockedByConsent = false;
        rewardCallback = null;
        failureCallback = null;

        UnsubscribeFromAdEvents();

        if (rewardedAd != null)
        {
            rewardedAd.Destroy();
            rewardedAd = null;
        }

        Instance = null;
    }

    /// <summary>
    /// Отправляет рекламное событие приложения в AppMetrica приложения
    /// через AppMetricaBootstrap.TrackEvent.
    ///
    /// Это НЕ встроенная AppMetrica-отчётность рекламного SDK Yandex
    /// (она отключена отдельно). Событие уходит только при действующем
    /// согласии на рекламу; согласие на аналитику проверяется внутри
    /// AppMetricaBootstrap.TrackEvent.
    ///
    /// Возвращает true, если событие передано в AppMetricaBootstrap.
    /// </summary>
    private static bool TrackAdEvent(
        string eventName,
        string jsonValue = null)
    {
        if (!PrivacyConsent3D.HasAdsConsent)
            return false;

        if (string.IsNullOrWhiteSpace(jsonValue))
        {
            AppMetricaBootstrap.TrackEvent(eventName);
        }
        else
        {
            AppMetricaBootstrap.TrackEvent(
                eventName,
                jsonValue);
        }

        return true;
    }

    private string PlacementPayload(string extraFields = null)
    {
        string payload =
            "{\"placement\":\"" + currentPlacement + "\"";

        if (!string.IsNullOrWhiteSpace(extraFields))
            payload += "," + extraFields;

        return payload + "}";
    }
}
