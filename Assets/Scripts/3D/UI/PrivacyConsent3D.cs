using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Единое состояние согласий Safe Zone Runner.
///
/// Два независимых разрешения:
///  * аналитика — AppMetrica;
///  * реклама — Yandex Mobile Ads.
///
/// Состояние загружается максимально рано (BeforeSceneLoad), до Awake
/// любых аналитических и рекламных менеджеров, и сразу применяется к SDK.
///
/// Старый общий флаг SafeZone_PrivacyConsent НЕ используется как согласие:
/// он остаётся в хранилище только как историческая запись.
///
/// Фиксация решения (кроме самих разрешений):
///  * версия политики, под которой принято решение;
///  * версия согласия на аналитику и версия согласия на рекламу;
///  * дата и время последнего принятия каждого согласия (UTC, ISO-8601);
///  * явное значение решения granted/declined;
///  * дата и время изменения/отзыва каждого согласия (UTC, ISO-8601);
///  * источник решения: первичный экран согласия или настройки;
///  * ограниченный локальный журнал изменений.
///
/// Ограничение локального журнала: PlayerPrefs можно очистить или изменить
/// на устройстве, поэтому журнал НЕ является независимым серверным
/// доказательством согласия. Он нужен для локальной диагностики и
/// восстановления истории в пределах одного устройства.
///
/// Возрастная модель (консервативная):
///  * пользователь указывает только категорию «18 лет исполнилось/нет»
///    (дата рождения, документы и данные представителей не собираются);
///  * для категории Minor и пока категория Unknown необязательные
///    аналитика и реклама не активируются;
///  * для Adult два согласия принимаются отдельно и независимо;
///  * возрастная категория хранится только локально и не передаётся
///    в аналитические или рекламные SDK;
///  * изменение категории делает прежние решения недействительными.
/// </summary>
public static class PrivacyConsent3D
{
    // =========================================================
    // КЛЮЧИ PLAYERPREFS
    // =========================================================

    public const string AnalyticsConsentKey =
        "SafeZone_AnalyticsConsent";

    public const string AdsConsentKey =
        "SafeZone_AdsConsent";

    public const string ConsentVersionKey =
        "SafeZone_PrivacyConsentVersion";

    public const string AnalyticsConsentDateKey =
        "SafeZone_AnalyticsConsentDate";

    public const string AdsConsentDateKey =
        "SafeZone_AdsConsentDate";

    /*
     * Версии отдельных согласий. Хранятся раздельно, чтобы история
     * аналитики и рекламы не смешивалась.
     */
    public const string AnalyticsConsentVersionKey =
        "SafeZone_AnalyticsConsentVersion";

    public const string AdsConsentVersionKey =
        "SafeZone_AdsConsentVersion";

    /*
     * Явное значение решения: granted / declined. Отличает решение
     * «отказался» от отсутствия решения.
     */
    public const string AnalyticsDecisionKey =
        "SafeZone_AnalyticsDecision";

    public const string AdsDecisionKey =
        "SafeZone_AdsDecision";

    /*
     * Источник решения: first_run / settings.
     */
    public const string AnalyticsConsentSourceKey =
        "SafeZone_AnalyticsConsentSource";

    public const string AdsConsentSourceKey =
        "SafeZone_AdsConsentSource";

    /*
     * Дата и время отзыва или изменения согласия (UTC, ISO-8601).
     */
    public const string AnalyticsConsentChangedDateKey =
        "SafeZone_AnalyticsConsentChangedDate";

    public const string AdsConsentChangedDateKey =
        "SafeZone_AdsConsentChangedDate";

    /*
     * Ограниченный локальный журнал изменений согласий.
     */
    public const string ConsentJournalKey =
        "SafeZone_ConsentJournal";

    /*
     * Локальный признак возрастной категории. Не является проверкой
     * личности и не передаётся в аналитические или рекламные сервисы.
     */
    public const string AgeCategoryKey =
        "SafeZone_AgeCategory";

    /*
     * Возрастная категория, при которой записано действующее решение.
     * Не позволяет переносить решения между изменениями возраста.
     */
    public const string ConsentAgeCategoryKey =
        "SafeZone_ConsentAgeCategory";

    /*
     * Версия существенных условий обработки. В отличие от технической
     * версии документов меняется только при изменениях, требующих
     * нового согласия. Именно она определяет действительность решения.
     */
    public const string ConsentTermsVersionKey =
        "SafeZone_ConsentTermsVersion";

