# ShopsService: карта владения данными и контрактов (P03)

Дополнение от 27 декабря 2026: под владельцем Loyalty добавлена `LoyaltyVisits` —
напитки, которые гость подтвердил после скана QR кофейни. Публикация чекина в неё
не пишет и от неё не зависит. [Протокол скана и штампа](loyalty-visits.md).

BE-04 добавляет под владельцем Loyalty `LoyaltyPresentations`. Выдача и
привязка QR меняют только данные Loyalty; проверка и просмотр результата ничего
не начисляют и не списывают. [Границы QR и проверок](loyalty-presentations.md).

BE-03 добавляет под владельцем Loyalty `LoyaltyProgramDrafts`, `LoyaltyRulePoints`
и `LoyaltyCampaignPoints`. Menus-owned `LoyaltyDrinkEligibility` проверяет и
блокирует definitions для публикации; Shops-owned `LoyaltyShopDirectory` возвращает
только публичные сведения о точках. Межмодульных записей нет.
[Протокол программ/кошелька и evidence](loyalty-programs.md).

BE-02 добавляет под владельцем Loyalty `LoyaltyStaffInvitations`,
`LoyaltyInvitationPoints`, `LoyaltyStaffGrants`, `LoyaltyGrantPoints`.
Shops-owned `LoyaltyShopAccess` предоставляет read/lock контекст текущего владения;
Loyalty не получает tracked shop и не меняет чужие таблицы.
[Протокол доступа и evidence](loyalty-access.md).

Дополнение от 12 декабря 2026 (BE-01): модуль **Loyalty** владеет 14 новыми
`Loyalty*` таблицами: Businesses, Points, Programs, RuleVersions, Memberships,
Campaigns, Orders, OrderSnapshots, Coupons, LedgerEntries, PaperTransfers,
CouponRestorations, ReviewCases и OperationReceipts. Полные физические имена
перечислены в [Loyalty foundation](loyalty-foundation.md) и table-owner тесте.
Общий `ShopsDbContext` остаётся transaction/migration boundary; Loyalty не пишет
таблицы Account, Shops или Menus. Runtime writers и staff authorization — следующие
срезы; эта миграция сама их не добавляет.

