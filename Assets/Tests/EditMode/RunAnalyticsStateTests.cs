using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// Проверки чистой логики забега: run_started/run_finished, агрегирование
/// ресурсов, фактические счётчики, один finish на забег, отсутствие
/// аналитики обучающего забега и корректные payload'ы.
/// </summary>
public class RunAnalyticsStateTests
{
    private List<KeyValuePair<string, AnalyticsPayload>> events;
    private RunAnalyticsState state;

    [SetUp]
    public void SetUp()
    {
        events = new List<KeyValuePair<string, AnalyticsPayload>>();
        state = new RunAnalyticsState(
            (name, payload) =>
                events.Add(
                    new KeyValuePair<string, AnalyticsPayload>(
                        name,
                        payload)));
    }

    [Test]
    public void RunStarted_WaitsForConfirmationAndHasContext()
    {
        state.Begin("run-1", "infinite", "max", 7, 3, 2);

        Assert.AreEqual(0, events.Count);

        Assert.IsTrue(state.ConfirmStarted());
        Assert.AreEqual(1, events.Count);
        Assert.AreEqual("run_started", events[0].Key);

        AnalyticsPayload payload = events[0].Value;
        Assert.AreEqual("\"run-1\"", payload.GetValue("run_id"));
        Assert.AreEqual("\"infinite\"", payload.GetValue("game_mode"));
        Assert.AreEqual("\"max\"", payload.GetValue("character_id"));
        Assert.AreEqual("7", payload.GetValue("character_level"));
        Assert.AreEqual("3", payload.GetValue("equipment_level"));
        Assert.AreEqual("2", payload.GetValue("session_number"));

        Assert.IsFalse(state.ConfirmStarted());
        Assert.AreEqual(1, events.Count);
    }

    [Test]
    public void OptionalRunContext_IsOmittedWhenUnavailable()
    {
        state.Begin("run-2", "unknown", "", -1, -1, 0);
        state.ConfirmStarted();

        AnalyticsPayload payload = events[0].Value;

        Assert.AreEqual("\"shelter\"", payload.GetValue("game_mode"));
        Assert.IsNull(payload.GetValue("character_id"));
        Assert.IsNull(payload.GetValue("character_level"));
        Assert.IsNull(payload.GetValue("equipment_level"));
        Assert.IsNull(payload.GetValue("session_number"));
    }

    [Test]
    public void TutorialRun_EmitsNothingAndCannotFinish()
    {
        state.Begin("run-t", "shelter", "max", 1, 0, 1);
        state.SuppressAsTutorial();

        Assert.IsFalse(state.ConfirmStarted());

        state.RecordCoins(100, "pickup", 500);
        state.RecordCrystals(10, "pickup", 500);
        state.RecordRescued(2, 500);
        state.RecordPersonLost();
        state.RecordRevive();
        state.RecordUpgradePurchased();
        state.NotifyDefeat();

        Assert.IsFalse(state.FinishVictory(500, 20));
        Assert.IsFalse(state.FinishDefeat(500, 20));
        Assert.IsFalse(state.FinishAbandoned(500, 20));
        Assert.AreEqual(0, events.Count);
        Assert.IsTrue(state.IsSuppressedAsTutorial);
        Assert.IsFalse(state.IsActive);
    }

    [Test]
    public void Coins_AreAggregatedByThresholdAndFlushedAtFinish()
    {
        BeginAndConfirm();

        Assert.IsFalse(state.RecordCoins(24, "pickup", 123));
        Assert.AreEqual(0, ResourceEvents("coins_collected").Count);

        Assert.IsTrue(state.RecordCoins(1, "pickup", 123));

        List<AnalyticsPayload> coinEvents =
            ResourceEvents("coins_collected");

        Assert.AreEqual(1, coinEvents.Count);
        AnalyticsPayload first = coinEvents[0];
        Assert.AreEqual("25", first.GetValue("amount"));
        Assert.AreEqual("\"pickup\"", first.GetValue("source"));
        Assert.AreEqual("\"shelter\"", first.GetValue("game_mode"));
        Assert.AreEqual("123", first.GetValue("distance_m"));
        Assert.AreEqual("\"100_249\"", first.GetValue("distance_band"));
        Assert.AreEqual("\"run-1\"", first.GetValue("run_id"));

        Assert.IsFalse(state.RecordCoins(10, "pickup", 300));
        Assert.IsFalse(state.RecordCoins(3, "rescue", 300));
        Assert.AreEqual(1, ResourceEvents("coins_collected").Count);

        Assert.IsTrue(state.FinishVictory(300, 12.34));

        List<AnalyticsPayload> afterFinish =
            ResourceEvents("coins_collected");
        Assert.AreEqual(3, afterFinish.Count);

        AnalyticsPayload pickupRest = afterFinish[1];
        AnalyticsPayload rescueRest = afterFinish[2];
        Assert.AreEqual("10", pickupRest.GetValue("amount"));
        Assert.AreEqual("3", rescueRest.GetValue("amount"));
        Assert.AreEqual("\"rescue\"", rescueRest.GetValue("source"));

        AnalyticsPayload finished = Last("run_finished");
        Assert.AreEqual("38", finished.GetValue("coins_collected"));
        Assert.AreEqual("0", finished.GetValue("crystals_collected"));
    }

