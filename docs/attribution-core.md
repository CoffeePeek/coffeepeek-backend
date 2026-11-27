# Серверное ядро атрибуции v1

Статус: реализованы хранение и API ядра в ShopsService, проверенный read port в AccountService и маршруты Gateway. Контракт: [ATTRIBUTION-CONTRACT.md](ATTRIBUTION-CONTRACT.md). Веб, админка и мобильные клиенты в этом изменении не подключаются.

## Границы реализации

- Новые изменения выполняются CQRS-командами через IMessageBus; IAttributionStore владеет локальной транзакцией и outbox commit. Attribution владеет 13 новыми таблицами в существующей Shops DB. Account DB не расширяется: используются существующие `AnalyticsEnabled`, дата создания и revision настройки. Прямых join между сервисными БД нет.
- Реестр publisher/campaign/link, неизменяемые source/destination snapshots, персональные share-ссылки с владельцем из проверенного principal.
- Функциональный `GET /l/{code}` и resolve без Click/Touch. Видимость назначения перепроверяется при открытии; администратор видит сохранённый canonical path даже после скрытия назначения.
- Разрешённые Touch/Click, observer lease, частные receipt, установки, атомарный claim, first-known и последнее известное non-direct касание. Unknown и self referral не занимают first-known и не вытесняют известный источник. Установка наблюдается отдельно от факта скачивания; `firstRunObserved` задаётся явно.
- Play handoff и ограниченная App Store campaign-разметка на существующих download redirects. Handoff коррелирует поток, сохраняя отдельные observer/SDK identities; сервер не отправляет alias/identify.
- События `share_link_created`, `acquisition_touch_observed`, `link_opened`, `installation_observed`, `attribution_attached` записываются в собственный outbox в той же транзакции. UUID, distinct_id, timestamp, source snapshot и свойства фиксируются при записи. Изменение publisher/campaign не переписывает историю.
- Подтверждённое удаление аккаунта подключено к существующему `AccountDeletionRequestedV1`: evidence, account pointers, установки, payload outbox и replay очищаются; observer отзывается и обезличивается; функциональные share-ссылки теряют связь с владельцем. Обработчик Wolverine перегенерирован штатным codegen.

Доставка outbox, повторная проверка разрешений, retry/dead-letter и retention реализованы: [runbook доставки](attribution-delivery.md). Отправка/collection выключены по умолчанию; после настройки ingestion token/host нужны staging smoke и подтверждение появления события в нужном проекте. Таблица ConversionSnapshot остаётся основой для будущих адаптеров `account_registered`/`check_in_creation_confirmed`; этот этап не создаёт фиктивные конверсии. Отчётные API и store aggregates пока не включены.

Текущие коллекции используют ID и capability-токены, а контракт требует публичный slug. Поэтому `collection` не рекламируется в admin options, а попытка создать такое назначение возвращает 404. Остальные назначения — home/catalog/public entity/public approved check-in. Поддержка коллекций требует отдельного публичного slug/read port владельца Discovery.

## API

Все новые ответы используют существующий `Response<T>`/`ErrorResponse`, camelCase и `Cache-Control: no-store`. Новые request DTO запрещают неизвестные поля; tagged unions также запрещают поля другой ветви, включая явные null. Размер тела — 8 KiB. Изменяющие POST требуют UUID `Idempotency-Key`. Повтор того же тела возвращает тот же ресурс с 200; другое тело — 409. Окно replay — 24 часа, после истечения — 409 для сверки результата. POST resolve является функциональным чтением с обязательным заголовком и не создаёт replay/telemetry.

| Метод и путь | Доступ / назначение |
| --- | --- |
| GET `/api/v1/attribution/capabilities` | Публичные deployment capabilities, без observer |
| GET `/api/admin/v1/acquisition-options` | Admin, источники, назначения, reporting flags |
| GET/POST `/api/admin/v1/acquisition-publishers` | Admin, список / создание publisher |
| PATCH `/api/admin/v1/acquisition-publishers/{id}` | Admin, name/profileUrl/state, `If-Match: "revision"` |
| GET/POST `/api/admin/v1/acquisition-campaigns` | Admin, список / создание campaign |
| PATCH `/api/admin/v1/acquisition-campaigns/{id}` | Admin, name/state, `If-Match` |
| GET/POST `/api/admin/v1/acquisition-links` | Admin, список / создание marketing link |
| GET/PATCH `/api/admin/v1/acquisition-links/{id}` | Admin, detail / title/state/trackingEnabled; PATCH с `If-Match` |
| GET `/api/admin/v1/acquisition-links/{id}/stats` | Admin, пока 503; `reporting.linkStatsEnabled=false` |
| POST `/api/v1/share-links` | Авторизация, функциональная share-ссылка, analytics необязательна |
| GET `/l/{code}` | 302 на canonical web URL с cp_link; no-referrer; без Click |
| POST `/api/v1/attribution/resolve` | Функциональное назначение / trackingEnabled, без наблюдения |
| POST `/api/v1/attribution/touches` | Проверенное разрешение; выдаёт observer при первом наблюдении |
| POST `/api/v1/attribution/claim` | Авторизация + observer + receipt; target account только из principal |
| POST `/api/v1/attribution/installations` | Разрешение + observer; глобально уникальный installationId |
| POST `/api/v1/attribution/download-intents` | Функциональный непрозрачный handoff; receipt необязателен |
| DELETE `/api/v1/attribution/observer` | Bearer capability в `X-Attribution-Observer`, допускается истёкший lease |
| GET `/internal/attribution/accounts/{id}` | Только подписанный service request; Gateway не публикует маршрут |

