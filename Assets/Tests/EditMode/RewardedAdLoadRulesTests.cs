using NUnit.Framework;

/// <summary>
/// Чистые проверки конфигурации rewarded-блока до обращения к SDK.
/// </summary>
public class RewardedAdLoadRulesTests
{
    [TestCase("R-M-20283523-1")]
    [TestCase("R-M-123456-1")]
    [TestCase("demo-rewarded-yandex")]
    [TestCase("demo-test")]
    public void IsValidAdUnitId_AcceptsProductionAndDemoIds(string id)
    {
        Assert.IsTrue(RewardedAdLoadRules.IsValidAdUnitId(id));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("R-M-")]
    [TestCase("demo-")]
    [TestCase("invalid")]
    [TestCase("R-M-20283523-1 ")]
    [TestCase(" R-M-20283523-1")]
    [TestCase("R-M-2028 3523-1")]
    [TestCase("R-M-20283523-1\n")]
    public void IsValidAdUnitId_RejectsMissingOrMalformedIds(string id)
    {
        Assert.IsFalse(RewardedAdLoadRules.IsValidAdUnitId(id));
    }

    [Test]
    public void IsValidAdUnitId_RejectsOverlongId()
    {
        string id = "R-M-" + new string('1', 130);

        Assert.IsFalse(RewardedAdLoadRules.IsValidAdUnitId(id));
    }
}
