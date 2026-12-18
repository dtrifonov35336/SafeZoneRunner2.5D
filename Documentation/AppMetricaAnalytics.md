# Аналитика AppMetrica в Safe Zone Runner

Документ описывает фактическую реализацию в ветке `main` после задачи по
внедрению AppMetrica Analytics и точечных исправлений по её аудиту
(минимизация `purchaseId`, повторная отправка Revenue/Ad Revenue, семантика
`SendRawEvent`). Все пути указаны относительно корня проекта.

## 0. Кратко об архитектуре

- Unity-плагин AppMetrica — **6.10.0** (native Android `io.appmetrica.analytics:analytics:8.4.1`).
- Yandex Mobile Ads Unity — **8.3.0** (native `com.yandex.android:mobileads:8.3.0`).
- Yandex AppMetrica Ad Revenue adapter — **1.0.0** (присутствует как зависимость
  `com.yandex.mobileads`, но Yandex-сеть не поддерживает).
- RuStore Pay — **11.1.0**, RuStore Core — **10.5.0**, EDM4U — **1.2.187**.

Единая точка отправки — статический класс `AppMetricaBootstrap`
(`Assets/Scripts/Analytics/`):

| Файл | Назначение |
|---|---|
| `AppMetricaBootstrap.cs` | активация, согласия, `ReportEvent`, ручной жизненный цикл штатных сессий, диагностические счётчики |
| `AppMetricaBootstrap.GameEvents.cs` | типизированные игровые события, достижения, обучение, ежедневная награда |
| `AppMetricaBootstrap.Commerce.cs` | покупки RuStore, `purchase_*`, `ReportRevenue`, раздельные состояния события/Revenue и отложенная повторная отправка |
| `AppMetricaBootstrap.Ads.cs` | рекламные события Yandex, `rewarded_ad_impression`, `ReportAdRevenue`, дедупликация impression и повторная отправка |
| `AppMetricaSessionController.cs` | Android-контроллер `OnApplicationPause`/`OnApplicationQuit` для штатных сессий |
| `RunAnalyticsTracker.cs` | runtime-обёртка забега; читает HUD/RunManager и вызывает `SendGameEvent` |

Чистая логика вынесена в `Assets/Scripts/Logic/Analytics/` и не зависит от
AppMetrica или сцен:

- `AnalyticsTaxonomy.cs` — константы имён событий, параметров и допустимых значений;
- `AnalyticsPayload.cs` — безопасный JSON-построитель (строки, целые, long, decimal, bool, whitelist-выборы);
- `AdRevenueParser.cs` — разбор `ImpressionData.rawData` Yandex Mobile Ads 8.3.0;
- `PurchaseAnalyticsLogic.cs` — список товаров, валюты, минорные единицы, SHA-256 ключ журнала;
- `AnalyticsDedupe.cs` — общий стабильный SHA-256-ключ (16 байт, 32 hex) для локальной дедупликации без исходных идентификаторов;
- `RunAnalyticsState.cs` — состояние одного забега, агрегирование ресурсов, одноразовый `run_finished`.

Проверка конфигурации rewarded-блока вынесена в
`Assets/Scripts/Logic/Ads/RewardedAdLoadRules.cs` (`IsValidAdUnitId`),
чтобы пустой или заведомо некорректный ID не доходил до SDK и покрывался
чистыми EditMode-тестами.

Чистая логика рекламного backoff лежит отдельно в
`Assets/Scripts/Logic/Ads/RewardedAdBackoff.cs` (не зависит от SDK, сцены и
таймеров; текущее время передаётся параметром, что позволяет тестировать
паузы 30/60/120/300 без ожидания).

Ограничения построителя: snake_case-ключи до 40 символов, не более 24
параметров, строки обрезаются до 200 символов, управляющие символы удаляются,
неизвестные значения whitelist-параметров сводятся к `other` или опускаются.
Персональные данные, ники, e-mail, телефоны, банковские реквизиты и сырой JSON
платёжного/рекламного SDK в события не передаются. Диагностические логи
выводятся только при `DEVELOPMENT_BUILD` или в Editor; в Release-сборке новые
аналитические `Debug.Log` отключены.

### Конфигурация активации

`AppMetricaBootstrap.BuildConfig()` сохраняет все авто-флаги выключенными:

```csharp
DataSendingEnabled = true,
SessionsAutoTrackingEnabled = false,
AppOpenTrackingEnabled = false,
CrashReporting = false,
NativeCrashReporting = false,
RevenueAutoTrackingEnabled = false,
AdvIdentifiersTracking = false,
LocationTracking = false
```

`SessionsAutoTrackingEnabled=false` не означает отказ от сессий AppMetrica:
используется официальный ручной жизненный цикл `ResumeSession()`/`PauseSession()`
(см. раздел 5). `RevenueAutoTrackingEnabled=false` — потому что вся выручка
RuStore отправляется вручную через `ReportRevenue` с собственной защитой от
дублей. Автоматический Ad Revenue Yandex отключён (см. раздел 4).

### Гейт отправки

`AppMetricaBootstrap.CanSendAnalytics(requireAdsConsent)` требует:

1. `isInitialized` — SDK активирован (а не просто выдано согласие);
2. `IsSendingEnabled` — приложение не отключило отправку после отзыва согласия;
3. `PrivacyConsent3D.HasAnalyticsConsent`;
4. для рекламных событий и Ad Revenue — дополнительно `PrivacyConsent3D.HasAdsConsent`.

Игровые и коммерческие события зависят только от согласия на аналитику.
Покупки, выдача товаров и игровые механики не зависят от согласий: при отказе
просто не отправляются события.

### Семантика `SendRawEvent()` и локальной модели доставки

`SendRawEvent(eventName, jsonValue, requireAdsConsent)` (и обёртки
`SendPayloadEvent`, `SendGameEvent`, `TrackEvent`) возвращает:

- **`true`** — вызов SDK `AppMetrica.ReportEvent` завершился без синхронного
  исключения, и событие передано SDK. Это **не** подтверждение приёма сервером
  AppMetrica: SDK не предоставляет синхронного server acknowledgement.
- **`false`** — событие заблокировано согласием, SDK ещё не активирован,
  имя события некорректно, payload не удалось сериализовать либо вызов SDK
  (или тестовый шов в Editor) выбросил исключение.

Исключения `ReportEvent` перехватываются внутри `SendRawEvent` и не выходят
в игровые скрипты; после неуспешного вызова диагностический счётчик
`TrackedEventCount` и наблюдатель не вызываются. Если наблюдатель сам
выбросил исключение, это не меняет уже успешный результат вызова SDK.
`TrackEvent` остаётся void-обёрткой, поэтому игровые вызовы не зависят от
возвращаемого значения.

Ветки `SendRawEvent` и тестовые швы:

- **Android production/development (`UNITY_ANDROID && !UNITY_EDITOR`)** —
  вызывается реальный `AppMetrica.ReportEvent`; тестовые sender-ы не
  используются. Исключение SDK перехватывается и даёт `false`.
- **Editor и не-Android Development (`UNITY_EDITOR || DEVELOPMENT_BUILD`)** —
  реальный SDK не вызывается; событие передаётся только явно установленному
  `TestReportEventSender`. Если sender равен `null`, возвращается `false`,
  observer и `TrackedEventCount` не обновляются: отсутствие тестового shim
  **не** является успешной отправкой. Успешный вызов делегата без исключения
  даёт `true`, исключение делегата — `false`; наружу исключение не выходит.
- **Прочие Release-платформы** — SDK недоступен, возвращается `false`.

Аналогично для Revenue/Ad Revenue: в Editor/Development отсутствие
`TestReportRevenueSender`/`TestReportAdRevenueSender` не считается успехом —
вызов перехватывается как ошибка, pending-запись остаётся для повтора.
Тестовые shim-ы существуют только при `UNITY_EDITOR || DEVELOPMENT_BUILD`
(в Release не компилируются), сбрасываются в `ResetStaticState` и не влияют
на production-вызовы SDK. Поэтому тесты обязаны явно устанавливать
успешные sender-ы для положительных сценариев; тесты отсутствующего sender
проверяют `false`.

`TrackedEventCount`, `TrackedRevenueCount`, `TrackedAdRevenueCount` — это
локальные счётчики вызовов SDK, завершившихся без синхронного исключения,
а не числа событий, принятых сервером. Для Revenue и Ad Revenue используется
такая же локальная модель повторных попыток: состояние «передано SDK»
фиксируется только после успешного возврата вызова, а при исключении
минимальная запись остаётся для следующей попытки. Бесконечных циклов нет:
повторы происходят только по явным триггерам жизненного цикла (активация,
возврат согласия, foreground) и при повторном callback; таймеров и фоновых
потоков нет. Гарантировать серверную доставку при обрыве связи или падении
процесса SDK не может; подробности — в разделах 3 и 4.

## 1. Все реализованные события

Типы параметров: `string`, `int`/`long`, `number` (JSON-число), `bool`.
В колонке «Параметры» перечислены все параметры; устаревшие алиасы отмечены
отдельно в разделах ниже и в таблице.