Примеры всех endpoint: [Attribution.http](../CoffeePeek.ShopsService/Attribution.http). Внешние запросы идут через Gateway с обычным Bearer JWT. `X-User-*` — внутренний протокол; браузер и мобилки его не формируют. Lists имеют page/pageSize (максимум 100), totalCount/totalPages и стабильный порядок createdAt/id. PATCH возвращает ETag, stale revision — 412; revoked terminal. Источник, campaign/publisher ссылки и назначение после создания не редактируются.

## Атомарность и безопасность

- Уникальные индексы защищают public code, campaign code, hash receipt/token, `(observer, observationId)`, installationId, outbox deduplication key и `(scopeHash, idempotencyKey)`.
- PostgreSQL transaction-scoped advisory locks берутся в стабильном порядке по hash узких scope/account/observer/receipt ключей. Commit включает бизнес-запись, immutable event и зашифрованный replay. Это не глобальная блокировка всех переходов.
- Observer/receipt токены — 256 случайных бит, в колонках credential только SHA-256. Replay и handoff защищены ASP.NET Data Protection с разными purpose. Сохранять и совместно использовать key ring между репликами Shops согласно существующей конфигурации DataProtection.
- Analytics по умолчанию выключена. Account preference читается свежим service request без кэша; missing/disabled — 403, недоступность — 503. Guest разрешён только в advertised platforms, по умолчанию web. Native guest добавляется в конфигурацию лишь после реализации opt-in UI. Клиентское permissionBasis не заменяет серверную проверку аккаунта.
- Observer привязан к context и SDK identity. Claim допускает guest → текущий account, проверяет origin observer и receipt и исключает второе присвоение другому account. Истёкший receipt не принимается; отозванный observer не возобновляется через replay или handoff. Отзыв отменяет pending outbox, но не уже отправленный запрос.
- POST download-intents до разрешения сохраняет только технический зашифрованный replay без события посещения, observer/SDK ID или индивидуального Click. Receipt остаётся приватным подтверждением, не авторизацией аккаунта.
- Новые outbox payload не содержат raw URL/query, receipt, observer-token, handoff или email. Download operational referrer теперь ограничен origin, чтобы не сохранять handoff/query в старом журнале. Download redirects выставляют no-referrer; повреждённый/истёкший handoff не ломает настроенное скачивание.
- Gateway сохраняет JWT/role gates и per-client rate limits; новые attribution 429 содержат Retry-After. Публичный URL не является произвольным redirect: origin задаётся конфигурацией, destination проверяется у владельца данных.

AccountAttribution хранит ссылки на первый известный и самый новый известный Touch. Это не готовый conversion attribution: будущий conversion adapter должен применять окно `[T-30d,T]`, разрешение на момент факта и замораживать снимок. Нельзя считать pointer без фильтра дат моделью last_non_direct_30d.

## Миграция и запуск

Миграция `AddAttributionCore` добавляет собственные таблицы, а `AddAttributionDeliveryRetention` — lease/permission/diagnostic metadata, nullable erased receipt hash и минимальный first-known snapshot; исторические миграции не изменены. В Account отдельной миграции нет. Применять миграцию Shops перед запуском обновлённых сервисов штатным deployment runner. Production DB в ходе разработки не использовалась. Сервис не вызывает Migrate на startup. Down удаляет новые attribution-данные; откат схемы после начала сбора допустим только с осознанной потерей этих данных.

Настройки `Attribution` (environment syntax `Attribution__...`):

```json
{
  "Attribution": {
    "AnalyticsEnabled": false,
    "PublicBaseUrl": "https://coffeepeek.by",
    "GuestPlatforms": ["web"],
    "ObserverLeaseHours": 24,
    "EvidenceDays": 30,
    "ServerVersion": "release-version"
  }
}
```

PublicBaseUrl — HTTPS origin без path/query/fragment. `GatewayAuth__SecretKey` совпадает между сервисами. Имя service discovery Account сохраняется существующее `coffeepeek-accountservice` (AppResources.AccountService); использовать штатную Aspire/dev network. Никаких PostHog personal API keys в VITE или клиентские настройки это ядро не добавляет.

Порядок: миграция Shops → Account с internal read port → Shops → Gateway → smoke функциональных ссылок → настройка sender/retention → включение сбора в staging → веб/админка и мобильные адаптеры по общему контракту → проверенный production rollout.

## Проверки

Результаты конкретного запуска: [attribution-core-verification.md](attribution-core-verification.md). Новый live gate использует только opt-in `COFFEEPEEK_LIVE_PG` и создаёт изолированную `cp_live_*` DB существующим guard helper; connection string без Password, секрет через pgpass. Для локальной проверки создана отдельная временная PostgreSQL, production connection не использовалась.

```text
dotnet test CoffeePeek.Shops.Infrastructure.Tests -c Release --filter FullyQualifiedName~Attribution
dotnet test CoffeePeek.ShopsService.Tests -c Release --filter FullyQualifiedName~Attribution
```
