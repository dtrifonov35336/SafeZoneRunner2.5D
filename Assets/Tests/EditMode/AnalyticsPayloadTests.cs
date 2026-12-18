using NUnit.Framework;

/// <summary>
/// Чистые проверки построителя JSON-параметров: типы, экранирование,
/// ограничения длины/числа параметров и белый список значений.
/// </summary>
public class AnalyticsPayloadTests
{
    [Test]
    public void EmptyPayload_IsEmptyJsonObject()
    {
        Assert.AreEqual("{}", new AnalyticsPayload().ToJson());
        Assert.AreEqual(0, new AnalyticsPayload().Count);
    }

    [Test]
    public void Strings_AreEscapedAndControlCharactersRemoved()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString("name", "a\"b\\c\n\t");

        string json = payload.ToJson();

        StringAssert.Contains("\"name\":\"a\\\"b\\\\c\"", json);
        StringAssert.DoesNotContain("\n", json);
        StringAssert.DoesNotContain("\t", json);
    }

    [Test]
    public void NumericAndBooleanParameters_AreTypedJsonValues()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddInt("count", 3)
            .AddLong("micros", 99000000L)
            .AddNumber("price", 199.50m)
            .AddBool("flag", true);

        Assert.AreEqual("3", payload.GetValue("count"));
        Assert.AreEqual("99000000", payload.GetValue("micros"));
        Assert.AreEqual("199.5", payload.GetValue("price"));
        Assert.AreEqual("true", payload.GetValue("flag"));
    }

    [Test]
    public void Booleans_AreSerializedWithoutQuotes()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddBool("a", true)
            .AddBool("b", false);

        Assert.AreEqual("true", payload.GetValue("a"));
        Assert.AreEqual("false", payload.GetValue("b"));
        StringAssert.Contains("\"a\":true", payload.ToJson());
        StringAssert.Contains("\"b\":false", payload.ToJson());
    }

    [Test]
    public void Choice_OnlyAllowsWhitelistAndUsesOtherFallback()
    {
        AnalyticsPayload withOther = new AnalyticsPayload()
            .AddChoice("source", "PICKUP", "pickup", "rescue", "other")
            .AddChoice("mode", "unknown_mode", "shelter", "infinite", "other");

        Assert.AreEqual("\"pickup\"", withOther.GetValue("source"));
        Assert.AreEqual("\"other\"", withOther.GetValue("mode"));

        AnalyticsPayload withoutOther = new AnalyticsPayload()
            .AddChoice("mode", "unknown_mode", "shelter", "infinite");

        Assert.IsNull(withoutOther.GetValue("mode"));
        Assert.AreEqual(0, withoutOther.Count);
    }

    [Test]
    public void InvalidKeys_AreIgnored()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString("Bad-Key", "x")
            .AddString("1key", "x")
            .AddString("", "x")
            .AddString("valid_key", "ok");

        Assert.AreEqual(1, payload.Count);
        Assert.AreEqual("\"ok\"", payload.GetValue("valid_key"));
    }

    [Test]
    public void StringLength_IsBounded()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString("long", new string('x', 1000), 500);

        string raw = payload.GetValue("long");

        Assert.IsNotNull(raw);
        Assert.LessOrEqual(
            raw.Length,
            AnalyticsPayload.MaxStringLength + 2);
        Assert.LessOrEqual(raw.Length, 202);
    }

    [Test]
    public void ParameterCount_IsBoundedAndDuplicateKeysReplaceValues()
    {
        AnalyticsPayload payload = new AnalyticsPayload();

        for (int i = 0; i < AnalyticsPayload.MaxParameters + 10; i++)
            payload.AddInt("p" + i, i);

        Assert.AreEqual(AnalyticsPayload.MaxParameters, payload.Count);
        Assert.IsNull(payload.GetValue("p" + AnalyticsPayload.MaxParameters));

        AnalyticsPayload duplicate = new AnalyticsPayload()
            .AddInt("key", 1)
            .AddString("key", "two");

        Assert.AreEqual(1, duplicate.Count);
        Assert.AreEqual("\"two\"", duplicate.GetValue("key"));
    }

    [Test]
    public void NullAndWhitespaceStrings_AreOmitted()
    {
        AnalyticsPayload payload = new AnalyticsPayload()
            .AddString("a", null)
            .AddString("b", "   ")
            .AddString("c", "\u0001\u0002");

        Assert.AreEqual(0, payload.Count);
        Assert.AreEqual("{}", payload.ToJson());
    }
}
