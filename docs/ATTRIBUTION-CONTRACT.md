# Общий контракт атрибуции Coffee Peek

Версия: `1.0.0`. Дата: 27 ноября 2026. Статус: спецификация для реализации.

Контракт общий для backend, customer web, admin, Android и iOS. Он определяет связь размещения, входящего перехода, наблюдения установки и аккаунта в PostHog. Новые API и события ниже ещё требуют реализации; наличие документа не подтверждает их доступность в production. Документ не включает изменение настроек облачного проекта, согласий пользователей или публикацию клиентов.

Слова **ДОЛЖЕН**, **НЕЛЬЗЯ** и **МОЖЕТ** обозначают обязательное требование, запрет и допустимую возможность. Имена DTO и JSON-полей API используют `camelCase`; свойства PostHog — `snake_case`. Все даты API — RFC 3339 UTC с миллисекундами; интервалы — `[from, to)`. Во всех средах ID передаются строками.

## 1. Границы и владельцы данных

| Компонент | Ответственность |
| --- | --- |
| Backend, модуль атрибуции | Реестр размещений и ссылок, разрешение назначения, разрешённые наблюдения, подтверждения переходов, привязки, снимки атрибуции и доставка серверных событий |
| Backend, сервис аккаунтов | Подтверждённый внутренний `userId`, создание аккаунта, настройка аналитики, удаление аккаунта |
| Backend, сервис чекинов | Подтверждённый факт нового чекина и его бизнес-идентификатор для внутренней дедупликации |
| Customer web | Разбор входящего контекста до редиректов, выбор аналитики, клиентские события, SDK identity, передача контекста к магазинам |
| Admin | Управление профилями размещения, кампаниями и ссылками; просмотр разрешённых агрегатов и детализации |
| Android и iOS | Открытие ссылок, разрешённая аналитика, SDK identity, наблюдение установки и платформенное восстановление контекста |
| PostHog | Продуктовые события и отчёты; разрешённые таблицы для сопоставления с агрегатами магазинов |

Модуль атрибуции размещается в существующем backend рядом с AppDistribution и использует существующие PostgreSQL/Wolverine/outbox. Сервисы обмениваются интеграционными событиями; модуль не читает напрямую таблицы аккаунтов и чекинов другого сервиса. Создание аккаунта или чекина и его outbox-факт атомарны в сервисе-владельце; межсервисная связь согласуется впоследствии без общей распределённой транзакции.

```mermaid
flowchart LR
    Placement["Профиль, публикация, QR или друг"] --> Link["Публичная ссылка"]
    Link --> Web["Веб или браузерный fallback"]
    Link --> App["Установленное приложение"]
    Web --> Store["Google Play, App Store или APK"]
    Store --> App
    Web --> Attribution["API атрибуции после разрешения"]
    App --> Attribution
    Accounts["Подтверждённый аккаунт"] --> Attribution
    Attribution --> Outbox["Outbox"]
    Outbox --> PostHog["PostHog EU"]
```

Ветка `Link → App` может не обращаться к веб-серверу. Запрос редиректа, клиентское открытие, нажатие магазина и установка — разные факты. Нельзя заменять один другим.

## 2. Сущности и идентификаторы

UUID доменных записей генерирует backend; `eventId` для новых серверных событий — UUIDv7. Публичный `code` — случайная строка base64url не короче 16 символов, не последовательный ID. Секретные подтверждения содержат минимум 256 бит случайности либо равноценную криптографическую защиту. Секреты хранятся на сервере в виде хеша или защищённого подписанного payload, исключаются из логов.

| Сущность | Основные поля | Инварианты |
| --- | --- | --- |
| `PublisherAccount` | `id`, `source`, `name`, `profileUrl?`, `state`, `revision` | Профиль размещения Coffee Peek или партнёра. Это не аккаунт посетителя в соцсети. `profileUrl` — административные метаданные, не свойство события |
| `Campaign` | `id`, `code`, `name`, `state`, `revision` | Код уникален, стабилен, не содержит персональных данных |
| `AcquisitionLink` | `id`, `code`, `kind`, `destination`, `sourceSnapshot`, `state`, `trackingEnabled`, `createdAtUtc`, `expiresAtUtc?`, `revision` | `kind=marketing` или `user_share`; назначение и снимок размещения неизменяемы после создания |
| `Share` | `id`, `linkId`, `ownerUserId`, `createdAtUtc` | В v1 персональную ссылку создаёт авторизованный пользователь; владелец берётся из JWT. Владение необходимо для управления ссылкой и само по себе не разрешает аналитику владельца |
| `AnalyticsObserver` | `id`, `userId?`, `permissionBasis`, `permissionRevision`, `allowedUntilUtc`, `revokedAtUtc?` | Один разрешённый контекст наблюдения. Токен observer — секретный управляющий credential; он не авторизует действия от имени аккаунта |
| `Click` | `id`, `linkId`, `observedAtUtc`, `observerId` | Возникает при разрешённом клиентском открытии размеченной ссылки. GET-редирект сам по себе не создаёт `Click` |
| `AttributionTouch` | `id`, `observationId`, `observerId`, `clickId?`, `sourceSnapshot`, `method`, `observedAtUtc`, `receivedAtUtc` | Неизменяемое наблюдение внешнего входа, включая поиск, UTM и вход без доступного сигнала |
| `InstallationObservation` | `id`, `installationId`, `platform`, `installChannel`, `firstRunObserved`, `observedAtUtc`, `touchId?` | Первое разрешённое наблюдение экземпляра установки. Не является магазинным подтверждением установки или уникальным физическим устройством |
| `AccountAttribution` | `userId`, `firstKnownTouchId?`, `lastNonDirectTouchId?`, `revision` | Связь существует только после подтверждения аккаунта и разрешения сбора; хранит указатели, а не меняет прошлые события |
| `ConversionSnapshot` | `conversionId`, `userId`, `occurredAtUtc`, `firstKnown`, `lastNonDirect30d`, `current`, `modelVersion` | Снимок замораживается при подготовке конверсии. Поздняя информация оформляется отдельным фактом |

### 2.1 Идентификаторы клиентов

| ID | Кто создаёт | Для чего используется |
| --- | --- | --- |
| `observationId` | Клиент, UUID, один на логический вход | Идемпотентность наблюдения при повторном callback, retry и перерисовке |
| `installationId` | Мобильный клиент после разрешения аналитики, случайный UUID | Корреляция разрешённых наблюдений локального экземпляра; не используется для identity merge |
| `sdkDistinctId` | SDK PostHog | Анонимный `distinct_id`; после `identify` совпадает с внутренним ID текущего аккаунта |
| `sessionId` | SDK PostHog | Сеанс клиента; не заменяется выдуманным серверным сеансом |
| `eventId` | Единственный производитель события | Стабильный UUID одного события; для серверной отправки становится transport `uuid` |

`userId` — существующий внутренний ID Coffee Peek без префикса платформы. Email, username, публичный slug, JWT, `installationId`, `clickId`, `linkId` и `shareId` нельзя использовать вместо него. Одна установка может иметь несколько последовательных аккаунтов; один аккаунт — несколько установок.

### 2.2 Назначение ссылки

```ts
type Destination =
  | { kind: 'home' }
  | { kind: 'catalog'; catalog: 'shops' | 'roasters' | 'coffees' }
  | { kind: 'entity'; entityType: 'coffee_shop' | 'roaster' | 'coffee' | 'user'; slug: string }
  | { kind: 'check_in'; id: string }
  | { kind: 'collection'; publicSlug: string };
```

Входной slug валидируется по действующему контракту публичных адресов. Backend разрешает alias и возвращает актуальный `canonicalPath`; внутренние ID публичных сущностей не подставляются в URL. `collection` разрешена только для опубликованной публичной коллекции. Unlisted/private коллекции и их access-токены в v1 не поддерживаются этим API; существующий функциональный шеринг таких коллекций продолжает жить по своему контракту.

Произвольный URL, `javascript:`, custom scheme, `//host` и параметры перехода на внешний домен запрещены. Магазин выбирается только из AppDistribution, а не из пользовательского `returnUrl`.

### 2.3 Снимок размещения

```ts
type SourceSnapshot = {
  source: string;
  medium: 'organic_social' | 'paid_social' | 'organic_search' | 'paid_search'
    | 'referral' | 'email' | 'qr' | 'unknown';
  campaignId: string | null;
  publisherAccountId: string | null;
  placement: string | null;
};
```

