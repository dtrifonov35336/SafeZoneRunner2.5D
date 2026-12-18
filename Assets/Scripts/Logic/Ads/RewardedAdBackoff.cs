using System;

/// <summary>
/// Чистая логика backoff для повторных загрузок rewarded-рекламы.
///
/// Время не хранится внутри в виде таймера: вызывающий код передаёт
/// текущее значение часов (в секундах) в каждый метод. Благодаря этому
/// менеджер не создаёт фоновых потоков и корутин, а тесты могут управлять
/// временем без реальных задержек.
///
/// Последовательные ошибки загрузки дают паузы 30, 60, 120 и далее 300
/// секунд. Успешная загрузка сбрасывает счётчик. Показ рекламы и его
/// закрытие этот счётчик не трогают.
/// </summary>
public sealed class RewardedAdBackoff
{
    public const int FirstCooldownSeconds = 30;
    public const int SecondCooldownSeconds = 60;
    public const int ThirdCooldownSeconds = 120;
    public const int MaxCooldownSeconds = 300;

    private static readonly int[] Cooldowns =
    {
        FirstCooldownSeconds,
        SecondCooldownSeconds,
        ThirdCooldownSeconds,
        MaxCooldownSeconds
    };

    /// <summary>Сколько последовательных ошибок уже зарегистрировано.</summary>
    public int ConsecutiveFailures { get; private set; }

    /// <summary>Пауза, назначенная последней ошибкой, в секундах.</summary>
    public int LastCooldownSeconds { get; private set; }

    /// <summary>Момент окончания паузы в тех же единицах, что и now.</summary>
    public double CooldownUntil { get; private set; }

    public static int GetCooldownSecondsForFailure(int failureNumber)
    {
        if (failureNumber < 1)
            failureNumber = 1;

        int index = failureNumber - 1;

        if (index >= Cooldowns.Length)
            index = Cooldowns.Length - 1;

        return Cooldowns[index];
    }

    public bool IsInCooldown(double now)
    {
        return now < CooldownUntil;
    }

    public double RemainingSeconds(double now)
    {
        if (now >= CooldownUntil)
            return 0d;

        return CooldownUntil - now;
    }

    /// <summary>
    /// Остаток паузы в целых секундах для сообщения пользователю и
    /// аналитического параметра cooldown_seconds. Никогда не отрицателен.
    /// </summary>
    public int RemainingSecondsCeil(double now)
    {
        double remaining = RemainingSeconds(now);

        if (remaining <= 0d)
            return 0;

        /*
         * Небольшой допуск убирает артефакт деления с плавающей точкой
         * вроде 29.999999999999996 -> 30, не сокращая реальную паузу.
         */
        return (int)Math.Ceiling(remaining - 0.000001d);
    }

    /// <summary>
    /// Регистрирует последовательную ошибку загрузки и возвращает
    /// назначенную паузу в секундах. Счётчик насыщается на int.MaxValue,
    /// чтобы длительная серия ошибок не переполнила его.
    /// </summary>
    public int RegisterFailure(double now)
    {
        if (double.IsNaN(now) || double.IsInfinity(now) || now < 0d)
            now = 0d;

        if (ConsecutiveFailures < int.MaxValue)
            ConsecutiveFailures++;

        int seconds = GetCooldownSecondsForFailure(ConsecutiveFailures);
        LastCooldownSeconds = seconds;
        CooldownUntil = now + seconds;
        return seconds;
    }

    /// <summary>
    /// Успешная загрузка: счётчик ошибок обнуляется, старая пауза снимается.
    /// </summary>
    public void RegisterSuccess()
    {
        ConsecutiveFailures = 0;
        LastCooldownSeconds = 0;
        CooldownUntil = 0d;
    }

    public void Reset()
    {
        RegisterSuccess();
    }
}
