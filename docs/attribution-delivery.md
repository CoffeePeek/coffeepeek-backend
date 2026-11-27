# Доставка outbox в PostHog и retention

Статус: реализовано в ветке `codex/attribution-core`. Общий контракт — [ATTRIBUTION-CONTRACT.md](ATTRIBUTION-CONTRACT.md), API ядра — [attribution-core.md](attribution-core.md). Production-настройки и production DB в этой задаче не изменяются.

## Доставка

`AttributionOutboxWorker` берёт до 50 due-записей через `IAttributionOutboxStore`. PostgreSQL `FOR UPDATE SKIP LOCKED` и короткий transaction lease разделяют работу между процессами; повторные попытки одного HTTP request не смешиваются с другой группой. На каждый захват назначается новый lease token. Запоздалый ответ процесса после потери lease, отзыва или удаления не может переписать состояние новой попытки.

Перед HTTP заново проверяются разрешение сбора, текущая настройка Account, наличие/срок/отзыв observer и исходная permission revision. Guest event после claim сохраняет исходный anonymous distinct ID, но проверяется также разрешение привязанного аккаунта. SDK hint никогда не определяет целевой account. Изменение preference revision аннулирует старые pending events и требует нового observer (`OBSERVER_EXPIRED` для продолжения старого). Поэтому выключение и повторное включение аналитики между двумя dispatch не возобновляет старую очередь. Проверка `false`/удалённого Account отменяет pending этого аккаунта во всех observers. Недоступность Account даёт backoff без отправки и без подмены неизвестным источником.

Разрешение отправителя Share проверяется отдельно. Если оно выключено, неизвестно или владелец удалён, recipient event сохраняет разрешённый входящий source без `share_id`. Новый export не добавляет связь, которой не было в исходном событии. Пока событие pending, исходный event snapshot в БД не переписывается; для отправки строится privacy projection.

Непосредственно перед отправкой выполняется локальная проверка под теми же account/observer advisory locks, что используют claim и revoke. Она выдаёт dispatch permit и увеличивает transport attempt. Далее HTTP выполняется **без DB transaction/locks**. После выдачи permit запрос считается начатым: отзыв не гарантирует отмену уже начавшегося запроса или удаление данных из cloud. Его поздний ответ не возвращает cancelled/dead_letter в accepted.