`source` и `placement` — коды из серверного справочника: ASCII lowercase, шаблон `^[a-z][a-z0-9_]{0,63}$`. Начальные source-коды: `instagram`, `threads`, `telegram`, `google`, `yandex`, `bing`, `partner`, `newsletter`, `offline`, `coffeepeek_user`, `app_store`, `google_play`, `unknown`. Новые коды добавляются явно в справочник. Названия профилей не зашиваются в `source`.

Для `marketing` source обязателен, `publisherAccountId` и `campaignId` могут быть `null`; заданный профиль должен принадлежать тому же source. Для `user_share` сервер задаёт `source=coffeepeek_user`, `medium=referral`, `publisherAccountId=null`, `campaignId=null`; `placement` — место кнопки (`shop_detail`, `coffee_detail`, `roaster_detail`, `profile`, `check_in`, `collection`, `settings`). Клиент не может подменить эти значения.

`installChannel=google_play|app_store|apk|unknown` хранится отдельно. Например, Instagram может привести установку через App Store. Отсутствие меток при установке не доказывает органический поиск в магазине.

## 3. Разрешение аналитики и приватность

### 3.1 Условия сбора

| Контекст | Условие разрешения |
| --- | --- |
| Web guest | Явно принято текущее браузерное разрешение продуктовой аналитики |
| Web signed in | Браузерное разрешение принято и настройка текущего аккаунта успешно загружена и включена |
| Android/iOS signed in | Настройка текущего аккаунта успешно загружена и включена; локальное неподтверждённое отключение имеет приоритет |
| Android/iOS guest | По умолчанию выключено. Включение требует отдельного guest opt-in UI и capability для платформы; значение настройки будущего аккаунта не является гостевым разрешением |

`permissionBasis=browser_opt_in|account_preference|guest_opt_in` описывает применённый механизм. Текущее значение настройки аккаунта `true` по умолчанию нельзя записывать как факт явно данного согласия. Этот контракт не меняет существующее значение настройки аккаунта и не включает гостевой сбор автоматически.

При ошибке загрузки настройки, несовпадении accountId или неизвестном состоянии сбор для известного аккаунта закрыт. Backend проверяет свою настройку при записи, claim и отправке outbox; клиентский флаг разрешения не может обойти серверный отказ. Управляющие запросы отзыва разрешены без включённой аналитики.

До разрешения допустим только контекст, необходимый для открытия выбранного контента и передачи функционального приглашения: public code или handoff. Нет SDK identity, `installationId`, аналитической очереди, индивидуального Click/Touch и персональной привязки. При отказе аналитический контекст удаляется. Позднее разрешение не воспроизводит прошлые события и не задним числом ставит `observedAtUtc`.

### 3.2 Observer и отзыв

Первый разрешённый `POST /api/v1/attribution/touches` создаёт observer и возвращает `observerToken`. Следующие аналитические запросы передают его в `X-Attribution-Observer`; при авторизации дополнительно передают обычный Bearer. Токен не публикуется в URL и не передаётся PostHog. Контекст, permission basis, SDK distinct ID и аккаунт observer не меняются произвольно. Claim допускает единственный переход guest → подтверждённый аккаунт с сохранением исходного anonymous hint и разрешения в уже созданных событиях. После такого перехода проверяется настройка аккаунта, а новый SDK distinct ID обязан совпадать с verified userId.

Начальный срок observer-token — 24 часа. Продление происходит на разрешённом запросе с действительным токеном и повторной проверкой настройки; после истечения создаётся новый observer с новой проверкой. Истечение lease и явный отзыв — разные состояния. Исторический разрешённый touch может быть предъявлен новым разрешённым observer по receipt, если исходный observer не отозван и touch не принадлежит другому аккаунту.

При отказе клиент немедленно останавливает capture, сбрасывает SDK identity, очищает очередь и отправляет `DELETE /api/v1/attribution/observer` с токеном. Backend помечает observer отозванным и отменяет неотправленные связанные события. При сетевой ошибке можно хранить только credential незавершённого отзыва, без событий и identity, максимум 7 дней, для повторения управляющего запроса. Затем credential удаляется. Сервер не гарантирует мгновенную остановку до получения отзыва или отмену уже отправленного запроса.

При отключении настройки аккаунта backend отменяет неотправленные аналитические события этого аккаунта во всех observer. Другие клиенты перечитывают настройку при восстановлении сессии и foreground. SDK reset не является удалением ранее принятых PostHog событий.

### 3.3 Минимизация и хранение

В PostHog не отправляются полные URL, raw UTM, HTTP Referer, query/hash, коды ссылок, receipt/handoff/observer токены, email, имена, JWT, приватные slug коллекций, точные координаты и содержимое форм. Допускаются нормализованные поля §2.3 и служебные аналитические ID по §7. Account ID используется как `distinct_id`, а не дублируется в бизнес-свойствах.

У ссылок `kind=user_share` экспорт связи с владельцем разрешён только при разрешённой аналитике владельца. Разрешение получателя проверяется отдельно. Получатель с включённой аналитикой может учитываться как referral без раскрытия и экспорта отключившего аналитику отправителя. Административный аудит создания ссылки хранится отдельно от продуктовой аналитики.

Исходные сроки v1 для нового хранилища: Click/Touch и данные observer — 90 дней; receipt и handoff — 30 дней; outbox retries — максимум 7 дней; подтверждения успешной отправки без payload — 90 дней; InstallationObservation, ConversionSnapshot и дневные обезличенные агрегаты — 13 месяцев. После 90 дней AccountAttribution может сохранять минимальный разрешённый снимок первого источника без observer/SDK ID до удаления аккаунта. Share/AcquisitionLink сохраняют функциональные метаданные, пока ссылка опубликована, с удалением персональных связей по процедуре удаления аккаунта. Изменение сроков требует версии политики и обновления документации до запуска. Это проектные сроки нового модуля, не обещание существующего тарифа PostHog.

Удаление аккаунта очищает его attribution/installation связи и экспортируемые соответствия владельца Share. Опубликованная ссылка может сохранить назначение без связи с удалённым аккаунтом. Удаление из PostHog выполняется отдельной подтверждённой процедурой с учётом связанных distinct ID и событий; миграция должна включить модуль в эту процедуру. Неперсонализированные агрегаты нельзя использовать для восстановления удалённой личности.

## 4. Формат API и общие ограничения

Все новые JSON API работают на существующем API-origin, через текущие HTTP-клиенты web/admin. Gateway добавляет маршруты и CORS для разрешённых клиентов. Все POST принимают `Content-Type: application/json`; JSON-body ограничен 8 KiB, неизвестные поля запроса отклоняются. Получатели игнорируют новые необязательные поля ответа в рамках major v1.

Optional-поле запроса опускается при отсутствии; null допускается только для явно nullable поля. PATCH должен содержать хотя бы одно разрешённое поле; пропущенные поля не меняются. Начальная revision — 1, успешное изменение увеличивает её на 1; no-op сохраняет revision. Клиентские типы и валидаторы переносятся из этого контракта с проверкой общих примеров, без самостоятельного изменения enum.

Успех использует существующую оболочку:

```ts
type Response<T> = { isSuccess: true; message: string | null; data: T };
type Failure = {
  isSuccess: false;
  message: string;
  errorCode: string;
  errors?: Record<string, string[]>;
};
type Page<T> = {
  items: T[]; totalItems: number; totalPages: number;
  currentPage: number; pageSize: number;
};
```

Новые ошибки следуют этой форме; адаптер существующего backend ErrorResponse обязан сохранить `errorCode`. Ошибки не возвращают receipt, токены, account ID другого пользователя или неизвестные входные значения в message.

| HTTP | Коды/смысл |
| --- | --- |
| 400 | `VALIDATION_FAILED`, `UNSUPPORTED_CONTRACT_VERSION`, `INVALID_DESTINATION` |
| 401 | `UNAUTHORIZED`, `OBSERVER_INVALID`, `OBSERVER_EXPIRED` |
| 403 | `ANALYTICS_NOT_PERMITTED`, `FORBIDDEN` |
| 404 | `LINK_NOT_FOUND`, `RESOURCE_NOT_FOUND` |
| 409 | `IDEMPOTENCY_CONFLICT`, `ATTRIBUTION_ALREADY_CLAIMED`, `OBSERVER_ACCOUNT_MISMATCH` |
| 410 | `LINK_UNAVAILABLE`, `ATTRIBUTION_RECEIPT_EXPIRED`, `HANDOFF_EXPIRED`, `OBSERVER_REVOKED` |
| 412 | `REVISION_MISMATCH` |
| 429 | `RATE_LIMITED`; `Retry-After` обязателен |
| 503 | `DEPENDENCY_UNAVAILABLE`; не маскируется как неизвестная ссылка |