| Event | Назначение | Параметры | Место вызова | Условия отправки |
|---|---|---|---|---|
| `game_started` | Запуск приложения | нет | `AppMetricaBootstrap.ActivateInternal()` | Только при активации на старте и наличии согласия на аналитику; при согласии, выданном позже, не отправляется |
| `run_started` | Начало обычного забега | `run_id`, `game_mode`, `mode` (legacy), `character_id`, `character_level`, `equipment_level`, `session_number` | `RunAnalyticsTracker.BeginRun()` → `RunAnalyticsTracker.ConfirmRunStarted()`; вызов из `RunManager3D.Start()` | После кадра проверки туториала; не для обучающего забега; аналитика согласована |
| `run_finished` | Окончание забега (один раз) | `run_id`, `game_mode`, `mode` (legacy), `result`, `distance_m`, `duration_sec`, `coins_collected`, `crystals_collected`, `people_rescued`, `people_lost`, `revives_used`, `upgrades_purchased`, `character_id`, `character_level`, `equipment_level`, `coins`/`rescued`/`missed` (legacy) | Победа — `ChaseManager.TriggerVictory()`; поражение — `ReviveManager.ReturnToMenu()`; досрочный выход — `PauseManager.Restart()/GoToMenu()`; закрытие приложения — `AppMetricaSessionController.OnApplicationQuit()` → `RunAnalyticsTracker.FinishOnQuit()` | Только для активного обычного забега; повторный вызов игнорируется; результат `victory`, `defeat` или `abandoned` |
| `coins_collected` | Агрегированный сбор монет | `amount`, `source` (`pickup`/`rescue`/`other`), `game_mode`, `distance_m`, `distance_band`, `run_id` | `RunAnalyticsTracker.RecordCoins()` из `Pickup3D` (pickup) и `RescuedPerson3D` (rescue) | Аналитика; пакетами по 25 монет одного источника, остаток — при завершении забега |
| `crystals_collected` | Агрегированный сбор кристаллов | `amount`, `source` (`pickup`/`distance_reward`/`other`), `game_mode`, `distance_m`, `distance_band`, `run_id` | `RunAnalyticsTracker.RecordCrystals()` из `Pickup3D` (алмаз) и `FreeDiamondReward3D.GrantRunDiamonds()` (награда за 1000 м в бесконечном режиме) | Аналитика; пакетами по 5 кристаллов одного источника, остаток — при завершении |
| `rescued_person_collected` | Фактическое спасение человека | `amount` (число людей), `source` (`run`), `game_mode`, `distance_m`, `distance_band`, `run_id` | `RescuedPerson3D.OnTriggerEnter()` → `RunAnalyticsTracker.RecordRescued(1)` | Только после фактического `AddRescued`/начисления; аналитика; одно событие на факт спасения |
| `upgrade_purchased` | Покупка улучшения за игровую валюту | `upgrade_type` (`hangar`/`equipment`/`other`), `upgrade_id`, `character_id`, `upgrade_level`, `upgrade_stage`, `currency_type` (`coins`/`crystals`), `currency_spent`, `game_mode`, `purchase_source` (`main_menu`/`tutorial`/`in_run`/`other`); legacy: `level`, `stage`, `coins_spent` | `HangarManager.OnUpgrade()` и `EquipmentManager.OnUpgrade()` | После списания монет и сохранения уровня; аналитика; не реальный платёж |
| `achievement_unlocked` | Первая фактическая разблокировка достижения | `achievement_id`, `achievement_category` (`shelter`/`infinite`), `reward_type` (`coins`), `reward_amount` | `AchievementSystem3D.Unlock()` | После `PlayerPrefs`-фиксации и только если `IsCompleted` был false; аналитика |
| `achievement_claimed` | Фактическое получение награды достижения | `achievement_id`, `achievement_category`, `reward_type`, `reward_amount` | `AchievementSystem3D.Claim()` | После начисления монет и сохранения `AchievementClaimed_*`; аналитика |
| `tutorial_completed` | Завершение обучения | `tutorial_type` (`run`/`main_menu`/`upgrade`), `tutorial_version` (1), `completion_status` (`completed`), `tutorial_id` (legacy) | `SafeZoneTutorialManager3D.FinishTutorialAfterReward()`, `SafeZoneMainMenuTutorial3D.CompleteTutorial()`, `SafeZoneUpgradeTutorial3D.FinishUpgradeTutorialAndStartMainMenuTutorial()` | Только после фактического прохождения/получения награды; закрытие окна не считается; аналитика |
| `tutorial_skipped` | Подтверждённый пропуск обучения | `tutorial_type`, `tutorial_version`, `completion_status` (`skipped`), `tutorial_id` (legacy) | `SafeZoneTutorialManager3D.MarkRunTutorialSkipped()`, `SafeZoneMainMenuTutorial3D.SkipTutorialConfirmed()`, `SafeZoneUpgradeTutorial3D.SkipMainMenuTutorialConfirmed()` | После подтверждения пропуска; аналитика |
| `daily_reward_claimed` | Получение ежедневной награды | `reward_type` (`coins`), `reward_amount`, `streak_day` (1..7), legacy: `day`, `coins` | `DailyLoginUI3D.TryClaimReward()` | После фактического начисления и сохранения; только клик получения, не открытие окна; аналитика |
| `shop_opened` | Открытие магазина | нет | `ShopManager.Start()` | Аналитика |
| `purchase_started` | Попытка оплаты RuStore Pay | `product_id`, `price` (основные единицы), `currency`, `quantity`, `purchase_status` (`started`), `payment_provider` (`rustore_pay`), `price_source` (`catalog`) | `ShopManager.OnBuy()` перед вызовом `RuStorePayClient.Purchase` | Только после проверки доступности, каталога и блокировки повторного входа; аналитика |
| `purchase_succeeded` | Подтверждённая RuStore покупка товара | `product_id`, `price`, `currency`, `quantity`, `purchase_status` (`succeeded`), `payment_provider`, `sandbox`, `price_source` (`purchase`/`catalog`); сумма может отсутствовать, если её нет; `purchase_id` **не передаётся** | `ShopManager.ResolvePurchaseAnalyticsAndAcknowledge()` и `ShopManager.RestorePendingPurchases()` → `AppMetricaBootstrap.TrackPurchaseSucceeded()` | Только после успешного callback `Purchase`, проверки товара и `purchaseId`; локальная дедупликация по SHA-256-хешу `purchaseId`; повторный callback не отправляет событие повторно; не при ошибке/отмене |
| `purchase_failed` | Ошибка оплаты или некорректный результат | `product_id`, `price`, `currency`, `quantity`, `purchase_status` (`failed`), `payment_provider`, `error_type`, `price_source` (`catalog`); `product_id=unknown` для неизвестного товара | `ShopManager.OnBuy()` (`onFailure`, исключение, пустой результат, несовпадение товара/id) | Аналитика; только факт ошибки; Revenue не вызывается |
| `purchase_cancelled` | Отмена оплаты пользователем | `product_id`, `price`, `currency`, `quantity`, `purchase_status` (`cancelled`), `payment_provider`, `error_type` (`cancelled`), `price_source` (`catalog`) | `ShopManager.OnBuy()` в `onFailure` для `ProductPurchaseCancelled` | Аналитика; Revenue не вызывается |
| `rewarded_ad_requested` | Начало реального запроса загрузки rewarded-объявления | `ad_network` (`yandex`), `ad_format` (`rewarded`), `placement` (`preload` для startup/after_show/consent_granted; `revive`/`shop_coins` для on-demand retry), `load_trigger`, `ad_unit_id`, `attempt_number` | `RewardedAdsManager3D.LoadRewardedAd()` перед `LoadAd` (Editor: перед заглушкой) | Только при согласиях на аналитику и рекламу; один раз на фактически начатый запрос; `load_trigger`: `startup`/`after_show`/`revive_retry`/`shop_retry`/`consent_granted` |
| `rewarded_ad_loaded` | Успешная загрузка объявления | `ad_network`, `ad_format`, `placement`, `load_trigger` текущего запроса, `ad_unit_id`, `attempt_number`, `is_loaded=true` | `RewardedAdsManager3D.HandleAdLoaded()` | После принятия актуального непустого объявления; оба согласия; успешная загрузка сбрасывает backoff |
| `rewarded_ad_load_failed` | Ошибка загрузки или запуска загрузки (включая пустой ответ SDK) | `ad_network`, `ad_format`, `placement`, `load_trigger`, `ad_unit_id` (если блок валиден), `attempt_number`, `cooldown_seconds`, `is_loaded=false`, `error_type=load_failed` | `RewardedAdsManager3D.HandleAdFailedToLoad()`, пустой `HandleAdLoaded()`, `FailCurrentLoadAttempt()` из `StartNativeLoadAttempt()` (ID/инициализация/загрузчик/синхронное исключение) | Только текущее поколение и ровно одна регистрация на попытку; оба согласия; запускает/увеличивает backoff; отмена по согласию/уничтожению/устаревшему поколению не является ошибкой; `Message` SDK не передаётся, `error_code` отсутствует |
| `rewarded_ad_show_requested` | Начало показа (вызов `Show()`) | `ad_network`, `ad_format`, `placement`, `ad_unit_id`, `attempt_number`, `is_loaded=true` | `RewardedAdsManager3D.ShowRewardedAd()` | После проверок согласия/готовности и до `Show()`; оба согласия |
| `rewarded_ad_shown` | SDK сообщил, что реклама показана | `ad_network`, `ad_format`, `placement`, `ad_unit_id`, `attempt_number` | `RewardedAdsManager3D.HandleAdShown()` | Только по `OnAdShown`; оба согласия |
| `rewarded_ad_clicked` | Клик по рекламе | `ad_network`, `ad_format`, `placement`, `ad_unit_id`, `attempt_number` | `RewardedAdsManager3D.HandleAdClicked()` | Только по `OnAdClicked`; оба согласия |
| `rewarded_ad_impression` | Фактический impression | `ad_network`, `ad_format`, `placement`, `ad_unit_id` | `RewardedAdsManager3D.HandleAdImpression()` → `AppMetricaBootstrap.TrackRewardedAdImpression()` | Один раз на уникальную попытку показа (GUID показа + номер + placement); повторный callback того же impression событие не дублирует; сырой attempt key/GUID не экспортируется; оба согласия |
| `rewarded_ad_completed` | Reward callback SDK | `ad_network`, `ad_format`, `placement`, `reward_type`, `reward_amount`, `ad_unit_id`, `attempt_number` | `RewardedAdsManager3D.HandleRewarded()` | Только по `OnRewarded`, если награда разрешена; повторный callback игнорируется; оба согласия |
| `rewarded_ad_dismissed` | Окно рекламы закрыто | `ad_network`, `ad_format`, `placement`, `rewarded` (bool), при `rewarded=true` — `reward_type`, `reward_amount`, плюс `ad_unit_id`, `attempt_number` | `RewardedAdsManager3D.HandleAdDismissed()` | По `OnAdDismissed`; оба согласия |
| `rewarded_ad_failed` | Ошибка показа / таймаут подтверждения / нет менеджера | `ad_network`, `ad_format`, `placement`, `stage`, `error_type`; `error_code` не передаётся (SDK не даёт код); `ad_unit_id`, `attempt_number` при наличии | `RewardedAdsManager3D`: таймаут (`unconfirmed`), `HandleAdFailedToShow` (`show`), исключение `Show()` (`show`), `manager_missing` из `ReviveManager.OnReviveAd()` | Только ошибки показа/подтверждения, не ошибки загрузки; обычное закрытие без reward — это `rewarded_ad_dismissed`; оба согласия |
| `rewarded_ad_not_configured` | Не задан рекламный блок | `ad_network`, `ad_format`, `placement`, `ad_unit_id` (если задан), `stage` (`config`), `error_type` (`not_configured`) | `RewardedAdsManager3D.ShowRewardedAd()` | Оба согласия |
| `rewarded_ad_unavailable` | Нажатие показа, когда объявления ещё нет, оно загружается или действует кулдаун | `ad_network`, `ad_format`, `placement`, `ad_unit_id`, `stage` (`show_request`), `error_type` (`not_loaded`), `is_loaded=false`, `cooldown_seconds` (если действует кулдаун) | `RewardedAdsManager3D.ShowRewardedAd()` | Оба согласия; не является событием запроса загрузки; повторные нажатия не создают `rewarded_ad_requested` |
| `rewarded_coins_granted` | Начислены 500 монет за рекламу в магазине | `placement` (`shop_coins`), `amount` (500, legacy), `reward_type` (`coins`), `reward_amount`, `ad_network`, `ad_format` | `ShopManager.GrantRewardedCoinsAfterAd()` | Только после фактического начисления и сохранения; оба согласия |
| `reward_granted` | Фактическая выдача награды за рекламу | `placement`, `reward_type` (`revive`/`coins`), `reward_amount` (1/500), `ad_network`, `ad_format` | `ReviveManager.OnReviveAd()` после `DoRevive()`; `ShopManager.GrantRewardedCoinsAfterAd()` после начисления | Оба согласия; не при простом reward callback |
| `revive_attempted` | Попытка возрождения | `method` (`ad`/`crystals`), `placement` (`revive`), `revive_index`, `game_mode`, `cost` (для кристаллов) | `ReviveManager.OnReviveAd()` / `OnReviveGems()` | Для `method=ad` требуются оба согласия; для кристаллов — аналитика |
| `revive_completed` | Возрождение фактически выполнено | `method`, `placement`, `crystals_spent`, `revive_index`, `game_mode` | `ReviveManager.DoRevive()` после восстановления игрока/HP/погони | Для `method=ad` — оба согласия; для кристаллов — аналитика |
| `revive_failed` | Возрождение за кристаллы не выполнено | `method`, `placement`, `reason` (`insufficient_balance`), `cost`, `revive_index`, `game_mode` | `ReviveManager.OnReviveGems()` при нехватке кристаллов | Аналитика; ошибочный ad-flow использует `rewarded_ad_failed` |

### 1.1. Устаревшие параметры

Чтобы не ломать уже существующие отчёты, сохранены старые имена:

- `run_started`: `mode` = `game_mode`; `run_finished`: `mode`, `coins` =
  `coins_collected`, `rescued` = `people_rescued`, `missed` = `people_lost`;
- `upgrade_purchased`: `level` = `upgrade_level`, `stage` = `upgrade_stage`,
  `coins_spent` = `currency_spent` (только для `currency_type=coins`);
- `tutorial_*`: `tutorial_id` = `tutorial_type`;
- `daily_reward_claimed`: `day` = `streak_day`, `coins` = `reward_amount`;
- `rewarded_coins_granted`: `amount` = `reward_amount`.

Новые отчёты следует строить на новых параметрах. Старые события не удалялись.

### 1.2. Ограниченные значения и кардинальность

- `game_mode`: `shelter`, `infinite`.
- `result`: `victory`, `defeat`, `abandoned`.
- `source` ресурсов: `pickup`, `rescue`, `distance_reward`, `run`, `other`.
- `distance_band`: `0_99`, `100_249`, `250_499`, `500_999`, `1000_1999`,
  `2000_4999`, `5000_plus`.
- `upgrade_type`: `hangar`, `equipment`, `other`; `purchase_source`:
  `main_menu`, `tutorial`, `in_run`, `other`.
- `achievement_category`: `shelter`, `infinite`, `other`.
- `tutorial_type`: `run`, `main_menu`, `upgrade`; `completion_status`:
  `completed`, `skipped`; `tutorial_version`: 1 (константа
  `AnalyticsValues.TutorialVersion`, увеличивается при существенном изменении
  сценария обучения).
- `placement`: `preload`, `revive`, `shop_coins` (или другой короткий
  технический placement из кода).
- `load_trigger`: `startup` (первичная загрузка при запуске/инициализации
  менеджера), `after_show` (предзагрузка следующего объявления после
  завершённого показа), `revive_retry` (on-demand загрузка по нажатию
  возрождения, когда объявления нет/после ошибки), `shop_retry` (то же для
  магазина), `consent_granted` (первичная загрузка уже созданного менеджера
  после выдачи согласия на рекламу).
- `error_type`: `load_failed`, `show_failed`, `show_exception`, `timeout`,
  `not_configured`, `not_loaded`, `manager_missing`, `payment_error`,
  `cancelled`, `sdk_exception`, `empty_result`, `product_mismatch`,
  `product_unknown`, `insufficient_balance`, `other`.
- `stage`: `load` (устаревшее только для совместимости старых вызовов),
  `show`, `unconfirmed`, `manager_missing`, `config`, `show_request`.
- `attempt_number` — порядковый номер попытки (для load-событий — номер
  запроса загрузки, для show-событий — номер показа); только положительное
  целое, увеличивается на единицу для каждой реальной попытки.
- `cooldown_seconds` — целое положительное число секунд (30/60/120/300 на
  `rewarded_ad_load_failed`; остаток паузы на `rewarded_ad_unavailable`).
- `is_loaded` — bool; `true` у успешной загрузки/начала показа, `false` у
  ошибки загрузки и недоступности объявления.
- `ad_unit_id` — идентификатор блока `R-M-20283523-1`; не является
  персональным данным.
- `error_message` намеренно не передаётся: `AdFailedToLoadEventArgs.Message`/
  `AdFailureEventArgs.Message` — свободный технический текст Yandex SDK,
  который может содержать чувствительные детали; остаётся нормализованный
  `error_type`. `show_attempt_id` также не экспортируется: случайный токен
  попытки входит в локальный ключ дедупликации impression и не нужен в
  отчётах; для порядка попыток используется `attempt_number`.

## 2. Игровая аналитика: детали

### 2.1. Жизненный цикл забега

1. `RunManager.Start()` вызывает `RunAnalyticsTracker.BeginRun(this)`: фиксирует
   `run_id` (GUID в памяти, не сохраняется), режим, `character_id`,
   `character_level` (`ProfileManager.GetLevel`), `equipment_level` (сумма
   целых уровней шести слотов снаряжения, 0..30) и `session_number`.
