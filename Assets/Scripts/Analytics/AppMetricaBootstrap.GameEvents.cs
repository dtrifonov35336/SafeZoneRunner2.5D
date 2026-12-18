using System.Collections.Generic;

/// <summary>
/// Типизированные игровые события: улучшения, достижения, обучение,
/// ежедневные награды. Все они проходят общий гейт аналитики.
/// </summary>
public static partial class AppMetricaBootstrap
{
    private static readonly string[] UpgradeTypes =
    {
        "hangar",
        "equipment"
    };

    private static readonly string[] CurrencyTypes =
    {
        "coins",
        "crystals"
    };

    private static readonly string[] PurchaseSources =
    {
        AnalyticsValues.PurchaseSourceMainMenu,
        AnalyticsValues.PurchaseSourceTutorial,
        "in_run"
    };

    private static readonly string[] AchievementCategories =
    {
        "shelter",
        "infinite"
    };

    private static readonly string[] RewardTypes =
    {
        AnalyticsValues.RewardTypeCoins,
        AnalyticsValues.RewardTypeRevive,
        "item",
        "other"
    };

    private static readonly string[] TutorialTypes =
    {
        AnalyticsValues.TutorialTypeRun,
        AnalyticsValues.TutorialTypeMainMenu,
        AnalyticsValues.TutorialTypeUpgrade
    };

    private static readonly string[] GameModes =
    {
        AnalyticsValues.GameModeShelter,
        AnalyticsValues.GameModeInfinite
    };

    public static bool TrackShopOpened()
    {
        return SendGameEvent(
            AnalyticsEvents.ShopOpened,
            new AnalyticsPayload());
    }

    public static bool TrackUpgradePurchased(
        string upgradeType,
        string upgradeId,
        string characterId,
        int upgradeLevel,
        int upgradeStage,
        string currencyType,
        int currencySpent,
        string gameMode,
        string purchaseSource)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddChoice(
                AnalyticsParams.UpgradeType,
                upgradeType,
                UpgradeTypes)
            .AddString(
                AnalyticsParams.UpgradeId,
                upgradeId,
                64)
            .AddString(
                AnalyticsParams.CharacterId,
                characterId,
                64)
            .AddInt(
                AnalyticsParams.UpgradeLevel,
                upgradeLevel)
            .AddInt(
                AnalyticsParams.UpgradeStage,
                upgradeStage)
            .AddChoice(
                AnalyticsParams.CurrencyType,
                currencyType,
                CurrencyTypes)
            .AddInt(
                AnalyticsParams.CurrencySpent,
                currencySpent)
            .AddChoice(
                AnalyticsParams.GameMode,
                gameMode,
                GameModes)
            .AddChoice(
                AnalyticsParams.PurchaseSource,
                purchaseSource,
                PurchaseSources);

        /*
         * Совместимость с существующими отчётами upgrade_purchased:
         * level, stage и coins_spent остаются в payload до миграции
         * дашбордов на upgrade_level/upgrade_stage/currency_spent.
         */
        payload
            .AddInt(AnalyticsParams.Level, upgradeLevel)
            .AddInt(AnalyticsParams.Stage, upgradeStage);

        if (currencyType == "coins")
            payload.AddInt(AnalyticsParams.CoinsSpent, currencySpent);

        return SendGameEvent(
            AnalyticsEvents.UpgradePurchased,
            payload);
    }

    public static bool TrackAchievementUnlocked(
        string achievementId,
        string category,
        string rewardType,
        int rewardAmount)
    {
        return SendAchievementEvent(
            AnalyticsEvents.AchievementUnlocked,
            achievementId,
            category,
            rewardType,
            rewardAmount);
    }

    public static bool TrackAchievementClaimed(
        string achievementId,
        string category,
        string rewardType,
        int rewardAmount)
    {
        return SendAchievementEvent(
            AnalyticsEvents.AchievementClaimed,
            achievementId,
            category,
            rewardType,
            rewardAmount);
    }

    public static bool TrackTutorialCompleted(string tutorialType)
    {
        return TrackTutorialOutcome(
            AnalyticsEvents.TutorialCompleted,
            tutorialType,
            AnalyticsValues.CompletionCompleted);
    }

    public static bool TrackTutorialSkipped(string tutorialType)
    {
        return TrackTutorialOutcome(
            AnalyticsEvents.TutorialSkipped,
            tutorialType,
            AnalyticsValues.CompletionSkipped);
    }

    public static bool TrackDailyRewardClaimed(
        int rewardAmount,
        int dayNumber)
    {
        if (dayNumber < 1)
            dayNumber = 1;

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(
                AnalyticsParams.RewardType,
                AnalyticsValues.RewardTypeCoins)
            .AddInt(
                AnalyticsParams.RewardAmount,
                rewardAmount)
            .AddInt(
                AnalyticsParams.StreakDay,
                dayNumber)
            /*
             * day и coins — прежние имена для совместимости с уже
             * существовавшим daily_reward_claimed.
             */
            .AddInt(AnalyticsParams.Day, dayNumber)
            .AddInt("coins", rewardAmount);

        return SendGameEvent(
            AnalyticsEvents.DailyRewardClaimed,
            payload);
    }

    private static bool SendAchievementEvent(
        string eventName,
        string achievementId,
        string category,
        string rewardType,
        int rewardAmount)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(
                AnalyticsParams.AchievementId,
                achievementId,
                64)
            .AddChoice(
                AnalyticsParams.AchievementCategory,
                category,
                AchievementCategories)
            .AddChoice(
                AnalyticsParams.RewardType,
                rewardType,
                RewardTypes)
            .AddInt(
                AnalyticsParams.RewardAmount,
                rewardAmount);

        return SendGameEvent(eventName, payload);
    }

    private static bool TrackTutorialOutcome(
        string eventName,
        string tutorialType,
        string completionStatus)
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddChoice(
                AnalyticsParams.TutorialType,
                tutorialType,
                TutorialTypes)
            .AddInt(
                AnalyticsParams.TutorialVersion,
                AnalyticsValues.TutorialVersion)
            .AddString(
                AnalyticsParams.CompletionStatus,
                completionStatus)
            /*
             * tutorial_id — прежнее имя параметра для совместимости
             * существующих отчётов tutorial_*.
             */
            .AddString(
                AnalyticsParams.TutorialId,
                tutorialType,
                64);

        return SendGameEvent(eventName, payload);
    }
}