Все изменяющие POST требуют `Idempotency-Key` (UUID одного логического действия). Ключ действует минимум 24 часа и scoped по route + авторизованному аккаунту либо observer; для первого guest observation (ещё без observer) — по `observationId`. Повтор того же тела возвращает тот же ресурс, ID и event ID; иное тело — 409. Обработка атомарна с записью результата. Клиент не повторяет действие с новым ключом после сетевой неопределённости. Автоматический retry API ограничен 24 часами; после этого нужно сверить результат, а не повторять создание.

Для Touch уникален `(observerId, observationId)` на всё время хранения; для InstallationObservation — `installationId` независимо от продления lease, нового observer, foreground и смены аккаунта; для бизнес-конверсии — внутренний ID факта и его тип. После отзыва installationId меняется, поэтому повторное разрешение может дать новый экземпляр наблюдения. Эти ограничения дополняют HTTP idempotency cache. Аналитические endpoint проверяют актуальное разрешение и до возврата cached результата.

Ответы resolver, touches, claim, installations, download-intents и observer имеют `Cache-Control: no-store`. Hints `sdkDistinctId`/`sessionId` и PostHog tracing headers — только контекст аналитики, не authentication. Для signed-in server events `distinct_id` всегда берётся из проверенного аккаунта. Внешний `CF-IPCountry` не считается доверенным без подтверждённой конфигурации proxy.

## 5. API реестра и функциональных ссылок

### 5.1 Справочники и capability

`GET /api/v1/attribution/capabilities` — публичное чтение без запуска SDK:

```json
{
  "isSuccess": true,
  "message": null,
  "data": {
    "contractVersion": "1.0.0",
    "supportedMajorVersions": [1],
    "analyticsEnabled": true,
    "guestPlatforms": ["web"],
    "supportedEntryKinds": ["tracked_link", "external", "handoff", "explicit_code"],
    "publicLinkBaseUrl": "https://coffeepeek.by/l/",
    "attributionWindowDays": 30
  }
}
```

`analyticsEnabled=false` выключает новые telemetry API и capture, но сохраняет функциональные resolve/download. Capability не заменяет выбор пользователя. Native guestPlatforms расширяется только после выпуска соответствующего opt-in UI; старый клиент не должен трактовать наличие платформы как согласие.

`GET /api/admin/v1/acquisition-options` (Admin) возвращает справочники `sources: {code: string, allowedMedia: string[]}[]`, `media: string[]`, `placements: string[]`, `destinationKinds: string[]` и `reporting: {linkStatsEnabled: boolean, downloadClicksAvailable: boolean}`. Один справочник используется серверной валидацией и формами админки. Флаги reporting описывают реализованные источники отчётов, не разрешение пользователя.

### 5.2 Профили и кампании

Все endpoint этого подраздела требуют Admin. Source-профиль не создаётся автоматически по Referer посетителя.

| Метод | Путь | Тело/ответ `data` |
| --- | --- | --- |
| GET | `/api/admin/v1/acquisition-publishers` | `Page<PublisherAccount>`; `page=1`, `pageSize=25` (1–100), `source?`, `state?` |
| POST | `/api/admin/v1/acquisition-publishers` | `{source,name,profileUrl?}` → 201 `PublisherAccount` |
| PATCH | `/api/admin/v1/acquisition-publishers/{id}` | `{name?,profileUrl?,state?}` → 200 `PublisherAccount` |
| GET | `/api/admin/v1/acquisition-campaigns` | `Page<Campaign>`; `page`, `pageSize`, `state?` |
| POST | `/api/admin/v1/acquisition-campaigns` | `{code,name}` → 201 `Campaign` |
| PATCH | `/api/admin/v1/acquisition-campaigns/{id}` | `{name?,state?}` → 200 `Campaign` |

`name`: trim, 1–120 символов. `Campaign.code` имеет шаблон кода §2.3, не меняется после создания. State профиля/кампании — `active|archived`; архив не ломает опубликованные ссылки. `profileUrl`: nullable HTTPS, без userinfo/query/hash, до 2048 символов; host проверяется по серверному allowlist соответствующего source. URL не скачивается backend. PATCH требует `If-Match: "<revision>"`; ответ detail/create/update содержит `ETag` и числовую `revision`.

Полные DTO справочников; nullable-поля в ответе присутствуют явно:

```ts
type PublisherAccount = {
  id: string; source: string; name: string; profileUrl: string | null;
  state: 'active' | 'archived'; revision: number; createdAtUtc: string;
};
type Campaign = {
  id: string; code: string; name: string;
  state: 'active' | 'archived'; revision: number; createdAtUtc: string;
};
```

### 5.3 Маркетинговые ссылки

`POST /api/admin/v1/acquisition-links` (Admin):

```json
{
  "title": "Instagram официальный профиль",
  "destination": { "kind": "catalog", "catalog": "shops" },
  "source": "instagram",
  "medium": "organic_social",
  "publisherAccountId": "019f0500-0000-7000-8000-000000000001",
  "campaignId": null,
  "placement": "profile_bio",
  "expiresAtUtc": null
}
```

Успех — 201 `LinkDto`. `title`: trim, 1–120; дата окончания, если задана, позже server now. В v1 ссылка создаётся `active`, `trackingEnabled=true`. Backend копирует размещение в неизменяемый снимок. Следующая история/публикация/профиль получает новую ссылку.

```ts
type LinkDto = {
  id: string; code: string; publicUrl: string; kind: 'marketing' | 'user_share';
  title: string; destination: Destination; canonicalPath: string;
  sourceSnapshot: SourceSnapshot; shareId: string | null;
  state: 'active' | 'archived' | 'revoked'; trackingEnabled: boolean;
  createdAtUtc: string; expiresAtUtc: string | null; revision: number;
};
```

`GET /api/admin/v1/acquisition-links`: `Page<LinkDto>`, фильтры `page`, `pageSize`, `kind?`, `state?`, `source?`, `publisherAccountId?`, `campaignId?`. Порядок стабилен: `createdAtUtc DESC, id DESC`. `GET /api/admin/v1/acquisition-links/{id}` возвращает detail. Владелец Share доступен только в защищённом admin-detail как `ownerUserId`, не в resolver/public DTO и не в общей выдаче посетителям.

`PATCH /api/admin/v1/acquisition-links/{id}` принимает только `{title?,state?,trackingEnabled?}` с `If-Match`. `archived` скрывает ссылку из активного списка, сохраняя открытие и разрешённый сбор; `trackingEnabled=false` сохраняет открытие без новых Touch/Click этой ссылки. Ранее разрешённые Touch остаются допустимыми для будущей конверсии внутри окна; выключение размещения не является отзывом разрешения пользователя. `revoked` — терминальное состояние с HTTP 410 при открытии. Истечение `expiresAtUtc` также даёт 410. Для изменения назначения или размещения создаётся новая ссылка. Ранее сохранённые снимки не меняются.

### 5.4 Пользовательский шеринг

`POST /api/v1/share-links` требует Bearer и принимает `{destination, placement}`. Ответ — 201 `LinkDto`. `ownerUserId`, `shareId`, source и medium определяются сервером; передавать их в запросе нельзя. Ссылка создаётся и при выключенной аналитике, но `share_link_created` для владельца не отправляется без разрешения.

Title пользовательской ссылки формируется сервером из типа и доступного публичного названия назначения. Ответ не включает сведения владельца. Событие share_link_created требует действовавшего разрешённого контекста владельца (§7.3); создание функциональной ссылки без такого контекста не ставит событие в очередь для последующего opt-in.

Повтор одного действия использует тот же idempotency key. Новая явная команда «Поделиться» может создать новый Share. Гость продолжает делиться canonical URL без персональной ссылки и без принудительного входа; привязка такого отправителя в v1 отсутствует. Повторное создание share-ссылки получателем имеет нового владельца и не наследует владельца входящей ссылки.

### 5.5 Открытие и resolver

`GET https://coffeepeek.by/l/{code}` — функциональный 302 на актуальный разрешённый canonicalPath с единственным служебным маркером `cp_link={code}`. Canonical/OG URL самого контента остаётся без маркера. Не выдаёт SDK/visitor cookie и не создаёт индивидуальный Touch. Операционный счётчик route/day/traffic class не содержит посетительских ID. Разрез link/day допускается для marketing-размещений; запросы user_share не сохраняются в персональном разрезе владельца без отдельного разрешённого аналитического observation. Поэтому requests для user_share в §10 недоступен.

Клиент читает marker до AuthRedirect/normalization, затем может удалить его через history replace. Нельзя переносить произвольный исходный query, включая auth-токены, в назначение. Access logs маскируют code/query и записывают шаблон маршрута. Ответ имеет `Referrer-Policy: no-referrer`, `Cache-Control: no-store`. Неизвестный code — 404; отозванная/истёкшая ссылка — 410; недоступность справочника адресов — 503.