2. Через один кадр `RunManager.ConfirmRunAnalyticsAfterTutorialCheck()` проверяет,
   запущен ли `SafeZoneTutorialManager3D`. Для обучающего забега состояние
   подавляется: ни `run_started`, ни `run_finished`, ни ресурсные события не
   отправляются. Это не даёт первому запуску создать два `run_started` и
   осиротевший учебный забег. Обычный забег после обучения начинает новый
   `run_started`.
3. `run_finished` формируется в `RunAnalyticsTracker`/`RunAnalyticsState`:
   - победа — сразу в `ChaseManager.TriggerVictory()` (после `GrantXP` и
     `HUDManager.StopRun()`/`Commit*`);
   - поражение — в `ChaseManager.TriggerGameOver()` только помечается
     `NotifyDefeat()`; фактическая отправка происходит в
     `ReviveManager.ReturnToMenu()` по истечении таймера возрождения;
   - досрочный выход (`PauseManager.GoToMenu()/Restart()`) — `result=abandoned`;
   - закрытие приложения — `OnApplicationQuit` контроллера: если поражение
     уже ожидает возрождения — `defeat`, иначе `abandoned`.
   `Finish*` идемпотентны: второй и последующие вызовы возвращают false и не
   отправляют событие. Resource-пул при завершении сначала сбрасывается
   отдельными агрегированными событиями, затем уходит `run_finished`.
4. Если игрок возродился, `RunAnalyticsTracker.RecordRevive()` увеличивает
   `revives_used` и снимает ожидание поражения; следующий `Show()` результатов
   не создаёт новый `run_finished`. Возрождение не начинает новый забег.
5. `ResultsManager.Show()` больше не отправляет `run_finished`; он только
   показывает UI. `run_finished` не зависит от показа/закрытия окна.
6. Ограничения: `OnApplicationQuit` на Android не гарантируется системой;
   если процесс убит без callback, финальное событие может не отправиться.
   `upgrades_purchased` всегда 0: в игре нет улучшений, покупаемых во время
   забега (есть только Ангар/Снаряжение в меню). `duration_sec` — активное
   время забега из `RunManager.GetRunTime()` (пауза и окно результатов в него
   не входят), округляется до 0.1 с. `distance_m` — из `HUDManager.GetDistance()`.

### 2.2. Ресурсы

- `RecordCoins` вызывается в `Pickup3D` (после фактического `AddCoins`) и в
  `RescuedPerson3D` (после `AddCoinsWithBonus`, по фактически полученной
  разнице баланса HUD). `source=pickup`/`rescue`.
- `RecordCrystals` вызывается в `Pickup3D` (фактически выданные `AddDiamonds`)
  и в `FreeDiamondReward3D.GrantRunDiamonds` (фактическая награда за дистанцию,
  `source=distance_reward`). `crystals_collected` учитывает полученные
  run-кристаллы; автоматические mastery-алмазы за достижения, начисляемые
  напрямую в постоянный баланс, не входят в счётчик забега.
- `rescued_person_collected` — после `HUDManager.AddRescued(1)` и фактического
  спасения; `people_lost` увеличивается в `RescuedPerson3D`, когда объект
  дошёл до `despawnZ` и вызвал `RegisterMissedRescue`.
- Монеты отправляются пакетами по **25** одного источника, кристаллы — по
  **5**; остаток любого источника сбрасывается при завершении забега.
  `amount` в пакете — приращение с прошлого пакета; `run_finished` содержит
  итог за весь забег. Повторный callback начисления не создаёт: один объект
  pickup имеет `collected`, а `RescuedPerson3D` — `isSaved`; повторный
  `Record*` с тем же объектом не вызывается. В `RunAnalyticsState` запись после
  `Finish*` игнорируется.
- `run_finished.coins_collected` включает монеты за спасённых (они реально
  получены в HUD); `crystals_collected` включает награду за дистанцию в
  бесконечном режиме. Это одна и та же величина, что и суммарные значения
  resource-событий забега.

### 2.3. Улучшения

- `HangarManager.OnUpgrade()` (`upgrade_type=hangar`) и
  `EquipmentManager.OnUpgrade()` (`upgrade_type=equipment`) отправляют
  `upgrade_purchased` после списания `TotalCoins` и сохранения `newStages`/`newLevel`.
- `upgrade_level` — целый уровень после покупки, `upgrade_stage` — номер
  стадии (1..25), `currency_type=coins`, `currency_spent=price`,
  `purchase_source=main_menu` или `tutorial` (если установлен
  `SafeZoneUpgradeTutorialPending`), `game_mode` — выбранный режим из
  `RunMode_Infinite` (иначе `shelter`).
- Реальные платежи RuStore (`purchase_*`, `Revenue`) отделены от улучшений за
  игровую валюту: это разные события и разные API AppMetrica.

### 2.4. Достижения

- `AchievementSystem3D.Unlock()` ставит `AchievementCompleted_<id>` и только
  затем отправляет `achievement_unlocked`; повторный вызов возвращается по
  `IsCompleted(id)` и событие не дублирует. Одновременно `GrantMasteryDiamonds`
  может начислить mastery-алмазы — это отдельная награда, не отражаемая в
  `reward_amount` (там всегда награда Claim: монеты).
- `AchievementSystem3D.Claim()` после начисления монет и записи
  `AchievementClaimed_<id>` отправляет `achievement_claimed`; повторный Claim
  отклоняется проверкой `IsClaimed`. Открытие/повторное открытие UI достижений
  не вызывает ни одного из этих событий.
- `achievement_category` берётся из `AchievementDefinition3D.mode`:
  `shelter`/`infinite`; `reward_type=coins`, `reward_amount=achievement.reward`.
- `ExpeditionSystem3D.Claim()` — отдельная система экспедиционных заданий,
  не `AchievementSystem3D`; она не отправляет `achievement_*` и в эту задачу
  не включалась.

### 2.5. Обучение

- `tutorial_type`: `run` — забег (`SafeZoneTutorialManager3D`), `main_menu` —
  обучение главного меню (`SafeZoneMainMenuTutorial3D`), `upgrade` — обучение
  снаряжению/ангару (`SafeZoneUpgradeTutorial3D`). `tutorial_version=1`.
- `tutorial_completed` для `run` отправляется только в
  `FinishTutorialAfterReward()` после подтверждения финального экрана и
  получения награды; `CompleteTutorial()` (показ финального окна) событие не
  отправляет. Для `main_menu` — после финального OK; для `upgrade` — в
  `FinishUpgradeTutorialAndStartMainMenuTutorial()` (плюс безопасно в
  `CompleteTutorial()`, который сейчас не вызывается).
- `tutorial_skipped` — только после подтверждения диалога пропуска:
  `MarkRunTutorialSkipped()` (run), `SkipTutorialConfirmed()` (main_menu),
  `SkipMainMenuTutorialConfirmed()` (upgrade; пропускает всю цепочку
  ангар→снаряжение→главное меню, поэтому фиксируется `upgrade skipped`).
  `MarkRunTutorialSkipped()` вызывается и при ручном пропуске из стартового
  меню (`SkipTutorialFromStartMenu`) — это подтверждённый пропуск.
- `completion_status`: `completed` для `tutorial_completed`, `skipped` для
  `tutorial_skipped`; `tutorial_id` продублирован для совместимости.

### 2.6. Ежедневные награды

- `DailyLoginUI3D.TryClaimReward()` отправляет `daily_reward_claimed` после
  начисления `TotalCoins`, записи даты и дневного индекса; открытие окна
  (`Open`/`Refresh`) событие не отправляет.
- `reward_type=coins`, `reward_amount` — фактически начисленная сумма,
  `streak_day` = `day+1` (позиция в 7-дневной серии; отдельного счётчика
  длины серии в игре нет). Старые `day`/`coins` сохранены.

## 3. RuStore Pay: события и Revenue

### 3.1. Фактическая цепочка

1. `ShopManager.OnBuy()` после проверки `paymentsAvailable`, наличия товара в
   `storeProducts` и `purchaseInProgress` вызывает
   `TrackPurchaseStarted(productId, catalogPriceMinor, catalogCurrency, 1)`
   и только затем `RuStorePayClient.Instance.Purchase(...)`.
   `purchase_started` — это попытка, не успех и не выручка.
2. `onFailure`: `ProductPurchaseCancelled` → `purchase_cancelled`, остальные
   ошибки → `purchase_failed` (`error_type=payment_error`); Revenue не
   вызывается. Исключение при запуске `Purchase` → `purchase_failed`
   (`error_type=sdk_exception`).
3. `onSuccess`: проверяются `result`, `result.productId == pack.id`,
   найденный `pack`, непустой `result.purchaseId`, количество. Несовпадение
   товара → `purchase_failed` (`error_type=product_mismatch`), без выдачи,
   успеха и Revenue. Затем `GrantPurchaseOnce(...)` начисляет товар и
   сохраняет ключ `SafeZoneRunner_RuStore_Granted_<purchaseId>` (существовавшая
   защита сохранена).
4. `ProductPurchaseResult` RuStore Pay 11.1.0 **не содержит** `price`/`currency`.
   Поэтому после выдачи `ShopManager.ResolvePurchaseAnalyticsAndAcknowledge()`
   вызывает `RuStorePayClient.Instance.GetPurchase(result.purchaseId, ...)`.
   Только при `ProductPurchase.status == CONFIRMED`, совпадении
   `productId`/`purchaseId` и наличии цены/валюты вызываются
   `TrackPurchaseSucceeded(...)` с `price_source=purchase` и
   `UpdateAcknowledgement(...)`.
5. Если `GetPurchase` недоступен/ошибся либо сумма отсутствует, используется
   официальная каталожная цена `Product.price`/`Product.currency`, уже
   полученная из `GetProducts`, с явным `price_source=catalog` (и в событии, и
   в `Revenue.Payload`). Это не называется подтверждённой суммой платежа.
   Если и каталожной цены нет, событие уходит без `price`/`currency`, а
   Revenue не отправляется.
6. `UpdateAcknowledgement` вызывается только после попытки отправить
   аналитику (вызов не бросает исключений; при сбое SDK pending-запись
   сохраняется для повтора). Если приложение оборвётся раньше, покупка останется
   `PENDING`/неподтверждённой и будет обработана
   `RestorePendingPurchases()` при следующем запуске.
7. `RestorePendingPurchases()` разбирает только `ProductPurchase` со
   `status == CONFIRMED` и `acknowledgementState == PENDING`, проверяет
   известный товар и `purchaseId`, вызывает `GrantPurchaseOnce` (идемпотентно),
   затем `TrackPurchaseSucceeded` с `price_source=purchase` из
   `ProductPurchase.price.value`/`currency.value`, затем подтверждает выдачу.
   Уже обработанная (ACKNOWLEDGED) покупка в восстановление не попадает.
   Если товар был выдан ранее, но аналитика не отправлена, восстановление
   всё равно пытается отправить успех — SHA-256-журнал и pending-состояние
   защищают от дубля.

### 3.2. Revenue API

Используется официальный API установленного AppMetrica Unity 6.10.0:

```csharp
var revenue = new Io.AppMetrica.Revenue(priceMicros, currency)
{
    ProductID = productId,
    Quantity = quantity,
    Payload = jsonPayload
};
AppMetrica.ReportRevenue(revenue);
```

Это делается только в `AppMetricaBootstrap.Commerce.cs` и только при
`CanSendAnalytics(false)`. E-commerce API (`ReportECommerce`) не используется.

Соответствие полей:

| Поле AppMetrica | Значение |
|---|---|
| `priceMicros` | `ProductPurchase.price.value` (минорные единицы RuStore) × `10^(6 - minorUnits(currency))`; для RUB 199,00 ₽ = `19900` копеек → `199000000` micros |
| `currency` | ISO 4217 из `ProductPurchase.currency.value` (или каталога при fallback), нормализуется в верхний регистр |
| `ProductID` | `result.productId.value` / `ProductPurchase.productId.value` |
| `Quantity` | подтверждённое количество, по умолчанию 1 |
| `Payload` | валидный JSON: `price_source`, `sandbox`, `payment_provider`, `quantity`; `purchase_id` отсутствует |
| `ReceiptValue` | не заполняется: `Revenue.Receipt` предназначен для Google Play/App Store; у RuStore другой формат. |

Правила:

- `Revenue` не отправляется при `purchase_started`, `purchase_failed`,
  `purchase_cancelled`, ошибке товара, неподтверждённой покупке, нулевой цене
  и при отсутствии цены/валюты.
- `sandbox=true` (достоверный признак из `ProductPurchase.sandbox` или
  `ProductPurchaseResult.sandbox`) → `purchase_succeeded` отправляется, но
  `Revenue` **не** отправляется, чтобы тестовые платежи не увеличивали
  реальную выручку. В документации это важно для тестовых аккаунтов RuStore.
- Идемпотентность и повторные попытки: `purchase_succeeded` и `Revenue`
  имеют раздельные состояния; журнал хранит только SHA-256-хеш. Исходный
  `purchaseId` не попадает ни в событие, ни в `Revenue.Payload`, ни в
  pending-запись, ни в диагностический observer. Подробная схема — в 3.4.
  Повторный callback, restore, повторный запуск приложения,
  `SetConsent`/переактивация статики не создают второе событие и не выдают
  товар повторно; уже успешно переданный SDK Revenue не отправляется второй
  раз. Все ошибки SDK обёрнуты в try/catch и не влияют на выдачу товара.