Дополнение от 10 декабря 2026 (#390–391): `CoffeePhotoCutouts` принадлежит CoffeeCatalog и хранит
read-проекцию результатов Media по `(MediaPhotoId, RecipeVersion)`, независимо от привязки к товару.
Единственный writer — `ICoffeeCutoutProjection`; Media публикует результат через durable outbox,
а consumer передаёт его этому порту. Инвентаризация для backfill — read-only `ICoffeeCutoutCandidates`.
Очередь/статусы обработки/прогоны находятся в собственной БД Media; cross-database writes отсутствуют.

Дополнение от 28 октября 2026: `BusinessOwnershipClaims` и `BusinessOwnershipChanges` принадлежат Shops.
Одобрение заявки, назначение владельца, аудит и outbox сохраняются в одной транзакции `ShopsDbContext`.
Изменение владельца обжарщика выполняется через `IRoasterOwnershipWriter` модуля CoffeeCatalog;
`Roasters.OwnerUserId` и `Roasters.ProfileRevision` принадлежат CoffeeCatalog. Доступ owner API определяется
текущей привязкой пользователя, а не историческим статусом заявки. Контракты: [API владения](business-ownership-api.md).

Срез реализации: 9 октября 2026 года, PR #340. Владельцы записи реализованы через модульные порты; оба architecture baseline пусты. Утверждённые бизнес-решения перечислены в [P02](shops-architecture-decisions.md). Папка, namespace и общий `ShopsDbContext` сами по себе не определяют владение.

Сверены 45 уникальных имён `ToTable` в [EF model snapshot](../CoffeePeek.Shops.Persistance/Migrations/ShopsDbContextModelSnapshot.cs) и три physical public-address таблицы из [миграции registry](../CoffeePeek.Shops.Persistance/Migrations/20260927112559_AddPublicAddressRegistries.cs) и [миграции audit](../CoffeePeek.Shops.Persistance/Migrations/20260928072406_AddPublicAddressAudit.cs). `ShopSchedule`/`ShopScheduleInterval` — отдельные таблицы owned-типов. Wolverine inbox/outbox и инфраструктурные таблицы не перечислены: ими владеет техническая инфраструктура, а не один из бизнес-модулей. Миграции остаются последовательными под единым владельцем `ShopsDbContextModelSnapshot`.

## Целевая зависимость модулей

```mermaid
flowchart LR
  Host[Host / HTTP / Wolverine adapters] --> Shops
  Host --> Menus
  Host --> Community
  Host --> CoffeeCatalog
  Host --> Discovery
  Host --> AppDistribution
  Host --> Shelf
  Shelf -->|published product read| CoffeeCatalog
  Shops -->|identity/active roaster port| CoffeeCatalog
  Menus -->|shop existence + optional price-range command| Shops
  Community -->|shop identity/public state port| Shops
  Discovery -->|read projections only| Read[(read-only SQL joins)]
  Read --> Shops
  Read --> Menus
  Read --> Community
  Read --> CoffeeCatalog
  Shops --> Addresses[PublicAddresses technical component]
  CoffeeCatalog --> Addresses
  Discovery --> Addresses
```

Стрелка означает вызов прикладного порта или разрешённое чтение проекции, **не прямую ссылку на реализацию репозитория/запись чужой таблицы**. Для устранения циклов `Shops → CoffeeCatalog` и `Menus → Shops` интерфейсы и данные-проекции размещаются у потребителя либо в узком контрактах, а composition root связывает адаптеры. Единый `DbContext` остаётся техническим transaction/snapshot boundary; architecture tests проверяют фактическое право записи, а не только namespace.

## Таблицы: один целевой владелец записи

| Владелец | Таблицы из EF snapshot | Право записи и замечание |
| --- | --- | --- |
| **Shops** | `Shops`, `Cities`, `CoffeeZones`, `CoffeeZoneMembershipOverrides`, `ShopSchedule`, `ShopScheduleInterval`, `ShopPhotos`, `AppliedShopChangeRequests` | Профиль, география, галерея профиля, учёт применённого изменения. Старые canonical photo строки оставлены для перехода; новые посещения в эту таблицу не пишут. |
| **Shops** | `ShopCoffeeShelfChangeReceipts` | Идемпотентный итог применения предложения, включая причину отказа. Запись в одной транзакции с изменением остатков точки. |
| **Shops** | `ShopCoffeeShelfItems` | Наличие пачки по точке, товару и весу. Прямые изменения требуют `If-Match` на `ProfileRevision`; предложения проходят отдельную проверку версии и модерацию. `CoffeeProducts`, `CoffeeProductSources` и `CoffeeVariants` читаются для проверки опубликованной фасовки, без записи в каталог или подмены цены. Личные `ShelfBags` не используются. |
| **Shops** | `BrewMethods`, `CoffeeBeans`, `EquipmentCategories`, `Equipments`, `ShopTags`, `CoffeeShopTags`, `CoffeeShopBrewMethods`, `CoffeeShopCoffeeBeans`, `CoffeeShopEquipments`, `CoffeeShopRoasters` | Справочники свойств кофейни и **назначения**. Сущность `Roaster` принадлежит CoffeeCatalog; `CoffeeShopRoasters` — Shops. `CoffeeShopEquipments` отображает сущность назначения `ShopEquipment`; per-shop/category primary защищён unique index и FK. |
| **Menus** | `CoffeeDrinkDefinitions`, `ShopMenus`, `ShopMenuItems`, `ShopMenuPhotos`, `MenuOcrJobs` | Напитки и меню, включая ссылки на файлы Media и OCR lifecycle. `MenuOcrJobs` хранит задания OCR под тем же владельцем. |
| **Community** | `CheckIns`, `CheckInPhotos`, `CheckInPhotoVariantManifests`, `CheckInHelpfulVotes`, `ReviewReports`, `AuthorNameVersions` | Посещения, публичность, голоса, жалобы. `AuthorNameVersions` хранит время последнего применённого переименования автора: более старое событие имя не меняет. Фото посещения принадлежат Community и сохраняются в `CheckInPhotos`. `CheckInPhotoVariantManifests` — проекция готовых размеров от Media; её применение не изменяет content revision. |
| **CoffeeCatalog** | `Roasters`, `RoasterPhotos`, `RoasterTags`, `RoasterTagAssignments`, `CoffeeProducts`, `CoffeeProductCountries`, `CoffeeProductSources`, `CoffeeProductPhotos`, `CoffeeVariants`, `CoffeeImportRuns`, `CoffeeFilterValues`, `Countries` | Обжарщик и его профиль, товары, предложения, импорт и классификация. Нынешний namespace `CoffeeShopAggregate.Entities.Roaster` не меняет владельца. `DiscoveryClassificationStore` пишет `CoffeeFilterValues`, поэтому это каталог, несмотря на имя. |
| **Discovery** | `DiscoveryFavorites`, `FavoriteCollections`, `FavoriteCollectionItems`, `SavedCollections`, `SavedCollectionItems`, `SavedCollectionPreferences`, `SavedCollectionCoverUses` | Частное глобальное избранное, неизменяемые опубликованные snapshots и отдельная редактируемая owner-библиотека с явной публичностью и одной opt-in подборкой в профиле. Поиск, карта, фасеты — read model; запись исходных Shops/Menus/Community/Catalog таблиц через Discovery запрещена. |
| **Discovery** | `WantToTryShops` | Личный список кофеен «хочу попробовать», отдельный от избранного и подборок. Наружу через Account отдаётся только число доступных кофеен. |
| **Discovery** | `EditorialCollections`, `EditorialCollectionRevisions`, `EditorialCollectionRevisionItems`, `EditorialCollectionAudits`, `EditorialCollectionOperations` | Редакционные подборки CoffeePeek: сервисная identity, неизменяемые сохранённые документы и ручной порядок кофеен, отдельный указатель публикации, аудит и receipts идемпотентности. Модератор — автор аудита, не владелец; удаление аккаунта не удаляет подборку или её медиа. Чтение актуальных Shops/Community данных выполняется пакетной проекцией без записи в исходные таблицы. |
| **Shelf** | `ShelfBags`, `ShelfProfilePreferences` | Личная полка пакетов кофе и owner-only архив. По умолчанию в профиле публична ограниченная проекция текущих `OnShelf` карточек; владелец может скрыть её явным `IsVisible=false`. Проверяются доступ к автору и защищённые фото. Архив и личные поля публично не выдаются. Позиции `OnShelf` непрерывны 0…n-1, не более 200; запись и настройки видимости сериализуются transaction-scoped advisory lock владельца. Каталог читается только для snapshot названия, обжарщика и текущего slug; байты карточки принадлежат Media. Полка не участвует в ленте, голосах и жалобах Community; это запись пользователя, а не read model Discovery. |
| **AccountDeletion** | `DeletedAccounts` | Техническая таблица: постоянная отметка об удалённом аккаунте (`UserId`, время), без внешних ключей. Её ставят обработчики `AccountDeletionRequestedV1` для избранного, подборок, полки, Loyalty и Attribution под advisory lock владельца. Записи этих данных проверяют отметку под тем же lock, поэтому запрос, принятый до удаления, либо попадает под очистку, либо получает `409 ACCOUNT_DELETED`. Loyalty берёт lock человека раньше строки кафе, Attribution — lock аккаунта раньше остальных. |
| **AppDistribution** | `AndroidReleases`, `AppDistributionSettings`, `AppDistributionAuditLogs`, `AppDownloadRedirectEvents` | Релизы, каналы, политика версий и учёт redirect. Запросы версий/настроек теперь читают default без создания строки. Redirect URL вычисляется чтением, после чего HTTP adapter отдельно отправляет команду необязательной аналитики; сбой постановки команды логируется и не отменяет redirect. События redirect удаляются ежедневно после настраиваемых 90 дней хранения. |
| **Attribution** | `AcquisitionPublishers`, `AcquisitionCampaigns`, `AcquisitionLinks`, `AcquisitionShares`, `AttributionObservers`, `AttributionClicks`, `AttributionTouches`, `AttributionInstallations`, `AccountAttributions`, `AttributionConversionSnapshots`, `AttributionOutbox`, `AttributionIdempotency`, `AttributionAudit` | Реестр ссылок, разрешённые наблюдения и связи с аккаунтами. Единственный writer — `IAttributionStore`; Account предоставляет только проверенный read port настройки аналитики. Подробности: [серверное ядро](attribution-core.md). |
| **PublicAddresses (технический компонент)** | `CoffeeShopPublicAddresses`, `RoasterPublicAddresses`, `PublicAddressAudit` | Единственный технический writer registry/history. Логическое право переименовать slug у владельца `Shops` или `CoffeeCatalog`; изменение его основной таблицы и registry — одна транзакция. Для City/Zone/Bean/Equipment/BrewMethod/ShopTag/CoffeeProduct slug живёт в owner row, отдельной registry таблицы нет. |

AddAttributionCore добавляет 13 таблиц модуля Attribution. Полный актуальный список имён проверяется `TableOwnershipTests`; legacy public-address registry/audit таблицы остаются в исторических миграциях. Таблица может содержать FK на другой модуль; FK не передаёт владельцу целевой таблицы право изменять чужую строку. `Shops.Location.CityId` защищён Restrict FK к `Cities`; old-data preflight и concurrent delete проверены PostgreSQL gate. `ShopMenus.CoffeeShopId`, `CheckIns.ShopId`, `CoffeeProducts.RoasterId` — ссылки между агрегатами, а не единый агрегат. [Контекст и mapping](../CoffeePeek.Shops.Persistance/Configuration/ShopsDbContext.cs), [меню](../CoffeePeek.Shops.Persistance/Configuration/ShopMenuConfiguration.cs), [каталог](../CoffeePeek.Shops.Persistance/Configuration/CoffeeCatalogConfiguration.cs).

### Особый случай `ShopPhotos`

`CheckInPhoto` и `CheckInPhotos` теперь принадлежат Community; галерея профиля использует `ShopPhoto` и `ShopPhotos`. Старые canonical строки сохранены с прежним FK для совместимого чтения. UUID/Media binding/HTTP DTO не меняются. Миграция делает preflight и backfill без удаления данных; одновременно работающие старый и новый writers запрещены. Репетиция перехода и условия отката описаны в [P18/P29 runbook](shops-community-photo-transition.md).

### Особый случай публичного адреса

[PublicAddressService](../CoffeePeek.Shops.Persistance/PublicAddresses/PublicAddressService.cs) и EF allocation сохраняют проверку уникальности, кандидатов и общую локальную транзакцию. Изменение сущности проходит через `IPublicAddressOwnerWriter` в Application: router проверяет expected revision и передаёт операцию `ShopPublicAddressWriter` либо `CoffeeCatalogPublicAddressWriter`. Каждый writer допускает только свои типы и вызывает конкретный доменный mutator; чужой owner отвергается. В `ShopsDbContext` используется тот же порт, поэтому автоматическая allocation, rename и backfill не создают отдельного bypass. Старые owner-column slug/revision и URL semantics сохраняются; registry/history не добавляются этим срезом.

## Операции записи: назначенный прикладной владелец

Имена ниже перечисляют обнаруженные команды/consumers и прямые записи в host. Физическое расположение пока не всегда совпадает с целевой границей. Перенос namespace/type Wolverine сообщений возможен только по P27 с проверкой очередей и сериализации. [Generated registry](../CoffeePeek.ShopsService/Internal/Generated/WolverineHandlers/GeneratedHandlerRegistry.cs) служит контрольным перечнем, но query с побочным эффектом и прямой host вызов также учитываются.

| Владелец | Входы/handlers текущего кода | Что записывают или координируют |
| --- | --- | --- |
| **Shops** | `CreateCity`, `UpdateCity`, `DeleteCity`; `CreateCoffeeZone`, `UpdateCoffeeZone`, `SetCoffeeZoneStatus`, `SetCoffeeZoneMembershipOverride`, `DeleteCoffeeZoneMembershipOverride` | Города, зоны, overrides; `GenerateCoffeeZoneCandidatesQuery` только вычисляет предложения. |
| **Shops** | `CreateEquipment`, `UpdateEquipment`, `DeleteEquipment`; `CreateCoffeeBean`, `UpdateCoffeeBean`, `DeleteCoffeeBean`; `CreateBrewMethod`, `UpdateBrewMethod`, `DeleteBrewMethod`; `CreateShopTag`, `UpdateShopTag`, `DeactivateShopTag`; `SetShopTags` | Справочники и назначения магазина. В текущем коде CRUD может физически удалять связанные справочники; политика P02/P09 нужна до смены поведения. |
| **Shops** | `UpdateAdminCoffeeShop`, `UpdateOwnerCoffeeShop`, `SetAdminCoffeeShopFocus`, `SetAdminCoffeeShopVisibility`, `AssignCoffeeShopOwner`, `ReorderAdminCoffeeShopPhotos`, `ReorderOwnerCoffeeShopPhotos`, `AddPublishedShopPhotos`, `RemovePublishedShopPhotos` | Профиль и галерея. Оба admin/owner входа вызывают один сценарий/инвариант Shops; исправленная защита от частичного сохранения остаётся. |
| **Shops** | `ModerationShopApproveHandler` (`ModerationShopApprovedEvent`), `CreateAdminCoffeeShopHandler`, `ShopChangeRequestApprovedHandler` (`ShopChangeRequestApprovedV1`) | Приём входящего события → Shops application use case; модерация не получает независимый writer в Shops таблицы. `AppliedShopChangeRequests` принадлежит Shops. Если событие несёт меню, Shops координирует вызов Menus порта в общей транзакции. |
| **Menus** | `CreateCatalogDrink`, `UpdateCatalogDrink`; `AttachAdminShopMenuPhotos`, `ParseAdminShopMenu`, `RemoveAdminShopMenuPhotos`, `UpdateAdminShopMenu`; `ParseMenuRequestedEventHandler`, `ApplyShopMenuSnapshotEventHandler`; `ParseMenuPhotosCommand` | Определения напитков, ручное меню, OCR request/result. `ParseMenuPhotosCommand` сам по себе внешний parse/read без DB writer, но его результат влияет на Menus. `ApplyShopMenuSnapshotEvent` не должен менять Shops напрямую: applySuggestedPriceRange передаётся через порт Shops в одной транзакции. |
| **Community** | `CreateUnifiedCheckIn`, `UpdateUnifiedCheckIn`, `ChangeUnifiedCheckInVisibility`, `DeleteUnifiedCheckIn`, `SetCheckInHelpful`, `SubmitReviewReport`, `ResolveReviewReport`; `CheckInModerationDecidedEventHandler`, `CheckInPhotoVariantsReadyHandler`, `UserNameChangedEventHandler` | Посещения, голоса, жалобы, публичность и имя автора; фото посещений записываются только в `CheckInPhotos`. `CheckInCacheInvalidationRequestedHandler` — технический исполнитель post-commit эффекта Community, не writer бизнес-таблиц. |
| **CoffeeCatalog** | `CreateRoaster`, `UpdateRoaster`, `DeleteRoaster`, `ModerationRoasterApproveHandler` (`ModerationRoasterApprovedEvent`); `CreateRoasterTag`, `EditRoasterTag`, `SetRoasterTags`; `CreateCoffee`, `EditCoffee`, `ArchiveCoffee`, `ImportCoffeeSnapshot` | Профиль обжарщика, теги, товары, импорт. `CoffeeCatalogStore.ImportAsync` пока содержит бизнес-координацию и транзакцию в Persistence; P20/P21 перенесут её к владельцу. |
| **CoffeeCatalog** | `RecordCoffeeImportFailureCommand`; `CreateCoffeeFilterValue`, `EditCoffeeFilterValue`, `DeactivateCoffeeFilterValue`, `EditCoffeeClassification`, `EditCoffeeVariantClassification` | `CoffeeImportRuns` и классификация записываются через application commands в Wolverine EF/outbox-транзакции. Ранний flush сохраняет mapping конкурентных ошибок и формирование ответа. |
| **Discovery** | `SetDiscoveryFavoriteCommand` (PUT/DELETE), `DeleteAccountFavoritesHandler` (`AccountDeletionRequestedV1`) | `DiscoveryFavorites`; для `coffee_shop` и `roaster` `SetDiscoveryFavoriteCommand` также меняет подборки владельца (`SavedCollections`, `SavedCollectionItems`), для `drink` — нет. При удалении аккаунта подборки удаляет отдельный `DeleteAccountSavedCollectionsHandler`; [store](../CoffeePeek.Shops.Persistance/Discovery/DiscoveryFavoritesStore.cs) выполняет flush внутри Wolverine-транзакции для обработки конкурентного idempotent PUT через EF savepoint. `DiscoveryQueryStore` и map/facets/search — read-only adapters через разрешённые joins. |
| **Discovery** | `SetWantToTryCommand` (PUT/DELETE), `DeleteAccountWantToTryHandler` (`AccountDeletionRequestedV1`), `WantToTryShopVisitedHandler` (локальное durable-сообщение `WantToTryShopVisited` от Community после создания чекина) | Только `WantToTryShops`; [store](../CoffeePeek.Shops.Persistance/Discovery/WantToTryStore.cs) берёт ту же блокировку владельца, что и подборки, поэтому параллельные PUT идемпотентны, а запись после удаления аккаунта отклоняется. |
| **Discovery** | `CreateFavoriteCollectionCommand`, `RevokeFavoriteCollectionCommand`, `AccountDeletionRequestedV1` | Только `FavoriteCollections` и `FavoriteCollectionItems`; создание проверяет текущее избранное, публичное чтение проецирует актуальные опубликованные карточки. Удаление аккаунта удаляет его подборки, повторная доставка события безопасна. |
| **Discovery** | `CreateSavedCollectionCommand`, `UpdateSavedCollectionCommand`, `ReplaceSavedCollectionItemsCommand`, `SetSavedCollectionMembershipCommand`, `SetFeaturedCollectionCommand`, `DeleteSavedCollectionCommand`, `DeleteAccountSavedCollectionsHandler` | Только четыре `Saved*` таблицы, независимо от snapshot/global favorites. Владелец сериализует writes своей транзакцией; cover attach/release публикуются через outbox. Media владеет приватными байтами, purpose binding и bounded orphan cleanup. |
| **Discovery** | `CreateEditorialCollectionCommand`, `SaveEditorialCollectionCommand`, `PublishEditorialCollectionCommand`, `HideEditorialCollectionCommand`, `ShowEditorialCollectionCommand` | Только пять `Editorial*` таблиц. Команды, immutable revision, указатель публикации, audit и request receipt сохраняются в общей Wolverine EF/outbox-транзакции с advisory locks. Media claim выполняется через `IEditorialCollectionCoverStore`; attach публикуется через outbox. Любая сохранённая ревизия удерживает обложку независимо от статуса публикации и жизни сотрудника. Контракт: [редакционные подборки](editorial-collections-api.md). |
| **Shelf** | `CreateShelfBag`, `UpdateShelfBag`, `ReorderShelf`, `FinishShelfBag`, `RestoreShelfBag`, `DeleteShelfBag`, `SetShelfProfileVisibility`; `DeleteAccountShelfHandler` и `DeleteShelfProfilePreferenceHandler` (`AccountDeletionRequestedV1`) | `ShelfBags` и `ShelfProfilePreferences`; замена и удаление карточки публикуют `ShelfBagPhotoReleasedEvent` в Media через outbox. `ShelfQueries` сохраняет owner-only чтение полки, архива и карточек. `ShelfProfileStore` владеет настройкой видимости (по умолчанию `true`) и ограниченной публичной проекцией; контроллер проверяет видимость профиля и неизменность автора до и после асинхронного чтения. |
| **AppDistribution** | `UpdateGooglePlayDownload`, `UpdateAndroidApkChannel`, `UpdateAppStoreDownload`, `UpdateAppVersionPolicy`, `CreateAndroidRelease`, `PublishAndroidRelease`; `GetAppDownloadRedirectQuery`, `GetPublicAppDownloadsQuery`, `GetAppVersionQuery`, `GetAdminAppDownloadsQuery` | Settings, releases, audit и redirect events. Все четыре `Get*` вызывают `GetOrCreateSettingsAsync`; redirect ещё сохраняет event. Убрать скрытую запись из чтения или классифицировать как write use case по P26. |
| **PublicAddresses** | `ChangePublicAddressCommand`, `BackfillPublicAddressesCommand`; автоматический `PublicAddressWriter` при `SaveChanges` | Initialize/rename/backfill проходят Wolverine; технический savepoint/advisory lock не коммитит внешнюю транзакцию. Перенос изменения owner row к Shops/CoffeeCatalog ещё нужен для закрытия межмодульного baseline. |

Полный поиск входов: [Features](../CoffeePeek.Shops.Application/Features), [Consumers](../CoffeePeek.Shops.Infrastructure/Consumers), [Controllers](../CoffeePeek.ShopsService/Controllers). Реестр P01/P28 и contract/generated-handler suites сверяют таблицу с зарегистрированными Wolverine handlers и маршрутами; generated-файлы руками не править. Прочие чтения `Get*`/`Search*` опущены; `GenerateCoffeeZoneCandidatesQuery` явно не записывает.

## Узкие межмодульные порты

Имена портов ниже обозначают **ответственность**, а не требование создать классы с такими точными именами. Порт должен возвращать DTO/идентификатор/результат, а не tracked EF entity другого модуля. Потребитель не получает чужой `DbSet`.

| Потребитель → владелец | Нужный контракт | Условие |
| --- | --- | --- |
| Menus → Shops | `GetShopWriteContext(shopId, actor)` (существование/владелец/статус), `ApplySuggestedPriceRange(shopId, range, expectedRevision)` | При admin menu + price-range один координатор Menus и один transaction boundary. |
| Community → Shops | `GetVisitTarget(shopId)` (доступность и публичный идентификатор) | CheckIn хранит `ShopId`, не правит `Shops`. Удаление магазина не должно молча обойти историю посещений. |
| Shops → CoffeeCatalog | `ResolveRoasters(ids)` (существование/активность/slug); затем Shops меняет только `CoffeeShopRoasters` | Каталог не меняет назначение обжарщика кофейне. |
| Menus/Community/Discovery → CoffeeCatalog | Активные drink definitions, roaster/product/classification read DTO | `CoffeeDrinkDefinitions` остаётся Menus; каталог кофе не владеет меню. |
| Shelf → CoffeeCatalog | `IShelfCatalogLookup`: опубликованный товар по slug (id, название, обжарщик) и текущие slug по id | Только `AsNoTracking`; переименование товара не переписывает snapshot `ShelfBags.Name`. |
| Discovery → Shops/Menus/Community/CoffeeCatalog | Специализированные read projections: опубликованная кофейня, предложение меню, публичная видимость/посещение, кофе и фасеты | Read adapter вправе SQL join чужих таблиц без tracking/SaveChanges. Правило видимости принадлежит Community; Discovery использует его контрактные примеры. |
| Owner module → PublicAddresses | Reserve/prepare/commit address and audit, resolve slug | Только технический компонент пишет registry/history; owner утверждает изменение своего slug. |
| Shops/Menus/Community/CoffeeCatalog/Shelf/Discovery → Media | Claim/lookup/photo identity по контракту Media | Media владеет файлом; модуль владеет назначением ссылки `StorageKey/MediaPhotoId`. HTTP reservation не является частью PG transaction; retry/compensation отдельно в P17. |
| Shops/Community → Moderation | Входящее решение с `submissionId`, revision, sequence и внешним event ID | Адаптер сообщения тонкий; соответствующий модуль применяет свой агрегат и business idempotency. |

`CoffeeCatalog → Menus` не нужен для изменения coffee product; совпадение слова «кофе» не создаёт общий агрегат. `AppDistribution` не зависит от остальных бизнес-модулей. Shared libraries остаются для технических примитивов, а не для универсального доступа к Shops DB.

## Разрешённые атомарные сценарии и исключения

1. **Menus + Shops.** `UpdateAdminShopMenu` с `ApplySuggestedPriceRange=true` меняет меню и price range кофейни; Menus координирует через Shops port, один EF transaction/commit. Если запись профиля конфликтует, всё меню откатывается. OCR без явного флага не меняет price range.
2. **Shops + Menus при публикации.** Входящий moderation snapshot может создать кофейню и начальное меню; Shops координирует Menus port в той же транзакции либо оформляет двухэтапную durable работу с явным промежуточным статусом. Нельзя молча делать независимые commit с видимостью частично опубликованной сущности. Выбор зависит от контракта сообщения P27.
3. **Owner row + PublicAddresses.** Смена slug и регистрация/аудит выполняются атомарно. Отдельная транзакция в техническом компоненте не должна завершить внешнюю операцию преждевременно.
4. **Community-фото разделены.** Новые writers используют `CheckInPhotos`; legacy строки `ShopPhotos` оставлены только для контролируемого перехода. Architecture baseline исключений пуст.
5. **Read-only joins.** Discovery и административные статистические запросы могут читать чужие таблицы с `AsNoTracking`/SQL без бизнес-мутации; список разрешённых query adapters узкий. Изменение запроса не даёт разрешение писать.
6. **Composition root.** `Host/InfrastructureExtensions` и DI видят реализации всех модулей только для регистрации. Generated Wolverine adapters являются транспортным кодом; их широкие зависимости не должны копироваться в Application.

Иных межмодульных multi-write разрешений по умолчанию нет. Новое исключение требует сценарий, координатора, owner каждой таблицы, transaction/failure tests и задачи удаления, если исключение временное.

## Первоначальный порядок переноса (история плана)

Следующие этапы сохранены как rationale. Текущее состояние owners/commands/constraints подтверждено [status](shops-implementation-status.md), [architecture gate](shops-architecture-baseline.md) и [P28 audit](shops-p28-write-protocol-audit.md); baseline исключений теперь нет. Исторический namespace Roaster сохранён ради контрактов, он не меняет owner CoffeeCatalog.

1. **P05:** проверять запрещённые ссылки/вызовы по фактическим зависимостям. Сохранить текущие пути как baseline только с владельцем и задачей удаления: `ShopPhotos`, `PublicAddressService`, `CoffeeCatalogStore`, прямые host→store writes, `ApplyShopMenuService → Shops` и `ShopChangeRequestApprovedHandler` бизнес-координация.
2. **P06–P07:** в каждом модуле один способ выражения отказа/commit/outbox. Прямые store saves внутри контроллеров и write-side `Get*` выделить в команды, не менять API маршрут. У входящих consumers сохранить wire type и очередь.
3. **P10–P21:** укреплять агрегаты и узкие порты по владельцам. `Roaster` и его repository постепенно вынести из папки `CoffeeShopAggregate` в каталог с адаптером прежнего namespace до P27, если он участвует в сериализации; массовое перемещение не совмещать с изменением поведения.
4. **P22–P26:** специализированные DTO для read paths, явные module registration points, AppDistribution без зависимости от кофейни. Общий `ShopsDbContext` пока допустим как composition/persistence объект; интерфейс Application не должен отдавать его наружу.
5. **P27–P29:** после wire compatibility и preflight данных разделить `ShopPhotos`, добавить FK/constraints/новые таблицы, последовательно создать миграции. Успешный architecture test запрещает прежний прямой cross-module write.

## Проверка карты

P05 падает на искусственной записи `Discovery → db.Shops.Update`, `Menus → db.CoffeeProducts.Add`, `Community → db.ShopPhotos.Add` после разделения фото и `CoffeeCatalog → db.CoffeeShopRoasters.Add`; на разрешённых read projections и composition root — проходить. P28 повторно инвентаризировал все команды, consumers, прямые host writes, `SaveChanges`, `ExecuteSql*` и невыраженные фоновые эффекты. P34 сравнивает старые и новые HTTP/queue fixtures; изменение одного физического владельца без сохранения контрактов не считается завершением P03.
