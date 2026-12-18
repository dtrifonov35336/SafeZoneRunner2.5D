using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// Чистое состояние аналитики одного забега.
///
/// Класс не знает о Unity, PlayerPrefs и AppMetrica: он накапливает
/// фактические начисления, ограничивает частоту событий сбора ресурсов,
/// формирует payload'ы и гарантирует ровно один run_finished на попытку.
/// Runtime-обёртка RunAnalyticsTracker передаёт сюда фактические значения
/// HUD и получает события через колбэк emitter.
/// </summary>
public sealed class RunAnalyticsState
{
    public const int CoinFlushThreshold = 25;
    public const int CrystalFlushThreshold = 5;

    private static readonly string[] CoinSources =
    {
        AnalyticsValues.SourcePickup,
        AnalyticsValues.SourceRescue
    };

    private static readonly string[] CrystalSources =
    {
        AnalyticsValues.SourcePickup,
        AnalyticsValues.SourceDistanceReward
    };

    private static readonly string[] RunResults =
    {
        AnalyticsValues.ResultVictory,
        AnalyticsValues.ResultDefeat,
        AnalyticsValues.ResultAbandoned
    };

    private readonly Action<string, AnalyticsPayload> emit;

    private readonly Dictionary<string, int> pendingCoins =
        new Dictionary<string, int>(StringComparer.Ordinal);

    private readonly Dictionary<string, int> pendingCrystals =
        new Dictionary<string, int>(StringComparer.Ordinal);

    private int pendingRescued;

    private bool active;
    private bool started;
    private bool suppressed;
    private bool finished;
    private bool defeatPending;

    private string runId = string.Empty;
    private string gameMode = AnalyticsValues.GameModeShelter;
    private string characterId = string.Empty;
    private int characterLevel = -1;
    private int equipmentLevel = -1;
    private int sessionNumber;

    private int coinsCollected;
    private int crystalsCollected;
    private int peopleRescued;
    private int peopleLost;
    private int revivesUsed;
    private int upgradesPurchased;

    public RunAnalyticsState(Action<string, AnalyticsPayload> emit)
    {
        this.emit = emit;
    }

    public bool IsActive
    {
        get { return active; }
    }

    public bool IsStarted
    {
        get { return started; }
    }

    public bool IsSuppressedAsTutorial
    {
        get { return suppressed; }
    }

    public bool IsFinished
    {
        get { return finished; }
    }

    public bool IsDefeatPending
    {
        get { return defeatPending; }
    }

    public string RunId
    {
        get { return runId; }
    }

    public int CoinsCollected
    {
        get { return coinsCollected; }
    }

    public int CrystalsCollected
    {
        get { return crystalsCollected; }
    }

    public int PeopleRescued
    {
        get { return peopleRescued; }
    }

    public int PeopleLost
    {
        get { return peopleLost; }
    }

    public int RevivesUsed
    {
        get { return revivesUsed; }
    }

    public int UpgradesPurchased
    {
        get { return upgradesPurchased; }
    }

    /// <summary>
    /// Начинает новую попытку забега. run_started отправляется только
    /// после ConfirmStarted(): это даёт возможность отличить обучающий
    /// забег и не порождать осиротевший run_started.
    /// </summary>
    public void Begin(
        string newRunId,
        string mode,
        string newCharacterId,
        int newCharacterLevel,
        int newEquipmentLevel,
        int newSessionNumber)
    {
        active = true;
        started = false;
        suppressed = false;
        finished = false;
        defeatPending = false;

        pendingCoins.Clear();
        pendingCrystals.Clear();
        pendingRescued = 0;

        coinsCollected = 0;
        crystalsCollected = 0;
        peopleRescued = 0;
        peopleLost = 0;
        revivesUsed = 0;
        upgradesPurchased = 0;

        runId = string.IsNullOrWhiteSpace(newRunId)
            ? Guid.NewGuid().ToString("N")
            : newRunId.Trim();

        gameMode =
            mode == AnalyticsValues.GameModeInfinite
                ? AnalyticsValues.GameModeInfinite
                : AnalyticsValues.GameModeShelter;

        characterId = newCharacterId == null
            ? string.Empty
            : newCharacterId.Trim();

        characterLevel = newCharacterLevel;
        equipmentLevel = newEquipmentLevel;
        sessionNumber = newSessionNumber;
    }