- Ограничения: сумма и валюта доступны только после `GetPurchase`/`GetPurchases`;
  при недоступности API используется каталожная цена с оговоркой
  `price_source=catalog`. Если приложение закрыто до получения `GetPurchase`,
  подтверждение выдачи не отправляется, чтобы не потерять аналитику; при
  следующем запуске покупка восстанавливается. Реальные платежи в рамках
  этой задачи **не выполнялись**; сценарии проверены на уровне чистой логики
  и EditMode-тестов с подстановкой данных, а также регрессией существующих
  тестов RuStore/согласий.

### 3.3. Параметры покупок

- `product_id` — один из шести ID: `pack_coins`, `big_pack_coin`,
  `pack_crystals`, `big_pack_crystals`, `pack_survivor`, `pack_weapons`.
- `price` — число в основных единицах валюты (199 для 199,00 ₽), `currency` —
  трёхбуквенный код ISO 4217. Для неуспешных/стартовавших событий источник —
  каталог; для успешных — подтверждённый `ProductPurchase` либо каталог с
  `price_source=catalog`.
- `quantity` — число, `purchase_status` — `started`/`succeeded`/`failed`/`cancelled`,
  `payment_provider=rustore_pay`, `sandbox` — только в `purchase_succeeded`
  (достоверный признак из SDK), `error_type` — в `purchase_failed`/
  `purchase_cancelled` (без текста ошибки). **`purchase_id` в аналитику не
  передаётся.** Исходный `purchaseId` остаётся только во внутренней логике
  `ShopManager`: ключ журнала выдачи `SafeZoneRunner_RuStore_Granted_<purchaseId>`,
  `GetPurchase`, `UpdateAcknowledgement`. Аналитический ledger использует
  `PurchaseAnalyticsLogic.StablePurchaseKey` = `AnalyticsDedupe.StableKey`
  (первые 16 байт SHA-256, 32 hex); он необратим и не является идентификатором
  покупки в отчётах.
- e-mail, телефон, банковская карта, `amountLabel` и сырой JSON SDK не передаются.

### 3.4. Раздельные состояния выдачи, события и Revenue; повторные попытки

Три разные сущности намеренно не смешиваются:

1. **Выдача товара** — `ShopManager.GrantPurchaseOnce` и журнал
   `SafeZoneRunner_RuStore_Granted_<исходный purchaseId>`. Он существовал
   раньше и не изменён: повторный callback RuStore не начисляет товар второй
   раз.
2. **Событие `purchase_succeeded`** — журнал
   `SafeZone_AnalyticsPurchaseSuccess_<hash> = 1` ставится только после
   успешного возврата `SendRawEvent` (SDK принял вызов без синхронного
   исключения). Повторный callback это событие не отправляет.
3. **Revenue** — для каждой подтверждённой покупки отдельно хранится
   `revenuePending`. Успех `ReportRevenue` фиксируется только после возврата
   SDK без исключения; ошибка не блокирует будущую попытку и не влияет на
   выдачу товара или на уже отправленное событие.

Минимальная pending-запись хранится одной строкой JSON в
`PlayerPrefs["SafeZone_AnalyticsPurchasePending"]` (список незавершённых
покупок). Поля записи: `keyHash` (32 hex), `productId`, `priceMinor`,
`currency`, `quantity`, `sandbox`, `priceSource`, `eventSent`,
`revenuePending`. Исходного `purchaseId`, e-mail, платёжных реквизитов и
`ReceiptValue` в ней нет. Для отложенной отправки этого минимума достаточно,
чтобы повторить вызов с теми же подтверждёнными ценой/валютой/товаром.
Запись создаётся и сохраняется **до** первого вызова SDK, поэтому при
прерывании процесса незавершённая часть остаётся для восстановления.

Последовательность `TrackPurchaseSucceeded`:

1. Валидация подтверждённой покупки и `CanSendAnalytics(false)`. При отказе
   в согласии или неготовом SDK метод возвращает `false`, не создавая pending
   и не «съедая» идентификатор.
2. По `purchaseId` вычисляется SHA-256-хеш (`StablePurchaseKey`); исходный ID
   дальше не используется для событий/хранилища.
3. Если pending-записи нет и `SafeZone_AnalyticsPurchaseSuccess_<hash> = 1`,
   это завершённая покупка: возврат `false`, никаких вызовов SDK.
4. Иначе создаётся/загружается запись. Незавершённое событие отправляется
   (и только после успеха ставится ledger-ключ), затем независимо
   отправляется Revenue, если он ещё ожидается. Возвращаемое значение —
   `true` только если `purchase_succeeded` был передан SDK в этом вызове;
   повторный callback вернёт `false`, но может завершить pending Revenue.
5. Если после шагов `eventSent == true` и `revenuePending == false`, запись
   удаляется; ledger-ключ события остаётся. Иначе запись сохраняется.

Повторная попытка запускается только:

- при следующем вызове `TrackPurchaseSucceeded` с тем же `purchaseId`;
- при активации/возврате согласия/`HandleApplicationPause(false)` —
  `RetryPendingRevenueAfterLifecycleChange()` → `RetryPendingPurchaseAnalytics()`.

Это конечное число попыток на явный триггер; таймеров, `while`-циклов
ожидания, фоновых потоков и `Thread.Sleep` нет. Вызовы SDK синхронны.
`ReportRevenue` повторяется **только** по сохранённой записи подтверждённой
покупки: новая покупка не инициируется, каталожная цена не пересчитывается,
`price_source=catalog` сохраняется как был. Sandbox (`sandbox=true`),
покупка без цены/валюты или неподтверждённая покупка не создают
`revenuePending`; Revenue для них не вызывается. После отзыва согласия
pending-запись остаётся на диске, но ни один триггер не вызовет SDK
(`CanSendAnalytics(false)` = false); после возврата согласия та же запись
может быть отправлена.

**Ограничение очереди pending RuStore Revenue — 100 записей.** Константа
`MaxPendingPurchaseRecords = 100`. При попытке добавить новую запись, когда
очередь уже заполнена, выполняется один синхронный проход отправки
накопленных записей (с учётом согласия и без бесконечных повторов). Если
после него место освободилось, новая запись добавляется и сохраняется до
вызова SDK. Если очередь всё ещё содержит 100 записей:

- существующие записи не удаляются, не перезаписываются и не выбираются
  случайно; подтверждённые данные для их повтора сохраняются;
- новая запись не сохраняется, SDK для неё не вызывается, а
  `TrackPurchaseSucceeded` возвращает `false`; в лог пишется
  диагностическое предупреждение `Pending purchase queue is full (100)`;
- выдача товара в `ShopManager` и его журнал `SafeZoneRunner_RuStore_Granted_*`
  от этого не зависят и не повторяются; при следующем callback/restore
  подтверждённая покупка может быть обработана снова, когда место
  освободится.

Записи, оставшиеся сверх лимита от старой версии, не удаляются
автоматически: они сохраняются до успешной отправки или ручной очистки, а
новые записи не добавляются, пока очередь не станет меньше 100.
`PlayerPrefs`-хранилище не растёт бесконечно; повторная выдача игрового
товара/награды не выполняется; `purchaseId` в pending-записях отсутствует.

**Ограничение модели:** AppMetrica SDK не возвращает подтверждение приёма
Revenue сервером. «Успех» здесь означает только, что синхронный вызов
`AppMetrica.ReportRevenue` завершился без исключения и данные переданы SDK.
Если SDK принял вызов, но затем бросил исключение (либо процесс упал между
вызовом и сохранением состояния), локальная модель может повторить вызов —
это at-least-once поведение для исключительных ситуаций, а не гарантия
ровно одного серверного события. При штатной работе успешная отправка
фиксируется и повторно не выполняется. Гарантировать доставку на сервер
при отсутствии сети SDK не может.

## 4. Yandex Mobile Ads и Ad Revenue

### 4.0. Схема загрузки rewarded-рекламы, backoff и `load_trigger`

Актуальные версии: Yandex Mobile Ads Unity **8.3.0**, native Yandex Mobile
Ads **8.3.0**, AppMetrica Unity **6.10.0**, native AppMetrica **8.4.1**,
RuStore Pay **11.1.0**, RuStore Core **10.5.0**, EDM4U **1.2.187**.
Устаревшие комментарии и диагностические сообщения `RewardedAdsManager3D`
о несуществующей в проекте версии Yandex SDK исправлены на фактические
**8.3.0**.

`RewardedAdsManager3D` — один общий singleton (`DontDestroyOnLoad`) для
возрождения (`placement=revive`) и магазина (`placement=shop_coins`).
Загрузчик `RewardedAdLoader` создаётся только при действующем согласии на
рекламу, один раз, и переиспользуется. Параллельная загрузка запрещена:
`TryBeginLoadFor` не начинает новую попытку, если `isLoading`, `isShowing`,
`showUnresolved`, уже есть готовое объявление или действует кулдаун.

Порядок загрузки и показов:

1. **Запуск менеджера.** В Android при согласии на рекламу `Awake`
   инициализирует SDK-обёртку и вызывает
   `LoadRewardedAd(startup, preload)` — это первоначальная предзагрузка.
   В Editor нативная загрузка не выполняется.
2. **Выдача согласия позже.** `OnAdsConsentChanged(true)` у уже созданного
   менеджера (когда показ не открыт и нет аварийного состояния) вызывает
   `LoadRewardedAd(consent_granted, preload)`. Это отдельный случай
   `load_trigger=consent_granted`, а не повтор действия игрока.
3. **Нажатие «возродиться»/«смотреть рекламу».** `ShowRewardedAd(...)`
   сначала проверяет согласие, состояние показа и наличие блока. Если
   объявления нет:
   - идёт загрузка → новый запрос **не** создаётся, показывается сообщение
     «Реклама ещё загружается…», `rewarded_ad_unavailable` с
     `is_loaded=false`;
   - действует кулдаун → запрос **не** создаётся, показывается
     «Реклама временно недоступна. Попробуйте снова через N сек.»,
     `rewarded_ad_unavailable` с `cooldown_seconds=N`;
   - загрузки нет и кулдаун прошёл → `rewarded_ad_unavailable`, затем
     on-demand загрузка: для `revive` — `load_trigger=revive_retry`,
     `placement=revive`; для `shop_coins` — `load_trigger=shop_retry`,
     `placement=shop_coins`. Игроку показывается, что реклама загружается.
   Если объявление уже загружено — отправляется `rewarded_ad_show_requested`
   и вызывается `Show()`.
4. **Callback-и показа.** `OnAdShown → rewarded_ad_shown`, `OnAdImpression →
   rewarded_ad_impression (+ Ad Revenue)`, `OnAdClicked → rewarded_ad_clicked`,
   `OnRewarded → rewarded_ad_completed` (только факт подтверждения награды
   SDK), `OnAdDismissed → rewarded_ad_dismissed + FinishAdAttempt`,
   `OnAdFailedToShow`/исключение `Show()` → `rewarded_ad_failed`.
5. **Выдача награды.** Только в `FinishAdAttempt` после `OnRewarded`, при
   действующем согласии на рекламу и отсутствии ошибки/таймаута. Повторный
   `OnRewarded` игнорируется флагом `rewardEarned`; ошибка показа сбрасывает
   его даже при ранее полученном `OnRewarded`. `reward_granted`/
   `rewarded_coins_granted` отправляются уже после фактического начисления
   в `ReviveManager`/`ShopManager`.
6. **Следующая предзагрузка.** `FinishAdAttempt` после завершённого показа
   (успех, закрытие без награды или ошибка показа) уничтожает текущее
   объявление и при согласии вызывает
   `LoadRewardedAd(after_show, preload)`. Успешный показ и закрытие сами по
   себе backoff не запускают.

Backoff после ошибок загрузки (`RewardedAdBackoff`, чистая логика в
`Assets/Scripts/Logic/Ads/RewardedAdBackoff.cs`):

| Последовательная ошибка загрузки | Пауза перед следующей попыткой |
|---:|---:|
| 1 | 30 секунд |
| 2 | 60 секунд |
| 3 | 120 секунд |
| 4 и последующие | 300 секунд |

Правила:

- Счётчик увеличивается только при ошибке **загрузки** текущего поколения:
  `HandleAdFailedToLoad` или пустое объявление в `HandleAdLoaded`.
  Устаревший callback старого поколения игнорируется и счётчик не меняет.
- Успешная загрузка (`HandleAdLoaded` с непустым объявлением) сбрасывает
  счётчик и снимает кулдаун. Показ и закрытие рекламы счётчик не меняют.
- Искусственного кулдауна после успешного просмотра нет; лимиты и
  cooldown награды за рекламу в магазине не изменены.
- Кулдаун общий для всего `RewardedAdsManager3D` (и `revive`, и
  `shop_coins`, и любые другие триггеры загрузки): магазин не может обойти
  ограничение после ошибки возрождения.
- Кулдаун хранится только в памяти менеджера в рамках текущей сессии; он
  не записывается в `PlayerPrefs` и не переживает перезапуск приложения.
- Время читается из `Time.realtimeSinceStartupAsDouble` на момент проверки;
  таймеров, фоновых потоков и корутин для backoff нет. Автоматического
  повторного запроса после паузы тоже нет: следующая попытка происходит по
  явному нажатию/триггеру и только после окончания паузы. Поэтому запросы
  не размножаются в фоне и не возникает бесконечного цикла.