    [Test]
    public void Crystals_AreAggregatedAndDoNotDoubleCount()
    {
        BeginAndConfirm();

        Assert.IsFalse(state.RecordCrystals(4, "pickup", 90));
        Assert.AreEqual(0, ResourceEvents("crystals_collected").Count);

        Assert.IsTrue(state.RecordCrystals(1, "pickup", 90));

        AnalyticsPayload first =
            ResourceEvents("crystals_collected")[0];
        Assert.AreEqual("5", first.GetValue("amount"));
        Assert.AreEqual("\"pickup\"", first.GetValue("source"));
        Assert.AreEqual("\"0_99\"", first.GetValue("distance_band"));

        Assert.IsFalse(state.RecordCrystals(2, "distance_reward", 1000));
        Assert.IsTrue(state.FinishVictory(1000, 30));

        Assert.AreEqual("7", Last("run_finished").GetValue("crystals_collected"));
        Assert.AreEqual(
            2,
            ResourceEvents("crystals_collected").Count);
    }

    [Test]
    public void RescuedAndLost_AreCountedFromActualEvents()
    {
        BeginAndConfirm();

        Assert.IsTrue(state.RecordRescued(1, 150));
        Assert.IsTrue(state.RecordRescued(2, 450));
        state.RecordPersonLost();
        state.RecordPersonLost();

        List<AnalyticsPayload> rescued =
            ResourceEvents("rescued_person_collected");
        Assert.AreEqual(2, rescued.Count);
        Assert.AreEqual("1", rescued[0].GetValue("amount"));
        Assert.AreEqual("2", rescued[1].GetValue("amount"));
        Assert.AreEqual("\"run\"", rescued[0].GetValue("source"));
        Assert.AreEqual("\"run-1\"", rescued[0].GetValue("run_id"));

        Assert.IsFalse(state.RecordRescued(0, 500));
        Assert.IsFalse(state.RecordRescued(-1, 500));

        Assert.IsTrue(state.FinishDefeat(500, 20));
        AnalyticsPayload finished = Last("run_finished");
        Assert.AreEqual("3", finished.GetValue("people_rescued"));
        Assert.AreEqual("2", finished.GetValue("people_lost"));
    }

    [Test]
    public void Revive_UpdatesCounterAndCancelsPendingDefeat()
    {
        BeginAndConfirm();
        state.NotifyDefeat();
        Assert.IsTrue(state.IsDefeatPending);

        Assert.IsTrue(state.RecordRevive());
        Assert.IsFalse(state.IsDefeatPending);
        Assert.AreEqual(1, state.RevivesUsed);

        state.NotifyDefeat();
        Assert.IsTrue(state.FinishDefeat(800, 45));

        AnalyticsPayload finished = Last("run_finished");
        Assert.AreEqual("\"defeat\"", finished.GetValue("result"));
        Assert.AreEqual("1", finished.GetValue("revives_used"));
    }

    [Test]
    public void Finish_IsIdempotentAndIgnoresLaterEvents()
    {
        BeginAndConfirm();
        state.RecordCoins(5, "pickup", 50);
        state.RecordUpgradePurchased();

        Assert.IsTrue(state.FinishVictory(50, 9.876));
        Assert.AreEqual(1, Count("run_finished"));

        Assert.IsFalse(state.FinishVictory(50, 9.876));
        Assert.IsFalse(state.FinishDefeat(50, 9.876));
        Assert.IsFalse(state.FinishAbandoned(50, 9.876));

        Assert.IsFalse(state.RecordCoins(100, "pickup", 60));
        Assert.IsFalse(state.RecordRevive());
        Assert.AreEqual(1, Count("run_finished"));

        AnalyticsPayload finished = Last("run_finished");
        Assert.AreEqual("5", finished.GetValue("coins_collected"));
        Assert.AreEqual("1", finished.GetValue("upgrades_purchased"));
        Assert.AreEqual("9.9", finished.GetValue("duration_sec"));
    }