    /// <summary>Подтверждает обычный (не обучающий) забег и шлёт run_started.</summary>
    public bool ConfirmStarted()
    {
        if (!active || suppressed || finished || started)
            return false;

        started = true;

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(AnalyticsParams.RunId, runId)
            .AddString(AnalyticsParams.GameMode, gameMode)
            /*
             * mode — прежнее имя game_mode для совместимости отчётов
             * run_started, существовавших до этой реализации.
             */
            .AddString(AnalyticsParams.LegacyMode, gameMode);

        if (characterId.Length > 0)
        {
            payload.AddString(
                AnalyticsParams.CharacterId,
                characterId);
        }

        if (characterLevel >= 0)
        {
            payload.AddInt(
                AnalyticsParams.CharacterLevel,
                characterLevel);
        }

        if (equipmentLevel >= 0)
        {
            payload.AddInt(
                AnalyticsParams.EquipmentLevel,
                equipmentLevel);
        }

        if (sessionNumber > 0)
        {
            payload.AddInt(
                AnalyticsParams.SessionNumber,
                sessionNumber);
        }

        Emit(AnalyticsEvents.RunStarted, payload);

        // На случай редких событий между Begin и Confirm (первый кадр).
        FlushPendingResources(0);
        return true;
    }

    /// <summary>
    /// Обучающий забег не учитывается как обычный: состояние очищается,
    /// ни run_started, ни run_finished, ни ресурсные события не уходят.
    /// </summary>
    public void SuppressAsTutorial()
    {
        if (!active || started || finished)
            return;

        active = false;
        suppressed = true;
        defeatPending = false;
        pendingCoins.Clear();
        pendingCrystals.Clear();
        pendingRescued = 0;
    }

    public bool RecordCoins(
        int amount,
        string source,
        int distanceMeters)
    {
        if (!active || finished || amount <= 0)
            return false;

        string normalizedSource = NormalizeSource(source, CoinSources);
        coinsCollected += amount;

        int pending;
        pendingCoins.TryGetValue(normalizedSource, out pending);
        pending += amount;
        pendingCoins[normalizedSource] = pending;

        if (started && pending >= CoinFlushThreshold)
            return FlushCoins(normalizedSource, distanceMeters);

        return false;
    }

    public bool RecordCrystals(
        int amount,
        string source,
        int distanceMeters)
    {
        if (!active || finished || amount <= 0)
            return false;

        string normalizedSource = NormalizeSource(
            source,
            CrystalSources);

        crystalsCollected += amount;

        int pending;
        pendingCrystals.TryGetValue(normalizedSource, out pending);
        pending += amount;
        pendingCrystals[normalizedSource] = pending;

        if (started && pending >= CrystalFlushThreshold)
            return FlushCrystals(normalizedSource, distanceMeters);

        return false;
    }

    public bool RecordRescued(
        int count,
        int distanceMeters)
    {
        if (!active || finished || count <= 0)
            return false;

        peopleRescued += count;

        if (!started)
        {
            pendingRescued += count;
            return false;
        }

        return EmitRescued(count, distanceMeters);
    }

    public void RecordPersonLost()
    {
        if (!active || finished)
            return;

        peopleLost++;
    }

    public bool RecordRevive()
    {
        if (!active || finished)
            return false;

        revivesUsed++;
        defeatPending = false;
        return true;
    }

    public bool RecordUpgradePurchased()
    {
        if (!active || finished)
            return false;

        upgradesPurchased++;
        return true;
    }

    public void NotifyDefeat()
    {
        if (!active || finished)
            return;

        defeatPending = true;
    }

    public bool FinishVictory(
        int distanceMeters,
        double durationSeconds)
    {
        return FinishCore(
            AnalyticsValues.ResultVictory,
            distanceMeters,
            durationSeconds);
    }

