using NUnit.Framework;

/// <summary>
/// Чистые проверки коммерческой аналитики: список товаров, валюты,
/// перевод цены RuStore в micros, валидация подтверждения и стабильный
/// ключ дедупликации (без хранения сырого purchaseId в журнале).
/// </summary>
public class PurchaseAnalyticsLogicTests
{
    [TestCase("pack_coins")]
    [TestCase("big_pack_coin")]
    [TestCase("pack_crystals")]
    [TestCase("big_pack_crystals")]
    [TestCase("pack_survivor")]
    [TestCase("pack_weapons")]
    public void AllRuStoreCatalogProducts_AreKnown(string productId)
    {
        Assert.IsTrue(
            PurchaseAnalyticsLogic.IsKnownProductId(productId));
    }

    [TestCase("")]
    [TestCase(null)]
    [TestCase("reward_ad")]
    [TestCase("pack_unknown")]
    [TestCase("PACK_COINS")]
    [TestCase("pack_coins ")]
    public void UnknownProductIds_AreRejected(string productId)
    {
        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsKnownProductId(productId));
    }

    [Test]
    public void CurrencyNormalization_RequiresThreeLatinLetters()
    {
        string currency;

        Assert.IsTrue(
            PurchaseAnalyticsLogic.TryNormalizeCurrency(
                " rub ",
                out currency));
        Assert.AreEqual("RUB", currency);

        Assert.IsFalse(
            PurchaseAnalyticsLogic.TryNormalizeCurrency(
                "R1B",
                out currency));
        Assert.IsFalse(
            PurchaseAnalyticsLogic.TryNormalizeCurrency(
                "RUBLE",
                out currency));
        Assert.IsFalse(
            PurchaseAnalyticsLogic.TryNormalizeCurrency(
                null,
                out currency));
    }

    [Test]
    public void PriceConversion_RespectsCurrencyMinorUnits()
    {
        long micros;

        Assert.IsTrue(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                19900,
                "RUB",
                out micros));
        Assert.AreEqual(199000000L, micros);
        Assert.AreEqual(
            199m,
            PurchaseAnalyticsLogic.PriceMinorToMajor(19900, "RUB"));

        Assert.IsTrue(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                999,
                "USD",
                out micros));
        Assert.AreEqual(9990000L, micros);

        Assert.IsTrue(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                500,
                "JPY",
                out micros));
        Assert.AreEqual(500000000L, micros);
        Assert.AreEqual(
            500m,
            PurchaseAnalyticsLogic.PriceMinorToMajor(500, "JPY"));

        Assert.IsTrue(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                1234,
                "KWD",
                out micros));
        Assert.AreEqual(1234000L, micros);
        Assert.AreEqual(
            1.234m,
            PurchaseAnalyticsLogic.PriceMinorToMajor(1234, "KWD"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(int.MinValue)]
    public void NonPositivePrice_DoesNotProduceRevenue(int priceMinor)
    {
        long micros = 123;

        Assert.IsFalse(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                priceMinor,
                "RUB",
                out micros));
        Assert.AreEqual(0L, micros);
    }

    [Test]
    public void InvalidCurrency_DoesNotProduceRevenue()
    {
        long micros = 123;

        Assert.IsFalse(
            PurchaseAnalyticsLogic.TryPriceMinorToMicros(
                100,
                "RU",
                out micros));
        Assert.AreEqual(0L, micros);
    }

    [Test]
    public void ConfirmedPurchaseValidation_RequiresMatchAndConfirmation()
    {
        Assert.IsTrue(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "pack_coins",
                "pack_coins",
                "purchase-1",
                1,
                true));

        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "pack_coins",
                "pack_coins",
                "purchase-1",
                1,
                false),
            "Без confirmed=true успех запрещён.");
        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "pack_coins",
                "big_pack_coin",
                "purchase-1",
                1,
                true),
            "ID товара в результате должен совпадать с запрошенным.");
        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "unknown_product",
                "unknown_product",
                "purchase-1",
                1,
                true),
            "Неизвестный товар не должен попадать в успех и Revenue.");
        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "pack_coins",
                "pack_coins",
                "",
                1,
                true));
        Assert.IsFalse(
            PurchaseAnalyticsLogic.IsValidConfirmedPurchase(
                "pack_coins",
                "pack_coins",
                "purchase-1",
                0,
                true));
    }

    [Test]
    public void StablePurchaseKey_IsStableDifferentAndDoesNotLeakRawId()
    {
        const string rawId = "8f6b7d9e-1234-4a5b-9c0d-0123456789ab";

        string first =
            PurchaseAnalyticsLogic.StablePurchaseKey(rawId);
        string second =
            PurchaseAnalyticsLogic.StablePurchaseKey(rawId);
        string other =
            PurchaseAnalyticsLogic.StablePurchaseKey(rawId + "-other");

        Assert.AreEqual(first, second);
        Assert.AreNotEqual(first, other);
        Assert.AreEqual(32, first.Length);
        StringAssert.DoesNotContain(rawId, first);
    }
}
