using NUnit.Framework;

/// <summary>
/// Проверки разбора impression-level revenue Yandex Mobile Ads 8.3.0.
/// Сумма — десятичная строка в валюте currency; revenueUSD не подменяет
/// исходную валюту; нулевой/отсутствующий/некорректный доход не становится
/// фиктивной выручкой.
/// </summary>
public class AdRevenueParserTests
{
    private const string ValidJson =
        "{\"ad_unit_id\":\"R-M-20283523-1\",\"adType\":\"rewarded\"," +
        "\"currency\":\"RUB\",\"revenue\":\"0.123456\"," +
        "\"revenueUSD\":\"0.0013\",\"precision\":\"estimated\"," +
        "\"network\":{\"name\":\"yandex\",\"ad_unit_id\":\"net-1\"}}";

    [Test]
    public void ValidImpressionData_IsParsedInOriginalCurrency()
    {
        AdRevenueInfo info;

        Assert.IsTrue(AdRevenueParser.TryParse(ValidJson, out info));
        Assert.IsTrue(info.HasValidJson);
        Assert.IsTrue(info.HasRevenue);
        Assert.AreEqual(0.123456m, info.Revenue);
        Assert.AreEqual("RUB", info.Currency);
        Assert.AreEqual("estimated", info.Precision);
        Assert.AreEqual("R-M-20283523-1", info.AdUnitId);
        Assert.AreEqual("yandex", info.NetworkName);
        Assert.AreEqual("net-1", info.NetworkAdUnitId);
        Assert.AreEqual("yandex", info.AdNetwork);
    }

    [Test]
    public void RevenueUsd_IsNotUsedInsteadOfSourceRevenue()
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":\"EUR\",\"revenue\":\"2.50\"," +
            "\"revenueUSD\":\"2.73\",\"precision\":\"publisher_defined\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsTrue(info.HasRevenue);
        Assert.AreEqual(2.50m, info.Revenue);
        Assert.AreEqual("EUR", info.Currency);
        Assert.AreEqual("publisher_defined", info.Precision);
    }

    [Test]
    public void RevenueUsdOnly_IsNotTreatedAsRevenue()
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":\"USD\",\"revenueUSD\":\"1.25\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsFalse(info.HasRevenue);
    }

    [Test]
    public void ZeroRevenue_IsNotBillable()
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":\"RUB\",\"revenue\":\"0\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsFalse(info.HasRevenue);
        Assert.AreEqual(0m, info.Revenue);
    }

    [TestCase("")]
    [TestCase("not-a-number")]
    [TestCase("-1.5")]
    [TestCase("NaN")]
    public void MissingOrInvalidRevenue_IsNotBillable(string revenue)
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":\"RUB\",\"revenue\":\"" + revenue + "\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsFalse(info.HasRevenue);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("RU")]
    [TestCase("RUBLE")]
    [TestCase("R1B")]
    public void MissingOrInvalidCurrency_IsNotBillable(string currency)
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":" +
            (currency == null ? "null" : "\"" + currency + "\"") +
            ",\"revenue\":\"1.25\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsFalse(info.HasRevenue);
    }

    [Test]
    public void NetworkFallback_IsYandexAndUnknownPrecisionIsIgnored()
    {
        AdRevenueInfo info;
        string raw =
            "{\"currency\":\"RUB\",\"revenue\":\"0.01\"," +
            "\"precision\":\"totally_made_up\"}";

        Assert.IsTrue(AdRevenueParser.TryParse(raw, out info));
        Assert.IsTrue(info.HasRevenue);
        Assert.AreEqual("yandex", info.AdNetwork);
        Assert.IsNull(info.Precision);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not json")]
    [TestCase("[]")]
    public void InvalidOrNullRawData_IsRejectedSafely(string raw)
    {
        AdRevenueInfo info;

        Assert.IsFalse(AdRevenueParser.TryParse(raw, out info));
        Assert.IsNotNull(info);
        Assert.IsFalse(info.HasRevenue);
    }

    [Test]
    public void EmptyJson_IsValidButNotBillable()
    {
        AdRevenueInfo info;

        Assert.IsTrue(AdRevenueParser.TryParse("{}", out info));
        Assert.IsTrue(info.HasValidJson);
        Assert.IsFalse(info.HasRevenue);
    }
}