- `OnDestroy` увеличивает поколение, отменяет текущую загрузку (если она
  идёт), снимает callbacks и не инициирует новую загрузку. Поздний callback
  уничтоженного менеджера не меняет backoff и не отправляет события.
- Сообщения кнопок: при загрузке — «Реклама ещё загружается…»; при
  кулдауне — «Реклама временно недоступна. Попробуйте снова через N сек.»;
  при on-demand повторе — «Реклама загружается…». `ReviveManager` возвращает
  таймер/кнопку в рабочее состояние, `ShopManager` сбрасывает
  `rewardedCoinsAdInProgress`, игра и остальной UI не блокируются.

**Ошибки запуска нативной загрузки и единственная регистрация попытки.**
Перед обращением к SDK `StartNativeLoadAttempt` проверяет:

1. попытка всё ещё актуальна (`isLoading`, поколение, не уничтожен, не
   разрешена), согласие на рекламу не отозвано;
2. ID блока прошёл `RewardedAdLoadRules.IsValidAdUnitId` (непустой,
   ≤128 символов, без пробелов/управляющих символов; production `R-M-…`
   или демо `demo-…`) — иначе ошибка конфигурации **до** инициализации SDK;
3. `InitializeAdsSystem()` выполнен без исключения; отсутствие загрузчика
   после инициализации также ошибка;
4. после инициализации состояние/согласие перепроверяются, затем создаётся
   `AdRequest` и вызывается `LoadAd` внутри `try/catch`.

Пустой/некорректный ID, синхронное исключение инициализации, отсутствующий
загрузчик, синхронное исключение `LoadAd` и иные синхронные ошибки до
фактического старта запроса завершают текущую попытку через
`FailCurrentLoadAttempt` → `HandleCurrentLoadFailure`: ровно один шаг
backoff (30/60/120/300), одно `rewarded_ad_load_failed` с `placement`,
`load_trigger`, `attempt_number`, `cooldown_seconds`, `error_type=load_failed`
и `is_loaded=false`, `isLoading=false`; автоматического retry нет.
Для ошибок конфигурации до запуска запроса `rewarded_ad_requested` не
отправляется; `ad_unit_id` в `rewarded_ad_load_failed` передаётся только для
валидного блока (для пустого/некорректного ID параметр опускается).
При синхронном исключении самого `LoadAd` `rewarded_ad_requested` уже
отправлен перед вызовом; `rewarded_ad_load_failed` остаётся один.

Каждая попытка имеет терминальный флаг: после успеха, ошибки или отмены
`FailCurrentLoadAttempt` игнорирует повторный callback/исключение того же
поколения. Если SDK синхронно вызвал `onFailed` и затем `LoadAd` бросил
исключение, вторая регистрация не происходит; если после ошибки поздно
пришёл `OnAdLoaded`, объявление уничтожается без замены состояния и без
`rewarded_ad_loaded`. Отзыв согласия, `OnDestroy` и устаревшее поколение
увеличивают/меняют поколение и не создают ошибку загрузки или backoff;
синхронное исключение после отзыва согласия также считается отменой, а не
ошибкой. Повторный вызов `LoadRewardedAd` во время активной загрузки или
кулдауна отклоняется в `TryBeginLoadFor` до начала попытки — счётчик и
события не меняются. Успешная загрузка сбрасывает счётчик и backoff, как и
раньше. `Awake` и `OnAdsConsentChanged(true)` больше не вызывают
инициализацию отдельно: она выполняется внутри `LoadRewardedAd`, поэтому
ошибка старта не вылетает из `Awake` и учитывается как ошибка
`startup`/`consent_granted` попытки.

`load_trigger` к load-событиям:

| Значение | Причина | `placement` |
|---|---|---|
| `startup` | первичная загрузка при запуске/инициализации менеджера | `preload` |
| `after_show` | предзагрузка следующего объявления после завершённого показа | `preload` |
| `revive_retry` | on-demand загрузка по нажатию возрождения, если объявления нет/после ошибки | `revive` |
| `shop_retry` | on-demand загрузка по нажатию магазина, если объявления нет/после ошибки | `shop_coins` |
| `consent_granted` | первичная загрузка уже созданного менеджера после выдачи согласия на рекламу | `preload` |

Параметр добавляется к `rewarded_ad_requested`, `rewarded_ad_loaded` и
`rewarded_ad_load_failed`. `rewarded_ad_unavailable` — не load-событие: оно
фиксирует нажатие, когда реклама не готова, и повторные нажатия не создают
дублирующих `rewarded_ad_requested`. В запросах и показах сохраняется
`placement`; статистика Яндекса по одному блоку `R-M-20283523-1`
агрегирует `revive` и `shop_coins`, а AppMetrica различает их по
`placement`/`load_trigger`.

**Про Fill rate и «показы»/«видимые показы».** 237 запросов из примера
аудита — это не 237 нажатий: сюда входят первичная загрузка (`startup`),
предзагрузки после показов (`after_show`), on-demand загрузки при нажатии
и повторы после ошибок; один блок используется и возрождением, и
магазином. Yandex разделяет запросы, подборы (fill), показы и видимые
показы; 96 подборов из 237 запросов и 44 показа из 96 подборов — это
воронка рекламной сети. В предоставленной статистике «показы» и «видимые
показы» оба равны 44, то есть все зарегистрированные показы оказались
видимыми; это не означает, что все запросы обязаны превращаться в показы.
Низкий Fill rate может быть вызван инвентарём/аукционом/частотой показов и
другими причинами на стороне рекламной сети; по этим данным нельзя
утверждать, что он вызван кодом игры. Вклад приложения в лишние запросы
(повторы после ошибок без backoff) теперь ограничен общим кулдауном;
успешные показы и штатная предзагрузка не ограничиваются. `rewarded_ad_loaded`
фиксирует успешный ответ SDK (подбор), `rewarded_ad_shown` — подтверждение
начала показа, `rewarded_ad_impression` — impression callback; отдельной
проверки viewability (видимости) в приложении нет.

### 4.1. Соответствие callback-ов и событий

Rewarded-менеджер (`Assets/Scripts/3D/UI/RewardedAdsManager3D.cs`) использует
фактические API Yandex Mobile Ads Unity **8.3.0**:
`RewardedAdLoader.LoadAd(adRequest, onLoaded, onFailed)` и события
`OnAdShown`, `OnAdClicked`, `OnAdImpression`, `OnRewarded`, `OnAdDismissed`,
`OnAdFailedToShow`. Загрузчик не имеет `OnAdLoaded`-события — используются
колбэки `LoadAd`.

| Реальное состояние | Событие | Где |
|---|---|---|
| Начало реального запроса загрузки | `rewarded_ad_requested` (+ `load_trigger`, `ad_unit_id`, `attempt_number`) | `LoadRewardedAd()` перед `LoadAd`; `placement=preload` для startup/after_show/consent_granted, `revive`/`shop_coins` для on-demand retry |
| Успешно загружено и принято | `rewarded_ad_loaded` (`is_loaded=true`, `load_trigger`, `attempt_number`) | `HandleAdLoaded()` |
| Ошибка загрузки/пустой ответ | `rewarded_ad_load_failed` (`cooldown_seconds`, `is_loaded=false`, `error_type=load_failed`) | `HandleAdFailedToLoad()`, пустой `HandleAdLoaded()` |
| Пользователь инициировал показ / начинаем `Show()` | `rewarded_ad_show_requested` (`attempt_number`, `is_loaded=true`) | `ShowRewardedAd()` перед `Show()`; фактический `placement` |
| SDK сообщил о показе | `rewarded_ad_shown` | `HandleAdShown()` |
| Клик | `rewarded_ad_clicked` | `HandleAdClicked()` |
| Impression | `rewarded_ad_impression` + Ad Revenue | `HandleAdImpression()` → `TrackRewardedAdImpression()`; один раз на уникальную попытку показа |
| Reward callback SDK | `rewarded_ad_completed` | `HandleRewarded()` (только если награда разрешена и ещё не получена) |
| Закрытие окна | `rewarded_ad_dismissed` | `HandleAdDismissed()`; `rewarded` = была ли подтверждена награда |
| Ошибка показа | `rewarded_ad_failed` (`stage=show`, `error_type=show_failed`/`show_exception`) | `HandleAdFailedToShow()`, catch `Show()` |
| Таймаут подтверждения закрытия | `rewarded_ad_failed` (`stage=unconfirmed`, `error_type=timeout`) | `RevokeWatchdogRoutine()` |
| Нет менеджера рекламы | `rewarded_ad_failed` (`stage=manager_missing`, `error_type=manager_missing`) | `ReviveManager.OnReviveAd()` |
| Нет настроенного блока | `rewarded_ad_not_configured` | `ShowRewardedAd()` |
| Реклама ещё не загружена/загружается/действует кулдаун | `rewarded_ad_unavailable` (`is_loaded=false`, при кулдауне — `cooldown_seconds`) | `ShowRewardedAd()`; запрос при этом не создаётся, если загрузка уже идёт или действует пауза |
| Фактическая выдача награды | `reward_granted`, а для магазина также `rewarded_coins_granted` | после `DoRevive()`/фактического начисления 500 монет |

Особенности:

- Обычное закрытие без reward больше **не** отправляет `rewarded_ad_failed`:
  оно отражается `rewarded_ad_dismissed` с `rewarded=false`; при этом
  пользовательский failure-callback по-прежнему вызывается, награда не
  выдаётся. Ошибка показа (`OnAdFailedToShow`, исключение `Show`) отдельно
  отправляет `rewarded_ad_failed`.
- `rewarded_ad_requested` — это запрос **загрузки**, а не попытка показа;
  он отправляется только при фактически начатом запросе (после проверки
  согласия, занятости, готового объявления и кулдауна). `placement=preload`
  используется для фоновых предзагрузок (`startup`/`after_show`/
  `consent_granted`); on-demand повтор из возрождения/магазина получает
  `revive_retry`/`shop_retry` и `placement=revive`/`shop_coins`.
  `rewarded_ad_show_requested` отражает именно начало показа.
  Это позволяет строить цепочку
  `rewarded_ad_requested → rewarded_ad_loaded → rewarded_ad_shown → …`
  (загрузка может произойти раньше нажатия пользователя — это нормальное
  предзагрузочное поведение).
- `rewarded_ad_load_failed` — отдельное событие ошибки загрузки (включая
  пустой ответ SDK). Оно не дублируется в `rewarded_ad_failed`; последний
  теперь только про показ/подтверждение/отсутствие менеджера. В
  `rewarded_ad_load_failed` есть `cooldown_seconds` (30/60/120/300),
  `load_trigger`, `placement`, `ad_unit_id`, `attempt_number`,
  `is_loaded=false`, `error_type=load_failed`. `rewarded_ad_unavailable`
  также не является ошибкой загрузки и не создаёт backoff.
- `rewarded_ad_completed` означает только reward callback SDK, а
  `reward_granted`/`rewarded_coins_granted` — уже фактическое начисление
  после успешного callback и закрытия окна. Ошибка после callback не выдаёт
  награду и не отправляет `reward_granted`.
- В событиях `rewarded_ad_failed`/`rewarded_ad_load_failed` нет `error_code`:
  Yandex Mobile Ads Unity 8.3.0 отдаёт только `Message`/`AdUnitId`;
  `error_message`/`Message` намеренно не передаются (свободный технический
  текст может содержать идентификаторы/чувствительные детали). Вместо
  него — нормализованный `error_type` и `stage` (для ошибок показа). Когда
  SDK добавит код ошибки, `error_code` можно будет заполнить без изменения
  остальной схемы (`AnalyticsParams.ErrorCode` уже предусмотрен).
- `ad_network=yandex`, `ad_format=rewarded`; значения ограничены константами.
- Существующие гарантии наград сохранены: награда только после `OnRewarded`,
  повторный callback игнорируется, ошибка показа/после callback не даёт
  награды, повторный показ во время активной рекламы заблокирован, после
  ошибки загрузка возможна заново, лимит 500 монет ×3/сутки и cooldown 3 часа
  не тронуты, возрождение за рекламу не списывает кристаллы.

### 4.2. Impression-level revenue (ILRD)

`HandleAdImpression` получает `ImpressionData` с единственным полем
`rawData` — JSON-строкой. `AdRevenueParser` разбирает документированные поля
Yandex Mobile Ads 8.3.0:

| Поле rawData | Тип | Использование |
|---|---|---|
| `ad_unit_id` | string | `AdRevenue.AdUnitId` (если пусто — id блока из менеджера) |
| `adType` | string | сохраняется в `AdRevenueInfo`, но AppMetrica получает `AdType=Rewarded` по факту rewarded-менеджера |
| `currency` | string | валюта показа; нормализуется в верхний регистр, обязательна |
| `revenue` | string | десятичная сумма **в валюте показа**, не в micros и не в долларах; передаётся в `new AdRevenue(decimal, currency)` |
| `revenueUSD` | string | **не используется** для Ad Revenue (исходная валюта дохода точнее и не требует конвертации) |
| `precision` | string | `publisher_defined`/`estimated` → `AdRevenue.Precision`; неизвестное опускается |
| `network.name` | string | `AdRevenue.AdNetwork`; если пусто — `yandex` |
| `network.ad_unit_id` | string | сохраняется в диагностике; в AppMetrica передаётся `ad_unit_id` |

Правила обработки дохода:

- Ad Revenue отправляется **только** при валидном JSON, положительном
  `revenue` и валидном трёхбуквенном `currency`. Нулевой, отрицательный,
  отсутствующий или нечисловой `revenue` не превращается в фиктивную выручку;
  событие impression при этом не теряется (оно отражает реальный показ).
  eCPM из кабинета не используется.
