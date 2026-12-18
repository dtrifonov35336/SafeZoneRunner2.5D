using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Безопасный построитель JSON-параметров события AppMetrica.
///
/// Возможности намеренно ограничены: строки, целые, дробные и логические
/// значения, ограниченные перечисления. Ключи проверяются на snake_case,
/// строки обрезаются, дубли ключей перезаписываются, общее число параметров
/// ограничено. Это защищает от случайной передачи лишних или слишком
/// длинных данных и от некорректного JSON.
/// </summary>
public sealed class AnalyticsPayload
{
    public const int MaxParameters = 24;
    public const int MaxStringLength = 200;
    public const int MaxKeyLength = 40;

    private readonly List<KeyValuePair<string, string>> entries =
        new List<KeyValuePair<string, string>>();

    public int Count
    {
        get { return entries.Count; }
    }

    public IEnumerable<KeyValuePair<string, string>> Entries
    {
        get { return entries; }
    }

    public AnalyticsPayload AddString(string key, string value)
    {
        return AddString(key, value, MaxStringLength);
    }

    public AnalyticsPayload AddString(
        string key,
        string value,
        int maxLength)
    {
        if (!IsValidKey(key) || value == null)
            return this;

        string cleaned = CleanString(value, maxLength);

        if (cleaned.Length == 0)
            return this;

        return Put(key, Quote(cleaned));
    }

    public AnalyticsPayload AddInt(string key, int value)
    {
        if (!IsValidKey(key))
            return this;

        return Put(
            key,
            value.ToString(CultureInfo.InvariantCulture));
    }

    public AnalyticsPayload AddLong(string key, long value)
    {
        if (!IsValidKey(key))
            return this;

        return Put(
            key,
            value.ToString(CultureInfo.InvariantCulture));
    }

    public AnalyticsPayload AddBool(string key, bool value)
    {
        if (!IsValidKey(key))
            return this;

        return Put(key, value ? "true" : "false");
    }

    public AnalyticsPayload AddNumber(string key, decimal value)
    {
        if (!IsValidKey(key))
            return this;

        string text = value.ToString(
            "0.######",
            CultureInfo.InvariantCulture);

        if (text.Length == 0 || text == "-0")
            text = "0";

        return Put(key, text);
    }

    /// <summary>
    /// Добавляет значение только из разрешённого множества. Неизвестное
    /// значение сводится к "other", если оно разрешено, иначе опускается.
    /// Это ограничивает кардинальность параметров.
    /// </summary>
    public AnalyticsPayload AddChoice(
        string key,
        string value,
        params string[] allowed)
    {
        if (!IsValidKey(key) || allowed == null || value == null)
            return this;

        string normalized = value.Trim().ToLowerInvariant();
        bool known = false;
        bool allowsOther = false;

        for (int i = 0; i < allowed.Length; i++)
        {
            string candidate = allowed[i];

            if (candidate == null)
                continue;

            candidate = candidate.ToLowerInvariant();

            if (candidate == normalized)
                known = true;

            if (candidate == "other")
                allowsOther = true;
        }

        if (known)
            return AddString(key, normalized);

        if (allowsOther)
            return AddString(key, "other");

        return this;
    }

    /// <summary>Сырое JSON-значение параметра (для тестов и диагностики).</summary>
    public string GetValue(string key)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Key == key)
                return entries[i].Value;
        }

        return null;
    }

    public string ToJson()
    {
        if (entries.Count == 0)
            return "{}";

        StringBuilder builder = new StringBuilder();
        builder.Append('{');

        for (int i = 0; i < entries.Count; i++)
        {
            if (i > 0)
                builder.Append(',');

            builder.Append('"');
            builder.Append(entries[i].Key);
            builder.Append("\":");
            builder.Append(entries[i].Value);
        }

        builder.Append('}');
        return builder.ToString();
    }

    public override string ToString()
    {
        return ToJson();
    }

    private AnalyticsPayload Put(string key, string jsonValue)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Key == key)
            {
                entries[i] = new KeyValuePair<string, string>(
                    key,
                    jsonValue);
                return this;
            }
        }

        if (entries.Count >= MaxParameters)
            return this;

        entries.Add(new KeyValuePair<string, string>(key, jsonValue));
        return this;
    }

    private static bool IsValidKey(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
            return false;

        if (key[0] < 'a' || key[0] > 'z')
            return false;

        for (int i = 1; i < key.Length; i++)
        {
            char c = key[i];

            bool valid =
                (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') ||
                c == '_';

            if (!valid)
                return false;
        }

        return true;
    }

    private static string CleanString(string value, int maxLength)
    {
        if (maxLength <= 0)
            maxLength = MaxStringLength;

        if (maxLength > MaxStringLength)
            maxLength = MaxStringLength;

        StringBuilder builder = new StringBuilder(
            Math.Min(value.Length, maxLength));

        for (int i = 0; i < value.Length && builder.Length < maxLength; i++)
        {
            char c = value[i];

            if (char.IsControl(c))
                continue;

            builder.Append(c);
        }

        return builder.ToString().Trim();
    }

    private static string Quote(string value)
    {
        StringBuilder builder = new StringBuilder(value.Length + 2);
        builder.Append('"');

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];

            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        builder.Append("\\u");
                        builder.Append(
                            ((int)c).ToString(
                                "x4",
                                CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }
                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }
}
