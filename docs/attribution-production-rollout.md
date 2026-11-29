# Production rollout атрибуции

## Текущий backend release — 29.11.2026

План `deploy/attribution/rollout.json` оставлен в read-only `status` и привязан к фактически запущенному образу `sha-db7eaedd2162948d05385917375a2df8e23492fd`. Это исходный коммит, прошедший [полный PR CI](https://github.com/CoffeePeek/coffeepeek-backend/actions/runs/46159692050); #386 влит в `main` squash-коммитом `5aa8a9e5b236ee68fad8b18bd392132017622927`. Из-за недоступного автоматического CD релиз 29.11 выполнен штатными VPS-скриптами из проверенного исходного коммита. Поэтому production image имеет SHA `db7eaedd`, а не SHA squash-коммита.

Повторная read-only проверка VPS 29.11.2026 подтвердила совпадение `IMAGE_TAG` и работающего Shops image, `healthy`, отсутствие pending deployment, collection/delivery/retention=true, EU ingestion host и настроенный токен без вывода его значения. Публичный `/api/v1/attribution/capabilities` вернул HTTP 200 и `analyticsEnabled=true`. Это проверка текущей конфигурации; подтверждение cloud ingestion по UUID ниже относится к 27.11.2026.

Ветка оператора объединена с текущим `main`, включая исправления #384 и #386. Тесты оператора теперь запускаются также в основном `ci-cd.yml`, до разрешения merge/deploy. Обновление плана не включает сбор повторно и не создаёт analytics events.

`expected_revision` всегда обозначает реально развёрнутый image, а не автоматически `main` или SHA текущего workflow. После следующего deployment оператор со старым планом должен остановиться на revision guard. Перед новой операцией нужно read-only сверить persisted/running image и явно обновить план либо передать проверенный `expected_revision` через manual dispatch. Текущий merge сам по себе не служит подтверждением доставки событий или состояния mobile releases.

## История rollout 27.11.2026

27.11.2026: владелец явно разрешил merge web #43, KMP #461 и Swift #12, запуск production и размещение ingestion token проекта PostHog Default 306763 в Vercel coffeepeek-client и сервере через GitHub secret POSTHOG_PROJECT_TOKEN. Значений ключей в репозитории нет.

Оператор deploy/scripts/attribution_production.py меняет только четыре ATTRIBUTION/POSTHOG переменные. Проверяет точный IMAGE_TAG и работающий image, обе migrations, health и retention. Использует общий release lock и запрещает работу при pending deployment. Рестартует только Shops с существующим image, без pull/migrations/остановки остальных сервисов. При ошибке возвращает исходный .env и повторно запускает прежнюю конфигурацию. Резервная копия .env остаётся только на сервере в /var/lib/coffeepeek/attribution/backups с правами 0600; в журнал её содержимое не попадает.

.github/workflows/attribution-production-operations.yml запускает версионированный план deploy/attribution/rollout.json из отдельной операционной ветки. Текущий versioned operation — read-only status; manual dispatch по умолчанию предлагает preflight. Enable/disable требуют явного изменения versioned operation либо manual dispatch с ожидаемой ревизией. Конфигурация передаётся через stdin закреплённого SSH, вне argv, затем временный файл удаляется. Actions закреплены по SHA. Status/preflight выполняют только bounded read-only SQL и возвращают counts, machine outcomes и UUID последних accepted; account IDs/payload/credentials не выдаются.

Проверка: 9 новых unit tests (quoted/multiline environment, duplicate assignments, unsafe token/host, idempotency/CRLF, atomic file handling и rollback), 17 существующих release-script tests. Изменение существующего parser ограничено необязательным assignment pattern; его прежнее поведение сохраняется.

Порядок: read-only preflight → исправленная production web-конфигурация VITE_POSTHOG_KEY/VITE_POSTHOG_HOST и redeploy → enable → capabilities/health/outbox → проверка UUID естественного разрешённого события в проекте 306763. Оператор не создаёт analytics events и не меняет consent. Изолированные PostgreSQL/wire/permission tests backend выполнены ранее; реальный cloud ingestion ими не подтверждён. Без отдельного разрешения synthetic capture в production не выполняется. Само включение флагов не подтверждает ingestion; конкретные разрешённые диагностики и cloud UUID приведены ниже.

Откат: изменить operation на disable при той же реально развёрнутой ревизии и выполнить workflow. Проверить capabilities=false и delivery=false; retention остаётся true, ссылки/таблицы сохраняются. Веб откатывается к предыдущему Vercel deployment dpl_12jZ8WkppZDoecwUZ5yrRPQCydyZ. Android APK и TestFlight имеют отдельные штатные release pipelines; App Store/Play production distribution и signed-device deep links не доказываются merge или CI-сборкой.
Фактический rollout 27.11.2026: web/admin #43 смержен как 8aa7585f, Android/KMP #461 — 6f08cbd0, native Swift #12 — b9507588. Vercel web deployment dpl_3dbKnH4UUDPxBc83TWDqmjp4nci7 READY с исправленными VITE_POSTHOG_KEY/HOST; production bundle сверяется с ожидаемым токеном по SHA-256 без вывода значения. AASA на coffeepeek.by содержит /l/*. Admin deployment dpl_8wB3AnpazdVtNVLwGDkvw1joijy1 READY.

Read-only preflight: https://github.com/CoffeePeek/coffeepeek-backend/actions/runs/46055221341 — обе migrations применены, Shops healthy, collection/delivery=false, retention=true, touches/outbox=0. Enable: https://github.com/CoffeePeek/coffeepeek-backend/actions/runs/46055419382 — 19:16:04 UTC, тот же image sha-6bcc048f950542489a32d44bad072de40034d0c5; collection/delivery=true, retention=true, tokenMatchesConfig=true, capabilities=true. Синтетические события не создавались; на момент включения accepted UUID ещё нет. План после включения возвращён в read-only status, чтобы следующий обычный push не включал сбор повторно.

Mobile release runs: Android https://github.com/CoffeePeek/coffeepeek-cross-mobile/actions/runs/46053229792; iOS TestFlight https://github.com/CoffeePeek/coffeepeek-cross-mobile/actions/runs/46053229708. Эти запуски и прохождение Apple/Google не равны распространению обновления всем пользователям. Отдельный Swift-репозиторий имеет CI, но пока не имеет собственного signed-release pipeline; merge #12 не заменяет опубликованное приложение.
## Подтверждённая доставка и ограничения

После включения владелец явно разрешил изолированную гостевую production-проверку, а затем ещё одну после исправления найденного web blocker. Это отдельное разрешение на диагностические события, без регистрации и изменений реальных аккаунтов; обычные тесты по-прежнему не направляются в production.

Web #44 исправил обработку отсутствующего refresh cookie: только известный HTTP 400 с message=Refresh token is required означает отсутствие гостевой сессии; остальные ошибки сохраняются. #45 отличает неизвестное начальное согласие от реального отзыва и сохраняет UTM при первом opt-in. Итог: 554 Jest tests/76 suites, 73 SSR tests, оба TypeScript checks и production build успешны. Vercel dpl_4Zi7m7iTcd8sdPyjoPM7L86ZMe74 READY на web merge 3192be44eb166a159876e7d68d6ac5a41bd785e9.

Диагностические записи в PostHog Default 306763, сверенные по точному touch_id:

| UTC 27.11.2026 | Touch ID | Event UUID | Источник |
| --- | --- | --- | --- |
| 19:50:01 | 01a21e8e-be04-7180-8cc8-c6cf45b56a74 | 01a21e8e-be28-7b87-b1fa-8ba9e7629387 | unknown; исходная потеря UTM до #45 |
| 20:18:07 | 01a21ea8-7ba0-7865-bd90-f4a2965311a7 | 01a21ea8-7ba0-70db-8ad9-60da486c244d | partner / referral, attribution_method=utm после #45 |

Оба события acquisition_touch_observed диагностические: их UUID/event_id исключают из бизнес-отчётов, они не доказывают естественное привлечение пользователей. utm_campaign=attribution_rollout_check передан во втором запросе, но соответствующая кампания не создавалась в реестре; это не CampaignId. Web context guest/windows/edge, permissionBasis=browser_opt_in; до принятия не наблюдалось capture. В последнем browser helper повторный click «Принять» завершился timeout при уже закрытом баннере; accepted-состояние подтверждено страницей приватности и permitted API, поэтому этот драйвер не считается самостоятельным измерением точного момента пользовательского клика. Отдельные unit-регрессии проверяют переход initial unknown → allowed. После каждой data-bearing проверки согласие отозвано в её тестовом контексте; DELETE observer=204, браузеры закрыты. Cloud history автоматически не удаляется.

[Status run 46060630444, attempt 2](https://github.com/CoffeePeek/coffeepeek-backend/actions/runs/46060630444/attempts/2) подтвердил readOnly=true, healthy, collection/delivery/retention=true и tokenMatchesConfig=true; оба UUID accepted/outcome=ok. За время rollout независимый штатный backend deployment обновил image до sha-4f1b45c9e392209a7ed87a5ee7c0f56668b3b17a. Старый status с ожидаемой 6bcc корректно остановился на revision guard; это не сбой сервиса. План обновлён на фактическую ревизию, operation остаётся status. Данные и чужое развёртывание не откатывались.

iOS TestFlight run 46053229708 завершён успешно: 2.0.0 (3480), processing=VALID. Android run 46053229792 пока не завершил unit/lint; публичный APK descriptor остаётся 3162/minimum 666. Подготовленный mobile activation operator требует успешных build и website publication, точного main SHA, версии/checksum и digest проекта SDK, затем использует существующий publish guard. Store public promotion, физические Play Referrer/Universal Links и реальная account-claim проверка не выполнены. Native guests остаются запрещены; mobile installation наблюдается после подтверждённого разрешения аккаунта, не как полный install census.