`POST /api/v1/attribution/resolve` принимает только `{contractVersion:1,code}` и возвращает 200 `{destination,canonicalPath,trackingEnabled}`. Он работает без аналитики и не создаёт Click/Touch. Приложение вызывает его, если ОС перехватила `/l/{code}`; этот путь должен быть явно добавлен в Android manifest, AASA и оба роутера. Состояние ссылки и адреса повторно проверяется при аналитическом наблюдении.

Для старых клиентов и встроенных браузеров функциональный 302 ведёт на рабочую веб-страницу. Переходы с canonical URL `?cp_link=...` также поддерживаются. Нельзя предполагать, что любой браузер автоматически откроет установленное приложение.

## 6. API наблюдений и привязки

### 6.1 Контекст и входящий сигнал

```ts
type ClientContext = {
  platform: 'web' | 'android' | 'ios';
  appVersion: string; // 1–64 символа после обрезки пробелов; в событии остаются только A–Z a–z 0–9 . _ + -
  environment: 'development' | 'staging' | 'production';
  permissionBasis: 'browser_opt_in' | 'account_preference' | 'guest_opt_in';
  permissionPolicyVersion: 'acquisition-v1';
  sdkDistinctId: string; // 1–200 символов, analytics hint
  sessionId?: string;   // фактический ID SDK; если отсутствует, опустить
  device?: {
    os: 'ios' | 'android' | 'windows' | 'macos' | 'linux' | 'other' | 'unknown';
    osVersion?: string;
    browser?: 'safari' | 'chrome' | 'firefox' | 'edge' | 'other' | 'unknown';
    deviceType: 'mobile' | 'tablet' | 'desktop' | 'unknown';
  };
};
type Entry =
  | { kind: 'tracked_link'; code: string }
  | { kind: 'external'; landingPath: string; utm?: {
      source?: string; medium?: string; campaign?: string; content?: string;
    }; referrerOrigin?: string }
  | { kind: 'handoff'; handoffToken: string; transport: 'play_referrer' | 'reopened_link' }
  | { kind: 'explicit_code'; code: string };
```

`Entry` — строгий discriminated union: поля других вариантов запрещены. `landingPath` — относительный путь до 512 символов, без query/hash, с маскированием закрытых маршрутов; он не экспортируется как произвольное свойство. `referrerOrigin` — только origin HTTP(S), без userinfo/path/query/hash, до 255 символов. Raw document.referrer разбирается локально и целиком не отправляется.

`device` содержит только доступные клиенту нормализованные значения, не hardware ID или модель устройства. `osVersion` — до 32 символов по `^[0-9]+(?:[._][0-9]+){0,3}$`, при отсутствии надёжного значения поле опускается. Backend не определяет ОС/город посетителя из своего User-Agent/IP и не подставляет их вместо client context. Web использует browser_opt_in, signed-in mobile — account_preference, разрешённый mobile guest — guest_opt_in; сервер проверяет соответствие platform, авторизации и capability.

UTM поля ограничены 64 ASCII-символами по шаблону кодов §2.3, передаются после локальной нормализации. Backend сопоставляет source/medium/placement со справочником, `campaign` — с Campaign.code. Неизвестное значение не сохраняется и не экспортируется; соответствующая нормализованная часть — `unknown`/`null`. Наличие UTM является заявленной разметкой, не доказательством показа рекламы.

### 6.2 Разрешённое наблюдение входа

`POST /api/v1/attribution/touches` требует разрешённый ClientContext и `Idempotency-Key`; Bearer обязателен для известного аккаунта, `X-Attribution-Observer` — для продолжения observer. Тело:

```json
{
  "contractVersion": 1,
  "observationId": "019f0500-0000-7000-8000-000000000002",
  "entry": { "kind": "tracked_link", "code": "example_public_code_01" },
  "context": {
    "platform": "web",
    "appVersion": "web-release-1",
    "environment": "production",
    "permissionBasis": "browser_opt_in",
    "permissionPolicyVersion": "acquisition-v1",
    "sdkDistinctId": "example-anonymous-sdk-id"
  }
}
```

Успех — 201 (повтор 200 с теми же данными):

```ts
type TouchResult = {
  touchId: string; clickId: string | null; linkId: string | null; shareId: string | null;
  observedAtUtc: string; sourceSnapshot: SourceSnapshot;
  method: 'tracked_link' | 'utm' | 'referrer' | 'no_signal'
    | 'play_referrer' | 'reopened_link' | 'explicit_code';
  receipt: string; receiptExpiresAtUtc: string;
  observerToken: string; observerTokenExpiresAtUtc: string;
};
```

Для `tracked_link` создаются один Click, один Touch и события §7; для `external` Click отсутствует. Для восстановленного handoff создаётся Touch с текущим временем наблюдения; существующий исходный `clickId`, если был, переиспользуется как корреляция, второй `link_opened` не создаётся. Если до разрешения Click не было, `clickId=null`: функциональный handoff не превращает прошлый запрос в аналитический клик. Введённый код — новый Touch, без выдуманного прошлого Click.

`observedAtUtc` назначает сервер при принятии разрешённого наблюдения; timestamp магазина хранится отдельно как reported evidence. Receipt — приватное подтверждение Touch на 30 дней; это не public code, не authorization и не PostHog identity. Backend проверяет trackingEnabled и permission; отключённая для tracking ссылка даёт 403 `ANALYTICS_NOT_PERMITTED`, но функциональный resolve продолжает работать.

### 6.3 Привязка к аккаунту

`POST /api/v1/attribution/claim` требует Bearer, текущий разрешённый observer и `Idempotency-Key`; тело `{contractVersion:1,receipt,context}`. Передавать целевой `userId` или `ownerUserId` запрещено. Ответ 200:

```ts
type ClaimResult = {
  status: 'attached' | 'already_attached' | 'ignored_self_referral';
  touchId: string;
  association: 'pre_registration' | 'existing_account' | 'recovered_after_signup';
  accountAttributionRevision: number;
};
```

Проверки выполняются атомарно: подпись/хеш и срок receipt; отсутствие отзыва исходного observer; разрешение текущего аккаунта; принадлежность touch, если уже известен его actor; единственность claim. Один receipt может быть привязан только к одному аккаунту. Повтор тем же аккаунтом возвращает `already_attached` и не создаёт событие; другой аккаунт получает 409 без раскрытия предыдущего владельца. Функциональность приложения не зависит от успеха claim.

Саморекомендация (`share.ownerUserId == currentUserId`) возвращает `ignored_self_referral`, не меняет attribution-указатели и не создаёт referral-конверсию. Открытие своего контента может оставаться отдельным разрешённым клиентским действием, но не привлечением.

`pre_registration` допустим при `touch.observedAtUtc <= account.createdAtUtc`. `recovered_after_signup` применяется только при handoff/explicit-code восстановлении после создания аккаунта и успешном claim не позже `account.createdAtUtc + 24 часа`. Все остальные случаи — `existing_account`, включая новое касание старого аккаунта. Время создания аккаунта приходит из сервиса-владельца, не из JWT iat; его недоступность даёт 503 для claim без влияния на auth. Recovered-случай нельзя выдавать за наблюдаемую дорегистрационную воронку.

В signup/federated-login pipeline допускаются необязательные `X-Attribution-Receipt` и `X-Attribution-Observer`; существующее тело auth API не меняется. После проверки аккаунта backend связывает receipt либо сохраняет задачу для модуля атрибуции. Клиент после успешного входа также выполняет idempotent claim: уже выполненная сервером связь вернёт already_attached, изменение тела auth-ответа не требуется. Некорректная/недоступная атрибуция никогда не отменяет успешную регистрацию. Если серверная настройка ещё не подтверждена, аналитическая привязка ждёт её либо отклоняется; неизвестное состояние не заменяется разрешением.

Frontend самостоятельно вызывает `identify` после подтверждённого входа. Claim не вызывает alias по присланному SDK ID и не склеивает людей. Handoff и общая ссылка связывают путь, а не доказывают общую личность двух анонимных устройств. Склейка web/mobile возможна после входа в тот же аккаунт; отправитель и получатель Share всегда остаются разными людьми.

### 6.4 Передача к магазину

`POST /api/v1/attribution/download-intents` — функциональный API с idempotency key, работающий без аналитики. Тело `{contractVersion:1,channel,code?,receipt?}`, где `channel=google_play|app_store|apk`. Code и receipt опциональны; при наличии обоих receipt обязан относиться к тому же code, иначе 400. Недействительный приватный receipt даёт 400 без блокирования обычной кнопки: клиент может выполнить новый функциональный intent без receipt, с новым ключом.