    /*
     * Техническая версия документов. Меняется при любой правке текстов
     * и фиксируется в документах и локальном журнале согласий.
     *
     * Версия 6 — редакция документов от 14.12.2026.
     */
    public const int DocumentsVersion = 6;

    /*
     * Версия существенных условий обработки. Меняется только при
     * изменении целей, категорий данных, получателей или способов
     * обработки, требующем нового согласия. Согласия предыдущих версий
     * условий не считаются действующими. Редакционные изменения,
     * не затрагивающие существенные условия, повышают только
     * техническую версию документов.
     */
    public const int ConsentTermsVersion = 6;

    /*
     * Журнал ограничен, чтобы PlayerPrefs не рос бесконечно.
     * Старые записи вытесняются первыми.
     */
    public const int MaxJournalEntries = 20;

    public const string DecisionGranted = "granted";
    public const string DecisionDeclined = "declined";

    public const string SourceFirstRun = "first_run";
    public const string SourceSettings = "settings";
    public const string SourceAgeChange = "age_change";

    // Старые ключи — только для миграции и диагностики.
    private const string LegacyConsentKey =
        "SafeZone_PrivacyConsent";

    private const string LegacyConsentDateKey =
        "SafeZone_PrivacyConsentDate";

    /// <summary>
    /// Источник решения пользователя.
    /// </summary>
    public enum ConsentSource
    {
        Unspecified = 0,
        FirstRun = 1,
        Settings = 2,
        AgeChange = 3
    }

    /// <summary>
    /// Локальная возрастная категория. Хранится только на устройстве.
    /// Unknown означает, что пользователь ещё не дал ответа.
    /// </summary>
    public enum AgeCategory
    {
        Unknown = 0,
        Minor = 1,
        Adult = 2
    }

    // =========================================================
    // СОСТОЯНИЕ
    // =========================================================

    private static bool initialized;
    private static bool hasDecision;
    private static bool analyticsConsent;
    private static bool adsConsent;
    private static bool sdksApplied;

    /*
     * true только после того, как приложение впервые передало
     * privacy-настройки рекламному SDK Yandex Mobile Ads.
     *
     * Это НЕ признак инициализации SDK: при отключённой автоматической
     * инициализации (манифест) сам SDK инициализируется перед первым
     * рекламным запросом. До первого разрешения рекламы приложение
     * не трогает классы Yandex SDK вообще.
     *
     * В редакторе значение выставляется как диагностическое: реального
     * нативного SDK там нет. Используется в тестах порядка инициализации.
     */
    public static bool IsYandexAdsPrivacyApplied { get; private set; }

    public static bool HasAnalyticsConsent
    {
        get
        {
            InitializeConsentState();
            return hasDecision && analyticsConsent;
        }
    }

    public static bool HasAdsConsent
    {
        get
        {
            InitializeConsentState();
            return hasDecision && adsConsent;
        }
    }

    public static bool HasDecision
    {
        get
        {
            InitializeConsentState();
            return hasDecision;
        }
    }

    // =========================================================
    // ДИАГНОСТИКА / АУДИТ (только чтение PlayerPrefs)
    // =========================================================

    /// <summary>Версия документов, под которой сохранено решение.</summary>
    public static int StoredDocumentsVersion =>
        PlayerPrefs.GetInt(ConsentVersionKey, 0);

    /// <summary>Возрастная категория, выбранная пользователем.</summary>
    public static AgeCategory CurrentAgeCategory
    {
        get
        {
            int raw = PlayerPrefs.GetInt(AgeCategoryKey, 0);

            if (raw == (int)AgeCategory.Minor)
                return AgeCategory.Minor;

            if (raw == (int)AgeCategory.Adult)
                return AgeCategory.Adult;

            return AgeCategory.Unknown;
        }
    }

    /// <summary>
    /// true, если пользователь уже указал возрастную категорию.
    /// </summary>
    public static bool HasAgeDecision =>
        CurrentAgeCategory != AgeCategory.Unknown;

    /// <summary>
    /// Версия существенных условий, под которой сохранено решение.
    /// Для записей до разделения версий используется версия документов.
    /// </summary>
    public static int StoredConsentTermsVersion
    {
        get
        {
            if (PlayerPrefs.HasKey(ConsentTermsVersionKey))
            {
                return PlayerPrefs.GetInt(
                    ConsentTermsVersionKey, 0);
            }

            return PlayerPrefs.GetInt(ConsentVersionKey, 0);
        }
    }

