using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

/// <summary>
/// Статический аудит Android-конфигурации (без сборки APK/AAB):
///  * автоматическая инициализация Yandex Mobile Ads отключена;
///  * встроенная AppMetrica-отчётность рекламного SDK отключена;
///  * PlayerPrefs исключены из Android Auto Backup и device-transfer;
///  * Unity-пакеты используют официально совместимую пару
///    Yandex 8.3.0 + AppMetrica Unity 6.10.0 (native analytics 8.4.1)
///    без Gradle force.
///
/// Это проверка исходных файлов, а не merged manifest и не поведение
/// нативного SDK. Итоговый manifest и backup проверяются только сборкой
/// и Android-устройством.
/// </summary>
public class AndroidPrivacyConfigAuditTests
{
    private static string Root =>
        Directory.GetCurrentDirectory();

    [Test]
    public void Manifest_DisablesYandexAutomaticInitialization()
    {
        XDocument manifest = LoadXml(
            "Assets/Plugins/Android/AndroidManifest.xml");

        XNamespace android =
            "http://schemas.android.com/apk/res/android";

        var metaData = manifest
            .Descendants("meta-data")
            .ToList();

        var automatic = metaData.FirstOrDefault(m =>
            (string)m.Attribute(android + "name") ==
            "com.yandex.mobile.ads.AUTOMATIC_SDK_INITIALIZATION");

        Assert.IsNotNull(
            automatic,
            "Yandex SDK не должен инициализироваться автоматически.");

        Assert.AreEqual(
            "false",
            (string)automatic.Attribute(android + "value"));
    }

    [Test]
    public void Manifest_DisablesYandexBuiltInAppMetricaReporting()
    {
        XDocument manifest = LoadXml(
            "Assets/Plugins/Android/AndroidManifest.xml");

        XNamespace android =
            "http://schemas.android.com/apk/res/android";

        var reporting = manifest
            .Descendants("meta-data")
            .FirstOrDefault(m =>
                (string)m.Attribute(android + "name") ==
                "com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED");

        Assert.IsNotNull(reporting);
        Assert.AreEqual(
            "false",
            (string)reporting.Attribute(android + "value"),
            "Встроенная AppMetrica-отчётность рекламного SDK должна быть выключена.");
    }

    [Test]
    public void Manifest_ReferencesBackupAndExtractionRules()
    {
        XDocument manifest = LoadXml(
            "Assets/Plugins/Android/AndroidManifest.xml");

        XNamespace android =
            "http://schemas.android.com/apk/res/android";

        XElement application = manifest
            .Descendants("application")
            .First();

        Assert.AreEqual(
            "@xml/safezone_backup_rules",
            (string)application.Attribute(
                android + "fullBackupContent"),
            "Нужны правила Android Auto Backup (Android 6–11).");

        Assert.AreEqual(
            "@xml/safezone_data_extraction_rules",
            (string)application.Attribute(
                android + "dataExtractionRules"),
            "Нужны правила data extraction (Android 12+).");
    }

    [Test]
    public void BackupRules_ExcludeAllSharedPreferences()
    {
        XDocument rules = LoadXml(
            "Assets/Plugins/Android/SafeZonePrivacy.androidlib/" +
            "res/xml/safezone_backup_rules.xml");

        var exclude = rules
            .Descendants("exclude")
            .FirstOrDefault(e =>
                (string)e.Attribute("domain") == "sharedpref");

        Assert.IsNotNull(
            exclude,
            "PlayerPrefs (возраст, согласия, журнал) не должны попадать в Auto Backup.");

        Assert.AreEqual(".", (string)exclude.Attribute("path"));
    }

    [Test]
    public void DataExtractionRules_ExcludeSharedPreferencesFromCloudAndTransfer()
    {
        XDocument rules = LoadXml(
            "Assets/Plugins/Android/SafeZonePrivacy.androidlib/" +
            "res/xml/safezone_data_extraction_rules.xml");

        foreach (string section in new[] { "cloud-backup", "device-transfer" })
        {
            var exclude = rules
                .Descendants(section)
                .Descendants("exclude")
                .FirstOrDefault(e =>
                    (string)e.Attribute("domain") == "sharedpref");

            Assert.IsNotNull(
                exclude,
                "Раздел " + section + " должен исключать sharedpref.");

            Assert.AreEqual(".", (string)exclude.Attribute("path"));
        }
    }

    [Test]
    public void UnityPackagesUseOfficiallyCompatibleYandexAppMetricaPair()
    {
        string manifest = File.ReadAllText(
            Path.Combine(Root, "Packages/manifest.json"));

        StringAssert.Contains(
            "\"com.yandex.mobileads\": \"8.3.0\"",
            manifest,
            "Yandex Unity 8.3.0 — последняя версия, чьи native-зависимости " +
            "совместимы с AppMetrica Unity 6.10.0 (analytics 8.4.1).");

        StringAssert.Contains(
            "appmetrica-unity-plugin.git#v6.10.0",
            manifest,
            "AppMetrica Unity должна оставаться на 6.10.0.");

        string gradle = File.ReadAllText(
            Path.Combine(
                Root,
                "Assets/Plugins/Android/mainTemplate.gradle"));

        StringAssert.Contains(
            "com.yandex.android:mobileads:8.3.0",
            gradle,
            "Native Yandex Mobile Ads должен соответствовать Unity-плагину 8.3.0.");

        StringAssert.Contains(
            "io.appmetrica.analytics:analytics:8.4.1",
            gradle,
            "AppMetrica native 8.4.1 удовлетворяет диапазону Yandex 8.3.0 [8.3.0,9.0.0).");

        StringAssert.DoesNotContain(
            "resolutionStrategy",
            gradle,
            "Официально совместимая пара не требует force-обхода Gradle.");
    }

    private static XDocument LoadXml(string relativePath)
    {
        string path = Path.Combine(Root, relativePath);

        Assert.IsTrue(
            File.Exists(path),
            "Не найден файл: " + relativePath);

        return XDocument.Load(path);
    }
}
