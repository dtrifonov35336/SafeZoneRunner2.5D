/// <summary>
/// Единый словарь событий и параметров Safe Zone Runner.
///
/// Здесь только строковые константы: имена событий и ключи параметров
/// не должны собираться вручную в игровом коде. Все значения — snake_case,
/// а для ограниченных множеств (режимы, результаты, placement) используйте
/// константы из AnalyticsValues.
/// </summary>
public static class AnalyticsEvents
{
    // Игровой цикл и ресурсы.
    public const string GameStarted = "game_started";
    public const string RunStarted = "run_started";
    public const string RunFinished = "run_finished";
    public const string CoinsCollected = "coins_collected";
    public const string CrystalsCollected = "crystals_collected";
    public const string RescuedPersonCollected = "rescued_person_collected";
    public const string UpgradePurchased = "upgrade_purchased";

    // Достижения, обучение и ежедневные награды.
    public const string AchievementUnlocked = "achievement_unlocked";
    public const string AchievementClaimed = "achievement_claimed";
    public const string TutorialCompleted = "tutorial_completed";
    public const string TutorialSkipped = "tutorial_skipped";
    public const string DailyRewardClaimed = "daily_reward_claimed";

    // Магазин и RuStore Pay.
    public const string ShopOpened = "shop_opened";
    public const string PurchaseStarted = "purchase_started";
    public const string PurchaseSucceeded = "purchase_succeeded";
    public const string PurchaseFailed = "purchase_failed";
    public const string PurchaseCancelled = "purchase_cancelled";

    // Реклама и возрождение.
    public const string RewardedAdRequested = "rewarded_ad_requested";
    public const string RewardedAdLoaded = "rewarded_ad_loaded";
    public const string RewardedAdLoadFailed = "rewarded_ad_load_failed";
    public const string RewardedAdShowRequested = "rewarded_ad_show_requested";
    public const string RewardedAdShown = "rewarded_ad_shown";
    public const string RewardedAdClicked = "rewarded_ad_clicked";
    public const string RewardedAdImpression = "rewarded_ad_impression";
    public const string RewardedAdCompleted = "rewarded_ad_completed";
    public const string RewardedAdDismissed = "rewarded_ad_dismissed";
    public const string RewardedAdFailed = "rewarded_ad_failed";
    public const string RewardedAdNotConfigured = "rewarded_ad_not_configured";
    public const string RewardedAdUnavailable = "rewarded_ad_unavailable";
    public const string RewardGranted = "reward_granted";
    public const string RewardedCoinsGranted = "rewarded_coins_granted";
    public const string ReviveAttempted = "revive_attempted";
    public const string ReviveCompleted = "revive_completed";
    public const string ReviveFailed = "revive_failed";
}

/// <summary>Ключи параметров. Имена фиксированы, чтобы отчёты не расползались.</summary>
public static class AnalyticsParams
{
    public const string AdFormat = "ad_format";
    public const string AdNetwork = "ad_network";
    public const string AdUnitId = "ad_unit_id";
    public const string Amount = "amount";
    public const string AttemptNumber = "attempt_number";
    public const string CharacterId = "character_id";
    public const string CharacterLevel = "character_level";
    public const string CoinsCollected = "coins_collected";
    public const string CoinsSpent = "coins_spent";
    public const string CompletionStatus = "completion_status";
    public const string CooldownSeconds = "cooldown_seconds";
    public const string Cost = "cost";
    public const string CrystalsCollected = "crystals_collected";
    public const string CrystalsSpent = "crystals_spent";
    public const string Currency = "currency";
    public const string CurrencySpent = "currency_spent";
    public const string CurrencyType = "currency_type";
    public const string Day = "day";
    public const string DistanceBand = "distance_band";
    public const string DistanceMeters = "distance_m";
    public const string DurationSeconds = "duration_sec";
    public const string EquipmentLevel = "equipment_level";
    public const string ErrorCode = "error_code";
    public const string ErrorType = "error_type";
    public const string GameMode = "game_mode";
    public const string Level = "level";
    public const string LoadTrigger = "load_trigger";
    /* Устаревшие имена параметров run_*: оставлены для совместимости. */
    public const string LegacyCoins = "coins";
    public const string LegacyMissed = "missed";
    public const string LegacyMode = "mode";
    public const string LegacyRescued = "rescued";
    public const string PaymentProvider = "payment_provider";
    public const string PeopleLost = "people_lost";
    public const string PeopleRescued = "people_rescued";
    public const string Placement = "placement";
    public const string Price = "price";
    public const string PriceSource = "price_source";
    public const string ProductId = "product_id";
    public const string PurchaseId = "purchase_id";
    public const string PurchaseSource = "purchase_source";
    public const string PurchaseStatus = "purchase_status";
    public const string Quantity = "quantity";
    public const string Result = "result";
    public const string RewardAmount = "reward_amount";
    public const string RewardType = "reward_type";
    public const string Rewarded = "rewarded";
    public const string ReviveIndex = "revive_index";
    public const string RevivesUsed = "revives_used";
    public const string RunId = "run_id";
    public const string Sandbox = "sandbox";
    public const string SessionNumber = "session_number";
    public const string Source = "source";
    public const string Stage = "stage";
    public const string IsLoaded = "is_loaded";
    public const string StreakDay = "streak_day";
    public const string TutorialId = "tutorial_id";
    public const string TutorialType = "tutorial_type";
    public const string TutorialVersion = "tutorial_version";
    public const string UpgradesPurchased = "upgrades_purchased";
    public const string UpgradeId = "upgrade_id";
    public const string UpgradeLevel = "upgrade_level";
    public const string UpgradeStage = "upgrade_stage";
    public const string UpgradeType = "upgrade_type";
    public const string AchievementCategory = "achievement_category";
    public const string AchievementId = "achievement_id";
    public const string Method = "method";
    public const string Reason = "reason";
}