    /// <summary>
    /// Возрастная категория на момент записи решения.
    /// </summary>
    public static AgeCategory StoredConsentAgeCategory
    {
        get
        {
            int raw = PlayerPrefs.GetInt(
                ConsentAgeCategoryKey, 0);

            if (raw == (int)AgeCategory.Minor)
                return AgeCategory.Minor;

            if (raw == (int)AgeCategory.Adult)
                return AgeCategory.Adult;

            return AgeCategory.Unknown;
        }
    }

    public static int AnalyticsConsentVersion =>
        PlayerPrefs.GetInt(AnalyticsConsentVersionKey, 0);

    public static int AdsConsentVersion =>
        PlayerPrefs.GetInt(AdsConsentVersionKey, 0);

    /// <summary>
    /// Дата и время последнего принятия согласия на аналитику (UTC).
    /// Пустая строка, если согласие ни разу не принималось.
    /// </summary>
    public static string AnalyticsConsentDate =>
        PlayerPrefs.GetString(AnalyticsConsentDateKey, string.Empty);

    /// <summary>
    /// Дата и время последнего принятия согласия на рекламу (UTC).
    /// Пустая строка, если согласие ни разу не принималось.
    /// </summary>
    public static string AdsConsentDate =>
        PlayerPrefs.GetString(AdsConsentDateKey, string.Empty);

    /// <summary>
    /// Дата и время последнего изменения/отзыва согласия на аналитику (UTC).
    /// </summary>
    public static string AnalyticsConsentChangedDate =>
        PlayerPrefs.GetString(
            AnalyticsConsentChangedDateKey,
            string.Empty);

    /// <summary>
    /// Дата и время последнего изменения/отзыва согласия на рекламу (UTC).
    /// </summary>
    public static string AdsConsentChangedDate =>
        PlayerPrefs.GetString(
            AdsConsentChangedDateKey,
            string.Empty);

    public static string AnalyticsDecision =>
        PlayerPrefs.GetString(AnalyticsDecisionKey, string.Empty);

    public static string AdsDecision =>
        PlayerPrefs.GetString(AdsDecisionKey, string.Empty);

    public static ConsentSource AnalyticsConsentSource =>
        ParseSource(
            PlayerPrefs.GetString(
                AnalyticsConsentSourceKey,
                string.Empty));

    public static ConsentSource AdsConsentSource =>
        ParseSource(
            PlayerPrefs.GetString(
                AdsConsentSourceKey,
                string.Empty));

    /// <summary>
    /// Локальный журнал изменений согласий в формате JSON.
    /// Не является независимым доказательством согласия.
    /// </summary>
    public static string ConsentJournalJson =>
        PlayerPrefs.GetString(ConsentJournalKey, string.Empty);

    /// <summary>Количество записей в локальном журнале.</summary>
    public static int ConsentJournalEntryCount
    {
        get
        {
            ConsentJournalData data = LoadJournal();
            return data.entries.Count;
        }
    }

    // =========================================================
    // РАННЯЯ ИНИЦИАЛИЗАЦИЯ
    // =========================================================

