# Архитектурный аудит CoffeePeek

Срез от 14 ноября 2026 года. Проверен текущий worktree на базе `332eec77` с локальными изменениями. Область аудита охватывает границы сервисов, владение данными и межсервисные сообщения Wolverine. Проверены production Compose, зависимости проектов, EF-модели, HTTP-адаптеры, обработчики и их сгенерированные транзакционные адаптеры.

## Границы и владельцы данных

| Сервис | Источник истины | Основные связи |
| --- | --- | --- |
| Gateway | Маршруты и политика публичного HTTP-входа | YARP проверяет JWT, удаляет входящие заголовки идентичности и выставляет доверенные заголовки для сервисов. Собственного бизнес-хранилища нет. |
| Account | `cpaccountdb` — пользователи, роли, сессии, профили, социальные связи и уведомления | Счётчики и рейтинг проецируются из событий. Админская сводка получает данные Shops и Moderation по HTTP и возвращает признаки доступности каждого источника. |
| Shops | `cpshopsdb` — опубликованные кофейни и обжарщики, каталог, меню, чекины, коллекции и полка | `ShopsDbContext` объединяет локальные модули в одну транзакционную границу. Discovery читает данные других модулей для выдачи, а межмодульные записи идут через порты владельца. |
| Moderation | `cpmoderationdb` — заявки, решения, аудит, очередь импорта | Решение передаётся событием. Публичную карточку создаёт Shops. Для проверки города и обжарщика используются HTTP-адаптеры Shops. |
| Media | `cpmediadb` — запись о файле, загрузки и задания на варианты. MinIO хранит байты | Shops хранит бизнес-ссылки на фото и определяет доступ к ним. Media проверяет и выдаёт файлы, а готовность вариантов сообщает событием. |