    public bool FinishDefeat(
        int distanceMeters,
        double durationSeconds)
    {
        return FinishCore(
            AnalyticsValues.ResultDefeat,
            distanceMeters,
            durationSeconds);
    }

    /// <summary>Досрочный выход (пауза → меню/рестарт или закрытие игры).</summary>
    public bool FinishAbandoned(
        int distanceMeters,
        double durationSeconds)
    {
        return FinishCore(
            AnalyticsValues.ResultAbandoned,
            distanceMeters,
            durationSeconds);
    }

    /// <summary>
    /// Принудительный flush при завершении забега. Возвращает число
    /// отправленных пакетов (0, если нечего отправлять).
    /// </summary>
    public int FlushPendingResources(int distanceMeters)
    {
        if (!started || suppressed)
            return 0;

        int sent = 0;

        if (pendingCoins.Count > 0)
        {
            List<string> sources =
                new List<string>(pendingCoins.Keys);

            for (int i = 0; i < sources.Count; i++)
            {
                if (FlushCoins(sources[i], distanceMeters))
                    sent++;
            }
        }

        if (pendingCrystals.Count > 0)
        {
            List<string> sources =
                new List<string>(pendingCrystals.Keys);

            for (int i = 0; i < sources.Count; i++)
            {
                if (FlushCrystals(sources[i], distanceMeters))
                    sent++;
            }
        }

        if (pendingRescued > 0)
        {
            int count = pendingRescued;
            pendingRescued = 0;

            if (EmitRescued(count, distanceMeters))
                sent++;
        }

        return sent;
    }

    /// <summary>
    /// Объединение количеств для отчётов без потери точности:
    /// 0-99, 100-249, 250-499, 500-999, 1000-1999, 2000-4999, 5000+.
    /// </summary>
    public static string GetDistanceBand(int distanceMeters)
    {
        if (distanceMeters < 0)
            distanceMeters = 0;

        if (distanceMeters < 100)
            return "0_99";

        if (distanceMeters < 250)
            return "100_249";

        if (distanceMeters < 500)
            return "250_499";

        if (distanceMeters < 1000)
            return "500_999";

        if (distanceMeters < 2000)
            return "1000_1999";

        if (distanceMeters < 5000)
            return "2000_4999";

        return "5000_plus";
    }

    private bool FinishCore(
        string result,
        int distanceMeters,
        double durationSeconds)
    {
        if (!active || finished || suppressed)
            return false;

        if (distanceMeters < 0)
            distanceMeters = 0;

        if (double.IsNaN(durationSeconds) ||
            double.IsInfinity(durationSeconds) ||
            durationSeconds < 0d)
        {
            durationSeconds = 0d;
        }

        if (!started)
            ConfirmStarted();

        FlushPendingResources(distanceMeters);

        decimal duration = Math.Round(
            (decimal)durationSeconds,
            1,
            MidpointRounding.AwayFromZero);

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString(AnalyticsParams.RunId, runId)
            .AddString(AnalyticsParams.GameMode, gameMode)
            .AddChoice(AnalyticsParams.Result, result, RunResults)
            .AddInt(AnalyticsParams.DistanceMeters, distanceMeters)
            .AddNumber(AnalyticsParams.DurationSeconds, duration)
            .AddInt(
                AnalyticsParams.CoinsCollected,
                coinsCollected)
            .AddInt(
                AnalyticsParams.CrystalsCollected,
                crystalsCollected)
            .AddInt(
                AnalyticsParams.PeopleRescued,
                peopleRescued)
            .AddInt(
                AnalyticsParams.PeopleLost,
                peopleLost)
            .AddInt(
                AnalyticsParams.RevivesUsed,
                revivesUsed)
            .AddInt(
                AnalyticsParams.UpgradesPurchased,
                upgradesPurchased);

        /*
         * Устаревшие имена run_finished (mode/coins/rescued/missed)
         * сохранены для существующих дашбордов. Новые отчёты должны
         * использовать game_mode/coins_collected/people_rescued/
         * people_lost.
         */
        payload
            .AddString(AnalyticsParams.LegacyMode, gameMode)
            .AddInt(AnalyticsParams.LegacyCoins, coinsCollected)
            .AddInt(AnalyticsParams.LegacyRescued, peopleRescued)
            .AddInt(AnalyticsParams.LegacyMissed, peopleLost);

        if (characterId.Length > 0)
        {
            payload.AddString(
                AnalyticsParams.CharacterId,
                characterId);
        }

        if (characterLevel >= 0)
        {
            payload.AddInt(
                AnalyticsParams.CharacterLevel,
                characterLevel);
        }

        if (equipmentLevel >= 0)
        {
            payload.AddInt(
                AnalyticsParams.EquipmentLevel,
                equipmentLevel);
        }

        finished = true;
        active = false;
        defeatPending = false;
        started = false;

        Emit(AnalyticsEvents.RunFinished, payload);
        return true;
    }

