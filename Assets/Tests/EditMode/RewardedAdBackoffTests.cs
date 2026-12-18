using NUnit.Framework;

/// <summary>
/// Чистые проверки расчёта кулдауна rewarded-рекламы без ожидания
/// реального времени и без SDK.
/// </summary>
public class RewardedAdBackoffTests
{
    [Test]
    public void FailureSchedule_Is30_60_120_Then300()
    {
        Assert.AreEqual(
            30,
            RewardedAdBackoff.GetCooldownSecondsForFailure(1));
        Assert.AreEqual(
            60,
            RewardedAdBackoff.GetCooldownSecondsForFailure(2));
        Assert.AreEqual(
            120,
            RewardedAdBackoff.GetCooldownSecondsForFailure(3));
        Assert.AreEqual(
            300,
            RewardedAdBackoff.GetCooldownSecondsForFailure(4));
        Assert.AreEqual(
            300,
            RewardedAdBackoff.GetCooldownSecondsForFailure(5));
        Assert.AreEqual(
            300,
            RewardedAdBackoff.GetCooldownSecondsForFailure(100));
        Assert.AreEqual(
            30,
            RewardedAdBackoff.GetCooldownSecondsForFailure(0));
    }

    [Test]
    public void RegisterFailure_ReturnsDelayAndBlocksUntilItExpires()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();

        int seconds = backoff.RegisterFailure(100d);

        Assert.AreEqual(30, seconds);
        Assert.AreEqual(1, backoff.ConsecutiveFailures);
        Assert.AreEqual(30, backoff.LastCooldownSeconds);
        Assert.IsTrue(backoff.IsInCooldown(100d));
        Assert.IsTrue(backoff.IsInCooldown(129.999d));
        Assert.IsFalse(
            backoff.IsInCooldown(130d),
            "На границе 30 секунд кулдаун уже закончен.");
    }

    [Test]
    public void FourAndSubsequentFailures_Use300Seconds()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();
        double now = 0d;

        Assert.AreEqual(30, backoff.RegisterFailure(now));
        now += 30d;
        Assert.AreEqual(60, backoff.RegisterFailure(now));
        now += 60d;
        Assert.AreEqual(120, backoff.RegisterFailure(now));
        now += 120d;
        Assert.AreEqual(300, backoff.RegisterFailure(now));
        now += 300d;
        Assert.AreEqual(300, backoff.RegisterFailure(now));
        now += 300d;
        Assert.AreEqual(300, backoff.RegisterFailure(now));

        Assert.AreEqual(6, backoff.ConsecutiveFailures);
        now += 300d;
        Assert.IsFalse(backoff.IsInCooldown(now));
        Assert.IsTrue(backoff.IsInCooldown(now - 0.1d));
        Assert.IsFalse(backoff.IsInCooldown(now + 1d));
    }

    [Test]
    public void Success_ResetsCounterAndClearsCooldown()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();

        backoff.RegisterFailure(10d);
        backoff.RegisterFailure(40d);
        Assert.AreEqual(2, backoff.ConsecutiveFailures);
        Assert.IsTrue(backoff.IsInCooldown(50d));

        backoff.RegisterSuccess();

        Assert.AreEqual(0, backoff.ConsecutiveFailures);
        Assert.AreEqual(0, backoff.LastCooldownSeconds);
        Assert.IsFalse(backoff.IsInCooldown(50d));
        Assert.AreEqual(0, backoff.RemainingSecondsCeil(50d));
    }

    [Test]
    public void NextFailureAfterSuccess_StartsAgainAt30Seconds()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();

        backoff.RegisterFailure(0d);
        backoff.RegisterFailure(30d);
        backoff.RegisterFailure(90d);
        backoff.RegisterSuccess();

        Assert.AreEqual(30, backoff.RegisterFailure(200d));
        Assert.AreEqual(1, backoff.ConsecutiveFailures);
        Assert.IsTrue(backoff.IsInCooldown(229d));
        Assert.IsFalse(backoff.IsInCooldown(230d));
    }

    [Test]
    public void RemainingSeconds_RoundsUpForUserMessageAndNeverNegative()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();

        backoff.RegisterFailure(50d);

        Assert.AreEqual(30, backoff.RemainingSecondsCeil(50d));
        Assert.AreEqual(30, backoff.RemainingSecondsCeil(50.000001d));
        Assert.AreEqual(1, backoff.RemainingSecondsCeil(79.5d));
        Assert.AreEqual(0, backoff.RemainingSecondsCeil(80d));
        Assert.AreEqual(0, backoff.RemainingSecondsCeil(500d));
        Assert.AreEqual(
            30d,
            backoff.RemainingSeconds(50d),
            0.0001d);
    }

    [Test]
    public void Reset_ClearsAllState()
    {
        RewardedAdBackoff backoff = new RewardedAdBackoff();

        backoff.RegisterFailure(5d);
        backoff.Reset();

        Assert.AreEqual(0, backoff.ConsecutiveFailures);
        Assert.AreEqual(0, backoff.LastCooldownSeconds);
        Assert.AreEqual(0d, backoff.CooldownUntil);
        Assert.IsFalse(backoff.IsInCooldown(5d));
    }
}