HTTP-клиент отправляет Capture v1 `POST /i/v1/analytics/events`. В запросе Bearer project ingestion token, User-Agent, PostHog-Sdk-Info, стабильный PostHog-Request-Id, attempt с 1 и новый Request-Timestamp. Event UUID, distinct ID, исходный timestamp и source неизменны; `options.disable_skew_correction=true`. Сверка timestamp учитывает микросекундную точность PostgreSQL, а отправляется более точный замороженный JSON timestamp. Это собственный HTTP transport; второй SDK queue/retry слой отсутствует. Автоматические HTTP retries, redirects и HTTP logger выключены. Deadline покрывает и получение headers, и чтение body; ответ ограничен 64 KiB. [Wire contract Capture v1](https://posthog.com/docs/api/capture-v1).

| Ответ | Состояние / действие |
| --- | --- |
| result `ok` / `warning` в results по event UUID | accepted; warning отмечается отдельным code |
| result `drop` | dropped, без retry |
| result `retry` | pending, только для этого события |
| Network/timeout, HTTP 404/408/429/500/502/503/504 | pending, backoff + jitter |
| Остальные HTTP статусы | dropped, terminal |
| Неоднозначный/повреждённый 2xx ACK, отсутствующий results/UUID | dropped `invalid_ack`; не считается accepted и не пересылается автоматически |
| Истёкший/отозванный observer, отключение Account или смена revision | cancelled |
| Неуспех до границы createdAt + 7 дней | dead_letter без автоматического повторного запуска |

Backoff — экспоненциальный от 5 секунд, jitter 0.8–1.2, предел базового интервала 1 час. `Retry-After` соблюдается от времени получения ответа; следующая попытка не назначается за пределы семидневного бюджета. Истечение observer lease может отменить событие раньше. HTTP retries сохраняют request ID и UUID; транспортные attempts считаются отдельно от lease/permission deferrals. Событие, ещё не отправлявшееся из-за недоступности Account, при восстановлении получает собственную новую request cohort и не добавляется к retry уже отправленного запроса.

Все terminal состояния немедленно стирают payload и освобождают lease. Dead-letter сохраняет только метаданные для диагностики/счётчиков, а не бессрочную копию персонального события. `accepted` означает полученный Capture ACK; `dead_letter` означает отсутствие подтверждения к дедлайну и не доказывает, что неоднозначная сетевая попытка ничего не сохранила. Для well-formed token другого проекта Capture тоже может вернуть ok: production rollout обязательно включает проверку появления события в нужном проекте. [Семантика ACK и токена](https://posthog.com/docs/api/capture-v1#responses).

## Хранение

`AttributionRetentionWorker` запускается независимо от collection/delivery flags и наличия ingestion token. По умолчанию — при запуске и каждый час, не более 20 bounded batches по 500 строк на категорию за цикл. Один transaction-scoped advisory lock исключает одновременный cleanup несколькими инстансами. Порядок удаления учитывает FK; логика не использует EF tracking одновременно с несинхронизированными bulk updates.

| Данные | Правило |
| --- | --- |
| Replay payload с observer/receipt/handoff | Стирается при ExpiresAt (24 часа); hash/key tombstone остаётся до 90 дней и возвращает 409 на просроченный retry |
| Receipt hash | Обнуляется при ReceiptExpiresAt (30 дней); выдававшийся ранее credential не восстанавливается |
| Handoff | Stateless Data Protection payload с 30-дневной проверкой expiry, отдельного click до разрешения нет |
| Pending outbox | Max 7 дней; затем terminal dead_letter без payload |
| Любой terminal outbox | Payload стирается сразу; accepted metadata хранится 90 дней от completedAt, прочие terminal metadata — 90 дней от createdAt |
| Click/Touch | Удаляются по observedAt через 90 дней |
| Observer | Max 90 дней от createdAt; lease дополнительно ограничен этой границей. SDK/context/account/token hash стираются; при оставшейся installation FK сохраняется обезличенный отозванный stub |
| First-known account source | Минимальный Source + observedAt + method, без touch/observer/SDK ID; не заменяется поздним claim после удаления исходного Touch |
| InstallationObservation/ConversionSnapshot | Удаляются через 13 **календарных** месяцев от observedAt/occurredAt |
| Functional links/campaigns/publishers/shares, administrative audit | Существующий функциональный lifecycle; это не outbox payload. Удаление аккаунта отвязывает owner и удаляет его attribution associations |

Применяется cutoff `<= now - period`. Физическое удаление выполняется на ближайшем цикле; TTL credential и право dispatch проверяются при использовании независимо от расписания cleanup. Израсходованный replay после удаления 90-дневного tombstone больше не гарантирует обнаружение старого key; клиентский retry разрешён только в первые 24 часа. После purge неузнаваемый credential отклоняется как недействительный, без раскрытия истории удалённой записи.

При удалении Touch FK установки/first/last pointers переходят в null. Observer stub не содержит SDK или Account ID; его установка сохраняет собственный разрешённый lifecycle до 13 месяцев. Исторический источник уже отправленного события остаётся его immutable свойством в PostHog. Локальные отчёты после 90 дней не должны зависеть от join к сырому Touch: для них нужны собственные агрегаты/conversion snapshots.

Этот worker чистит backend storage. Retention и подтверждённое удаление уже отправленных данных в PostHog настраиваются отдельно в проекте; reset/DELETE observer не являются удалением принятой cloud-истории. Таблиц дневных aggregates в текущем ядре ещё нет: отчётные flags остаются false, адаптеры canonical business conversions и aggregates — отдельные следующие задачи.

## Конфигурация и rollout

Настройки необязательны: без ключа/host приложение запускается, sender не захватывает записи; вне Production логируется warning с именами переменных без значений. Retention продолжает работу. Отправка и collection выключены по умолчанию. `AttributionDelivery__ProjectToken` — ingestion token, personal `phx_` key отклоняется; ключ не передаётся в VITE, API body, журнал или metric label.

| Section / ключ | Default |
| --- | --- |
| Attribution:AnalyticsEnabled | false |
| AttributionDelivery:Enabled | false |
| AttributionDelivery:Host / ProjectToken | пусто; Host — HTTPS origin без path/query/userinfo |
| AttributionDelivery:BatchSize / PollSeconds | 50 / 5; clamps 1–50 / 1–60 |
| AttributionDelivery:RequestTimeoutSeconds | 10, clamp 1–30 |
| AttributionDelivery:LeaseSeconds | 180, clamp 180–600 |
| AttributionRetention:Enabled / PollMinutes | true / 60, период 1–1440 минут |
| AttributionRetention:BatchSize / MaxBatchesPerCycle | 500 / 20, clamps 1–1000 / 1–100 |

Прямой запуск .NET использует `Section__Key`. В существующем `deploy/docker-compose.yml` параметры передаются только Shops; [deploy/.env.example](../deploy/.env.example) содержит placeholders и соответствие `POSTHOG_HOST`, `POSTHOG_PROJECT_TOKEN`, `ATTRIBUTION_*`. Для текущего проекта использован EU host из общего контракта. Реальный token в репозиторий не добавлялся.

1. Применить обе новые Shops migrations штатным migrator: AddAttributionCore, затем AddAttributionDeliveryRetention. Startup не вызывает Migrate.
2. Выпустить Account internal preference read port и Shops с worker; проверить Gateway маршруты и общий Data Protection key ring.
3. В staging настроить project token/host, явно включить collection и delivery. Retention оставить true.
4. Через Gateway проверить разрешённый Touch → ACK, revoke до send, временную ошибку Account/ingestion → retry; проверить в ожидаемом PostHog project наличие конкретного event UUID. В этой задаче real cloud smoke не выполнялся.
5. Включать production только после этой проверки. Подключать веб/админку/мобильные клиенты по прежнему контракту; на OBSERVER_EXPIRED создавать новый разрешённый observer.

Down migration не восстанавливает удалённые SDK/receipt/payload. Для nullable erased receipt hashes создаются уникальные невалидные tombstones, чтобы rollback не столкнул несколько null в один unique empty string. Downgrade требует остановки новых workers; он удаляет sender metadata/snapshots, поэтому не используется как способ «переиграть» старую очередь.

## Наблюдение и проверка

Метрики в существующем meter CoffeePeek.Shops: `shops.attribution.delivery.outcomes` (state/code, включая warning/drop), `worker.failures`, `retention.rows`, `outbox.pending`, `outbox.dead_letters`, `outbox.oldest_pending_age`, `outbox.sample_age`, `delivery.configured` — последние имена с префиксом `shops.attribution.`. Gauge не выдаёт фиктивный ноль до первого успешного sample; sample_age показывает устаревание. Labels ограничены machine codes, без User/Event IDs. Последние code/status/attempts/request/lease доступны в БД; raw HTTP response и персональный payload после завершения не сохраняются.

[Результаты проверок](attribution-delivery-verification.md) · [границы security review](attribution-delivery-review.md).