    private bool FlushCoins(string source, int distanceMeters)
    {
        int amount;

        if (!pendingCoins.TryGetValue(source, out amount) ||
            amount <= 0)
        {
            return false;
        }

        pendingCoins.Remove(source);

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddInt(AnalyticsParams.Amount, amount)
            .AddChoice(
                AnalyticsParams.Source,
                source,
                CoinSources)
            .AddString(AnalyticsParams.GameMode, gameMode)
            .AddInt(
                AnalyticsParams.DistanceMeters,
                Math.Max(0, distanceMeters))
            .AddString(
                AnalyticsParams.DistanceBand,
                GetDistanceBand(distanceMeters))
            .AddString(AnalyticsParams.RunId, runId);

        Emit(AnalyticsEvents.CoinsCollected, payload);
        return true;
    }

    private bool FlushCrystals(string source, int distanceMeters)
    {
        int amount;

        if (!pendingCrystals.TryGetValue(source, out amount) ||
            amount <= 0)
        {
            return false;
        }

        pendingCrystals.Remove(source);

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddInt(AnalyticsParams.Amount, amount)
            .AddChoice(
                AnalyticsParams.Source,
                source,
                CrystalSources)
            .AddString(AnalyticsParams.GameMode, gameMode)
            .AddInt(
                AnalyticsParams.DistanceMeters,
                Math.Max(0, distanceMeters))
            .AddString(
                AnalyticsParams.DistanceBand,
                GetDistanceBand(distanceMeters))
            .AddString(AnalyticsParams.RunId, runId);

        Emit(AnalyticsEvents.CrystalsCollected, payload);
        return true;
    }

    private bool EmitRescued(int count, int distanceMeters)
    {
        if (count <= 0)
            return false;

        AnalyticsPayload payload = new AnalyticsPayload()
            .AddInt(AnalyticsParams.Amount, count)
            .AddString(
                AnalyticsParams.Source,
                AnalyticsValues.SourceRun)
            .AddString(AnalyticsParams.GameMode, gameMode)
            .AddInt(
                AnalyticsParams.DistanceMeters,
                Math.Max(0, distanceMeters))
            .AddString(
                AnalyticsParams.DistanceBand,
                GetDistanceBand(distanceMeters))
            .AddString(AnalyticsParams.RunId, runId);

        Emit(AnalyticsEvents.RescuedPersonCollected, payload);
        return true;
    }

    private void Emit(
        string eventName,
        AnalyticsPayload payload)
    {
        if (emit == null)
            return;

        try
        {
            emit(eventName, payload);
        }
        catch (Exception)
        {
            // Аналитика не должна ронять игровой забег.
        }
    }

    private static string NormalizeSource(
        string source,
        string[] allowed)
    {
        if (string.IsNullOrWhiteSpace(source))
            return allowed[0];

        string normalized = source.Trim().ToLowerInvariant();

        for (int i = 0; i < allowed.Length; i++)
        {
            if (allowed[i] == normalized)
                return normalized;
        }

        return "other";
    }
}
