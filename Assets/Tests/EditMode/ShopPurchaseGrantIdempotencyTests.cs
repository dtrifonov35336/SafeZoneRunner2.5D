using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Проверяет внутреннюю защиту ShopManager от повторной выдачи товара.
/// Исходный purchaseId остаётся во внутреннем журнале RuStore-выдачи и
/// не подменяется аналитическим хешем; повторный callback не начисляет
/// товар второй раз.
/// </summary>
public class ShopPurchaseGrantIdempotencyTests
{
    private const BindingFlags InstanceFlags =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private const string LedgerPrefix =
        "SafeZoneRunner_RuStore_Granted_";

    private GameObject managerGo;
    private object manager;
    private Type shopType;
    private MethodInfo grantPurchaseOnce;
    private string rawPurchaseId;
    private string ledgerKey;

    private bool hadCoins;
    private int savedCoins;
    private bool hadDiamonds;
    private int savedDiamonds;
    private bool hadLedger;
    private int savedLedger;

    [SetUp]
    public void SetUp()
    {
        shopType = Type.GetType("ShopManager, Assembly-CSharp");
        Type packDataType =
            Type.GetType("ShopPackData, Assembly-CSharp");

        Assert.IsNotNull(shopType, "ShopManager не найден.");
        Assert.IsNotNull(packDataType, "ShopPackData не найден.");

        grantPurchaseOnce = shopType.GetMethod(
            "GrantPurchaseOnce",
            InstanceFlags);

        Assert.IsNotNull(
            grantPurchaseOnce,
            "ShopManager.GrantPurchaseOnce не найден.");

        rawPurchaseId =
            "internal-grant-test-" + Guid.NewGuid().ToString("N");
        ledgerKey = LedgerPrefix + rawPurchaseId;

        hadCoins = PlayerPrefs.HasKey("TotalCoins");
        savedCoins = PlayerPrefs.GetInt("TotalCoins", 0);
        hadDiamonds = PlayerPrefs.HasKey("TotalDiamonds");
        savedDiamonds = PlayerPrefs.GetInt("TotalDiamonds", 0);
        hadLedger = PlayerPrefs.HasKey(ledgerKey);
        savedLedger = PlayerPrefs.GetInt(ledgerKey, 0);

        PlayerPrefs.SetInt("TotalCoins", 100);
        PlayerPrefs.SetInt("TotalDiamonds", 10);
        PlayerPrefs.DeleteKey(ledgerKey);
        PlayerPrefs.Save();

        managerGo = new GameObject("ShopManagerGrantTest");
        manager = managerGo.AddComponent(shopType);

        object pack = Activator.CreateInstance(packDataType);
        packDataType.GetField("id").SetValue(pack, "pack_coins");
        packDataType.GetField("displayName").SetValue(pack, "Test Pack");
        packDataType.GetField("grantCoins").SetValue(pack, 2000);
        packDataType.GetField("grantDiamonds").SetValue(pack, 50);

        Type listType = typeof(List<>).MakeGenericType(packDataType);
        IList packs = (IList)Activator.CreateInstance(listType);
        packs.Add(pack);

        FieldInfo packsField = shopType.GetField(
            "packs",
            BindingFlags.Instance | BindingFlags.Public);

        Assert.IsNotNull(packsField);
        packsField.SetValue(manager, packs);
    }

    [TearDown]
    public void TearDown()
    {
        if (managerGo != null)
            UnityEngine.Object.DestroyImmediate(managerGo);

        managerGo = null;
        manager = null;

        RestoreInt("TotalCoins", hadCoins, savedCoins);
        RestoreInt("TotalDiamonds", hadDiamonds, savedDiamonds);
        RestoreInt(ledgerKey, hadLedger, savedLedger);
        PlayerPrefs.Save();
    }

    [Test]
    public void GrantPurchaseOnce_UsesRawPurchaseIdInternally_AndNeverGrantsTwice()
    {
        object purchaseId = CreatePurchaseId(rawPurchaseId);

        bool first = (bool)grantPurchaseOnce.Invoke(
            manager,
            new object[] { "pack_coins", purchaseId, false, 1 });

        Assert.IsTrue(first);
        Assert.AreEqual(2100, PlayerPrefs.GetInt("TotalCoins", 0));
        Assert.AreEqual(60, PlayerPrefs.GetInt("TotalDiamonds", 0));
        Assert.AreEqual(
            1,
            PlayerPrefs.GetInt(ledgerKey, 0),
            "Внутренний журнал выдачи должен использовать исходный purchaseId.");

        bool second = (bool)grantPurchaseOnce.Invoke(
            manager,
            new object[] { "pack_coins", purchaseId, false, 1 });

        Assert.IsTrue(
            second,
            "Повторный вызов идемпотентен и сообщает, что покупка уже обработана.");
        Assert.AreEqual(
            2100,
            PlayerPrefs.GetInt("TotalCoins", 0),
            "Повторный callback не должен начислять монеты ещё раз.");
        Assert.AreEqual(
            60,
            PlayerPrefs.GetInt("TotalDiamonds", 0),
            "Повторный callback не должен начислять алмазы ещё раз.");
        Assert.AreEqual(1, PlayerPrefs.GetInt(ledgerKey, 0));
    }

    private object CreatePurchaseId(string rawId)
    {
        Type parameterType =
            grantPurchaseOnce.GetParameters()[1].ParameterType;

        return Activator.CreateInstance(
            parameterType,
            new object[] { rawId });
    }

    private static void RestoreInt(
        string key,
        bool existed,
        int value)
    {
        if (existed)
            PlayerPrefs.SetInt(key, value);
        else
            PlayerPrefs.DeleteKey(key);
    }
}
