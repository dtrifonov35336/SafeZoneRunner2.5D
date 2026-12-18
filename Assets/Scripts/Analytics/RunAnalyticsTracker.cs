using System;
using UnityEngine;

/// <summary>
/// Runtime-обёртка RunAnalyticsState: читает фактические значения HUD и
/// RunManager, но не содержит собственной бизнес-логики начисления.
///
/// Один забег = один run_started и максимум один run_finished. Обучающий
/// забег в аналитику обычных забегов не входит: RunManager сначала
/// запускает проверку через кадр, не запущен ли SafeZoneTutorialManager3D;
/// для обучающего забега состояние подавляется до run_started.
/// </summary>
public static class RunAnalyticsTracker
{
    private static RunAnalyticsState state;
    private static RunManager runManager;
    private static float startedAtRealtime;

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        ResetForTests();
    }

    /// <summary>Сброс статического состояния (тесты, отключённый Domain Reload).</summary>
    public static void ResetForTests()
    {
        state = null;
        runManager = null;
        startedAtRealtime = 0f;
    }

    public static bool IsRunActive
    {
        get { return state != null && state.IsActive; }
    }

    public static int RevivesUsed
    {
        get { return state == null ? 0 : state.RevivesUsed; }
    }

    public static int NextReviveIndex
    {
        get { return RevivesUsed + 1; }
    }

    public static string CurrentGameMode
    {
        get
        {
            RunManager manager = runManager;

            if (manager != null)
            {
                return manager.infiniteRun
                    ? AnalyticsValues.GameModeInfinite
                    : AnalyticsValues.GameModeShelter;
            }

            return PlayerPrefs.GetInt("RunMode_Infinite", 0) == 1
                ? AnalyticsValues.GameModeInfinite
                : AnalyticsValues.GameModeShelter;
        }
    }

    /// <summary>
    /// Начинает попытку забега, но откладывает run_started до проверки
    /// обучающего режима (ConfirmRunStarted вызывается из RunManager).
    /// </summary>
    public static void BeginRun(RunManager manager)
    {
        if (manager == null)
            return;

        runManager = manager;
        startedAtRealtime = Time.realtimeSinceStartup;

        string characterId =
            ProfileManager.GetSelectedCharacterId();

        int characterLevel = 0;

        if (!string.IsNullOrWhiteSpace(characterId))
        {
            characterLevel = ProfileManager.GetLevel(characterId);
        }

        int equipmentLevel = GetEquipmentLevel(characterId);

        state = new RunAnalyticsState(Emit);
        state.Begin(
            Guid.NewGuid().ToString("N"),
            manager.infiniteRun
                ? AnalyticsValues.GameModeInfinite
                : AnalyticsValues.GameModeShelter,
            characterId,
            characterLevel,
            equipmentLevel,
            AppMetricaBootstrap.CurrentSessionNumber);
    }

    /// <summary>Подтверждает обычный забег и отправляет run_started.</summary>
    public static void ConfirmRunStarted()
    {
        if (state != null)
            state.ConfirmStarted();
    }

    /// <summary>Отменяет аналитику обучающего забега до run_started.</summary>
    public static void SuppressAsTutorial()
    {
        if (state != null)
            state.SuppressAsTutorial();
    }

    public static bool RecordCoins(int amount, string source)
    {
        if (state == null)
            return false;

        return state.RecordCoins(
            amount,
            source,
            CurrentDistance());
    }

    public static bool RecordCrystals(int amount, string source)
    {
        if (state == null)
            return false;

        return state.RecordCrystals(
            amount,
            source,
            CurrentDistance());
    }

    public static bool RecordRescued(int count)
    {
        if (state == null)
            return false;

        return state.RecordRescued(count, CurrentDistance());
    }

    public static void RecordPersonLost()
    {
        if (state != null)
            state.RecordPersonLost();
    }

    public static bool RecordRevive()
    {
        if (state == null)
            return false;

        return state.RecordRevive();
    }

    public static bool RecordUpgradePurchased()
    {
        if (state == null)
            return false;

        return state.RecordUpgradePurchased();
    }

    public static void NotifyDefeat()
    {
        if (state != null)
            state.NotifyDefeat();
    }

    public static bool FinishVictory()
    {
        if (state == null || !state.IsActive)
            return false;

        bool finished = state.FinishVictory(
            CurrentDistance(),
            CurrentDuration());

        if (finished)
            runManager = null;

        return finished;
    }

    public static bool FinishDefeat()
    {
        if (state == null || !state.IsActive)
            return false;

        bool finished = state.FinishDefeat(
            CurrentDistance(),
            CurrentDuration());

        if (finished)
            runManager = null;

        return finished;
    }

    /// <summary>Досрочный выход: пауза → меню/рестарт.</summary>
    public static bool FinishAbandoned()
    {
        if (state == null || !state.IsActive)
            return false;

        bool finished = state.FinishAbandoned(
            CurrentDistance(),
            CurrentDuration());

        if (finished)
            runManager = null;

        return finished;
    }

    /// <summary>
    /// Закрытие приложения. Если забег уже проигран и ждёт экран
    /// результатов/возрождения, фиксируем поражение, иначе — досрочное
    /// завершение. OnApplicationQuit на Android не гарантируется системой.
    /// </summary>
    public static void FinishOnQuit()
    {
        if (state == null || !state.IsActive)
            return;

        if (state.IsDefeatPending)
            FinishDefeat();
        else
            FinishAbandoned();
    }

    private static void Emit(
        string eventName,
        AnalyticsPayload payload)
    {
        AppMetricaBootstrap.SendGameEvent(eventName, payload);
    }

    private static int CurrentDistance()
    {
        try
        {
            HUDManager hud = HUDManager.Instance;

            if (hud != null)
            {
                return Mathf.Max(
                    0,
                    Mathf.RoundToInt(hud.GetDistance()));
            }
        }
        catch (Exception)
        {
            // Аналитика не должна влиять на забег.
        }

        return 0;
    }

    private static double CurrentDuration()
    {
        try
        {
            RunManager manager = runManager;

            if (manager != null)
            {
                float runTime = manager.GetRunTime();

                if (runTime >= 0f)
                    return runTime;
            }
        }
        catch (Exception)
        {
            // Ниже используется запасной расчёт по реальному времени.
        }

        return Math.Max(
            0d,
            (double)(Time.realtimeSinceStartup - startedAtRealtime));
    }

    /*
     * Суммарный уровень снаряжения выбранного персонажа:
     * сумма целых уровней шести слотов (0..30). Прогресс внутри уровня
     * (стадии) намеренно не учитывается, чтобы equipment_level был
     * стабильным и сопоставимым между забегами.
     */
    private static int GetEquipmentLevel(string characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId))
            return 0;

        string[] equipmentIds =
        {
            "medkit",
            "radio",
            "flashlight",
            "backpack",
            "armor",
            "booster"
        };

        int total = 0;

        for (int i = 0; i < equipmentIds.Length; i++)
        {
            int stages = UpgradeProgression.GetEquipmentStages(
                equipmentIds[i],
                characterId,
                5);

            total += UpgradeProgression.GetLevel(stages, 5);
        }

        return total;
    }
}