- Используется официальный
  `AppMetrica.ReportAdRevenue(new AdRevenue(...))` AppMetrica 6.10.0; поля:
  `AdRevenueValue`, `Currency`, `AdNetwork`, `AdPlacementId`/`AdPlacementName`
  (`placement`), `AdType=AdType.Rewarded`, `AdUnitId`, `AdUnitName=rewarded`,
  `Precision`, `Payload` (`placement`, `ad_format`, `source=yandex_ilrd`).
- Идемпотентность: `RewardedAdsManager3D.ShowRewardedAd()` перед реальным
  `Show()` увеличивает `showAttemptId` и генерирует новый `showAttemptToken`
  (GUID). `HandleAdImpression` передаёт ключ
  `showAttemptId + ":" + showAttemptToken + ":" + placement`; при прямом
  вызове без `Show()` токен создаётся лениво один раз. GUID делает ключ
  уникальным между запусками приложения, поэтому старый impression не
  блокирует новую рекламу после перезапуска. Внутри запуска повторный
  `OnAdImpression` с тем же ключом не создаёт ни второй
  `rewarded_ad_impression`, ни второй Ad Revenue. Новая попытка с новым
  ключом может дать новую выручку.
- `AnalyticsDedupe.StableKey(attemptKey)` даёт SHA-256-хеш (16 байт, 32 hex)
  для диска. Успешно завершённые impression запоминаются только хешами в
  `PlayerPrefs["SafeZone_AnalyticsAdImpressionsSent"]` (ограниченный список
  последних 128). Сам ключ попытки, `rawData`, `revenueUSD` и полный ILRD
  на диск не сохраняются.
- Незавершённые impression/Ad Revenue хранятся в
  `PlayerPrefs["SafeZone_AnalyticsAdRevenuePending"]` как минимальные
  нормализованные записи: `keyHash`, `placement`, `adUnitId`, `network`,
  `currency`, `revenueText`, `precision`, `eventSent`, `revenuePending`.
  `revenueText` — исходная положительная десятичная сумма конкретного
  impression; `revenueUSD` в неё не подставляется. Запись создаётся до
  первого вызова SDK. `rewarded_ad_impression` и Ad Revenue имеют раздельные
  флаги: исключение при отправке события не мешает попытке Ad Revenue
  (если доход валиден), а исключение `ReportAdRevenue` оставляет
  `revenuePending=true`.
- Повторный callback того же impression использует **сохранённую** запись, а
  не новые `rawData`: сумма, валюта, сеть, placement и precision остаются
  исходными. `rewarded_ad_impression` повторно не отправляется, если уже был
  принят SDK; Ad Revenue отправляется только если `revenuePending=true`.
  Запись удаляется, а её хеш добавляется в список завершённых только когда
  событие передано SDK и Revenue больше не ожидается (или доход изначально
  невалиден/нулевой — тогда Ad Revenue не создаётся вовсе).
- Повторные попытки Ad Revenue запускаются только: при повторном callback
  того же impression, при активации/возврате согласия/`HandleApplicationPause(false)`
  (`RetryPendingAdRevenue`) и при следующем показе. Таймеров, фоновых
  потоков и бесконечных циклов нет; каждая попытка — один синхронный вызов
  SDK. Нулевой, отрицательный, отсутствующий или некорректный `revenue`,
  отсутствующая/невалидная валюта не создают Ad Revenue; eCPM не
  используется. `revenueUSD` не используется для расчёта.
- Требуются одновременно согласия на аналитику и рекламу. При отзыве любого
  из них pending-запись сохраняется, но ни impression, ни Ad Revenue, ни
  повторная попытка не отправляются. После возврата обоих согласий та же
  сохранённая запись может быть отправлена; новый реальный callback после
  восстановления согласий обрабатывается по обычным правилам.
- **Очередь pending Ad Revenue ограничена 100 записями**
  (`MaxPendingAdRevenueRecords = 100`). При попытке сохранить новый
  impression, когда очередь заполнена, сначала выполняется один проход
  отправки накопленных записей; если место появилось, новая запись
  сохраняется до вызова SDK. Если очередь всё ещё полна:
  - существующие записи и их исходные данные не удаляются и не
    перезаписываются;
  - новый impression не отправляется и не фиксируется в completed-хешах;
    событие `rewarded_ad_impression`/Ad Revenue для него не отправляются,
    `TrackRewardedAdImpression` возвращает `false`, в лог пишется
    предупреждение `Pending ad revenue queue is full (100)`;
  - повторный callback с тем же `attemptKey` после освобождения места
    обрабатывается штатно (ключ не был «сожжён»), дублирование показа и
    награды не происходит.
  Записи сверх лимита от старой версии не удаляются; новые не добавляются,
  пока очередь не уменьшится. Список завершённых impression остаётся
  ограничен 128 SHA-256-хешами; исходные идентификаторы показов в
  pending-записях и аналитике не хранятся.
- **Ограничение модели:** AppMetrica не подтверждает серверный приём
  Ad Revenue. Успех — это возврат `ReportAdRevenue` без синхронного
  исключения (данные переданы SDK). При исключении возможна локальная
  повторная попытка с теми же исходными данными; если SDK принял вызов, но
  затем бросил исключение, либо процесс упал до сохранения флага, возможен
  повтор (at-least-once для исключительной ситуации), а не гарантия ровно
  одного серверного события. Полный список завершённых impression ограничен
  128 хешами: очень старый повторный callback после многих новых показов
  может не быть распознан; это ограничение локальной памяти, а не сети.

### 4.3. Почему Ad Revenue отправляется вручную и почему нет дублей

Проверенные факты по установленным пакетам:

1. Встроенная отчётность Yandex → AppMetrica отключена дважды:
   `AndroidManifest.xml` содержит
   `com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED android:value="false"`,
   а `PrivacyConsent3D` вызывает `YandexAds.setAppAdAnalyticsReporting(false)`
   перед инициализацией рекламного SDK. `AUTOMATIC_SDK_INITIALIZATION=false`
   дополнительно не позволяет SDK инициализироваться до согласия/первого
   рекламного запроса.
2. Адаптер `com.yandex.mobileads.appmetrica.adrevenue.adapter` **1.0.0** —
   UPM-пакет с C#-кодом (не отдельная native/Gradle-зависимость; в Gradle
   dependency tree его нет, версия подтверждается `Packages/packages-lock.json`)
   — в `AdRevenueAutoCollectionResolver` покрывает только AppLovin V8,
   IronSource V8/V9 и TopOn V2. Yandex-сеть в нём отсутствует.
   `AppMetricaAdRevenueAdapter.Activate()` — пустая заглушка для сохранения
   модуля; native-конфигурация AppMetrica 6.10.0
   (`plugin_supported_ad_revenue_sources=[]`) также не содержит Yandex.
3. Поэтому штатным источником Ad Revenue для rewarded-показов Yandex является
   только наш ручной `ReportAdRevenue` из `HandleAdImpression`; скрытой
   автоматической отправки, с которой он мог бы дублироваться, при текущих
   флагах нет. Если когда-либо включить `APPMETRICA_ANALYTICS_ENABLED=true`
   и/или `setAppAdAnalyticsReporting(true)`, авто-отчётность Yandex нужно
   сначала проверить, а ручной вызов — убрать, иначе будет двойная выручка.
4. Само приложение не отправляет Ad Revenue через `ReportEvent` как обычное
   событие; для этого используется только официальный `ReportAdRevenue`.

## 5. Сессии, удержание и поведение пользователей

### 5.1. Почему авто-флаги остались false

Ранее в проекте было:

```csharp
SessionsAutoTrackingEnabled = false,
AppOpenTrackingEnabled = false,
RevenueAutoTrackingEnabled = false
```

Причины сохранены:

- У AppMetrica 6.10.0 нет публичной полной деактивации и очистки буфера:
  `SetDataSendingEnabled(false)` только останавливает отправку, локальный
  сбор/буферизация могут продолжаться. Автоматические сессии/app-open/Revenue
  после отзыва согласия могли бы накапливаться и уйти после повторного согласия.
- `RevenueAutoTrackingEnabled` — авто-трекинг **in-app purchase** (не Ad
  Revenue). Он не понимает RuStore-подтверждения и не имеет нашей
  идемпотентности по SHA-256-журналу/sandbox, поэтому выручка отправляется
  вручную через `ReportRevenue` с локальным журналом/повторами (см. 3.4).
- `AppOpenTrackingEnabled` не нужен: deeplink-кампании в этой задаче не
  задействованы. `game_started` и штатные сессии дают запуски.

### 5.2. Как сессии реализованы сейчас

Официальная документация AppMetrica 6.10.0 для `SessionsAutoTrackingEnabled=false`
предписывает ручной жизненный цикл `AppMetrica.ResumeSession()`/`PauseSession()`.
Он и используется — это **штатные сессии AppMetrica**, а не самодельные
`session_started`/`session_ended`. Поэтому отдельные события сессий не
отправляются (не дублируем штатный механизм).

- `AppMetricaSessionController` создаётся только в Android-сборке
  (`RuntimeInitializeOnLoadMethod` после загрузки сцены, `DontDestroyOnLoad`).
  В Editor он не создаётся, чтобы тесты не получали фоновые вызовы;
  `AppMetricaBootstrap.HandleApplicationPause` тестируется напрямую.
- При активации с согласием (на старте или после выдачи внутри сессии)
  вызывается `ResumeSession()`, если приложение на переднем плане и сессия
  ещё не активна. Счётчик `SessionResumeCount` увеличивается; в
  `PlayerPrefs` хранится только порядковый номер сессии
  (`SafeZone_AnalyticsSessionNumber`, не ПДн).
- `OnApplicationPause(true)` → `PauseSession()` (если сессия активна);
  `OnApplicationPause(false)` → `ResumeSession()`, но только при действующем
  согласии и включённой отправке. `OnApplicationQuit` → `PauseSession()` и
  попытка финализировать забег.
- Отзыв согласия: `ApplyAnalyticsConsent(false)` немедленно вызывает
  `PauseSessionIfActive()`, затем `SetDataSendingEnabled(false)`; без согласия
  `ResumeSession` не вызывается. Повторное согласие возобновляет сессию без
  повторной активации SDK.
- Номер сессии (`run_started.session_number`) — порядковый номер возобновления
  штатной сессии в пределах установки; после перезапуска приложения счётчик
  продолжает расти. Это не ПДн.

### 5.3. Какие метрики даёт такая схема

| Метрика | Источник |
|---|---|
| DAU / WAU / MAU | штатные сессии AppMetrica + события пользователя (уникальные пользователи SDK) |
| Количество сессий | штатные сессии, управляемые `ResumeSession`/`PauseSession` |
| Длительность сессии, среднее время в игре | штатные сессии AppMetrica |
| Количество запусков | старты сессий + `game_started` при стартовом согласии |
| D1/D7/D30 retention и возвращаемость | когорты AppMetrica по установке/первой активности и последующим сессиям |
| Поведение: забеги, ресурсы, конверсии, покупки, реклама | пользовательские события и Revenue/Ad Revenue |

**Ограничения и честные оговорки:**

- Сами метрики AppMetrica не проверены в веб-интерфейсе/DebugView в рамках
  этой задачи: проверена логика вызовов на EditMode/PlayMode и, при наличии
  устройства, будет проверен лог. D1/D7/D30 нельзя объявлять «реализованными
  и проверенными», пока когорты не увидены в отчёте AppMetrica после
  нескольких дней реальных запусков. Архитектура для них есть: штатные сессии
  + стабильный SDK-профиль установки.
- Сессии стартуют только после согласия на аналитику; если согласие выдано
  посреди сессии, `game_started` для этого запуска не отправляется (прежнее
  правило), но сессия стартует. Если согласие отозвано, сессия ставится на
  паузу; SDK-буфер при этом может содержать ранее собранные данные (ограничение
  SDK 6.10.0, не приложения).
- `OnApplicationQuit` на Android не гарантируется при убийстве процесса;
  `OnApplicationPause` отрабатывает штатно.

## 6. Поведение при согласиях

1. **До согласия / Unknown / Minor:** `AppMetrica.Activate` не вызывается;
   `AppMetricaBootstrap` не инициализирован, все события и любые Revenue
   blocked. Рекламный SDK также не инициализируется до согласия на рекламу.
2. **Analytics=true, Ads=false:** игровые и коммерческие события (покупки,
   Revenue) разрешены; все рекламные события и Ad Revenue заблокированы.
3. **Analytics=false, Ads=true:** рекламный SDK может работать для показа
   рекламы, но ни рекламные события, ни Ad Revenue, ни игровые события не
   отправляются; приложение не вызывает `ReportEvent`/`ReportRevenue`/
   `ReportAdRevenue`.
4. **Отзыв аналитики:** `IsSendingEnabled=false`, сессия ставится на паузу,
   все последующие события/Revenue/Ad Revenue блокируются. Незавершённые
   pending-записи Revenue/Ad Revenue (минимальные параметры подтверждённой
   покупки/конкретного impression, без сырого purchaseId) остаются на диске,
   но не отправляются; обычные события в очередь не накапливаются. Уже
   переданные в SDK события могут находиться в его буфере — это ограничение SDK.
5. **Повторное согласие:** SDK не активируется второй раз; отправка и сессия
   возобновляются; новые события снова проходят, а сохранённые pending-записи
   повторно пытаются отправиться только при наличии нужных согласий
   (аналитика для RuStore Revenue; аналитика и реклама для Ad Revenue).
