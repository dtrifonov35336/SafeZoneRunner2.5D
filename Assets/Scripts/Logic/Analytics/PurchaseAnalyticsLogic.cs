using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Чистая логика аналитики RuStore Pay: товары, валюты, минорные единицы
/// и стабильный ключ дедупликации. Не обращается к SDK, сцене или PlayerPrefs.
/// </summary>
public static class PurchaseAnalyticsLogic
{
    public static readonly string[] KnownProductIds =
    {
        "pack_coins",
        "big_pack_coin",
        "pack_crystals",
        "big_pack_crystals",
        "pack_survivor",
        "pack_weapons"
    };

    private static readonly HashSet<string> ZeroDecimalCurrencies =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW",
            "PYG", "RWF", "UGX", "UYI", "VND", "VUV", "XAF", "XOF",
            "XPF"
        };

    private static readonly HashSet<string> ThreeDecimalCurrencies =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND"
        };

    public static bool IsKnownProductId(string productId)
    {
        if (string.IsNullOrWhiteSpace(productId))
            return false;

        for (int i = 0; i < KnownProductIds.Length; i++)
        {
            if (KnownProductIds[i] == productId)
                return true;
        }

        return false;
    }

    public static bool TryNormalizeCurrency(
        string raw,
        out string currency)
    {
        currency = null;

        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string value = raw.Trim().ToUpperInvariant();

        if (value.Length != 3)
            return false;

        for (int i = 0; i < 3; i++)
        {
            if (value[i] < 'A' || value[i] > 'Z')
                return false;
        }

        currency = value;
        return true;
    }

    public static int GetMinorUnitExponent(string currency)
    {
        string normalized = null;

        if (!TryNormalizeCurrency(currency, out normalized))
            return 2;

        if (ZeroDecimalCurrencies.Contains(normalized))
            return 0;

        if (ThreeDecimalCurrencies.Contains(normalized))
            return 3;

        return 2;
    }

    /// <summary>
    /// Переводит цену в минимальных единицах RuStore (копейки для RUB)
    /// в микроединицы для AppMetrica Revenue API.
    /// Возвращает false для отрицательных/нулевых сумм и переполнения.
    /// </summary>
    public static bool TryPriceMinorToMicros(
        int priceMinor,
        string currency,
        out long priceMicros)
    {
        priceMicros = 0;

        string normalized = null;

        if (!TryNormalizeCurrency(currency, out normalized))
            return false;

        if (priceMinor <= 0)
            return false;

        int exponent = GetMinorUnitExponent(normalized);
        long multiplier = 1;

        for (int i = exponent; i < 6; i++)
            multiplier *= 10;

        try
        {
            checked
            {
                priceMicros = (long)priceMinor * multiplier;
            }
        }
        catch (OverflowException)
        {
            priceMicros = 0;
            return false;
        }

        return priceMicros > 0;
    }

    /// <summary>Цена в основных единицах для числового параметра price.</summary>
    public static decimal PriceMinorToMajor(
        int priceMinor,
        string currency)
    {
        int exponent = GetMinorUnitExponent(currency);
        decimal divisor = 1m;

        for (int i = 0; i < exponent; i++)
            divisor *= 10m;

        return (decimal)priceMinor / divisor;
    }

    public static string FormatMajor(
        int priceMinor,
        string currency)
    {
        return PriceMinorToMajor(priceMinor, currency).ToString(
            "0.######",
            CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Проверка достаточности данных для purchase_succeeded.
    /// Товар должен быть из известного каталога, purchaseId — непустым,
    /// количество — положительным; подтверждение обязательно.
    /// </summary>
    public static bool IsValidConfirmedPurchase(
        string requestedProductId,
        string resultProductId,
        string purchaseId,
        int quantity,
        bool confirmed)
    {
        return confirmed &&
            IsKnownProductId(requestedProductId) &&
            requestedProductId == resultProductId &&
            !string.IsNullOrWhiteSpace(purchaseId) &&
            purchaseId.Length <= 200 &&
            quantity >= 1;
    }

    /// <summary>
    /// Стабильный (не зависящий от запуска) ключ для локального журнала
    /// отправленных покупок. Сам purchaseId в журнал не пишется.
    /// </summary>
    public static string StablePurchaseKey(string purchaseId)
    {
        if (string.IsNullOrEmpty(purchaseId))
            return "empty";

        using (SHA256 sha = SHA256.Create())
        {
            byte[] bytes = sha.ComputeHash(
                Encoding.UTF8.GetBytes(purchaseId));

            StringBuilder builder = new StringBuilder(32);

            for (int i = 0; i < 16 && i < bytes.Length; i++)
                builder.Append(bytes[i].ToString("x2"));

            return builder.ToString();
        }
    }
}
