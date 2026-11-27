# Область проверки outbox/retention

Изменение: C# 15/.NET 11, EF Core 10/Npgsql; Infrastructure HTTP worker → разрешённый серверной конфигурацией PostHog host; PostgreSQL принадлежит Attribution. Входные границы — существующий разрешённый immutable event, текущие Account/Observer разрешения, недоверенный HTTP ответ ingestion, operator configuration. Секрет ingestion берётся только из server environment. User IDs и токены не являются metric labels и не логируются.

Применимые главы ASVS: V4 (разрешение на dispatch), V5 (ограниченная схема payload/response и parameterized SQL), V6 (существующая защита credential/replay), V7 (безопасные ошибки и логи), V8 (сроки хранения/минимизация), V9 (HTTPS без redirect), V14 (опциональная конфигурация). Нужны PostgreSQL проверки гонок lease/revoke/cleanup, частичных ACK, восстановления после сбоя и границ retention.


## Результат scoped review

Открытых Critical/High/Medium находок в новой границе не осталось. Это проверка нового transport/retention, не сертификация всего проекта по ASVS.

| Контроль | Проверка и результат |
| --- | --- |
| V4 / CWE-862 | Fresh Account permission + frozen revision, observer expiry/revocation и отдельный Share-owner gate; deny/unknown не разрешают экспорт |
| V4 / CWE-362 | Общий порядок account/observer locks, короткие SKIP LOCKED leases, fencing lease token и state; запоздалый ACK не отменяет revoke/cleanup |
| V5 / CWE-20, CWE-89 | Parameterized SQL и Guid arrays, ограниченные размер/схема payload/ACK, явная обработка per-event UUID; PostgreSQL timestamp precision учтена |
| V7 / CWE-532 | Нет токена/payload/raw response в логах, нет User/Event IDs в metric labels; только machine outcome codes и статус |
| V8 / CWE-359 | Удаление terminal/replay payload, receipt hash, observer identity; FK stub обезличен, first source минимален; установка не продлевает хранение SDK |
| V9, V14 / CWE-918, CWE-400 | URL только из operator config, HTTPS origin, redirect/retry/logger выключены; linked deadline включает body, response <=64 KiB, batch <=50 |

Связанные failure/revoke/retention сценарии подтверждены [успешными тестами](attribution-delivery-verification.md). Известная граница — уже выданный dispatch permit/in-flight HTTP и неоднозначные сетевые ACK: cloud-запрос нельзя гарантированно отменить задним числом. Это отражено в контракте; late completion fenced, автоматического восстановления revoked/terminal work нет. Состояние accepted — ACK Capture API, а не независимая проверка принадлежности well-formed token проекту; staging cloud smoke обязателен перед включением.

Откат: сначала остановить новые workers/отправку, затем согласовать downgrade schema. Очистка персональных данных необратима; down не восстанавливает истёкшие credentials или payload и не используется для повторного запуска старой очереди. Обязательные ссылки/метаданные этапа отражены в runbook; production не изменялась.