Ответ 201 `{downloadPath,handoffExpiresAtUtc}`. `downloadPath` — относительный `/download/android?handoff=...`, `/download/ios?handoff=...` или `/download/apk?handoff=...`; только непрозрачный handoff, без userId/SDK ID/receipt в URL. До разрешения handoff содержит только функциональное назначение и public link reference, не создаёт индивидуальной записи посещения. С разрешённым receipt он может ссылаться на уже записанный Click/Touch. Срок — 30 дней.

Редиректы повторно проверяют настройки AppDistribution. `/download/auto` сохраняет handoff при выборе платформы. На Android handoff передаётся Google Play через percent-encoded `referrer`; `transport=play_referrer` принимается только с `platform=android` и handoff, выданным для `google_play`, иначе 400. Если у handoff нет code, источник берётся из исходного наблюдения, без него остаётся unknown; iOS получает настроенную Campaign Link, где `ct` соответствует кампании/размещению, а не человеку. Прямая передача handoff через App Store в приложение не предполагается.

Сам intent/302 не создаёт `installation_observed`. Если модуль атрибуции недоступен, обычные стабильные download-пути продолжают работать с неизвестным источником. Существующие операционные записи AppDownloadRedirect не переименовываются в пользовательские установки.

### 6.5 Наблюдение установки

`POST /api/v1/attribution/installations` требует разрешённый observer, ClientContext и idempotency key. Тело:

```ts
type ObserveInstallationRequest = {
  contractVersion: 1;
  installationId: string;
  platform: 'android' | 'ios';
  installChannel: 'google_play' | 'app_store' | 'apk' | 'unknown';
  firstRunObserved: boolean;
  receipt?: string;
  reportedStoreInstallStartedAtUtc?: string;
  context: ClientContext;
};
```

Platform совпадает с context; Android не принимает app_store, iOS — google_play/apk. `reportedStoreInstallStartedAtUtc` допустим только для проверенного handoff transport `play_referrer` из предъявленного receipt; это значение получено клиентом через API, а не криптографическое доказательство личности или факта установки сервером.

Ответ 201 `{installationObservationId,observedAtUtc,firstRunObserved,attributionStatus}`; повтор — 200 без нового события и изменения первого наблюдения. Клиент сохраняет факт подтверждения для installationId; смена observer/аккаунта не означает новую установку. При запросе того же installationId из другого аккаунта не возвращаются источник, receipt, actor и другие сведения прежнего аккаунта; attributionStatus для нового аккаунта остаётся unknown без собственного допустимого доказательства, первая запись не переатрибутируется. `firstRunObserved=true` допустим только если разрешённый сбор действительно работал при первом запуске этого локального экземпляра. При позднем разрешении — false; отсутствие наблюдения не восстанавливается задним числом. `attributionStatus=known|unknown`; неизвестный receipt не превращается в источник account_history автоматически.

installationId создаётся только после разрешения, сбрасывается при отзыве, удалении локальных данных и переустановке. Его нельзя восстанавливать из постоянного hardware ID, Keychain/backup ради переживания отказа. Повторное разрешение может дать новое наблюдение; поэтому эта метрика не называется числом магазинных установок.

### 6.6 Отзыв observer

`DELETE /api/v1/attribution/observer` с `X-Attribution-Observer` возвращает 204 и не создаёт продуктовое событие. Повтор отзыва известного observer — тоже 204; невалидный credential — 401. Для отзыва принимается и истёкший lease credential, пока хранится запись observer: expiry запрещает новые observations, но не управляющий отзыв. Все его неподтверждённые receipt отклоняются, ожидающие отправки события отменяются. Bearer сам по себе не разрешает отозвать observer другого аккаунта; отключение аккаунтной настройки применяется через существующий защищённый preference API.

## 7. Контракт событий PostHog

### 7.1 Общая оболочка

Целевой существующий проект — Coffee Peek EU `306763`, ingest `https://eu.i.posthog.com`. Проект/host конфигурируются окружением, без секретов управления в браузере. `event_schema_version=2` означает producer с этим расширением; `attribution_schema_version=1`, `attribution_model_version=1` независимы. Producers со старой схемой 1 остаются совместимыми как события без нового контекста.

Для каждого нового события обязательны:

| Свойство | Тип/значения |
| --- | --- |
| `event_id` | string, стабильный UUID конкретного события |
| `event_schema_version` | integer, `2` |
| `attribution_schema_version` | integer, `1` |
| `attribution_model_version` | integer, `1` |
| `event_origin` | `client` или `server` |
| `app` | существующие `coffee-peek`, `coffee-peek-android`, `coffee-peek-ios`; для серверных фактов `coffee-peek-backend` |
| `platform` | `web`, `android`, `ios`, `server` |
| `app_version` | версия producer; у backend — версия server release |
| `environment` | `development`, `staging`, `production` |
| `auth_state` | `guest` или `signed_in` |
| `page_type` | существующий стабильный тип экрана; серверный fallback `server` |
| `attribution_status` | `known`, `unknown`, `pending`; pending — только для позднего сбора источника, не разрешение отправлять без consent |
| `acquisition_source`, `acquisition_medium` | нормализованный снимок выбранной модели; для unknown — `unknown` |
| `attribution_method` | методы Touch из §6.2; для unknown — `unknown` |

Необязательные разрешённые свойства: `campaign_id`, `campaign_code` (код кампании из справочника, для чтения отчётов), `publisher_account_id`, `placement`, `link_id`, `share_id`, `click_id`, `touch_id`, `installation_id`, `install_channel`, `association`, `first_run_observed`, `share_method`, `entry_point`, `conversion_id`, `conversion_kind`, `attribution_unknown_reason`, `client_platform`, `client_app`, `client_app_version`, `client_os`, `client_os_version`, `client_browser`, `client_device_type`. Null-поля опускаются, не заменяются пустой строкой. Дополнительные бизнес-свойства существующих событий сохраняются по их текущему allowlist.

У server producer `app/platform/app_version` описывают backend. Если факт имеет ClientContext, он обязательно переносит `client_platform`, `client_app` (соответствующее существующее имя web/Android/iOS) и `client_app_version`; device-поля добавляются только при наличии нормализованного context.device. У чисто серверного факта без ClientContext они отсутствуют. Разрез платформ серверных конверсий строится по client_platform с отдельным unknown, а не по platform=server. page_type выводится из назначения/маршрута по существующему справочнику; произвольный slug не становится типом экрана.

`attribution_unknown_reason`: `no_signal|unregistered_source|legacy_client|expired_evidence|unsupported_install_path|late_observation|dependency_unavailable`. Отказ пользователя не отправляется как персональное событие со значением `consent_denied`.

Свойства acquisition_* описывают входящий источник actor события. Для share_link_created/share_action_completed это источник отправителя; link_id/share_id относятся к созданной исходящей ссылке. Нельзя присваивать отправителю acquisition_source=coffeepeek_user только потому, что он создал referral-ссылку. Для acquisition_touch_observed/link_opened/attribution_attached это наблюдаемый входящий источник получателя.

Существующие `source`/`entry_point` событий каталога описывают переход внутри продукта. Они не переименовываются и не используются для marketing attribution. Префикс `acquisition_` исключает конфликт.

### 7.2 Единственные производители и значения событий

| Событие | Producer | Когда / обязательные дополнительные свойства | Дедупликация |
| --- | --- | --- | --- |
| `share_link_created` | Server | Share сохранён и аналитика владельца разрешена; `share_id`, `link_id`, `placement` | Share ID |
| `share_action_completed` | Client | Clipboard success или share API вернул success; `share_method=clipboard|system_share`, `placement`; share_id/link_id при наличии | UUID одной явной share-команды |
| `acquisition_touch_observed` | Server | Разрешённый Touch записан; `touch_id`, method; при наличии link/click ID | Touch ID |
| `link_opened` | Server по клиентскому observation | Разрешённый клиент закончил открытие публичного назначения, оно активно/видимо; `link_id`, `click_id`, `touch_id` | Click ID; один event на корневой click |
| `installation_observed` | Server по клиентскому observation | Впервые принято разрешённое наблюдение установки; `installation_id`, `install_channel`, `first_run_observed` | InstallationObservation ID |
| `attribution_attached` | Server | Новый успешный claim; `touch_id`, `association`; `share_id` только если разрешён экспорт | account + Touch ID |
| `account_registered` | Server аккаунтов через outbox | Создан новый аккаунт, включая social login только при фактическом создании; `conversion_id`, `conversion_kind=registration` | Внутренний факт создания аккаунта |
| `check_in_creation_confirmed` | Server чекинов через outbox | Создан новый visit/home check-in, не edit; `conversion_id`, `conversion_kind=check_in` | Внутренний ID факта нового чекина |

