using System.IO;
using NUnit.Framework;

/// <summary>
/// Статический аудит источников: покупки RuStore не должны обходить
/// типизированный гейт AppMetricaBootstrap и передавать сырые платёжные
/// данные; рекламные события должны проходить через единый гейт.
/// </summary>
public class PrivacyDataAuditTests
{
    [Test]
    public void Shop_PurchaseAnalytics_DoesNotSendRawPaymentData()
    {
        string path = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "Shop",
            "ShopManager.cs");

        Assert.IsTrue(File.Exists(path));

        string source = File.ReadAllText(path);

        StringAssert.DoesNotContain(
            "inapp_purchase_",
            source,
            "Устаревшие негейтированные purchase-события не возвращаются.");
        StringAssert.DoesNotContain(
            "AppMetrica.ReportRevenue",
            source,
            "ShopManager не должен обходить гейт AppMetricaBootstrap.");
        StringAssert.DoesNotContain(
            "AppMetrica.ReportEvent",
            source);
        StringAssert.Contains(
            "AppMetricaBootstrap.TrackPurchaseSucceeded",
            source,
            "Успешная покупка должна идти через типизированный гейт.");
        StringAssert.Contains(
            "AnalyticsValues.PriceSourcePurchase",
            source,
            "Подтверждённая сумма должна маркироваться price_source=purchase.");
        StringAssert.Contains(
            "AnalyticsValues.PriceSourceCatalog",
            source,
            "Каталожный fallback должен явно маркироваться price_source=catalog.");
        StringAssert.Contains(
            "GetPurchase",
            source,
            "Должна запрашиваться подтверждённая сумма покупки.");
    }

    [Test]
    public void YandexSdkAnalyticsReporter_IsDisabled()
    {
        string manifestPath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Plugins",
            "Android",
            "AndroidManifest.xml");

        Assert.IsTrue(File.Exists(manifestPath));

        string manifest = File.ReadAllText(manifestPath);

        StringAssert.Contains(
            "com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED",
            manifest,
            "В манифесте должен быть явный переключатель аналитики рекламного SDK.");

        StringAssert.Contains(
            "android:name=\"com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED\" android:value=\"false\"",
            manifest,
            "Встроенная аналитика Yandex Mobile Ads должна быть выключена.");

        string consentPath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "3D",
            "UI",
            "PrivacyConsent3D.cs");

        Assert.IsTrue(File.Exists(consentPath));

        string consent = File.ReadAllText(consentPath);

        StringAssert.Contains(
            "setAppAdAnalyticsReporting",
            consent,
            "Должен быть явный вызов отключения ad-отчётности SDK.");
    }

    [Test]
    public void RewardedAds_OnlyUsesConsentGatedAdEventHelper()
    {
        string path = Path.Combine(
            Directory.GetCurrentDirectory(),
            "Assets",
            "Scripts",
            "3D",
            "UI",
            "RewardedAdsManager3D.cs");

        Assert.IsTrue(File.Exists(path));

        string source = File.ReadAllText(path);

        int directCalls = 0;
        int index = 0;

        while ((index = source.IndexOf(
            "AppMetricaBootstrap.TrackEvent(",
            index,
            System.StringComparison.Ordinal)) >= 0)
        {
            directCalls++;
            index += 10;
        }

        Assert.LessOrEqual(
            directCalls,
            2,
            "Прямые вызовы TrackEvent допустимы только внутри TrackAdEvent.");
    }
}
