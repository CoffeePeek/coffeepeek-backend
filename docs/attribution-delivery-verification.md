# Проверка доставки и retention

Дата: 2026-11-27. Ветка: `codex/attribution-core`. [Runbook](attribution-delivery.md) · [security scope](attribution-delivery-review.md).

## Результат

| Проверка | Результат |
| --- | --- |
| Полная Release build CI solution filter | Успешно, 0 ошибок; compiler warnings сохраняются |
| Общий Debug-набор, 12 assemblies | **3254 passed, 366 skipped, 0 failed** |
| Полный профильный attribution-набор на PostgreSQL | **83 passed, 0 skipped, 0 failed**: 58 live-сценариев и 25 pure-проверок |
| Отдельные wire/migration проверки до финального прогона | Прошли; входят в 83 выше |
| Дополнительные SQL health assertions после финального прогона | 2 passed: pending/dead-letter counts и oldest pending timestamp |
| Архитектура, ownership inventory, OpenAPI, production pre-generated adapters | Прошли в общем Debug-наборе |
| Vulnerable packages, включая transitive | Уязвимых пакетов не найдено; зависимости не добавлялись |
| History secret scan | 1208 commits, no leaks |
| Working files secret scan | 202 новых/изменённых файла (исходники, migrations, Compose и docs): no leaks |
| Compose configuration | Валидатор Docker Compose v2.40.0: `config --quiet` прошёл с шаблоном и синтетическими значениями 13 обязательных переменных, без daemon/production env |
| Historical migrations / diff whitespace | Исходные migrations не изменены; AddAttributionCore совпадает с копией результата прошлого этапа; `git diff --check` прошёл |

Общий Debug-прогон использует ранее проверенный обход ошибки Hot Reload SDK .NET 11: `-p:EnableHotReloadInRuntimeConfigDevFile=false`. Настройки проектов/SDK ради этого не менялись. Skipped — отдельные интеграционные стенды вне настроенного окружения; 58 профильных PostgreSQL сценариев выполнены отдельно без skips.

## Что проверено

- Capture v1 headers/body, UUID-keyed results, partial ACK и retry только unresolved событий. UUID/timestamp/request ID сохраняются, HTTP attempt растёт, Request-Timestamp обновляется, skew correction выключена.
- Network/timeout и точный список retryable HTTP статусов; warning/drop/terminal HTTP не повторяются. Retry-After отсчитывается от получения ответа, не от начала медленного запроса.
- Таймаут охватывает чтение body после headers. Повреждённый/неоднозначный 2xx, duplicate UUID ACK и неизвестные поля персонального payload не превращаются в успешный accepted.
- Missing optional config не захватывает и не теряет записи. Коллектор и sender остаются выключенными по умолчанию.
- Account false/удаление, недоступность, смена revision и выключение/повторное включение настройки. Старый observer/replay требует новой авторизации. Недоступность разрешения откладывает отправку, а не разрешает её.
- Отзыв между lease и dispatch, отзыв во время HTTP, устаревший ACK, crash/lease recovery и два конкурентных workers с непересекающимися batches <=50.
- Отдельное разрешение Share owner и удаление share_id только из transport projection. Исходный frozen payload не меняется до terminal erasure.
- Permission-deferred событие, ещё не имевшее HTTP attempt, не добавляется к retry cohort уже отправленного запроса при своём первом send.
- Seven-day deadline/dead-letter и немедленная очистка payload; pending/dead letter диагностика доступна без raw response.
- Retention работает при выключенных delivery/collection, соблюдает bounded batches и FK. Receipt/replay очищаются по собственному expiry. Installation/ConversionSnapshot — 13 календарных месяцев, включая точную границу и короткий февраль.
- Старые observer SDK/context/account/token удаляются независимо от более долгой installation FK; source pointers становятся null, минимальный first-known snapshot остаётся и не перезаписывается поздним claim.
- Заполненная Core DB → AddAttributionDeliveryRetention backfill → down с несколькими erased null receipt hashes → повторный up без unique collisions. EF model не имеет pending changes; существующая core migration не изменялась.

## Окружение и пределы проверки

Использована отдельная временная PostgreSQL 17.12 на loopback/порту задачи. Каждый новый live тест создаёт свою cp_live_* DB существующим guard helper; её удаление защищено проверкой имени/владельца. Все обращения к ingestion в тестах перехватываются тестовым HttpMessageHandler; реальные события в PostHog не отправлялись. Реальный ingestion token не читался и не записывался.

Full Docker stack с RabbitMQ/Redis/MinIO и live cloud smoke не запускались. Production DB/migrations/config не применялись; временный PostgreSQL остановлен после проверок. Для production остаётся операционный rollout из runbook, включая подтверждение события в ожидаемом PostHog project. Общие SDK/HTTP API зависимости восстановлены ранее; текущий change не добавляет пакеты и не меняет message handler signatures, поэтому повторный Wolverine codegen для этого этапа не требовался. Полный pre-generated-handler gate прошёл.

Инструмент Compose скачан из [официального релиза](https://github.com/docker/compose/releases/tag/v2.40.0) и проверен опубликованной SHA-256; бинарник и синтетическая env находятся только в ignored .tools.