`conversion_id` — отдельный случайный/детерминированно защищённый аналитический UUID, не raw ID приватного чекина. Бизнес-ID для idempotency хранится только внутри backend. Auth method и вид чекина могут добавляться из существующего контролируемого allowlist; текст, рейтинг и дата посещения не добавляются.

`link_opened` и `acquisition_touch_observed` описывают связанные этапы и не суммируются как два перехода. Handoff recovery не создаёт повторный link_opened. Отмена/ошибка share не порождает share_action_completed. Успех share API не доказывает отправку другу, доставку или прочтение.

При API touches клиент вызывает observation только после успешной маршрутизации и видимого содержимого, не по загрузке preview/SSR, background/preload или повторному render. Сигнал клиента не является абсолютным доказательством человека: traffic classification и исключение известных ботов применяются отдельно.

Существующие `$pageview`, `$screen`, `sign_in_completed`, `sign_up_completed`, `app_download_clicked`, `check_in_created` и `check_in_saved` сохраняют имена/смысл и client producer. Новый backend **не отправляет вторую копию** этих имён. Для подтверждённых регистраций/чекинов отчёты используют `account_registered`/`check_in_creation_confirmed`; клиентские аналоги с ними не суммируются. `check_in_saved` включает edit; session restore не является sign-in или регистрацией.

### 7.3 Identity, снимки и доставка

Для client events используется текущий разрешённый SDK distinct ID; после подтверждённого входа — `identify(internalUserId)`. Для server facts после авторизации `distinct_id=internalUserId`. Для разрешённых guest observations сервер использует сохранённый SDK hint исходного observer и `options.process_person_profile=false`; он не использует hint для auth, alias или записи бизнес-данных аккаунта. `session_id` прикрепляется только из реального клиентского сеанса; backend-origin факты без такого контекста оставляют его отсутствующим.

Владелец доменного факта передаёт модулю снимок `AnalyticsAuthorization`: basis, проверенный actor, observer/revision при наличии и признак разрешения на момент факта по §3. Для web одного account preference без браузерного разрешения недостаточно. Для native account_preference должен быть подтверждён сервером в успешной auth/business операции; значение default не отмечается как explicit opt-in. Если разрешение на момент факта отсутствовало, доменный бизнес-факт остаётся в своей системе, а персональный PostHog event не создаётся и не воспроизводится после позднего согласия. Повторная проверка перед dispatch может отменить разрешённое ранее событие, но не разрешить запрещённое ранее.

При logout/account switch: остановить capture → сбросить identity/очередь старого аккаунта → закрыть observer → удалить receipt и pending source старого аккаунта → загрузить настройку нового аккаунта → создать новый разрешённый контекст. Общий installationId не является основанием для alias. На устройствах одного аккаунта identify использует один и тот же userId; sender и recipient Share никогда не identify друг за друга.

Person properties допустимы как удобные текущие/initial поля, но не источник истины исторических конверсий. Для событий входа базовый снимок — текущий Touch; для конверсий — только `lastNonDirect30d`, с unknown при отсутствии подходящего касания. Текущий Touch участвует в той же проверке времени, не обходит 30-дневное окно. Первое известное касание и альтернативные модели доступны через ConversionSnapshot в экспортируемой таблице. После новой кампании старое событие не меняется.

Outbox хранит immutable event payload, исходный occurredAt, UUIDv7, permission/observer revision и состояние `pending|accepted|dropped|cancelled|dead_letter`. Перед отправкой повторно проверяются разрешение аккаунта/observer и удаление данных. Истёкший без продления observer lease отменяет связанные pending observations: срок retries не продлевает разрешение. Факты с самостоятельным действительным account authorization проверяются по нему. SDK capture/внутренняя очередь не считается подтверждением cloud ingestion.

Server sender использует Capture API v1 `POST https://eu.i.posthog.com/i/v1/analytics/events`: `uuid=eventId`, `timestamp=occurredAtUtc`, `distinct_id` и properties из allowlist; для серверного UTC timestamp отключается skew correction поддерживаемым API-параметром. `event_id` в properties — корреляция, а не замена transport UUID. На retry сохраняются event UUID и request ID, обновляются attempt/request timestamp; повторяются только retry/network результаты с backoff/jitter и Retry-After. `ok`/`warning` завершают доставку, `drop` — терминальная ошибка с метрикой; бесконечного повтора нет. Формат transport и per-event результатов проверяется против актуальной документации перед реализацией sender.

Пакеты outbox ограничены 50 событиями; бизнес-свойства события — 8 KiB. После 7 дней неуспешной доставки — dead_letter без автоматического продления хранения. Для SDK клиентов остаётся их собственная единственная очередь и существующая мобильная политика foreground-only; дополнительная durable очередь клиента этим контрактом не вводится. Внешний outbox ретраит собственные HTTP-пакеты, но не оборачивает SDK capture в ещё один слой retry.

### 7.4 Пример канонического серверного события

Пример тела Capture v1 после заморозки снимка регистрации. Header авторизации и ingestion token берутся из server environment; payload не содержит их. UUID и все ID ниже демонстрационные. Это схема примера, не команда отправки в production.

```json
{
  "created_at": "2026-11-27T12:00:00.250Z",
  "batch": [
    {
      "event": "account_registered",
      "uuid": "01a21ce0-6e00-7000-8000-000000000010",
      "distinct_id": "example-internal-account-id",
      "timestamp": "2026-11-27T12:00:00.000Z",
      "options": { "process_person_profile": true },
      "properties": {
        "event_id": "01a21ce0-6e00-7000-8000-000000000010",
        "event_schema_version": 2,
        "attribution_schema_version": 1,
        "attribution_model_version": 1,
        "event_origin": "server",
        "app": "coffee-peek-backend",
        "platform": "server",
        "app_version": "backend-release-1",
        "environment": "production",
        "auth_state": "signed_in",
        "page_type": "server",
        "client_platform": "web",
        "client_app": "coffee-peek",
        "client_app_version": "web-release-1",
        "attribution_status": "known",
        "acquisition_source": "instagram",
        "acquisition_medium": "organic_social",
        "attribution_method": "tracked_link",
        "placement": "profile_bio",
        "conversion_id": "01a21ce0-6e00-7000-8000-000000000011",
        "conversion_kind": "registration"
      }
    }
  ]
}
```

## 8. Алгоритм атрибуции v1

Внутренние типы снимков (не публичный DTO посетителя):

```ts
type TouchSnapshot = {
  touchId: string; observedAtUtc: string; sourceSnapshot: SourceSnapshot;
  method: TouchResult['method']; linkId: string | null;
  shareId: string | null; clickId: string | null;
};
type ConversionSnapshot = {
  conversionId: string; userId: string; occurredAtUtc: string;
  firstKnown: TouchSnapshot | null;
  lastNonDirect30d: TouchSnapshot | null;
  current: TouchSnapshot | null;
  modelVersion: 1;
};
```

`SourceSnapshot` внутри TouchSnapshot копируется, не читается по изменяемому publisher/campaign при построении исторического отчёта. Nullable snapshot означает отсутствие подходящего касания для этой модели. Экспорт содержит только разрешённые строки и минимальные колонки для нужного отчёта; отзыв/удаление учитываются также для warehouse views и их синхронизированных копий.

### 8.1 Приоритет источника

Для одного observation выбирается один источник: валидный tracked code/handoff → нормализованные UTM с зарегистрированным source и допустимым medium → классификация referrer origin → unknown. Неизвестная campaign при известном source не отменяет этот source, но campaignId остаётся null; полностью нераспознанная UTM не блокирует fallback на referrer. Если есть code и противоречащая ему UTM на странице, выбирается серверный снимок code; конфликт учитывается обезличенным диагностическим счётчиком, raw значения не сохраняются.

При совпадении с поисковым доменом классификатор может дать organic_search без распознанной платной разметки. Это классификация referrer, не доказательство поискового запроса или отсутствия рекламы. Для социальной сети без code можно определить источник сети, но нельзя вывести publisherAccountId, конкретный пост или личность посетителя.

Пустой referrer без меток даёт `source=unknown`, `medium=unknown`, `method=no_signal`; UI группирует это как «Прямой или неизвестный». Нельзя утверждать, что это точно bookmark/ручной ввод: так же могут выглядеть мессенджеры и изолированные in-app browsers. Внутренние переходы, фильтры и смена экрана не создают новое внешнее касание.

