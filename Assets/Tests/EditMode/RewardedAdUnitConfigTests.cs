using System.IO;
using System.Linq;
using NUnit.Framework;

/// <summary>
/// Статическая проверка рекламного блока rewarded:
///  * в MainMenu и в default-значении менеджера установлен реальный ID;
///  * старый демо-ID больше не используется как значение по умолчанию;
///  * скрытого fallback на демо-ID в коде рекламы нет;
///  * AdRequest получает настроенный rewardedAdUnitId.
///
/// Проверка исходников/сцены, не замена Android-проверке выдачи рекламы.
/// </summary>
public class RewardedAdUnitConfigTests
{
    private const string ProductionAdUnitId = "R-M-20283523-1";
    private const string LegacyDemoAdUnitId = "demo-rewarded-yandex";

    private static string Root => Directory.GetCurrentDirectory();

    [Test]
    public void MainMenu_UsesProductionRewardedAdUnitId()
    {
        string scene = File.ReadAllText(
            Path.Combine(Root, "Assets/Scenes/MainMenu.unity"));

        StringAssert.Contains(
            "rewardedAdUnitId: " + ProductionAdUnitId,
            scene,
            "MainMenu должен передавать реальный rewarded-блок.");

        StringAssert.DoesNotContain(
            LegacyDemoAdUnitId,
            scene,
            "Старый демо-ID не должен оставаться в MainMenu.");
    }

    [Test]
    public void Manager_DefaultAndRequest_UseProductionAdUnitId()
    {
        string source = ReadManagerSource();

        StringAssert.Contains(
            "private string rewardedAdUnitId = \"" +
            ProductionAdUnitId + "\";",
            source,
            "Default-значение менеджера должно совпадать с реальным блоком.");

        StringAssert.Contains(
            "new AdRequest(rewardedAdUnitId)",
            source,
            "SDK должен получать настроенный rewardedAdUnitId.");

        StringAssert.DoesNotContain(
            LegacyDemoAdUnitId,
            source,
            "Старый демо-ID не должен оставаться в коде менеджера.");
    }

    [Test]
    public void RewardFlow_HasNoHiddenDemoFallback()
    {
        string scripts = Path.Combine(Root, "Assets/Scripts");
        string scenes = Path.Combine(Root, "Assets/Scenes");

        string[] files = Directory
            .GetFiles(scripts, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(scenes, "*.unity", SearchOption.AllDirectories))
            .ToArray();

        string[] offenders = files
            .Where(path => File.ReadAllText(path).Contains(LegacyDemoAdUnitId))
            .Select(path => Path.GetRelativePath(Root, path))
            .ToArray();

        CollectionAssert.IsEmpty(
            offenders,
            "Демо-ID не должен использоваться как скрытый fallback: " +
            string.Join(", ", offenders));
    }

    private static string ReadManagerSource()
    {
        return File.ReadAllText(
            Path.Combine(
                Root,
                "Assets/Scripts/3D/UI/RewardedAdsManager3D.cs"));
    }
}