    /*
     * При отключённом Domain Reload статические поля переживают
     * перезапуск Play Mode. Сбрасываем их в начале каждого запуска,
     * чтобы состояние согласия всегда перечитывалось из PlayerPrefs.
     */
    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        initialized = false;
        sdksApplied = false;
        hasDecision = false;
        analyticsConsent = false;
        adsConsent = false;
        IsYandexAdsPrivacyApplied = false;
    }

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        InitializeConsentState();
    }

    /// <summary>
    /// Загружает сохранённое состояние и применяет его к SDK.
    /// Метод идемпотентен и безопасен при повреждённых значениях.
    /// Ничего не записывает в PlayerPrefs: при запуске приложения
    /// решение не создаётся и не подтверждается автоматически.
    /// </summary>
    public static void InitializeConsentState()
    {
        if (initialized)
            return;

        initialized = true;

        LoadState();
        ApplyToSdks();
    }

    private static void LoadState()
    {
        int storedTermsVersion =
            StoredConsentTermsVersion;

        AgeCategory age = CurrentAgeCategory;

        bool analyticsKeyExists =
            PlayerPrefs.HasKey(AnalyticsConsentKey);

        bool adsKeyExists =
            PlayerPrefs.HasKey(AdsConsentKey);

        /*
         * Решение действительно только при совпадении версии
         * существенных условий, наличии обоих значений, отсутствии
         * противоречий в метаданных согласий и действующей возрастной
         * категории. Для категорий Minor и Unknown необязательная
         * обработка запрещена, поэтому согласие не может быть
         * действующим. Любые повреждённые/отсутствующие данные
         * трактуются как отсутствие решения — согласие никогда
         * не включается по умолчанию.
         */
        bool metadataConsistent =
            IsConsentMetadataConsistent(
                AnalyticsConsentKey,
                AnalyticsConsentVersionKey,
                AnalyticsDecisionKey) &&
            IsConsentMetadataConsistent(
                AdsConsentKey,
                AdsConsentVersionKey,
                AdsDecisionKey);

        bool ageAllowsOptionalProcessing =
            age == AgeCategory.Adult &&
            StoredConsentAgeCategory == AgeCategory.Adult;

        hasDecision =
            storedTermsVersion == ConsentTermsVersion &&
            ageAllowsOptionalProcessing &&
            analyticsKeyExists &&
            adsKeyExists &&
            metadataConsistent;

        analyticsConsent =
            hasDecision &&
            PlayerPrefs.GetInt(AnalyticsConsentKey, 0) == 1;

        adsConsent =
            hasDecision &&
            PlayerPrefs.GetInt(AdsConsentKey, 0) == 1;

        Debug.Log("[Privacy] Consent state loaded");
        Debug.Log(
            "[Privacy] Age category: " + age);
        Debug.Log(
            "[Privacy] Documents version: " + DocumentsVersion +
            " (terms: " + ConsentTermsVersion + ")" +
            (storedTermsVersion > 0 &&
             storedTermsVersion != ConsentTermsVersion
                ? " (stored: " + storedTermsVersion +
                  ", decision outdated — new decision required)"
                : string.Empty));

        if (age != AgeCategory.Adult)
        {
            Debug.Log(
                "[Privacy] Optional SDKs disabled: age category is " +
                age);
        }

        if (!metadataConsistent)
        {
            Debug.LogWarning(
                "[Privacy] Consent metadata is inconsistent; " +
                "decision ignored");
        }

        Debug.Log(
            "[Privacy] Analytics consent: " +
            (analyticsConsent ? "true" : "false") +
            " (decision: " + DescribeStoredDecision(
                AnalyticsDecisionKey, AnalyticsConsentKey) +
            ", version: " + AnalyticsConsentVersion +
            ", source: " + DescribeStoredSource(
                AnalyticsConsentSourceKey) + ")");
        Debug.Log(
            "[Privacy] Ads consent: " +
            (adsConsent ? "true" : "false") +
            " (decision: " + DescribeStoredDecision(
                AdsDecisionKey, AdsConsentKey) +
            ", version: " + AdsConsentVersion +
            ", source: " + DescribeStoredSource(
                AdsConsentSourceKey) + ")");

        bool legacyConsent =
            PlayerPrefs.GetInt(LegacyConsentKey, 0) == 1;

        if (!hasDecision && legacyConsent)
        {
            /*
             * Старое согласие было общим и относилось к прошлой версии
             * документов. Оно не даёт прав ни аналитике, ни рекламе,
             * но сохраняется в PlayerPrefs как историческая запись.
             */
            Debug.Log(
                "[Privacy] Legacy consent found but ignored; " +
                "a new decision is required");
        }
    }

    /*
     * Если метаданные согласия существуют, они не должны противоречить
     * сохранённому значению. Отсутствие метаданных не блокирует решение
     * (совместимость с записями без расширенных полей), но любое
     * противоречие — основание считать решение недействительным.
     */
    private static bool IsConsentMetadataConsistent(
        string valueKey,
        string versionKey,
        string decisionKey)
    {
        if (PlayerPrefs.HasKey(versionKey) &&
            PlayerPrefs.GetInt(versionKey, 0) != ConsentTermsVersion)
        {
            return false;
        }

        if (!PlayerPrefs.HasKey(decisionKey))
            return true;

        string decision =
            PlayerPrefs.GetString(decisionKey, string.Empty);

        bool granted =
            PlayerPrefs.GetInt(valueKey, 0) == 1;

        if (decision == DecisionGranted)
            return granted;

        if (decision == DecisionDeclined)
            return !granted;

        return false;
    }

    private static void ApplyToSdks()
    {
        if (sdksApplied)
            return;

        sdksApplied = true;

        bool analytics = hasDecision && analyticsConsent;
        bool ads = hasDecision && adsConsent;

        AppMetricaBootstrap.ApplyAnalyticsConsent(analytics);

        ApplyAdsConsent(ads, notifyManager: false);
    }

    // =========================================================
    // ПУБЛИЧНОЕ API
    // =========================================================

    /// <summary>
    /// Сохраняет решение пользователя по обоим направлениям.
    /// Вызывается только после явного нажатия кнопки сохранения.
    ///
    /// Даты принятия не перезаписываются, если значение не менялось.
    /// При отзыве фиксируется дата изменения, при повторном принятии —
    /// новое время принятия.
    /// </summary>
    public static void SaveDecision(
        bool allowAnalytics,
        bool allowAds,
        ConsentSource source = ConsentSource.Settings)
    {
        InitializeConsentState();

        if (CurrentAgeCategory != AgeCategory.Adult)
        {
            /*
             * Для категорий Minor и Unknown решения по необязательным
             * согласиям не принимаются и не записываются.
             */
            Debug.LogWarning(
                "[Privacy] Consent decision ignored: age category is " +
                CurrentAgeCategory);

            return;
        }

        bool previousDecisionValid = hasDecision;
        bool previousAnalytics =
            previousDecisionValid && analyticsConsent;
        bool previousAds =
            previousDecisionValid && adsConsent;

        string timestamp = DateTime.UtcNow.ToString("o");
        string sourceText = DescribeSource(source);

        WriteConsent(
            AnalyticsConsentKey,
            AnalyticsConsentDateKey,
            AnalyticsConsentVersionKey,
            AnalyticsDecisionKey,
            AnalyticsConsentSourceKey,
            AnalyticsConsentChangedDateKey,
            "analytics",
            allowAnalytics,
            previousAnalytics,
            previousDecisionValid,
            timestamp,
            sourceText);

        WriteConsent(
            AdsConsentKey,
            AdsConsentDateKey,
            AdsConsentVersionKey,
            AdsDecisionKey,
            AdsConsentSourceKey,
            AdsConsentChangedDateKey,
            "ads",
            allowAds,
            previousAds,
            previousDecisionValid,
            timestamp,
            sourceText);

        /*
         * Версии записываются только вместе с действующим решением.
         * Иначе PlayerPrefs содержал бы версию документов без решения.
         */
        PlayerPrefs.SetInt(
            ConsentVersionKey,
            DocumentsVersion);

        PlayerPrefs.SetInt(
            ConsentTermsVersionKey,
            ConsentTermsVersion);

        PlayerPrefs.SetInt(
            ConsentAgeCategoryKey,
            (int)AgeCategory.Adult);

        PlayerPrefs.Save();

        analyticsConsent = allowAnalytics;
        adsConsent = allowAds;
        hasDecision = true;

        Debug.Log(
            "[Privacy] Decision saved: analytics=" +
            (allowAnalytics ? "true" : "false") +
            ", ads=" +
            (allowAds ? "true" : "false") +
            ", version=" + DocumentsVersion +
            ", source=" + sourceText);

        AppMetricaBootstrap.ApplyAnalyticsConsent(allowAnalytics);

        /*
         * Рекламному менеджеру сообщаем только о фактическом изменении:
         * повторное сохранение того же значения не должно запускать
         * повторную инициализацию/загрузку рекламы.
         */
        ApplyAdsConsent(
            allowAds,
            notifyManager:
                !previousDecisionValid ||
                previousAds != allowAds);
    }

    public static void SetAnalyticsConsent(bool value)
    {
        InitializeConsentState();
        SaveDecision(
            value,
            hasDecision && adsConsent,
            ConsentSource.Settings);
    }

    public static void SetAdsConsent(bool value)
    {
        InitializeConsentState();
        SaveDecision(
            hasDecision && analyticsConsent,
            value,
            ConsentSource.Settings);
    }

    public static void RevokeAnalyticsConsent()
    {
        SetAnalyticsConsent(false);
    }

    public static void RevokeAdsConsent()
    {
        SetAdsConsent(false);
    }

    public static void RevokeAllConsent()
    {
        SaveDecision(false, false, ConsentSource.Settings);
    }

    /// <summary>
    /// Сохраняет локальную возрастную категорию.
    /// Любое изменение категории делает прежние решения по согласиям
    /// недействительными. При переходе в Minor действующие согласия
    /// принудительно отзываются; при переходе в Adult согласия
    /// не восстанавливаются и требуют нового решения пользователя.
    /// </summary>
    public static void SetAgeCategory(AgeCategory category)
    {
        InitializeConsentState();

        AgeCategory previous = CurrentAgeCategory;

        if (previous == category)
            return;

        bool previousDecisionValid = hasDecision;
        bool previousAnalytics =
            previousDecisionValid && analyticsConsent;
        bool previousAds =
            previousDecisionValid && adsConsent;

        PlayerPrefs.SetInt(AgeCategoryKey, (int)category);

        /*
         * Решение больше не действует ни при каком изменении категории:
         * после возврата в Adult согласия не должны «включаться» сами.
         */
        PlayerPrefs.DeleteKey(ConsentAgeCategoryKey);

        if (category == AgeCategory.Minor)
        {
            if (previousAnalytics || previousAds)
            {
                ForceRevokeActiveConsents(
                    previousAnalytics,
                    previousAds);
            }
            else
            {
                /*
                 * Даже без действующего решения в хранилище не должно
                 * оставаться разрешающих значений.
                 */
                PlayerPrefs.SetInt(AnalyticsConsentKey, 0);
                PlayerPrefs.SetInt(AdsConsentKey, 0);
            }
        }

        PlayerPrefs.Save();

        /*
         * Перечитываем состояние и применяем к SDK без повторной
         * активации: для категории Minor оба направления запрещены.
         */
        initialized = false;
        sdksApplied = false;
        hasDecision = false;
        analyticsConsent = false;
        adsConsent = false;

        InitializeConsentState();

        if (RewardedAdsManager3D.Instance != null)
        {
            RewardedAdsManager3D.Instance
                .OnAdsConsentChanged(false);
        }

        Debug.Log(
            "[Privacy] Age category changed: " +
            previous + " -> " + category);
    }

    /*
     * Принудительный отзыв действующих согласий при изменении
     * возрастной категории. Записи фиксируются в локальном журнале
     * с источником age_change.
     */
    private static void ForceRevokeActiveConsents(
        bool previousAnalytics,
        bool previousAds)
    {
        string timestamp = DateTime.UtcNow.ToString("o");

        WriteConsent(
            AnalyticsConsentKey,
            AnalyticsConsentDateKey,
            AnalyticsConsentVersionKey,
            AnalyticsDecisionKey,
            AnalyticsConsentSourceKey,
            AnalyticsConsentChangedDateKey,
            "analytics",
            false,
            previousAnalytics,
            true,
            timestamp,
            SourceAgeChange);

        WriteConsent(
            AdsConsentKey,
            AdsConsentDateKey,
            AdsConsentVersionKey,
            AdsDecisionKey,
            AdsConsentSourceKey,
            AdsConsentChangedDateKey,
            "ads",
            false,
            previousAds,
            true,
            timestamp,
            SourceAgeChange);

        PlayerPrefs.SetInt(
            ConsentVersionKey,
            DocumentsVersion);

        PlayerPrefs.SetInt(
            ConsentTermsVersionKey,
            ConsentTermsVersion);
    }

    // =========================================================
    // ВНУТРЕННЕЕ
    // =========================================================

    /// <summary>
    /// Записывает решение по одному согласию.
    /// Возвращает true, если решение фактически изменилось.
    /// </summary>
    private static bool WriteConsent(
        string valueKey,
        string dateKey,
        string versionKey,
        string decisionKey,
        string sourceKey,
        string changedDateKey,
        string consentName,
        bool value,
        bool previousValue,
        bool previousDecisionValid,
        string timestamp,
        string sourceText)
    {
        /*
         * Новое решение фиксируется, если действующего решения текущей
         * версии не было, либо если значение изменилось. Отказ — такое же
         * решение, но не согласие.
         */
        bool changed =
            !previousDecisionValid ||
            previousValue != value;

        PlayerPrefs.SetInt(valueKey, value ? 1 : 0);

        /*
         * Версия согласия и явное значение решения обновляются при каждой
         * записи решения: они описывают действующее решение, а не историю.
         */
        PlayerPrefs.SetInt(versionKey, ConsentTermsVersion);
        PlayerPrefs.SetString(
            decisionKey,
            value ? DecisionGranted : DecisionDeclined);

        if (!changed)
        {
            /*
             * Пользователь не менял это решение: дата принятия,
             * дата изменения, источник и журнал остаются прежними.
             */
            return false;
        }

        PlayerPrefs.SetString(sourceKey, sourceText);
        PlayerPrefs.SetString(changedDateKey, timestamp);

        /*
         * Дата принятия перезаписывается только при выдаче согласия.
         * При отзыве сохраняется время последнего принятия (история),
         * а время отзыва фиксируется отдельным ключом.
         */
        if (value)
            PlayerPrefs.SetString(dateKey, timestamp);

        AppendJournalEntry(
            consentName,
            value ? DecisionGranted : DecisionDeclined,
            timestamp,
            sourceText);

        Debug.Log(
            "[Privacy] " + consentName + " decision changed: " +
            (value ? DecisionGranted : DecisionDeclined) +
            " (" + sourceText + ", version "
            + DocumentsVersion + ")");

        return true;
    }

    /// <summary>
    /// Отключает встроенную в Yandex Mobile Ads отчётность рекламного SDK
    /// в AppMetrica (собственный AppMetrica library adapter рекламного SDK).
    ///
    /// Это НЕ управление AppMetrica приложения:
    ///  * AppMetrica приложения активируется только через
    ///    AppMetricaBootstrap и только при аналитическом согласии;
    ///  * здесь отключается встроенная отчётность рекламного SDK.
    /// Метод `setAppAdAnalyticsReporting` присутствует в
    /// Yandex Mobile Ads Android 8.5.0 (проверено по составу AAR).
    /// Манифест дополнительно содержит
    /// com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED=false.
    /// Метод не отключает загрузку и показ рекламы.
    /// </summary>
    private static void DisableYandexAdAnalyticsReporter()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var yandexAds =
                new AndroidJavaClass(
                    "com.yandex.mobile.ads.common.YandexAds"))
            {
                yandexAds.CallStatic(
                    "setAppAdAnalyticsReporting",
                    false);
            }

            Debug.Log(
                "[Privacy] Yandex ad SDK analytics reporter disabled");
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[Privacy] Failed to disable Yandex ad SDK " +
                "analytics reporter: " + exception);
        }