### 8.2 Выбор касаний

1. Учитываются только разрешённые наблюдения с успешным claim к этому аккаунту или собственным verified actor. Общее IP, устройство, Share или installationId не являются основанием связи людей.
2. `current` — касание текущего разрешённого входа. Внутренние переходы наследуют его до нового внешнего входа/сброса контекста; собственные переходы не меняют маркетинговый источник.
3. `firstKnown` устанавливается один раз при первой успешной ассоциации известного source с аккаунтом: выбирается минимальное `(observedAtUtc, touchId)` среди подходящих уже связанных Touch в этой операции. Unknown/no_signal и self referral не занимают firstKnown. Поздний claim более старого Touch не переписывает его; для ранее существовавшего аккаунта это первый известный источник с начала наблюдения, а не доказательство первоначального привлечения.
4. `lastNonDirect30d` для конверсии в T — последнее известное внешнее касание в `[T - 30 дней, T]`, имевшее доступную на момент заморозки снимка связь с аккаунтом; порядок `observedAtUtc, touchId`. Unknown/no_signal и self referral не вытесняют известное касание.
5. Если подходящего источника нет, снимок unknown. Первый источник аккаунта старше окна остаётся доступным как firstKnown, но не подставляется в lastNonDirect30d.
6. Функциональный handoff или явный код, восстановленный после конверсии, создаёт новый Touch с текущим observedAt и `association=recovered_after_signup`, если применимо. Ранее отправленный account_registered не меняется и не создаётся повторно.

Внутреннее событие нового аккаунта/чекина попадает в outbox сервиса-владельца. Модуль атрибуции ждёт зависимость/claim не более 5 минут с occurredAt конверсии, затем замораживает известный снимок либо unknown. Повторная доставка интеграционного факта не создаёт новую конверсию. Если факт поступил уже после этого срока, снимок строится сразу по имеющимся данным с касаниями не позже occurredAt. Источник, установленный позднее, оформляется attribution_attached и анализируется отдельным отчётом recovered, не изменяет историческую воронку.

`account_history` — разрешённая связь с уже известным первым источником аккаунта в административной аналитике, а не метод подтверждения источника конкретной установки. Она не заменяет неизвестный installation touch и не считается персонально атрибутированной установкой.

## 9. Android, iOS и агрегаты магазинов

| Сценарий | Сигнал | Что допустимо утверждать |
| --- | --- | --- |
| Web с code/разрешением | Client observation + серверный snapshot | Известное размещение и разрешённое открытие |
| Установленный Android/iOS | App/Universal Link → resolve → разрешённый Touch | Открытие контента приложением по известной ссылке |
| Установка через Google Play | Handoff из Install Referrer → Touch → InstallationObservation | Восстановленная связь потока с наблюдаемой установкой; с указанием метода |
| Установка через App Store | Campaign Link + store report | Агрегаты кампании, без per-user соответствия |
| iOS после повторного открытия/ввода кода | Новый разрешённый Touch | Явная связь с источником, с фактическим поздним временем наблюдения |
| APK | Download redirect; затем повторная ссылка/код | Переход к файлу отдельно от наблюдения установки |

Android Install Referrer читается с обработкой временных ошибок и дедупликацией; отсутствие Play API не подменяется органическим источником. Deep-link callbacks обрабатываются при холодном/тёплом запуске. Certificate SHA256 для App Links сверяется с реально подписанной Play/Direct сборкой.

iOS требует корректный AASA с HTTP 200 JSON без redirect и entitlement нужного домена. Пути `/l/*` и поддерживаемые public destinations синхронизируются между AASA, Android manifest и обоими роутерами. Ввод URL в адресную строку Safari не заменяет тест нажатия ссылки. Автоматический перенос произвольного receipt через App Store не предполагается; fingerprinting и скрытое чтение clipboard не используются.

`StoreCampaignDaily` — отдельная агрегированная таблица: `{store,campaignId,storeCampaignCode,date,timezone,territory?,deviceClass?,metric,value,suppressionState,reportRevision,importedAtUtc}`. `store=google_play|app_store`; `metric=first_time_downloads|total_downloads|product_page_views`; единицы метрик берутся из отчёта магазина, не из клиентских событий. date — календарная дата магазина `YYYY-MM-DD` в указанной timezone, не произвольно сдвинутая дата UTC. `suppressionState=visible|withheld|unavailable`; value обязателен только при visible и неотрицателен, иначе null. Скрытое/отсутствующее значение не заменяется нулём.

Ключ импорта: store + campaign + date + timezone + territory + deviceClass + metric, где отсутствующие измерения нормализованы как отдельное aggregate-значение. Повторный импорт заменяет ревизию строки; уровни детализации не смешиваются и не суммируются с итоговыми строками. Таблица синхронизируется в PostHog Data Warehouse через выделенное read-only представление PostgreSQL. Store rows не превращаются в события с фиктивным distinct_id.

Связь store campaigns с внутренними campaign/placement хранится отдельно. На iOS `ct` задаётся на уровне пригодной для агрегирования кампании, не для каждого Share/аккаунта. Порог приватности и окно магазина не заменяются 30-дневным окном нашей модели.

## 10. Отчёты и API админки

`GET /api/admin/v1/acquisition-links/{id}/stats` (Admin) принимает `from`, `to` с timezone и `model=last_non_direct_30d` (default) либо `first_known`. Максимальный интервал одного запроса — 90 дней; время нормализуется в UTC. Ответ 200:

```ts
type LinkStats = {
  from: string; to: string; model: 'last_non_direct_30d' | 'first_known'; modelVersion: 1;
  requests: number | null; // marketing GET /l за интервал; для user_share недоступно
  knownBotRequests: number | null; // null при недоступном requests
  clientOpens: number; // уникальные Click ID, наблюдавшиеся за интервал
  identifiedVisitors: number; // уникальные разрешённые account ID с подходящим Touch за интервал
  downloadClicks: number | null; // client app_download_clicked, если доступен соответствующий источник отчёта
  installationObservations: number; // по observedAt, не магазинные установки
  attributedRegistrations: number; // канонические серверные конверсии в интервале по выбранной модели
  attributedFirstCheckIns: number; // первый подтверждённый новый чекин аккаунта, время конверсии в интервале
  recoveredAssociations: number; // поздние claim отдельно от дорегистрационной воронки
  asOfUtc: string;
};
```

Requests/clientOpens не являются общим знаменателем конверсии: установленное приложение может миновать GET, SDK/API могут терять наблюдения, а пользователь может не разрешить аналитику. Для user_share requests/knownBotRequests равны null; разрешённые клиентские observations считаются отдельно. `downloadClicks=null` означает отсутствие подключённого источника, не ноль. До реализации агрегата backend не должен выдавать придуманное число; используются reporting-флаги acquisition-options (§5.1), при linkStatsEnabled=false stats API возвращает 503 DEPENDENCY_UNAVAILABLE. Во всех запросах требуется from < to; произвольный model отклоняется с 400.

Отчёты PostHog фильтруются по `environment=production`, поддерживаемой схеме, согласованной модели и исключению тестового traffic/ботов. Уникальные пользователи считаются по объединённой person identity, а не числу distinct_id. Первые чекины считаются по серверному правилу первого нового чекина аккаунта; клиенты не определяют «первый» по локальной истории.

Начальные отчёты: размещение → наблюдаемый вход → account_registered → первый check_in_creation_confirmed → retention 7/30; publisher/кампании; Share owners → получатели → подтверждённые конверсии; платформы/каналы установки; качество атрибуции и доставки. Высококардинальные share/click/installation ID используются для drill-down, не для основных breakdown. Store aggregates показываются отдельными рядами и не складываются с installation_observed.

## 11. Совместимость и внедрение

HTTP `contractVersion=1` — major API, версия документа `1.0.0` — полная версия. Добавление необязательного поля ответа совместимо; изменение значения события, обязательного запроса, enum или правил модели требует согласованного обновления версии/клиентов. Отсутствующие поля старого клиента — legacy/unknown, не direct/organic.

В актуальном web GitHub/main уже есть `src/lib/analytics.ts` и схема 1; локальный checkout аудита содержит более узкий `src/lib/posthog.ts`. Реализация должна опираться на актуальный main и сохранять его существующие события. Customer routes используют публичные slug; admin/internal API сохраняют собственные ID. Этот контракт не меняет бизнес-контракты каталогов/чекинов и не мигрирует их старые локальные версии.

Порядок поставки: backend migrations/API с выключенным telemetry → формы admin и тестовые ссылки → web → общий mobile → Android/iOS механизмы → проверка AASA/manifest/фактических сборок → отчёты/импорт магазинов → публикация размещений. Новые пути домена включаются с рабочим browser fallback и поддержкой выпущенных клиентов. Управление сбором — собственная конфигурация приложения/backend; подключение PostHog feature flags не требуется.

