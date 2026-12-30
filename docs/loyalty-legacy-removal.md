# Удаление старой лояльности

Задача: [coffeepeek-tracker#121](https://github.com/CoffeePeek/coffeepeek-tracker/issues/121). План составлен
27.12.2026. Удалять можно после выхода приложений без старых экранов (#119) и проверки в кофейне (#122).

Старая модель — QR гостя, заказ с резервом, купоны, акции, спорные случаи и перенос бумажных карт.
Новая описана в [loyalty-visits.md](loyalty-visits.md).

## Что решает владелец проекта

Запрос ниже только читает. Его запускает человек с доступом к продакшену, ответ — одна строка на показатель.

```sql
begin transaction read only;
select 'программы: активные и на паузе' as "что", count(*) from "LoyaltyPrograms" where "Status" in (1, 2)
union all select 'карты гостей', count(*) from "LoyaltyMemberships"
union all select 'карты с набранными штампами', count(*) from "LoyaltyMemberships" where "Progress" > 0
union all select 'записи старых заказов', count(*) from "LoyaltyLedgerEntries" where "OrderId" is not null
union all select 'действующие купоны', count(*) from "LoyaltyCoupons" where "Status" = 0 and "ExpiresAtUtc" > now()
union all select 'купоны всего', count(*) from "LoyaltyCoupons"
union all select 'незакрытые заказы', count(*) from "LoyaltyOrders" where "State" in (0, 4)
union all select 'нерешённые спорные случаи', count(*) from "LoyaltyReviewCases" where not "Resolved"
union all select 'акции, которые ещё выдаются', count(*) from "LoyaltyCampaigns"
  where "Published" and not "Stopped" and "ExpiresAtUtc" > now()
union all select 'переносы бумажных карт', count(*) from "LoyaltyPaperTransfers"
union all select 'штампы новой схемы', count(*) from "LoyaltyVisits";
rollback;
```

- Все строки, кроме последней, равны нулю: терять нечего, нужна только обычная резервная копия.
- Есть карты со штампами: переносить их не нужно. Новая схема считает по тем же `LoyaltyMemberships`
  и `LoyaltyLedgerEntries`.
- Есть действующие купоны: новая схема их не видит, гость потеряет обещанный напиток. Нужно решение:
  дождаться срока или выдать гостю выгоду иначе.

## Что остаётся

| Таблицы | Зачем нужны новой схеме |
| --- | --- |
| `LoyaltyBusinesses`, `LoyaltyPoints` | кофейня и её точка |
| `LoyaltyPrograms`, `LoyaltyProgramDrafts`, `LoyaltyRuleVersions`, `LoyaltyRulePoints` | условия программы |
| `LoyaltyMemberships`, `LoyaltyLedgerEntries`, `LoyaltyVisits`, `LoyaltyOperationReceipts` | карта, штампы, журнал, защита от повтора |
| `LoyaltyStaffInvitations`, `LoyaltyInvitationPoints`, `LoyaltyStaffGrants`, `LoyaltyGrantPoints` | доступ бариста |

## Что удаляется

| Часть | Код | Таблицы |
| --- | --- | --- |
| QR гостя и касса | `LoyaltyPresentationsController`, `LoyaltyPresentationStore*`, `LoyaltyPresentationTokens` | `LoyaltyPresentations` |
| Заказы | `LoyaltyOrdersController`, `LoyaltyOrderStore*`, `LoyaltyAccrualCalculator`, `LoyaltyOrderSnapshot` | `LoyaltyOrders`, `LoyaltyOrderSnapshots`, `LoyaltyReviewCases` |
| Купоны и акции | `LoyaltyProgramStore.Campaigns`, `.Claims`, адреса `owner/campaigns`, `campaigns/{id}/claims` | `LoyaltyCoupons`, `LoyaltyCouponRestorations`, `LoyaltyCampaigns`, `LoyaltyCampaignPoints` |
| Кошелёк и вступление | `me/wallet`, `me/memberships/{id}/history`, `programs/{id}/memberships`, `LoyaltyPublicProgramsController` | нет |
| Перенос бумажных карт | `LoyaltyPaperTransfer` | `LoyaltyPaperTransfers` |
| Приглашение по токену | `owner/businesses/{id}/staff`, `/invitations`, `invitations/{id}/accept`, `owner/grants/{id}/revoke` | нет, таблицы общие |

Перед удалением проверить поиском:

- `Loyalty:PresentationKey` подписывает и новые QR. Ключ остаётся: смена сломает все напечатанные QR.
- `LoyaltyLedgerEntries` ссылается на заказы и купоны (`OrderId`, `CouponId`). Сначала убрать связи,
  сами записи оставить, иначе пропадут штампы.
- `LoyaltyOperationReceipts` остаётся: по ней новая схема узнаёт повтор и не ставит второй штамп.
- `LoyaltyProgramStore` общий: админка создаёт и публикует через него программы.

## Старые версии приложения

Выпущенные версии вызывают `checkins`, `me/checkins/{id}`, `me/wallet`, `presentations`,
`programs/{id}/memberships`, `programs/by-shop/{slug}`, `work/checkins/scan`, `work/orders…`,
`work/presentations/resolve`. На этих адресах остаётся один ответ: `410 Gone`, код `LOYALTY_REPLACED`, текст
«Обновите приложение». `work/access` работает как раньше. Убрать отказы можно, когда таких запросов не будет 30 дней.

До выпуска проверить старую версию приложения с этим ответом: экран не падает, чекин сохраняется.

## Порядок

1. Запрос к продакшену, решение владельца, резервная копия и пробное восстановление.
2. Выпуск с отказами `410` вместо старых адресов. Таблицы на месте, откат безопасен.
3. Удаление кода, тестов и связей из `LoyaltyLedgerEntries`. В старых записях заменить номер
   аккаунта в `ActorId` случайным: защиту от изменений снять и вернуть в той же миграции. Это касается и напитков
   новой модели, записанных до перехода на номер карты. Из `LoyaltyPrivacyStore` убрать `LoyaltyCoupons` и
   `LoyaltyPresentations`: иначе после шага 4 удаление аккаунта будет падать.
4. Последним выпуском — миграция, которая удаляет таблицы из списка выше. Откатить её можно только из копии.
