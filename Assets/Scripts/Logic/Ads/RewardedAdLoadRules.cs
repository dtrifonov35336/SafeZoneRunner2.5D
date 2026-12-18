using System;

/// <summary>
/// Проверки конфигурации rewarded-блока до обращения к Yandex Mobile Ads.
///
/// Пустой или заведомо некорректный ID не должен доходить до нативного
/// запроса: это синхронная ошибка текущей попытки загрузки, которая должна
/// пройти через общий backoff и попасть в rewarded_ad_load_failed.
/// </summary>
public static class RewardedAdLoadRules
{
    public const string YandexRewardedPrefix = "R-M-";
    public const string DemoPrefix = "demo-";
    public const int MaxAdUnitIdLength = 128;

    /// <summary>
    /// Допускает production-блок Яндекс Рекламы формата R-M-... и
    /// официальные демо-блоки с префиксом demo-. Пробелы и управляющие
    /// символы в ID недопустимы.
    /// </summary>
    public static bool IsValidAdUnitId(string adUnitId)
    {
        if (string.IsNullOrWhiteSpace(adUnitId))
            return false;

        if (adUnitId.Length > MaxAdUnitIdLength)
            return false;

        for (int i = 0; i < adUnitId.Length; i++)
        {
            char character = adUnitId[i];

            if (char.IsWhiteSpace(character) ||
                char.IsControl(character))
            {
                return false;
            }
        }

        if (adUnitId.StartsWith(
                DemoPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return adUnitId.Length > DemoPrefix.Length;
        }

        return adUnitId.StartsWith(
                   YandexRewardedPrefix,
                   StringComparison.Ordinal) &&
               adUnitId.Length > YandexRewardedPrefix.Length;
    }
}