#endif
    }

    /// <summary>
    /// Подготавливает рекламный SDK Yandex Mobile Ads к работе:
    /// выставляет privacy-настройки до первого рекламного запроса.
    ///
    /// Вызывается из RewardedAdsManager3D непосредственно перед созданием
    /// RewardedAdLoader / первым запросом рекламы. Для Unknown, Minor и
    /// Adult без действующего рекламного согласия метод ничего не делает
    /// и не трогает классы Yandex SDK.
    /// </summary>
    public static void PrepareYandexAdsSdkForUse()
    {
        InitializeConsentState();

        if (CurrentAgeCategory != AgeCategory.Adult ||
            !HasAdsConsent)
        {
            Debug.LogWarning(
                "[Privacy] Yandex SDK preparation blocked: " +
                "age=" + CurrentAgeCategory +
                ", adsConsent=" +
                (hasDecision && adsConsent));

            return;
        }

        ApplyYandexAdsPrivacy(true);
    }

    /*
     * Передаёт privacy-настройки рекламному SDK Yandex Mobile Ads.
     *
     * Один раз (перед первым использованием SDK) отключается встроенная
     * AppMetrica-отчётность рекламного SDK, затем выставляется
     * SetUserConsent. Автоматическая инициализация Yandex SDK отключена
     * в AndroidManifest.xml, поэтому SDK инициализируется только перед
     * первым рекламным запросом — уже после этого вызова.
     *
     * В редакторе выставляется только диагностический флаг.
     */
    private static void ApplyYandexAdsPrivacy(bool consent)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!IsYandexAdsPrivacyApplied)
        {
            DisableYandexAdAnalyticsReporter();
        }

        try
        {
            YandexMobileAds.YandexAds.SetUserConsent(consent);
            Debug.Log(
                "[Privacy] Yandex privacy applied: consent=" +
                (consent ? "true" : "false"));
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[Privacy] Failed to apply Yandex privacy: " +
                exception);
        }