Старая canonical ссылка остаётся рабочей; старая версия приложения без новых полей не ломается. При недоступности attribution API пользователь продолжает читать контент, входить и устанавливать приложение. Отключение sender/telemetry не удаляет опубликованные ссылки. Откат сохраняет записи/ID для расследования, не запускает массовый повтор событий с новыми UUID.

## 12. Архитектурные решения

Решения имеют статус «целевое для реализации»; фактическое внедрение подтверждается отдельными PR и проверками.

| ADR | Контекст и решение | Альтернатива и последствия |
| --- | --- | --- |
| ATTR-001 | Нужна связь размещений и пользовательского шеринга. Собственный реестр в существующем backend + PostgreSQL/outbox | Одних UTM мало для владения Share/claim; отдельная attribution-платформа может понадобиться для платной рекламы. Собственный модуль требует поддержки ссылок и sender |
| ATTR-002 | Назначение должно открываться независимо от выбора аналитики. Functional resolve/download отделены от разрешённых observations | Сбор на каждом redirect проще, но смешивает bots, отказ и открытие клиентом. Разделение требует дополнительного API и допускает неполный охват |
| ATTR-003 | Конверсии должны быть воспроизводимыми. Immutable Touch/ConversionSnapshot и отдельные серверные события | Latest person property удобно для текущего профиля, но меняет смысл исторического breakdown. Снимки требуют хранения и версионирования модели |
| ATTR-004 | Нужна честная мобильная атрибуция. Play referrer, explicit iOS recovery и store aggregates хранятся раздельно | Универсальное обещание per-user install attribution не поддерживается этими сигналами. Сравнение платформ требует указания метода и разных знаменателей |

## 13. Критерии приёмки

| Сценарий | Ожидаемый результат |
| --- | --- |
| Social code → web → signup → новый чекин, аналитика разрешена | Один Click, один Touch, один account_registered и один check_in_creation_confirmed; одинаковый источник допустимой модели |
| Тот же code открыт двумя людьми | Одна ссылка, разные Click/Touch/person; нет общей identity |
| Отправитель A → получатель B | Share принадлежит A, конверсии — B; никакого alias A/B |
| A открывает собственную Share | ignored_self_referral, нет referral-конверсии и изменения attribution-указателей |
| У отправителя аналитика выключена, у получателя включена | Функциональная ссылка работает; данные владельца не экспортируются; получатель может учитываться обезличенным по владельцу referral |
| Отказ/неизвестная настройка | Рабочий resolve/download; нет SDK setup, Touch/Click/InstallationObservation и персональных PostHog событий |
| Разрешение после нескольких экранов | Нет replay предыдущих экранов/запусков; новая фактическая точка наблюдения |
| Повтор touches/claim/installations с тем же ключом | Те же ID, нет второго события; другой payload с тем же ключом — 409 |
| Два аккаунта одновременно предъявляют один receipt | Один атомарный claim; другому 409 без раскрытия личности |
| Logout/account switch во время async callback | Поздний callback старого контекста не отправляется и не привязывается новому аккаунту |
| Auth redirect, slug alias, обновление фильтров | Разрешённый входящий контекст не теряется; произвольный query не переносится |
| Code конфликтует с UTM | Побеждает серверный snapshot code; конфликт без raw данных |
| Пустой referrer | Unknown, UI «Прямой или неизвестный», прошлый non-direct не стирается |
| App Link миновал веб-сервер | Mobile resolve/observation создаёт корректный Click без требования GET /l |
| Play install с handoff, повторный callback | Один InstallationObservation; исходный click коррелируется, link_opened не дублируется |
| Handoff был до разрешения, Click отсутствует | Восстановленный Touch с текущим временем, clickId=null; прошлого link_opened нет |
| iOS install без повторной ссылки/кода | Только доступный store aggregate; пользовательская установка с неизвестным источником |
| iOS recovery после регистрации | attribution_attached/recovered_after_signup; account_registered не повторяется и не переписывается |
| APK скачан, приложение не запущено | Только download факт, нет installation_observed |
| Archive / tracking off / revoke | Archive открывается; tracking off открывается без новых Touch; revoke возвращает 410 |
| Preview bot или background preload | Возможен requests counter, нет клиентского Click по одному GET |
| Новый источник после регистрации | Может влиять на будущую last-touch конверсию, не переписывает прошлый снимок |
| Повтор server delivery, timeout после приёма cloud | Сохраняются UUID/request ID, повторяются только неопределённые/retry события |
| Отзыв перед outbox dispatch | Сервер отменяет pending события; уже отправленное не обещает отозвать |
| Store metric withheld или повторный импорт | Null с suppressionState; повтор не удваивает строки/не превращает null в 0 |
| Старый клиент / API недоступен | Контент/auth/download работают; attribution unknown/legacy, конверсии не выдумываются |
| Удаление аккаунта | Очищены персональные связи нового модуля и включена существующая процедура удаления PostHog данных |

Проверки выполняются отдельно для web, опубликованной Play-сборки, Direct APK и подписанного iOS-приложения на реальных устройствах. Mock/API/unit-проверки не подтверждают production App/Universal Links или приём событий облаком. Для документации достаточно проверки примеров JSON, ссылок и согласованности схем; runtime проверки относятся к PR реализации.

## 14. Основания и связанные документы

- [Контракт публичных адресов](../coffee-peek/docs/PUBLIC-ADDRESSES-CONTRACT.md) и [административные контракты](../coffee-peek-admin/docs/BACKEND-API-SPEC.md) — существующие правила адресов, транспорта и авторизации.
- [Web analytics на проверенном main](https://github.com/CoffeePeek/coffeepeek-cross-web/blob/0fff549c886947925136ebdba13246e5559160c2/coffee-peek/docs/ANALYTICS.md) — существующая схема 1, consent, события и очистка URL.
- [Mobile analytics](https://github.com/CoffeePeek/coffeepeek-cross-mobile/blob/3128c7dc0002367b05038753c16a6c3163f850ce/docs/ANALYTICS.md) — существующий account preference, identity и foreground-only очередь; гостевой сбор выключен.
- [Download redirects](https://github.com/CoffeePeek/coffeepeek-backend/blob/3c1ea2368b574b795827b90d411fc1b1a1ca877b/CoffeePeek.ShopsService/Controllers/DownloadRedirectsController.cs) — существующие функциональные редиректы и операционная запись.
- [PostHog identify](https://posthog.com/docs/product-analytics/identify) и [identity resolution](https://posthog.com/docs/product-analytics/identity-resolution) — согласование distinct ID и переход anonymous → identified.
- [PostHog Capture API v1](https://posthog.com/docs/api/capture-v1) — transport UUID, timestamps, per-event результат и retries. [Data Warehouse](https://posthog.com/docs/data-warehouse) — импорт отдельных бизнес-таблиц.
- [Google Play Install Referrer](https://developer.android.com/google/play/installreferrer) — доступные сигналы установки через Play.
- [Apple Campaign Links](https://developer.apple.com/help/app-store-connect-analytics/acquisition/campaign-links) и [Universal Links](https://developer.apple.com/documentation/xcode/supporting-universal-links-in-your-app) — агрегаты кампаний и открытие установленного приложения.
- [Web Share API](https://www.w3.org/TR/web-share/) — границы подтверждения системного шеринга.

Числа 30/90 дней, 24 часа (lease/idempotency/recovery), 7 дней, 13 месяцев, 5 минут, схемы нового API и имена новых событий — решения этого проекта для v1. Они не выдаются за ограничения магазинов или PostHog. Изменения фиксируются в следующей версии этого контракта.


## Уточнения реализации delivery/retention v1 (2026-11-27)

Общие сущности/API и policy durations выше сохранены. Sender/cleanup реализованы по [runbook](attribution-delivery.md): terminal payload стирается сразу; replay payload — при 24h expiry с 90-дневным hash/key tombstone; expired receipt hash — при 30d expiry. Observer имеет абсолютный предел 90 дней от создания, затем его персональный контекст стирается, даже если installation ещё хранится. Первый источник сохраняется минимальным snapshot без SDK/observer/touch ID. Любая смена server preference revision требует нового observer и отменяет старые pending observations; это исключает возобновление очереди после выключения и повторного включения аналитики. Неоднозначный 2xx ACK — terminal invalid_ack, а не успешная доставка или бесконечный retry. После dispatch permit запрос считается начатым и уже не имеет гарантии отмены, но поздний ACK не переписывает cancellation/retention state.