/// <summary>Ограниченные значения параметров и версия схемы обучения.</summary>
public static class AnalyticsValues
{
    public const string GameModeShelter = "shelter";
    public const string GameModeInfinite = "infinite";

    public const string ResultVictory = "victory";
    public const string ResultDefeat = "defeat";
    public const string ResultAbandoned = "abandoned";

    public const string PurchaseStatusStarted = "started";
    public const string PurchaseStatusSucceeded = "succeeded";
    public const string PurchaseStatusFailed = "failed";
    public const string PurchaseStatusCancelled = "cancelled";

    public const string PaymentProviderRuStorePay = "rustore_pay";
    public const string SandboxNotAvailable = "unknown";

    public const string PriceSourcePurchase = "purchase";
    public const string PriceSourceCatalog = "catalog";
    public const string PriceSourceUnavailable = "unavailable";

    public const string AdNetworkYandex = "yandex";
    public const string AdFormatRewarded = "rewarded";
    public const string PlacementPreload = "preload";
    public const string PlacementRevive = "revive";
    public const string PlacementShopCoins = "shop_coins";

    public const string LoadTriggerStartup = "startup";
    public const string LoadTriggerAfterShow = "after_show";
    public const string LoadTriggerReviveRetry = "revive_retry";
    public const string LoadTriggerShopRetry = "shop_retry";
    /*
     * Дополнительный реальный сценарий: первичная загрузка после выдачи
     * согласия на рекламу уже созданному менеджеру. Он не является
     * повтором действия игрока и не должен смешиваться с startup.
     */
    public const string LoadTriggerConsentGranted = "consent_granted";

    public const string RewardTypeCoins = "coins";
    public const string RewardTypeRevive = "revive";

    public const string TutorialTypeRun = "run";
    public const string TutorialTypeMainMenu = "main_menu";
    public const string TutorialTypeUpgrade = "upgrade";

    public const string CompletionCompleted = "completed";
    public const string CompletionSkipped = "skipped";

    public const string SourcePickup = "pickup";
    public const string SourceRescue = "rescue";
    public const string SourceDistanceReward = "distance_reward";
    public const string SourceRun = "run";

    public const string PurchaseSourceMainMenu = "main_menu";
    public const string PurchaseSourceTutorial = "tutorial";

    public const string ReviveMethodAd = "ad";
    public const string ReviveMethodCrystals = "crystals";

    public const string ErrorTypeLoadFailed = "load_failed";
    public const string ErrorTypeShowFailed = "show_failed";
    public const string ErrorTypeShowException = "show_exception";
    public const string ErrorTypeTimeout = "timeout";
    public const string ErrorTypeNotConfigured = "not_configured";
    public const string ErrorTypeNotLoaded = "not_loaded";
    public const string ErrorTypeManagerMissing = "manager_missing";
    public const string ErrorTypePaymentError = "payment_error";
    public const string ErrorTypeCancelled = "cancelled";
    public const string ErrorTypeSdkException = "sdk_exception";
    public const string ErrorTypeEmptyResult = "empty_result";
    public const string ErrorTypeProductMismatch = "product_mismatch";
    public const string ErrorTypeProductUnknown = "product_unknown";
    public const string ErrorTypeInsufficientBalance = "insufficient_balance";

    /*
     * Версия содержания обучения. Увеличивайте вместе с существенным
     * изменением сценария обучения, чтобы сравнивать воронки между версиями.
     */
    public const int TutorialVersion = 1;
}
