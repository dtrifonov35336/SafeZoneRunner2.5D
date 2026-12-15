using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Play Mode проверки выдачи 500 монет после подтверждённой rewarded-награды
/// в ShopManager: начисление только при активной попытке, защита от
/// повторного callback, сохранение существующих лимитов и cooldown.
///
/// Вызывается приватный обработчик, который в Android-ветке передаётся
/// как onRewarded в RewardedAdsManager3D.ShowRewardedAd. Нативный SDK
/// в редакторе не участвует.
/// </summary>
public class ShopRewardedCoinsPlayModeTests
{
    private const string TotalCoinsKey = "TotalCoins";
    private const string DayKey = "SafeZoneRunner_RewardAd_Day";
    private const string CountKey = "SafeZoneRunner_RewardAd_Count";
    private const string NextTimeKey = "SafeZoneRunner_RewardAd_NextUtc";

    private const BindingFlags InstanceFlags =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private static readonly string[] Keys =
    {
        TotalCoinsKey,
        DayKey,
        CountKey,
        NextTimeKey
    };

    private Type shopType;
    private object shop;
    private FieldInfo fInProgress;
    private MethodInfo mGrant;
    private MethodInfo mCooldown;

    private readonly Dictionary<string, int> savedInts =
        new Dictionary<string, int>();
    private readonly Dictionary<string, string> savedStrings =
        new Dictionary<string, string>();
    private readonly HashSet<string> absentInts = new HashSet<string>();
    private readonly HashSet<string> absentStrings = new HashSet<string>();

    [SetUp]
    public void SetUp()
    {
        shopType = Type.GetType("ShopManager, Assembly-CSharp");

        Assert.IsNotNull(
            shopType,
            "ShopManager не найден в Assembly-CSharp.");

        fInProgress = shopType.GetField(
            "rewardedCoinsAdInProgress", InstanceFlags);
        mGrant = shopType.GetMethod(
            "GrantRewardedCoinsAfterAd", InstanceFlags);
        mCooldown = shopType.GetMethod(
            "GetRewardedCoinsCooldownRemaining", InstanceFlags);

        Assert.IsNotNull(fInProgress);
        Assert.IsNotNull(mGrant);
        Assert.IsNotNull(mCooldown);

        SavePrefs();

        foreach (string key in Keys)
            PlayerPrefs.DeleteKey(key);

        PlayerPrefs.SetInt(TotalCoinsKey, 0);
        PlayerPrefs.Save();

        // Не вызываем Start/UI: нужен только чистый обработчик начисления.
        shop = FormatterServices.GetUninitializedObject(shopType);

        FieldInfo packViews = shopType.GetField(
            "packViews", InstanceFlags);

        Assert.IsNotNull(packViews);
        packViews.SetValue(
            shop,
            Activator.CreateInstance(packViews.FieldType));
    }

    [TearDown]
    public void TearDown()
    {
        RestorePrefs();
    }

    [Test]
    public void ConfirmedReward_Grants500Once_AndStartsCooldown()
    {
        fInProgress.SetValue(shop, true);
        mGrant.Invoke(shop, null);

        Assert.AreEqual(
            500,
            PlayerPrefs.GetInt(TotalCoinsKey, 0),
            "Подтверждённая награда должна начислить 500 монет.");
        Assert.AreEqual(1, PlayerPrefs.GetInt(CountKey, 0));
        Assert.IsFalse(
            (bool)fInProgress.GetValue(shop),
            "После успешной выдачи попытка должна завершиться.");

        long cooldown = (long)mCooldown.Invoke(shop, null);
        Assert.Greater(
            cooldown, 0,
            "После первого просмотра должен действовать cooldown.");

        // Повторный callback по той же попытке: флаг уже false.
        mGrant.Invoke(shop, null);

        Assert.AreEqual(
            500,
            PlayerPrefs.GetInt(TotalCoinsKey, 0),
            "Повторный вызов не должен начислять монеты ещё раз.");
        Assert.AreEqual(1, PlayerPrefs.GetInt(CountKey, 0));
    }

    [Test]
    public void GrantWithoutActiveAttempt_DoesNothing()
    {
        fInProgress.SetValue(shop, false);

        mGrant.Invoke(shop, null);

        Assert.AreEqual(
            0,
            PlayerPrefs.GetInt(TotalCoinsKey, 0),
            "Награда не может начислиться без активной рекламной попытки.");
        Assert.AreEqual(0, PlayerPrefs.GetInt(CountKey, 0));
    }

    [Test]
    public void ThirdReward_RespectsDailyLimit_AndClearsCooldown()
    {
        PlayerPrefs.SetString(
            DayKey,
            DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        PlayerPrefs.SetInt(CountKey, 2);
        PlayerPrefs.SetString(NextTimeKey, "0");
        PlayerPrefs.Save();

        fInProgress.SetValue(shop, true);
        mGrant.Invoke(shop, null);

        Assert.AreEqual(500, PlayerPrefs.GetInt(TotalCoinsKey, 0));
        Assert.AreEqual(
            3,
            PlayerPrefs.GetInt(CountKey, 0),
            "Третий просмотр фиксируется как 3/3.");
        Assert.IsFalse(
            PlayerPrefs.HasKey(NextTimeKey),
            "После третьего просмотра cooldown снимается до полуночи.");
    }

    private void SavePrefs()
    {
        savedInts.Clear();
        savedStrings.Clear();
        absentInts.Clear();
        absentStrings.Clear();

        savedInts[TotalCoinsKey] = PlayerPrefs.GetInt(TotalCoinsKey, 0);
        savedStrings[DayKey] = PlayerPrefs.GetString(DayKey, string.Empty);
        savedInts[CountKey] = PlayerPrefs.GetInt(CountKey, 0);
        savedStrings[NextTimeKey] =
            PlayerPrefs.GetString(NextTimeKey, string.Empty);

        foreach (string key in new[] { DayKey, NextTimeKey })
        {
            if (!PlayerPrefs.HasKey(key))
                absentStrings.Add(key);
        }
    }

    private void RestorePrefs()
    {
        foreach (string key in Keys)
            PlayerPrefs.DeleteKey(key);

        PlayerPrefs.SetInt(TotalCoinsKey, savedInts[TotalCoinsKey]);
        PlayerPrefs.SetInt(CountKey, savedInts[CountKey]);

        if (!absentStrings.Contains(DayKey))
            PlayerPrefs.SetString(DayKey, savedStrings[DayKey]);

        if (!absentStrings.Contains(NextTimeKey))
            PlayerPrefs.SetString(NextTimeKey, savedStrings[NextTimeKey]);

        PlayerPrefs.Save();
    }
}
