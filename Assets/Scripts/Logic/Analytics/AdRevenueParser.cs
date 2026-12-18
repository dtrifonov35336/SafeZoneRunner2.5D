using System;
using System.Globalization;
using UnityEngine;

/// <summary>Разобранные impression-level данные Yandex Mobile Ads (ILRD).</summary>
public sealed class AdRevenueInfo
{
    public string AdUnitId;
    public string AdType;
    public string Currency;
    public decimal Revenue;
    public string Precision;
    public string NetworkName;
    public string NetworkAdUnitId;
    public bool HasValidJson;
    public bool HasRevenue;

    /// <summary>
    /// Доход в валюте из поля currency. revenueUSD намеренно не используется:
    /// AppMetrica Ad Revenue принимает исходную валюту показа.
    /// </summary>
    public string AdNetwork
    {
        get
        {
            return string.IsNullOrWhiteSpace(NetworkName)
                ? AnalyticsValues.AdNetworkYandex
                : NetworkName.Trim();
        }
    }
}

/// <summary>
/// Разбор impression-level revenue Yandex Mobile Ads 8.3.0.
///
/// По документации ILRD rawData — JSON-строка с полями:
/// ad_unit_id, adType, currency, revenue, revenueUSD, precision,
/// network.name, network.ad_unit_id. revenue — десятичная строка в
/// валюте currency, НЕ в micros. Нулевой, отрицательный, отсутствующий
/// или некорректный revenue не должен превращаться в фиктивную выручку.
/// </summary>
public static class AdRevenueParser
{
    private static readonly string[] AllowedPrecision =
    {
        "publisher_defined",
        "estimated"
    };

    [Serializable]
    private sealed class NetworkPayload
    {
        public string name;
        public string ad_unit_id;
    }

    [Serializable]
    private sealed class ImpressionPayload
    {
        public string ad_unit_id;
        public string adType;
        public string currency;
        public string revenue;
        public string revenueUSD;
        public string precision;
        public NetworkPayload network;
    }

    public static bool TryParse(
        string rawData,
        out AdRevenueInfo info)
    {
        info = new AdRevenueInfo();

        if (string.IsNullOrWhiteSpace(rawData))
            return false;

        ImpressionPayload payload = null;

        try
        {
            payload = JsonUtility.FromJson<ImpressionPayload>(rawData);
        }
        catch (Exception)
        {
            return false;
        }

        if (payload == null)
            return false;

        info.HasValidJson = true;
        info.AdUnitId = SafeText(payload.ad_unit_id, 100);
        info.AdType = SafeText(payload.adType, 40);
        info.Precision = NormalizePrecision(payload.precision);
        info.Currency = NormalizeCurrency(payload.currency);

        if (payload.network != null)
        {
            info.NetworkName = SafeText(payload.network.name, 100);
            info.NetworkAdUnitId =
                SafeText(payload.network.ad_unit_id, 100);
        }

        decimal revenue;

        if (!decimal.TryParse(
                payload.revenue,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out revenue))
        {
            return true;
        }

        if (revenue <= 0m || info.Currency == null)
            return true;

        info.Revenue = revenue;
        info.HasRevenue = true;
        return true;
    }

    private static string NormalizeCurrency(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string value = raw.Trim().ToUpperInvariant();

        if (value.Length != 3)
            return null;

        for (int i = 0; i < 3; i++)
        {
            if (value[i] < 'A' || value[i] > 'Z')
                return null;
        }

        return value;
    }

    private static string NormalizePrecision(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string value = raw.Trim().ToLowerInvariant();

        for (int i = 0; i < AllowedPrecision.Length; i++)
        {
            if (AllowedPrecision[i] == value)
                return value;
        }

        return null;
    }

    private static string SafeText(string raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string value = raw.Trim();

        if (value.Length > maxLength)
            value = value.Substring(0, maxLength);

        return value;
    }
}