#else
        Debug.Log(
            "[Privacy] Yandex privacy applied (editor stub): consent=" +
            (consent ? "true" : "false"));
#endif

        IsYandexAdsPrivacyApplied = true;
    }

    /*
     * Применяет состояние рекламного согласия к SDK.
     *
     * До первого явного рекламного согласия (Adult + adsConsent=true)
     * приложение не трогает Yandex SDK вообще: ни SetUserConsent,
     * ни setAppAdAnalyticsReporting, ни загрузчики. Это возможно, потому
     * что автоматическая инициализация Yandex SDK отключена в манифесте,
     * а privacy-настройки передаются до первого запроса рекламы.
     *
     * Если SDK уже использовался в этой сессии (повторное согласие или
     * отзыв), privacy-состояние обновляется явно.
     */
    private static void ApplyAdsConsent(
        bool value,
        bool notifyManager)
    {
        bool canUseOptionalAds =
            CurrentAgeCategory == AgeCategory.Adult &&
            hasDecision &&
            adsConsent;

        if (value && canUseOptionalAds)
        {
            ApplyYandexAdsPrivacy(true);
        }
        else if (IsYandexAdsPrivacyApplied)
        {
            ApplyYandexAdsPrivacy(false);
        }
        else
        {
            Debug.Log(
                "[Privacy] Yandex SDK is not engaged before ads consent");
        }

        if (notifyManager &&
            RewardedAdsManager3D.Instance != null)
        {
            RewardedAdsManager3D.Instance
                .OnAdsConsentChanged(value);
        }
    }

    // =========================================================
    // ЛОКАЛЬНЫЙ ЖУРНАЛ
    // =========================================================

    [Serializable]
    private class ConsentJournalEntry
    {
        public string timestamp;
        public string consent;
        public string decision;
        public int version;
        public string source;
    }

    [Serializable]
    private class ConsentJournalData
    {
        public List<ConsentJournalEntry> entries =
            new List<ConsentJournalEntry>();
    }

    private static void AppendJournalEntry(
        string consentName,
        string decision,
        string timestamp,
        string sourceText)
    {
        ConsentJournalData data = LoadJournal();

        data.entries.Add(
            new ConsentJournalEntry
            {
                timestamp = timestamp,
                consent = consentName,
                decision = decision,
                version = DocumentsVersion,
                source = sourceText
            });

        while (data.entries.Count > MaxJournalEntries)
            data.entries.RemoveAt(0);

        PlayerPrefs.SetString(
            ConsentJournalKey,
            JsonUtility.ToJson(data));
    }

    private static ConsentJournalData LoadJournal()
    {
        string raw = PlayerPrefs.GetString(
            ConsentJournalKey,
            string.Empty);

        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                ConsentJournalData parsed =
                    JsonUtility.FromJson<ConsentJournalData>(raw);

                if (parsed != null &&
                    parsed.entries != null)
                {
                    return parsed;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[Privacy] Consent journal is corrupted and " +
                    "will be restarted: " + exception.Message);
            }
        }

        return new ConsentJournalData();
    }

    // =========================================================
    // ХЕЛПЕРЫ
    // =========================================================

    private static string DescribeSource(ConsentSource source)
    {
        switch (source)
        {
            case ConsentSource.FirstRun:
                return SourceFirstRun;

            case ConsentSource.Settings:
                return SourceSettings;

            case ConsentSource.AgeChange:
                return SourceAgeChange;

            default:
                return SourceSettings;
        }
    }

    private static ConsentSource ParseSource(string value)
    {
        if (value == SourceFirstRun)
            return ConsentSource.FirstRun;

        if (value == SourceSettings)
            return ConsentSource.Settings;

        if (value == SourceAgeChange)
            return ConsentSource.AgeChange;

        return ConsentSource.Unspecified;
    }

    private static string DescribeStoredDecision(
        string decisionKey,
        string valueKey)
    {
        string decision =
            PlayerPrefs.GetString(decisionKey, string.Empty);

        if (!string.IsNullOrEmpty(decision))
            return decision;

        return PlayerPrefs.GetInt(valueKey, 0) == 1
            ? DecisionGranted
            : DecisionDeclined;
    }

    private static string DescribeStoredSource(string sourceKey)
    {
        string source =
            PlayerPrefs.GetString(sourceKey, string.Empty);

        return string.IsNullOrEmpty(source) ? "unknown" : source;
    }
}
