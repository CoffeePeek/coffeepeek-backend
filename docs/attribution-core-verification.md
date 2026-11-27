# Проверка серверного ядра атрибуции

Дата: 2026-11-27. Ветка: `codex/attribution-core`, база `origin/main` 3c1ea2368b574b795827b90d411fc1b1a1ca877b. [Границы реализации и запуск](attribution-core.md).

## Результаты

| Проверка | Результат |
| --- | --- |
| Restore CI solution filter и pinned dotnet tools | Успешно |
| Полная Release build `CoffeePeek.Backend.ci.slnf` | Успешно, 0 ошибок |
| Общий Debug-набор, 12 test assemblies | 3240 passed, 327 skipped, 0 failed |
| Attribution rules + live PostgreSQL gate | 30 passed, 0 skipped, 0 failed; 19 live сценариев и 11 pure проверок |
| HTTP contract и внутренний Account read port | Входят в общий успешный набор; Kestrel используется для HTTP границы Shops |
| Архитектурные guards, ownership inventory, OpenAPI generation и production generated handlers | Прошли в общем наборе ShopsService |
| `dotnet list ... package --vulnerable --include-transitive` | Уязвимые зависимости не найдены |
| Штатный Gitleaks history scan | 1208 commits, утечек не найдено |
| Gitleaks текущих новых/изменённых файлов отдельно от history | Утечек не найдено; SDK/временная DB/локальные конфиги не копировались в review |
| `git diff --check` | Прошёл |

Репозиторий требует SDK 11.0.100; он использован локально после проверки официальной SHA-512. Обычный Debug build обнаружил ошибку static-web-assets Hot Reload SDK: `Microsoft.NET.Sdk.BlazorWeb.HotReload...lib.module.js` не имеет matching endpoints в service test projects. Общий успешный Debug-прогон выполнен с `-p:EnableHotReloadInRuntimeConfigDevFile=false`, без изменения project/global configuration. Это отключает browser hot reload в тестовой сборке, не меняет бизнес-код. Release build проходит без этого параметра.

Skipped в общем наборе — явно отключённые интеграционные проверки внешних PostgreSQL/MinIO/RabbitMQ/Redis стендов. Новые 19 PostgreSQL сценариев запущены отдельно без skips на собственном временном PostgreSQL 17.12, bind 127.0.0.1, отдельный порт; БД создавались/удалялись только существующим `cp_live_*` guard helper. Полный Docker-стенд и production миграция не запускались.

## Что подтверждают новые проверки

- Одна ссылка и одна audit запись при конкурентных POST с одинаковым idempotency key; конфликт тела возвращает 409. Touch replay возвращает прежние receipt/observer/resource IDs и не дублирует click/outbox events; replay в БД зашифрован.
- Два конкурентных claim одного receipt дают одного победителя. После привязки observer его другие receipts не переходят второму аккаунту. JWT account и SDK identity согласованы. Self referral игнорируется; unknown не вытесняет известную атрибуцию.
- Revocation отменяет pending events и блокирует cached response; истёкший observer нельзя использовать для нового наблюдения, но можно отозвать. Отключённая/недоступная Account preference запрещает сбор без создания Click.
- Functional resolve/download доступны с analytics disabled. Tracking switch сохраняет resolve. Видимость назначения перепроверяется в функциональном resolve, а admin list не падает из-за скрытого назначения.
- Handoff сохраняет root click без дублирования link_opened и без alias/identify разных observers; повреждённый handoff не создаёт observer. Повтор installationId с новым request key не создаёт второе installation event.
- Account deletion очищает связи/evidence/outbox payload и обезличивает отозванный observer. CQRS через message bus возвращает результат после commit; повтор команды читает прежнюю ссылку.
- Миграция проверена с нуля, через upgrade с предыдущего migration, down и повторный upgrade. Существующая sentinel запись города сохраняется; EF model не имеет pending changes.
- Реальная HTTP-граница проверяет 401/403, поддельные internal identity headers, неизвестные поля/ветви union, отсутствие Idempotency-Key/If-Match, no-store/no-referrer и 302. Ошибка модели не отражает присланные PII. Internal Account API не вызывает read port без service signature.

## Проверка безопасности и оставшиеся границы

Проверены новые auth/role границы, источник account identity, ownership receipt/observer, параметризованные SQL и lock keys, строгий input, allowlist destinations/referrer hosts, криптографические credential и отсутствие их plaintext в replay/outbox, fail-closed permission и процедура account deletion. Существенных нерешённых находок в этих границах не осталось. Это scoped review нового ядра, не аудит всего проекта по всем требованиям ASVS.

Production сбор остаётся выключенным по умолчанию. PostHog dispatch, очереди retries/dead-letter/retention, conversion adapters и статистика относятся к следующим этапам, перечисленным в runbook. Без этих этапов нельзя включать production-сбор и считать pending outbox доставленной аналитикой. Публичные collection slugs пока не поддержаны владельцем Discovery: создание такого destination возвращает 404 и option не рекламируется.


Следующий этап sender/retention реализован и проверяется отдельно: [актуальная проверка доставки](attribution-delivery-verification.md). Числа выше относятся к этапу исходного ядра.