6. **Реклама:** `PrivacyConsent3D` управляет `YandexAds.SetUserConsent` и
   отключением встроенного AppMetrica-репортера Yandex; манифест
   `APPMETRICA_ANALYTICS_ENABLED=false` и
   `AUTOMATIC_SDK_INITIALIZATION=false` сохранены. Встроенный адаптер
   AppMetrica 1.0.0 не покрывает Yandex (см. 4.3), поэтому обхода согласий
   через авто-отчётность нет.
7. **Покупки и игра:** отказ от аналитики или рекламы не блокирует магазин,
   RuStore Pay, сохранение прогресса, забеги и возрождение. Аналитические
   вызовы безопасны: исключения SDK перехватываются; игра не зависит от
   результата отправки.

## 7. Воронки и отчёты

### 7.1. Поддерживаемые воронки

1. **Первая игровая сессия:**
   `game_started → tutorial_completed → run_started → run_finished`.
   Обучающий забег не отправляет `run_started`/`run_finished`, поэтому первая
   воронка не путается с учебной попыткой: обычный `run_started` появляется
   после завершения обучения (при пропуске обучения `tutorial_completed` не
   будет — стройте отдельную ветку по `tutorial_skipped`). Если согласие
   выдано после запуска, `game_started` отсутствует (см. ограничения).
2. **Покупка:** `shop_opened → purchase_started → purchase_succeeded`.
   `purchase_started` — только при фактическом вызове RuStore `Purchase`;
   `purchase_succeeded` — только после подтверждения и проверки товара.
   Отдельно отслеживаются `purchase_failed` / `purchase_cancelled`.
3. **Реклама:** `rewarded_ad_requested → rewarded_ad_loaded →
   rewarded_ad_shown → rewarded_ad_completed → reward_granted`.
   Для фоновой предзагрузки первые два события имеют `placement=preload` и
   `load_trigger=startup`/`after_show`/`consent_granted`; on-demand загрузка
   после нажатия — `load_trigger=revive_retry`/`shop_retry` и
   `placement=revive`/`shop_coins`; показ — с фактическим `placement`.
   Ошибка загрузки — отдельное `rewarded_ad_load_failed` с
   `cooldown_seconds`. Если объявление уже предзагружено, загрузка
   закономерно происходит раньше нажатия пользователя. Для магазина и
   возрождения дополнительно есть `rewarded_coins_granted` /
   `revive_completed`.
4. **Возрождение:** `revive_attempted → rewarded_ad_shown → revive_completed`
   (по `placement=revive` и `method=ad`). Для кристаллов `method=crystals`
   идёт отдельная ветка без рекламы; при нехватке — `revive_failed`.
5. **Достижения:** `run_finished → achievement_unlocked → achievement_claimed`
   (через `achievement_id`; `achievement_unlocked` происходит только при
   первой разблокировке, `achievement_claimed` — только при фактическом
   получении награды).

### 7.2. Что можно смотреть в AppMetrica

- установки/запуски и активность (DAU/WAU/MAU — через штатные сессии);
- конверсию онбординга (`tutorial_*` по `tutorial_type`, `tutorial_version`);
- количество и исходы забегов, распределение по `game_mode`, `result`,
  `distance_m`/`distance_band`, длительности, числу возрождений и спасённых;
- средний сбор монет/кристаллов и баланс источников (`source`, `amount`);
- покупки улучшений по `upgrade_id`/`upgrade_type`, средний чек в игровой
  валюте, различия `purchase_source=main_menu/tutorial`;
- достижения: какие разблокируют и какие награды забирают
  (`achievement_id`, категория);
- ежедневные награды по `streak_day` и дням;
- магазин: `shop_opened → purchase_started → purchase_succeeded`, ошибки и
  отмены, реальную выручку (`Revenue`), товар, валюту, количество; sandbox
  можно отфильтровать по `sandbox=true` в событиях (в Revenue их нет);
- рекламу: загрузки/ошибки/показы/клики/impression/completed/dismissed по
  placement; Ad Revenue в отчётах AppMetrica Ad Revenue (валюта/сеть/точность);
- возрождения: попытки, успехи, нехватка кристаллов, рекламные возрождения.

## 8. Оставшиеся ограничения

1. Реальные платежи RuStore, реальный показ рекламы Yandex и приём
   impression-level данных на устройстве в рамках автоматических тестов не
   выполнялись; автоматические проверки используют EditMode/PlayMode-заглушки
   и статические аудиты. Практическая проверка — по чек-листу раздела 9.
2. `ProductPurchaseResult` RuStore Pay 11.1.0 не содержит цену/валюту; они
   берутся из `GetPurchase`/`GetPurchases`. Каталожный fallback явно
   маркируется `price_source=catalog`; при отсутствии и каталожной суммы
   Revenue не отправляется. `ReceiptValue` не заполняется (не формат RuStore).
3. Sandbox-платежи не отправляются в Revenue. Если продукт в Console настроен
   как тестовый, реальная выручка в AppMetrica не появится — это
   предусмотрено, чтобы не искажать доход. Проверку Revenue в тестовом режиме
   нужно проводить на реальном (не sandbox) платеже с отдельным разрешением.
4. `rewarded_ad_failed.error_code` не передаётся: Yandex Mobile Ads Unity
   8.3.0 не предоставляет код ошибки в публичных callback-ах. `error_type`
   нормализован, сырой `Message` не уходит.
5. Обучающий забег не входит в обычные `run_*`; его прохождение видно по
   `tutorial_completed/skipped`. Нет улучшений внутри забега, поэтому
   `run_finished.upgrades_purchased` всегда 0, а `purchase_source=in_run`
   зарезервирован на будущее.
6. `ExpeditionSystem3D` (экспедиционные задачи) не отправляет
   `achievement_*`; это отдельная механика награды за задания.
7. `game_started` отправляется только при активации на старте приложения с
   уже действующим согласием; при первом согласии внутри сессии сессия
   стартует, но `game_started` не отправляется (прежнее правило).
8. SDK AppMetrica 6.10.0 не умеет полностью деактивироваться/очистить буфер:
   после отзыва согласия приложение блокирует свои вызовы и ставит сессию на
   паузу, но уже собранные SDK данные могут оставаться в его локальном
   буфере. Это ограничение библиотеки; оно не обходится.
9. `OnApplicationQuit` на Android не гарантируется; при аварийном убийстве
   процесса финальный `run_finished`/закрытие сессии могут не отправиться.
10. `error_code` — зарезервированный параметр `AnalyticsParams.ErrorCode`;
    сейчас не заполняется (см. п. 4).
11. Метрики DAU/WAU/MAU, длительности сессии и D1/D7/D30 не проверены в
    AppMetrica DebugView/веб-отчётах; для D1/D7/D30 нужны реальные дни
    наблюдений. Нельзя считать их подтверждёнными только по автотестам.
12. У AppMetrica SDK нет синхронного подтверждения серверной доставки
    `ReportRevenue`/`ReportAdRevenue`/`ReportEvent`. Успешный возврат вызова
    означает только «передано SDK без исключения». Pending-механизм
    обрабатывает синхронные исключения и восстановление после перезапуска,
    но не гарантирует ровно одну серверную запись при падении процесса в
    узком окне между вызовом SDK и сохранением состояния; это at-least-once
    для исключительных ситуаций (см. 3.4 и 4.2).
13. Повторные попытки не являются фоновой очередью: они выполняются только
    на явных триггерах жизненного цикла/повторного callback/нового показа,
    синхронно в главном потоке, без таймеров и циклов ожидания. Если
    исключение SDK повторяется, запись остаётся до следующего триггера;
    бесконечных повторов внутри одного вызова нет. При отзыве согласия
    запись сохраняется, но не отправляется до его возврата.
14. Список завершённых рекламных impression ограничен последними 128
    SHA-256-хешами в `PlayerPrefs`: повторный callback очень старого
    impression после многих новых показов может быть не распознан как дубль.
    Для новых показов используется GUID-токен попытки, поэтому коллизий с
    прежними запусками нет.
15. Исходный `purchaseId` не входит в события, `Revenue.Payload`,
    pending-хранилище или диагностику; в аналитике остаётся только
    необратимый 32-hex SHA-256-хеш локального ledger. Сам `purchaseId`
    по-прежнему нужен RuStore и внутренней логике выдачи/подтверждения
    покупки в `ShopManager`.
16. Очереди pending Revenue ограничены 100 записями каждая. При
    переполнении после попытки отправить накопленное новая запись
    отклоняется с предупреждением (без удаления/перезаписи чужих
    подтверждённых данных и без ложного успеха). Это означает, что при
    длительной недоступности SDK и 100 уже накопленных записях новая
    Revenue-попытка не попадёт в очередь и не сможет быть повторена;
    выдача товара/награды при этом не дублируется. Компромисс между
    неограниченным ростом `PlayerPrefs` и сохранением каждой записи
    выбран в пользу ограниченного хранилища и явной диагностики.

## 9. Как проверить после следующего релиза

1. **Сборка/лог.** Установить Development APK (диагностические `[Analytics]`
   логи включены только в Development/Editor). Проверить logcat: отсутствие
   ошибок AppMetrica/Yandex, `AppMetrica initialized`, `Rewarded ad loading
   started`, `session resumed (#N)`, события `[Analytics] <event>`.
2. **Согласия (реальный Android).**
   - Первый запуск без согласия: в logcat нет `AppMetrica initialized`,
     `[Analytics]`, сетевых запросов AppMetrica; игровые события не уходят.
   - Adult + analytics, без рекламы: после `Accept` появляются
     `game_started` (если приложение стартовало с согласием) и `session
     resumed`; игровые события и покупки идут, рекламные — нет, реклама не
     загружается.
   - Минор/Unknown: SDK не активируется, реклама не инициализируется.
   - Отзыв аналитики в настройках: `AppMetrica sending disabled`, `session
     paused`; новые события не появляются. Повторное включение — `session
     resumed`, новые события идут, повторной активации нет.
3. **AppMetrica DebugView / отчёты.**
   - В DebugView проверить `game_started`, `run_started` (не для обучения),
     `run_finished` с `game_mode`, `result`, `distance_m`, `duration_sec`,
     `coins_collected`, `crystals_collected`, `people_rescued`,
     `people_lost`, `revives_used`, `upgrades_purchased`, `character_id`,
     `equipment_level`.
   - Собрать 25+ монет / 5+ кристаллов: пакетные `coins_collected`/
     `crystals_collected`; завершить забег разными способами (победа,
     поражение после таймера, возрождение, пауза→меню) и убедиться, что
     `run_finished` для одного забега ровно один, `result` корректен,
     `revived`-забег не даёт дубль.
   - Проверить воронки из 7.1 и параметры `placement`, `tutorial_type`,
     `achievement_id`, `daily_reward_claimed`.
4. **Покупки (только с отдельного разрешения и не на реальных деньгах).**
   Включить тестовый платёж RuStore (sandbox) и убедиться: `purchase_started`
   при открытии оплаты, `purchase_cancelled`/`purchase_failed` без Revenue,
   `purchase_succeeded` только после подтверждения, `sandbox=true`, Revenue
   отсутствует. Для реального (не sandbox) товара проверить в AppMetrica
   Revenue: товар, количество, валюту, сумму micros; повторно открыть магазин
   и перезапустить приложение — количество покупок и Revenue не увеличиваются.
   Убедиться, что в `purchase_succeeded` и в `Revenue.Payload` нет
   `purchase_id` и исходного идентификатора RuStore; локальный ledger в
   PlayerPrefs содержит только SHA-256-хеш. При повторном callback после
   сбоя отправки проверить, что событие не дублируется, а Revenue
   повторяется из сохранённой записи; при отзыве согласия pending не уходит
   до его возврата.
   При недоступности `GetPurchase` проверить `price_source=catalog` и оговорку
   в отчёте. Никогда не запускать реальную покупку без явного разрешения.
5. **Реклама.** В DebugView проверить цепочку
   `rewarded_ad_requested(preload, load_trigger=startup) →
   rewarded_ad_loaded(preload, load_trigger=startup) →
   rewarded_ad_show_requested → rewarded_ad_shown → rewarded_ad_impression →
   rewarded_ad_completed → rewarded_ad_dismissed → reward_granted` для
   возрождения и магазина, а после закрытия — новый
   `rewarded_ad_requested(preload, load_trigger=after_show)`. Для on-demand
   повтора проверить `load_trigger=revive_retry`/`shop_retry` и
   `placement=revive`/`shop_coins`. `rewarded_ad_requested` не должен
   появляться при каждом показе или при повторном нажатии во время загрузки/
   кулдауна; `rewarded_ad_show_requested`/`rewarded_ad_shown` различают
   возрождение и магазин по `placement`, а `ad_unit_id` показывает общий
   блок `R-M-20283523-1`. Закрыть рекламу без награды:
   `rewarded_ad_dismissed(rewarded=false)`, без `completed`/`reward_granted`
   и без `rewarded_ad_failed`. При ошибке загрузки — отдельное
   `rewarded_ad_load_failed` с `load_trigger`, `attempt_number`,
   `cooldown_seconds` (30/60/120/300) и `error_type=load_failed`, без
   сырого текста `Message`/`error_message`; `rewarded_ad_failed` остаётся
   для ошибок показа. В оффлайн-сетевой ситуации проверить, что повторные
   нажатия во время паузы не создают `rewarded_ad_requested`, показывают
   сообщение о недоступности/загрузке, а после окончания паузы следующее
   нажатие запускает штатную загрузку. Успешный показ не должен запускать
   паузу; кулдаун общий для возрождения и магазина.