    [Test]
    public void EarlyExit_IsMarkedAsAbandonedAndFlushesResources()
    {
        BeginAndConfirm();
        state.RecordCoins(7, "pickup", 60);
        state.RecordCrystals(2, "pickup", 60);
        state.RecordRescued(1, 60);

        Assert.IsTrue(state.FinishAbandoned(60, 5.25));

        Assert.AreEqual(1, Count("coins_collected"));
        Assert.AreEqual(1, Count("crystals_collected"));
        Assert.AreEqual(1, Count("rescued_person_collected"));
        Assert.AreEqual("\"abandoned\"", Last("run_finished").GetValue("result"));
        Assert.AreEqual("7", Last("run_finished").GetValue("coins_collected"));
        Assert.AreEqual("2", Last("run_finished").GetValue("crystals_collected"));
    }

    [Test]
    public void ResourcesRecordedBeforeConfirm_AreEmittedAfterRunStarted()
    {
        state.Begin("run-early", "shelter", "max", 1, 0, 1);
        state.RecordCoins(30, "pickup", 10);
        state.RecordRescued(1, 10);

        Assert.AreEqual(0, events.Count);

        Assert.IsTrue(state.ConfirmStarted());

        Assert.AreEqual("run_started", events[0].Key);
        Assert.AreEqual(1, Count("coins_collected"));
        Assert.AreEqual(1, Count("rescued_person_collected"));
        Assert.AreEqual(
            "30",
            events[1].Value.GetValue("amount"));
    }

    [Test]
    public void RunFinished_HasRequiredParametersAndTypes()
    {
        state.Begin("run-2", "shelter", "max", 4, 2, 9);
        state.ConfirmStarted();
        state.RecordCoins(25, "pickup", 250);
        state.RecordCrystals(5, "pickup", 250);
        state.RecordRescued(1, 250);
        state.RecordPersonLost();
        state.RecordRevive();
        state.RecordUpgradePurchased();
        state.NotifyDefeat();
        Assert.IsTrue(state.FinishDefeat(250, 60));

        AnalyticsPayload p = Last("run_finished");

        Assert.AreEqual("\"run-2\"", p.GetValue("run_id"));
        Assert.AreEqual("\"shelter\"", p.GetValue("game_mode"));
        Assert.AreEqual("\"defeat\"", p.GetValue("result"));
        Assert.AreEqual("250", p.GetValue("distance_m"));
        Assert.AreEqual("60", p.GetValue("duration_sec"));
        Assert.AreEqual("25", p.GetValue("coins_collected"));
        Assert.AreEqual("5", p.GetValue("crystals_collected"));
        Assert.AreEqual("1", p.GetValue("people_rescued"));
        Assert.AreEqual("1", p.GetValue("people_lost"));
        Assert.AreEqual("1", p.GetValue("revives_used"));
        Assert.AreEqual("1", p.GetValue("upgrades_purchased"));
        Assert.AreEqual("\"max\"", p.GetValue("character_id"));
        Assert.AreEqual("4", p.GetValue("character_level"));
        Assert.AreEqual("2", p.GetValue("equipment_level"));
    }

    [TestCase(-5, "0_99")]
    [TestCase(0, "0_99")]
    [TestCase(99, "0_99")]
    [TestCase(100, "100_249")]
    [TestCase(249, "100_249")]
    [TestCase(250, "250_499")]
    [TestCase(499, "250_499")]
    [TestCase(500, "500_999")]
    [TestCase(999, "500_999")]
    [TestCase(1000, "1000_1999")]
    [TestCase(1999, "1000_1999")]
    [TestCase(2000, "2000_4999")]
    [TestCase(4999, "2000_4999")]
    [TestCase(5000, "5000_plus")]
    public void DistanceBands_AreStableAndBounded(int distance, string band)
    {
        Assert.AreEqual(band, RunAnalyticsState.GetDistanceBand(distance));
    }

    private void BeginAndConfirm()
    {
        state.Begin("run-1", "shelter", "max", 3, 1, 1);
        state.ConfirmStarted();
        events.Clear();
    }

    private List<AnalyticsPayload> ResourceEvents(string name)
    {
        List<AnalyticsPayload> result =
            new List<AnalyticsPayload>();

        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].Key == name)
                result.Add(events[i].Value);
        }

        return result;
    }

    private int Count(string name)
    {
        return ResourceEvents(name).Count;
    }

    private AnalyticsPayload Last(string name)
    {
        for (int i = events.Count - 1; i >= 0; i--)
        {
            if (events[i].Key == name)
                return events[i].Value;
        }

        Assert.Fail("Событие не найдено: " + name);
        return null;
    }
}