В просмотренных production-проектах межсервисные зависимости проходят через `CoffeePeek.Contract` и HTTP-адаптеры. Прямых ссылок на чужой `DbContext` не обнаружено. Физическая изоляция полномочий слабее логического разделения баз, см. A1. [Gateway](../../CoffeePeek.Gateway/Extensions/YarpAuthTransforms.cs#L25), [базы в AppHost](../../CoffePeek.AppHost/AppHost.cs#L10), [владение внутри Shops](../shops-module-ownership.md), [агрегация статистики](../../CoffeePeek.Account.Infrastructure/Admin/AdminStatsClient.cs#L24)

```mermaid
flowchart LR
    Client[Клиент] --> Gateway[YARP Gateway]
    Gateway --> Account
    Gateway --> Shops
    Gateway --> Moderation
    Gateway --> Media
    Account --> AccountDb[(cpaccountdb)]
    Shops --> ShopsDb[(cpshopsdb)]
    Moderation --> ModerationDb[(cpmoderationdb)]
    Media --> MediaDb[(cpmediadb)]
    Media --> MinIO[(MinIO)]
    Shops -. исключения авторов .-> Account
    Shops -. привязка и выдача фото .-> Media
    Media -. сверка ссылок и backfill .-> Shops
    Moderation -. справочники .-> Shops
    Account <--> Broker[RabbitMQ / Wolverine]
    Shops <--> Broker
    Moderation <--> Broker
    Media <--> Broker
```

У синхронных зависимостей разная политика отказа. Авторизованная лента при недоступности проверки блокировок Account возвращает `503`. Очистка обложек Media оставляет файл при неопределённом результате сверки с Shops. Админская статистика допускает частичный ответ. Эти решения сохраняют соответственно приватность, данные и доступность сводки. [Проверка блокировок](../../CoffeePeek.Shops.Infrastructure/Account/AccountAuthorVisibilityLookup.cs#L15), [сверка обложки](../../CoffeePeek.MediaService/Services/CollectionCoverCleanup.cs#L28), [сводка](../../CoffeePeek.Account.Infrastructure/Admin/AdminStatsClient.cs#L39)

## Wolverine и обмен событиями

Четыре сервиса включают PostgreSQL persistence, durable inbox, outbox и локальные очереди. Производственный режим использует статические сгенерированные адаптеры. В адаптерах решения Moderation и публикации Shops проверено подключение одного `DbContext` к outbox, затем сохранение и commit либо rollback. Это обеспечивает локальную атомарность. Доставка одного envelope и однократное применение бизнес-операции имеют разные ключи. `NamingSource.FromHandlerType` связывает имена слушателей с CLR-типами обработчиков, а `Solo` рассчитан на один экземпляр сервиса. [Конфигурация](../../CoffeePeek.Shared.Persistence/Extensions/WolverineModule.cs#L38), [адаптер Moderation](../../CoffeePeek.ModerationService/Internal/Generated/WolverineHandlers/UpdateModerationCoffeeShopStatusCommandHandler1234752849.cs#L38), [адаптер Shops](../../CoffeePeek.ShopsService/Internal/Generated/WolverineHandlers/ModerationShopApprovedEventHandler1413519569.cs#L49), [документация Wolverine](https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox)

| Поток | Как применяется | Что важно проверить |
| --- | --- | --- |
| Moderation → Shops и Account | `ModerationShopApprovedEvent` и `ModerationRoasterApprovedEvent` запускают публикацию и независимо обновляют счётчики. Shops проверяет уникальный `ModerationId`. Для кофейни результат возвращается через `ModerationShopApproveCompleteResponse`. | Связь решения с фактической публикацией и восстановление после постоянного отказа, A3. |
| Shops ↔ Moderation | `CheckInModerationRequestedEvent` передаёт снимок, `CheckInModerationDecidedEvent` возвращает решение. Shops применяет его к актуальной ревизии. | Перестановка событий и повторная доставка при обновлении схемы. |
| Shops → Account | `ActivityScoreChanged` хранится по ключу источника и применяет только более новую версию. `CheckinCreatedEvent` отдельно увеличивает счётчик посещений. | Идемпотентность счётчиков по бизнес-ключу, A4. |
| Shops ↔ Media | Shops отправляет события прикрепления и освобождения файлов. `CheckInPhotoVariantsReadyEvent` обновляет проекцию вариантов в Community. | Привязка к подтверждённому объекту и правильному Media ID. Аватары используют отдельный устаревший поток, A2. |
| Account → Shops | `AccountDeletionRequestedV1` запускает удаление полки, её настроек, снимков коллекций и редактируемых коллекций. | Полнота охвата данных и подтверждение завершения, A5. |

[Применение решения по чекину](../../CoffeePeek.Shops.Infrastructure/Consumers/CheckInModerationDecidedHandler.cs#L12), [версионированный рейтинг](../../CoffeePeek.Account.Persistence/Leaderboards/LeaderboardStore.cs#L34), [обработчик вариантов](../../CoffeePeek.Shops.Infrastructure/Consumers/CheckInPhotoVariantsReadyHandler.cs), [цепочка удаления](../../CoffeePeek.ShopsService/Internal/Generated/WolverineHandlers/AccountDeletionRequestedV1Handler716491709.cs#L49)

## Замечания по приоритету

### A1 · P1 · Общая привилегированная учётная запись PostgreSQL

Compose подставляет один `POSTGRES_USER` и пароль во все четыре приложения. При начальной инициализации официальный образ назначает этой роли права суперпользователя. Таким образом, имя базы задаёт точку подключения, а права роли распространяются на весь кластер. Кроме того, Account и Moderation получают корневые реквизиты MinIO. Account использует его настройки для формирования URL аватаров. [Compose PostgreSQL](../../deploy/docker-compose.yml#L68), [Account](../../deploy/docker-compose.yml#L242), [Shops](../../deploy/docker-compose.yml#L309), [Moderation](../../deploy/docker-compose.yml#L342), [Media](../../deploy/docker-compose.yml#L393), [провайдер URL](../../CoffeePeek.Account.Infrastructure/Media/MediaUrlProvider.cs#L9), [документация образа](https://github.com/docker-library/docs/blob/master/postgres/README.md#postgres_user)

Ввести роли приложения и мигратора для каждой базы. Приложению выдать доступ к его таблицам и хранилищу Wolverine. Отдельно проверить запуск и создание ресурсов Wolverine с ограниченными правами. Убрать из Account и Moderation неиспользуемые ключи MinIO. На временном окружении проверить, что каждая роль работает со своим хранилищем, а PostgreSQL отказывает ей в подключении к чужим базам.

### A2 · P1 · Запрос URL загрузки меняет аватар до появления файла

Media сохраняет `PhotoMetadata.Pending` и публикует `PhotoUploadedEvent` при выдаче presigned URL. Account применяет событие как готовый аватар. Прерванная загрузка оставляет профиль со ссылкой на отсутствующий объект, а поздняя доставка старого события может перезаписать новый выбор. При `PATCH` Account также принимает метаданные без сверки с Media и создаёт собственный UUID. `PhotoReplacedEvent.OldPhotoId` берётся из этой локальной записи, тогда как Media ищет по своему UUID. Для аватаров, созданных по этим путям, очистка старого файла по этому событию не находит объект. [Выдача URL](../../CoffeePeek.MediaService/Handlers/GenerateAvatarUploadHandler.cs#L24), [обработчик Account](../../CoffeePeek.Account.Infrastructure/Consumers/UserPhotoUploadedHandler.cs#L14), [замена](../../CoffeePeek.Account.Application/Features/User/UpdateUserProfile/UpdateAvatar/UpdateProfileAvatarRequestHandler.cs#L21), [создание локального ID](../../CoffeePeek.Account.Domain/Entities/PhotoMetadata.cs#L23), [очистка Media](../../CoffeePeek.MediaService/Consumers/PhotoReplacedHandler.cs#L12)

Оставить Media владельцем подтверждения загрузки, а Account — владельцем выбора аватара. Переиспользовать подход с claim, проверкой байтов и стабильным Media ID. Привязку применять по ревизии либо по явной команде выбора. Проверить незавершённую загрузку, перестановку двух замен, повтор события и освобождение предыдущего файла.

**Исправлено в рабочей ветке.** Account применяет выбор только после подтверждения Media и хранит Media ID. Удаление предыдущего объекта запускает `AvatarReplacedEvent` из outbox Account. События выдачи ссылки больше не меняют профиль. Тесты с PostgreSQL и локальными очередями Wolverine покрывают повторную доставку и обратный порядок двух замен. [Контракт аватаров](../api/profiles.md#замена-аватара)

### A3 · P1 · Решение модератора и результат публикации расходятся при отказе

Moderation фиксирует `Approved` до создания карточки. Повторный approve уже одобренной кофейни не отправляет событие. До обработки ответа `ShopId` остаётся пустым. Для обжарщика в просмотренном потоке потребитель Shops завершает работу без обратного события о создании. Account получает исходное одобрение по отдельной очереди и может начислить вклад, пока публикация задержана или сообщение находится в DLQ. Outbox защищает отправку после локального commit, а постоянный отказ потребителя оставляет незавершённую бизнес-операцию. [Решение Moderation](../../CoffeePeek.Moderation.Application/Features/Shop/UpdateModerationShopStatus/UpdateModerationCoffeeShopStatusHandler.cs#L32), [повтор approve](../../CoffeePeek.Moderation.Domain/Aggregates/ModerationShopAggregate/ModerationShop.Actions.cs#L209), [подтверждение кофейни](../../CoffeePeek.Moderation.Infrastructure/Consumers/ModerationShopApproveCompleteHandler.cs#L13), [обжарщик](../../CoffeePeek.Shops.Infrastructure/Consumers/ModerationRoasterApproveHandler.cs#L11), [счётчик Account](../../CoffeePeek.Account.Infrastructure/Consumers/ModerationShopApprovedAccountHandler.cs#L13)

Отразить отдельно решение и состояние публикации с корреляцией по ID заявки. Добавить подтверждение успеха и наблюдаемый постоянный отказ, а для зависших заявок — сверку и безопасное восстановление. Если счётчики профиля означают опубликованные объекты, начислять вклад по факту commit в Shops. Сохранить совместимость очередей и текущих событий на время перехода.

### A4 · P2 · Счётчики Account зависят от уникальности envelope

`CheckinCreatedHandler` и `ModerationShopApprovedAccountHandler` читают пользователя, увеличивают значение в памяти и сохраняют его. `CheckInId` и `Shop.Id` не используются для дедупликации. Replay с новым envelope ID даёт повторный эффект. Параллельные операции по одному счётчику также могут сохранить одинаковое новое значение, поскольку у счётчиков отсутствует проверка версии. У `RoasterContributionStore` уже есть подходящий шаблон с уникальной записью вклада и атомарным `UPDATE`. [Чекины](../../CoffeePeek.Account.Infrastructure/Consumers/CheckinCreatedHandler.cs#L9), [кофейни](../../CoffeePeek.Account.Infrastructure/Consumers/ModerationShopApprovedAccountHandler.cs#L20), [маппинг счётчиков](../../CoffeePeek.Account.Persistence/Configuration/UserConfiguration.cs#L58), [атомарный вклад](../../CoffeePeek.Account.Persistence/Profiles/RoasterContributionStore.cs#L15)

Использовать уникальный бизнес-ключ каждого вклада и атомарное обновление в той же транзакции. При переходе определить границу для старых событий и существующих счётчиков. Добавить PostgreSQL-проверки повторной доставки с новым ID и двух разных событий для одного пользователя.

**Исправлено в рабочей ветке.** `UserContributionStore` записывает `CheckInId` либо ID заявки в `UserContributionCredits` и увеличивает счётчик одним SQL-запросом. Проверки с PostgreSQL покрывают повтор и параллельные события. Для событий старше миграции записей нет.

### A5 · P2 · Очистка после удаления аккаунта покрывает часть данных Shops

Account физически удаляет пользователя и ставит событие в outbox. Сгенерированный обработчик Shops удаляет полку, настройку видимости и оба вида коллекций. Очистки строк `DiscoveryFavorites` по владельцу в этой цепочке нет. Публичная коллекция продолжает открываться по ID до применения события, так как её чтение проверяет локальное состояние коллекции. Это окно eventual consistency и пробел в перечне очищаемых данных. Требования к хранению исторических чекинов и записей модерации следует утвердить отдельно. [Подтверждение удаления](../../CoffeePeek.Account.Application/Features/User/DeleteUser/ConfirmAccountDeletionHandler.cs#L68), [подписчики Shops](../../CoffeePeek.ShopsService/Internal/Generated/WolverineHandlers/AccountDeletionRequestedV1Handler716491709.cs#L53), [удаление коллекций](../../CoffeePeek.Shops.Persistance/Discovery/SavedCollectionsStore.Writes.cs#L95), [публичное чтение](../../CoffeePeek.ShopsService/Controllers/FavoriteCollectionsController.cs#L23)

Зафиксировать перечень данных и владельца очистки для каждого сервиса, а также допустимое время до исчезновения публичных ссылок. Добавить очистку личного избранного и наблюдаемое завершение по ID запроса. Проверить задержку очереди и повторное применение сообщения.

### A6 · P2 · Смена обработчика требует проверки очередей и wire-совместимости

Есть тесты CLR-имён отдельных контрактов и сгенерированных адаптеров. Имена очередей задаются соглашением от типа обработчика. Поэтому переименование потребителя и изменение идентичности сообщения надо проверять как изменения маршрута. Для Shops уже есть fault-gate, метрики и выборочный replay. Сопоставимый артефакт с маршрутами, ключами идемпотентности и условиями replay для всех четырёх сервисов в проверенных материалах отсутствует. [Тест контрактов](../../CoffeePeek.ShopsService.Tests/ShopsCompatibilityContractTests.cs#L65), [правила совместимости](../shops-contract-compatibility.md), [fault-gate](../shops-fault-gate.md), [runbook Shops](../shops-operations-runbook.md)

Снять карту bindings из тестового RabbitMQ для установленной версии, проверять критические маршруты и старые envelopes в CI. Для каждого потока фиксировать business key, стратегию replay и метрику незавершённых операций. Перед переименованием определить период совместной работы или опустошить старую очередь. Отдельно проверить режим durability перед появлением второй реплики.

## Предложения для ADR

| Решение на согласование | Компромисс и критерий приёмки |
| --- | --- |
| Сохранить четыре базы на одном PostgreSQL с ролями по владельцам | Отдельные кластеры улучшили бы изоляцию отказов и усложнили бы бэкапы, мониторинг и сопровождение. Роли на общем кластере закрывают текущий пробел полномочий. Общий отказ PostgreSQL остаётся общей зависимостью. |
| Сохранить асинхронную публикацию через outbox и хранить её результат отдельно | Синхронный вызов Shops повысил бы связанность и сохранил бы риск неопределённого результата при сетевом сбое. Состояние публикации и сверка добавляют работу, зато зависшие заявки видны и восстанавливаемы по ID. |
| Хранить привязку профиля в Account, объект и подтверждение загрузки в Media | Проверка объекта добавляет сетевой шаг в момент выбора аватара. В случае отказа Media профиль продолжает показывать предыдущий подтверждённый аватар. |

## Проверки и ограничения

- Release-сборка прошла. В целевом наборе прошли 55 тестов архитектуры, контрактов, потребителей и статических адаптеров. В этом прогоне восемь PostgreSQL-тестов были пропущены, затем все восемь прошли на временном PostgreSQL 17 вместе с пятью тестами Shops на транзакции и outbox.
- Работающий RabbitMQ, production ACL и фактические DLQ не инспектировались. Точные имена очередей, задержки доставки, доступность и поведение нескольких реплик остаются предметом отдельной runtime-проверки. Выводы о сценариях отказа в A2–A5 основаны на коде и конфигурации.