6. **Ad Revenue.** В отчёте AppMetrica Ad Revenue/Logs проверить запись с
   валютой и суммой impression. В logcat Development-сборки — строка
   `[Analytics] ad_revenue <revenue> <currency> placement=...` (значение из
   `ImpressionData.rawData`, не eCPM). Проверить, что повторный callback
   impression/повторный показ не удваивает сумму, а нулевой/некорректный
   `revenue` не создаёт запись. Повторный callback того же impression после
   перезапуска не должен создавать вторую запись; новый показ (новый
   GUID-токен попытки) должен создавать новую. При отзыве согласия на
   рекламу pending не отправляется до возврата согласия.
7. **Сессии/удержание.** В AppMetrica «Аудитория»/«Сессии» проверить
   появление сессий после согласия, рост DAU/WAU; через 1/7/30 дней —
   когортную retention. Не включать `SessionsAutoTrackingEnabled=true` и
   `APPMETRICA_ANALYTICS_ENABLED=true` без пересмотра согласий и удаления
   ручного Ad Revenue (см. 4.3).

## 10. Автоматические тесты этой реализации

Фактические результаты на 18.12.2026 (после доработки Rewarded Ads,
диагностики воронки и повторного аудита):

- **EditMode:** 287 тестов, все пройдены (было 272; добавлено 15 новых).
- **PlayMode:** 98 тестов, все пройдены (было 86; добавлено 12 новых) в Editor GUI
  при портретном GameView (1170×2532, мобильная ориентация). В headless
  batchmode с разрешением 640×480 два существующих UI-теста
  `PrivacySettingsUiPlayModeTests.AdsToggle_Independent_AndSaves` и
  `BothTogglesOff_DisableBoth` не находят переключатель рекламы (он ниже
  видимой области ScrollRect); при портретном разрешении оба проходят.
  Это ограничение разрешения тестового UI, не аналитики; код приложения и
  проверки не ослаблялись.
- Новые файлы EditMode (исходная задача): `AnalyticsPayloadTests.cs` (9),
  `AdRevenueParserTests.cs` (19), `PurchaseAnalyticsLogicTests.cs` (20),
  `RunAnalyticsStateTests.cs` (25), `AppMetricaAnalyticsIntegrationTests.cs`
  (23; теперь 45 — 14 регрессионных тестов аудита и 8 новых тестов этой
  задачи).
  Дополнительный файл аудита — `ShopPurchaseGrantIdempotencyTests.cs` (1):
  проверяет, что `ShopManager.GrantPurchaseOnce` по-прежнему использует
  исходный `purchaseId` во внутреннем журнале выдачи и не начисляет товар
  дважды при повторном callback.
- Новый файл этой задачи — `RewardedAdBackoffTests.cs` (7): лестница
  30/60/120/300/300, граница окончания паузы, `RemainingSecondsCeil`,
  сброс счётчика успехом и повторный старт с 30 секунд.
- Новый файл этой задачи — `RewardedAdLoadRulesTests.cs` (15): production
  `R-M-…` и demo-блоки, пустые/пробельные/управляющие/слишком длинные и
  некорректные ID отклоняются до обращения к SDK.
- Регрессионные EditMode-тесты аудита покрывают: отсутствие `purchase_id`/
  исходного `purchaseId` в `purchase_succeeded`, `Revenue.Payload`,
  диагностике и pending-хранилище; SHA-256 ledger; раздельные состояния
  события/Revenue; исключение `ReportRevenue` и повтор только Revenue;
  исключение `ReportEvent` без блокировки независимой попытки Revenue;
  восстановление pending после перезапуска без дубля события; отзыв
  согласия и повтор после возврата; исключение `ReportAdRevenue` и повтор
  из сохранённого исходного impression; дедупликацию после перезапуска;
  отзыв рекламного согласия; семантику `SendRawEvent` (`true` только после
  успешного синхронного вызова SDK; `false` для отсутствия согласия/
  неготового SDK/невалидного имени/исключения). Новые EditMode-тесты этой
  задачи: отсутствие тестового sender даёт `false`; успешный sender даёт
  `true`; пропуск `TestReportRevenueSender` оставляет pending; все значения
  `load_trigger` и раздельные `rewarded_ad_load_failed`/`rewarded_ad_failed`;
  переполнение обеих очередей при 100 записях (без перезаписи существующих,
  с предупреждением и последующей штатной отправкой после освобождения
  места).
- В `RewardedAdsConsentPlayModeTests.cs` было 5 новых тестов исходной задачи
  (закрытие без награды, reward+dismiss, impression/Ad Revenue без дубля,
  блокировка impression без согласия, ошибка загрузки без сырого текста) и
  добавлено ещё 4: блокировка/возобновление загрузки по кулдауну и
  `load_trigger`; общий кулдаун revive/shop, лестница 30/60/120/300,
  сообщения кнопки, успешный показ без кулдауна и `after_show`-предзагрузка;
  уничтоженный менеджер/старый callback не запускают загрузку; аналитика не
  содержит сырой GUID/attempt key impression.
- Добавлено ещё 12 PlayMode-тестов этой задачи (итого 98): отсутствующий
  загрузчик после инициализации; синхронное исключение инициализации;
  пустой/пробельный/некорректный ID (4 TestCase); синхронное исключение
  `LoadAd`; синхронный callback с последующим исключением без второй
  регистрации; повторные callback-и ошибки без дубля события/backoff;
  повторное нажатие во время активной загрузки и отзыв согласия без
  backoff; синхронное исключение после отзыва согласия; успешная загрузка
  после ошибки сбрасывает счётчик/кулдаун и отправляет корректные
  `load_trigger`/`attempt_number`. Editor-швы нативных ошибок
  (`editorEmulateNativeLoad`, `editorInitializeAdsSystemHook`,
  `editorStartLoadHook`) существуют только под `#if UNITY_EDITOR`.
- Изменённые существующие тесты:
  - `AppMetricaConsentGateTests.cs`: устаревшие проверки «покупки не
    отправляются» заменены на проверки, что `ReportRevenue`/`ReportAdRevenue`
    вызываются только из гейтированного `AppMetricaBootstrap`, а
    `ShopManager` использует только типизированные методы Bootstrap и
    `GetPurchase`; остальные проверки согласий не ослаблены.
  - `PrivacyDataAuditTests.cs`: проверка покупок переведена на новую политику
    (нет прямого SDK/сырых платёжных данных, есть типизированный гейт,
    `GetPurchase`, явный `price_source`); проверки манифеста/адаптера и
    рекламного гейта сохранены.
  - `AgeGateUiPlayModeTests.cs`: в `SetUp` добавлена очистка сохранённых
    согласий перед `consentInitialize`, чтобы тест не зависел от
    PlayerPrefs, оставшихся в Editor от ручных запусков (исходные значения
    восстанавливаются в `TearDown`); логика и проверки теста не изменены.
  - `RewardedAdsConsentPlayModeTests.cs`: добавлены 5 новых тестов; прежние
    проверки сохранены. Для нового backoff/триггеров добавлено ещё 4 теста,
    а в SetUp/StartAnalyticsCapture установлены явные успешные тестовые
    sender-ы; старые проверки не удалялись. `CurrentLoadFailure_...` теперь
    проверяет паузу до повтора, а `Analytics_LoadFailure_...` ожидает
    `rewarded_ad_load_failed` вместо старого `rewarded_ad_failed(stage=load)`.
  - `AppMetricaConsentGateTests.cs` и `AgeGateConsentTests.cs`: после
    `ResetStaticState` helper-ы устанавливают явный успешный
    `TestReportEventSender`, иначе положительные проверки «событие проходит
    гейт» были бы ложными после запрета пустого sender-а. Логика проверок
    гейтов не ослаблена: без согласия и при отзыве события по-прежнему не
    проходят.
- `AppMetricaConfigTests` не изменялись и по-прежнему требуют
  `SessionsAutoTrackingEnabled=false`, `AppOpenTrackingEnabled=false`,
  `RevenueAutoTrackingEnabled=false` и остальные авто-флаги `false`.

### 10.1. Android-сборка и статические проверки

- EDM4U Force Resolve выполнен (`ResolveSync(true)` → `true`). Активный
  `mainTemplate.gradle` содержит `io.appmetrica.analytics:analytics:8.4.1` и
  `com.yandex.android:mobileads:8.3.0`; `resolutionStrategy.force` не
  используется.
- Gradle dependency report (`:launcher:dependencies`,
  `debugRuntimeClasspath`, `Logs/gradle-dependencies-debug.txt`) подтверждает:
  `io.appmetrica.analytics:analytics` разрешается в **8.4.1** (Yandex-запрос
  `{strictly [8.3.0,9.0.0); prefer 8.3.0} -> 8.4.1`), версии 8.0.0 в
  разрешённом графе нет; ошибок разрешения/`FAILED` нет;
  `com.yandex.android:mobileads` — **8.3.0**; RuStore core — 10.5.0, pay —
  11.1.0.
- Собрана проверочная Development-сборка этой задачи:
  `build/Android/SafeZoneRunner-1.0.1-backoff-dev.apk` — 163 000 161 байт
  (SHA-256 `ad642c5f…c474ab91`), versionCode 2, versionName 1.0.1, package
  `com.zgames.safezonerunner`, ARM64 только (`arm64-v8a`). Сборка успешна:
  `result=Succeeded`, 0 ошибок, 977 предупреждений (шейдерные
  предупреждения Unity Sentis/SkyUnlit; предупреждений C# — 0), время
  сборки 9 мин 11 с. Сборка выполнялась в batchmode временным helper-ом с
  `useCustomKeystore=false`, подпись — **Android Debug** (`CN=Android
  Debug`, SHA-256 `216032a4…65a82a`); release-ключ не применялся, APK не
  предназначен для публикации. Временный helper, его `.meta`, правка
  `Library/PackageCache` и `Assets/packages-merged-link` после сборки
  удалены/восстановлены. Предыдущая сборка
  `SafeZoneRunner-1.0.1-ads-audit-dev.apk` остаётся в `build/Android/`.
- **Релизный APK не собран:** `ProjectSettings` указывает на
  `D:/IT/Safe Zone Runner/safezonerunner_release.keystore`, alias
  `safezonerunner_release`. Проверка `keytool`/OpenSSL с переданным
  паролем вернула `keystore password was incorrect`/`Mac verify error:
  invalid password?`; подписать APK этим ключом нельзя. Ключ не
  изменялся, не пересоздавался и не заменялся debug-ключом; для
  получения release-подписи нужен верный пароль (или другой keystore).
- Свежий APK (`aapt2 dump xmltree`) содержит:
  `com.yandex.mobile.ads.APPMETRICA_ANALYTICS_ENABLED=false`,
  `com.yandex.mobile.ads.AUTOMATIC_SDK_INITIALIZATION=false`,
  `io.appmetrica.analytics.plugin_id="unity-6.10.0"`,
  `plugin_supported_ad_revenue_sources="[]"`. Дублирующихся
  provider/service/receiver/activity нет (6/2/1/6 записей, все уникальны).
- Android-устройство `R5CW31SJAAM` после перезапуска `adb`
  (`adb kill-server`/`adb start-server`) оставалось в статусе
  **unauthorized**; `adb reconnect` не авторизовал его. Установка и
  проверка на реальном устройстве не выполнялись (нужно подтвердить
  отладку на телефоне). Реальные RuStore-покупки и рекламный показ не
  запускались; AppMetrica DebugView/отчёты не проверялись.
- Технические логи: `Logs/backoff-build-cli.log`,
  `Logs/backoff-build-result.txt`, `Logs/backoff-build-status.txt`,
  `Logs/backoff-apk-manifest-dump.txt`, `Logs/backoff-apk-badging.txt`,
  `Logs/backoff-apk-signature.txt`, `Logs/playmode-backoff-fix-run2.txt`,
  `Logs/editmode-backoff-fix-run.txt`.
- Финальный PlayMode-прогон 98/98 выполнен в Editor GUI при
  `Screen=1170×2532` (в GameView выбран custom-размер 1170×2532; это
  локальное состояние Editor, не git). Финальный EditMode-прогон 287/287
  также выполнен в Editor GUI; оба результата — MCP `tests-run`.
- Во время сборки встретилась инфраструктурная проблема самого Unity-MCP:
  его `LinkExtractor` в preprocess блокирует batchmode на `Client.List()`
  без таймаута. Для сборки в `Library/PackageCache` (не входит в git)
  временно добавлен fallback чтения `link.xml` из `Library/PackageCache`;
  после сборки файл восстановлен. Итоговый merged `link.xml` содержал
  сохранение `RuStorePay` (и Newtonsoft), сборка прошла; в git-изменения
  эта правка не входит. После сборки временный `Assets/packages-merged-link`
  также удалён.
- Подготовка следующего релиза (19.12.2026): в `ReleaseBuildGuard`
  установлены `ReleaseVersion = "1.0.2"` и `ReleaseVersionCode = 3`,
  в `ProjectSettings.asset` — `bundleVersion: 1.0.2` и
  `AndroidBundleVersionCode: 3`. Значения применены в Unity Editor и
  сохранены; сборка APK 1.0.2 не выполнялась (её запускает пользователь).
  Записи о сборках 1.0.1 выше остаются историческими.

Подробные фактические результаты устройства — в итоговом отчёте задачи;
они не заменяют проверку в реальном AppMetrica.
