// Генератор статической страницы GitHub Pages с документами по персональным данным.
//
// Источник истины — тексты в Assets/Resources/Privacy. Скрипт копирует их
// байт-в-байт и дополнительно формирует HTML-версии без изменения текста.
//
// Запуск: node Docs/build-pages-site.js

"use strict";

const fs = require("fs");
const path = require("path");

const repoRoot = path.resolve(__dirname, "..");
const sourceDir = path.join(repoRoot, "Assets", "Resources", "Privacy");
const outputDir = path.join(__dirname, "pages-site");

function htmlEscape(value) {
    return String(value)
        .replace(/&/g, "&amp;")
        .replace(/</g, "&lt;")
        .replace(/>/g, "&gt;")
        .replace(/"/g, "&quot;")
        .replace(/'/g, "&#39;");
}

function writeUtf8(filePath, text) {
    fs.writeFileSync(filePath, text, { encoding: "utf8" });
}

const documents = [
    {
        file: "privacy_policy.txt",
        page: "privacy_policy.html",
        title: "Политика конфиденциальности",
        short: "Политика конфиденциальности"
    },
    {
        file: "consent_analytics.txt",
        page: "consent_analytics.html",
        title: "Согласие на обработку данных для аналитики",
        short: "Согласие на аналитику"
    },
    {
        file: "consent_ads.txt",
        page: "consent_ads.html",
        title: "Согласие на обработку данных для показа рекламы",
        short: "Согласие на рекламу"
    }
];

fs.rmSync(outputDir, { recursive: true, force: true });
fs.mkdirSync(outputDir, { recursive: true });

writeUtf8(path.join(outputDir, ".nojekyll"), "");

const navHtml = `    <nav class="nav" aria-label="Документы">
      <a href="privacy_policy.html">Политика конфиденциальности</a>
      <a href="consent_analytics.html">Согласие на аналитику</a>
      <a href="consent_ads.html">Согласие на рекламу</a>
    </nav>`;

const pageTemplate = `<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>__TITLE__ — Safe Zone Runner</title>
<style>
:root { color-scheme: light dark; }
* { box-sizing: border-box; }
body {
  margin: 0;
  font-family: system-ui, -apple-system, "Segoe UI", Roboto, Arial, sans-serif;
  line-height: 1.55;
  background: #f4f6f8;
  color: #1b1f23;
}
header { background: #1f3b2c; color: #eef5f0; padding: 14px 20px; }
header a { color: #eef5f0; font-weight: 600; text-decoration: none; }
header span { color: #b9d2c2; }
.wrap { max-width: 900px; margin: 0 auto; padding: 0 20px; }
main { padding: 26px 20px 40px; }
h1 { font-size: 24px; margin: 18px 0 8px; }
.meta { color: #5b6670; font-size: 14px; margin: 6px 0; }
.nav { display: flex; flex-wrap: wrap; gap: 10px; margin: 0 0 18px; }
.nav a {
  display: inline-block;
  padding: 7px 12px;
  border: 1px solid #cdd6dd;
  border-radius: 8px;
  background: #ffffff;
  color: #1f3b2c;
  text-decoration: none;
  font-size: 14px;
}
.nav a:hover { background: #eaf1ec; }
pre.doc {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  background: #ffffff;
  border: 1px solid #d7dbe0;
  border-radius: 10px;
  padding: 20px;
  font-size: 15px;
  font-family: inherit;
}
footer { padding: 18px 20px 30px; color: #5b6670; font-size: 13px; }
footer a { color: #2c5c41; }
</style>
</head>
<body>
<header>
  <div class="wrap"><a href="./">Safe Zone Runner</a> · <span>документы по обработке персональных данных</span></div>
</header>
<main class="wrap">
__NAV__
<h1>__TITLE__</h1>
<p class="meta">Версия 6. Редакция от 14.12.2026. Текст приведён без изменений.</p>
<pre class="doc">__TEXT__</pre>
<p class="meta"><a href="__PLAIN__">Скачать исходный текст в .txt</a> · <a href="./">К списку документов</a></p>
</main>
<footer class="wrap">
  Safe Zone Runner · документы опубликованы для пользователей и для карточки приложения в RuStore.
</footer>
</body>
</html>
`;

for (const doc of documents) {
    const sourcePath = path.join(sourceDir, doc.file);

    if (!fs.existsSync(sourcePath)) {
        throw new Error("Не найден документ: " + sourcePath);
    }

    // Точная копия исходного текста (байт-в-байт).
    fs.copyFileSync(sourcePath, path.join(outputDir, doc.file));

    const text = fs.readFileSync(sourcePath, "utf8");
    const html = pageTemplate
        .replace("__TITLE__", htmlEscape(doc.title))
        .replace("__NAV__", navHtml)
        .replace("__TEXT__", htmlEscape(text))
        .replace("__PLAIN__", doc.file);

    writeUtf8(path.join(outputDir, doc.page), html);
}

const indexTemplate = `<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Safe Zone Runner — документы по обработке персональных данных</title>
<style>
:root { color-scheme: light dark; }
* { box-sizing: border-box; }
body {
  margin: 0;
  font-family: system-ui, -apple-system, "Segoe UI", Roboto, Arial, sans-serif;
  line-height: 1.55;
  background: #f4f6f8;
  color: #1b1f23;
}
header { background: #1f3b2c; color: #eef5f0; padding: 22px 20px; }
header .label { color: #b9d2c2; font-size: 14px; }
header h1 { margin: 4px 0 0; font-size: 22px; color: #ffffff; }
.wrap { max-width: 900px; margin: 0 auto; padding: 0 20px; }
main { padding: 26px 20px 30px; }
p.intro { margin: 0 0 20px; }
.cards { display: grid; gap: 14px; }
.card { background: #ffffff; border: 1px solid #d7dbe0; border-radius: 10px; padding: 16px 18px; }
.card h2 { margin: 0 0 6px; font-size: 18px; }
.card p { margin: 0 0 10px; color: #5b6670; font-size: 14px; }
.card .links { display: flex; flex-wrap: wrap; gap: 10px; }
.card a {
  display: inline-block;
  padding: 7px 12px;
  border: 1px solid #cdd6dd;
  border-radius: 8px;
  color: #1f3b2c;
  text-decoration: none;
  font-size: 14px;
}
.card a:hover { background: #eaf1ec; }
ul.notes { margin: 18px 0 0; padding-left: 20px; color: #3d474f; font-size: 14px; }
ul.notes li { margin: 6px 0; }
footer { padding: 18px 20px 34px; color: #5b6670; font-size: 13px; }
footer a { color: #2c5c41; }
</style>
</head>
<body>
<header>
  <div class="wrap">
    <div class="label">Safe Zone Runner</div>
    <h1>Документы по обработке персональных данных</h1>
  </div>
</header>
<main class="wrap">
  <p class="intro">
    На этой странице опубликованы действующие документы мобильного приложения Safe Zone Runner.
    Документы приведены без изменений по сравнению с редакцией, включённой в приложение.
    Актуальная редакция — версия 6 от 14.12.2026.
  </p>

  <div class="cards">
    <div class="card">
      <h2>Политика конфиденциальности и обработки персональных данных</h2>
      <p>Порядок обработки и защиты персональных данных, права пользователя, реквизиты Оператора.</p>
      <div class="links">
        <a href="privacy_policy.html">Открыть</a>
        <a href="privacy_policy.txt">Скачать .txt</a>
      </div>
    </div>
    <div class="card">
      <h2>Согласие на обработку данных для аналитики</h2>
      <p>Необязательная аналитика AppMetrica. Доступна только пользователям 18 лет и старше.</p>
      <div class="links">
        <a href="consent_analytics.html">Открыть</a>
        <a href="consent_analytics.txt">Скачать .txt</a>
      </div>
    </div>
    <div class="card">
      <h2>Согласие на обработку данных для показа рекламы</h2>
      <p>Необязательная реклама Yandex Mobile Ads и РСЯ. Доступна только пользователям 18 лет и старше.</p>
      <div class="links">
        <a href="consent_ads.html">Открыть</a>
        <a href="consent_ads.txt">Скачать .txt</a>
      </div>
    </div>
  </div>

  <ul class="notes">
    <li>Основной игровой процесс доступен независимо от возраста и от отказа от необязательных функций.</li>
    <li>Необязательная аналитика и реклама не активируются для пользователей младше 18 лет.</li>
    <li>Предыдущие редакции документов сохраняются в истории git-репозитория проекта.</li>
    <li>Оператор и его реквизиты указаны в разделе 13 Политики конфиденциальности.</li>
  </ul>
</main>
<footer class="wrap">
  Статическая страница без форм. Документы опубликованы для пользователей и для карточки приложения в RuStore.
</footer>
</body>
</html>
`;

writeUtf8(path.join(outputDir, "index.html"), indexTemplate);

const readme = `# Страница документов по персональным данным

Публичная статическая страница с действующими документами приложения
Safe Zone Runner для GitHub Pages.

## Источник истины

Тексты документов берутся из приложения:

- \`Assets/Resources/Privacy/privacy_policy.txt\`
- \`Assets/Resources/Privacy/consent_analytics.txt\`
- \`Assets/Resources/Privacy/consent_ads.txt\`

Файлы \`*.txt\` в этой ветке — точная копия исходных текстов.
HTML-страницы сгенерированы из них без изменения текста
(скрипт \`Docs/build-pages-site.js\` в ветке \`main\`).

## Публикация

Ветка публикации: \`gh-pages\` (корень репозитория).

## Версия

Версия 6. Редакция от 14.12.2026.

При изменении текстов документов страницу нужно перегенерировать и обновить
ветку \`gh-pages\`; историю предыдущих редакций удалять нельзя.
`;

writeUtf8(path.join(outputDir, "README.md"), readme);

console.log("Site built at: " + outputDir);
for (const name of fs.readdirSync(outputDir).sort()) {
    const stat = fs.statSync(path.join(outputDir, name));
    console.log("  " + name + "  (" + stat.size + " bytes)");
}
