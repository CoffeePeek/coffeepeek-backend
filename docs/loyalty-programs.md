# Loyalty V1 — programs, campaigns and wallet (BE-03)

Issue: [BE-03 #397](https://github.com/CoffeePeek/coffeepeek-backend/issues/397).
Parent: [BE-02 #406](https://github.com/CoffeePeek/coffeepeek-backend/pull/406),
`9d4f0b6e2aaabef731c8d65cd8f802687b0abb82`.
Branch: `codex/migration-loyalty-programs`.

## Ownership and availability

Loyalty owns the new domain transitions, persistence and application ports inside
ShopsService. Existing Shops ownership and Menus definitions are accessed through
read/lock adapters; their tables are never modified by Loyalty. The store owns
its transaction and the generated Wolverine adapters resolve its scoped ports.

Endpoints do not require a deployment flag. A café participates only after its
verified owner binds the point and publishes its program. Privacy/retention,
protected key-ring and operator prerequisites still apply to production writes.

This slice implements explicit business grouping, program/campaign drafts and
publication, participation, public terms and personal reads. QR presentations,
stamp calculation, campaign claims, redemption and corrections remain BE-04–BE-08.
In particular, publishing an offer does not issue a coupon or change `IssuedCount`.

## API

All paths below start with `/api/loyalty`. Responses use the existing `Response<T>`
and `ErrorResponse` envelopes; response schema metadata is declared for OpenAPI.

| Method / path | Access / input |
| --- | --- |
| GET `/programs/{programId}` | Anonymous, published terms only |
| GET `/programs/by-shop/{slug}` | Anonymous, a current participating point or active published campaign point |
| GET `/owner/businesses?cursor=&limit=` | Current owner groups; private paginated discovery |
| GET `/owner/businesses/{id}/programs?cursor=&limit=` | Owner programs and drafts; private paginated discovery |
| GET `/owner/programs/{id}/campaigns?businessId=&cursor=&limit=` | Owner campaigns, including drafts/stopped; paginated |
| POST `/owner/businesses` | Current shop owner; requestId, title, shopIds |
| POST `/owner/businesses/{id}/programs/drafts` | Owner; requestId, rules |
| GET `/owner/programs/{id}?businessId=` | Owner draft and published snapshot |
| PUT `/owner/programs/{id}/draft` | Owner; businessId, requestId, expectedRevision, rules |
| POST `/owner/programs/{id}/publish` | Owner; businessId, requestId, expectedRevision |
| POST `/owner/programs/{id}/pause` / `/resume` | Owner; businessId, requestId, expectedRevision |
| POST `/owner/programs/{id}/campaigns` | Owner; businessId, requestId, terms |
| GET `/owner/campaigns/{id}?businessId=` | Owner campaign state and terms |
| PUT `/owner/campaigns/{id}/draft` | Owner; businessId, requestId, expectedRevision, terms |
| POST `/owner/campaigns/{id}/publish` / `/stop-issuance` | Owner; businessId, requestId, expectedRevision |
| POST `/programs/{id}/memberships` | Signed-in account; requestId |
| GET `/me/wallet?cursor=&limit=` | Current account only |
| GET `/me/memberships/{id}/history?cursor=&limit=` | Membership's account only |

The actor always comes from the signed gateway context. A global Owner role is
neither required nor sufficient. Only the two exact GET public routes are
anonymous at the gateway; writes and personal reads remain authenticated.
Private answers and public summaries use `Cache-Control: no-store`.
Management request bodies are limited to 64 KiB before command dispatch.

`rules`: name, positive threshold, eligibleDrinkIds, rewardDrinkIds, pointIds,
discountedAccrual (default false), rewardValidityDays (default 90).
Guest settings, all optional so the released admin page keeps working: benefitKind
(`FreeDrink`/`DrinkDiscount`/`PermanentDiscount`), discountPercent (1–99, required
for both discounts, absent for `FreeDrink`), stampIntervalHours (1–168, default 3),
printedQrStamps (default true), stampValidityDays (empty means stamps never expire).
A page that omits them resets them to the defaults when it saves the draft.
See [guest visits](loyalty-visits.md) for how they apply.
`terms`: name, kind (`Percent`/`Gift`), discountPercent (required in (0,100] for
Percent, absent for Gift), drinkIds, pointIds, positive limit, expiresAtUtc.
Date/time inputs are UTC; campaign expiry must be in the future at publication.
Identity sets are normalized; maximums are 50 shops/points and 200 drinks per set.

## Transactions and lifecycle

Business grouping requires current ownership of every selected visible shop and
captures the ownership epoch used by BE-02. An active shop binding belongs to only
one Loyalty business. Bootstrap request identity is serialized with an advisory
transaction lock and a unique receipt; competing bindings yield one winner.
Initial group composition is explicit. Ownership/group changes requiring repair
remain a support operation; no automatic regrouping or deletion is performed.

Owner commands lock the business and current shop bindings before reading an
idempotency receipt. Changed payload/target/revision under the same request ID
returns 409 `IDEMPOTENCY_CONFLICT`; an old receipt cannot bypass current ownership.
Business commands commit the mutation and receipt together. Receipt cleanup is
not introduced; the original identity must survive any later retention policy.

Program drafts are separate rows. Saving a draft advances the program revision
without replacing the published rule. Publication validates active Menus UUIDs
and owned participating points, inserts a new rule/version scope, then advances
the published pointer in the same transaction. The database permits one live
program per business. Stale or competing publication rolls back all new rows.
Published versions are immutable through the domain/API; no published-rule edit
endpoint exists. Draft deletion and final closure are not introduced here.

Memberships remain bound to their original rule and point scope when new rules
are published, including zero-progress started cards. Wallet reads expose that
rule and the next published rule separately. Switching at a completed cycle is
part of BE-05, not a read-side migration. Pausing forbids new participation and
marks accrual unavailable, while preserving membership/coupons. Existing join
requests return the same membership; repeated join never creates another card.
Join replay projects current card state rather than restoring an old balance.

Only campaign drafts can be edited. Publication freezes their terms and point
scope; stopping changes issuance availability without modifying issued coupons.
A previously published campaign can retain its original point scope after the
program's next rule selects different points. Public reads exclude draft, stopped,
expired or invalidly owned campaign scopes. A public program summary includes up
to 100 active campaign summaries. Campaign-capacity claim races belong to BE-06.

## Personal reads and privacy

Public DTOs contain no owner account ID, draft, private revision or issued count.
Public terms and wallet reads use a repeatable-read snapshot. The wallet also
captures one server timestamp for expiry/reservation status, so its cards/coupons
and reported time describe one consistent read. These snapshots grant no write
authority; later operations must recheck current rights in their transaction.

The wallet returns `cards`, `coupons`, `nextCursor`, `serverTime`. A single keyset
page spans both collections, ordered by creation time, kind and UUID. Limits are
1–100, default 20. The protected cursor is bound to the account and purpose.
History cursors are additionally bound to the membership. Owner discovery lists
use the same account/resource-bound keysets and limits, so a new device can find
server-held drafts without cached resource IDs. Group pages omit stale ownership
bindings; follow `nextCursor` even if such filtering produces an empty page.
Global unique UUID
indexes make externally routed program/campaign/membership/coupon IDs unambiguous.

History omits staff actor IDs and private correction reasons. Coupon status
`Expired` or `Reserved` is derived without persisting an expiry or release; reads
do not issue, consume or restore anything. `CanPresent` is a current-state hint,
not confirmation that a future redemption will succeed. Hidden/transferred points
do not expose private business data or erase the customer's existing wallet.

## Migration and executed evidence — 12 December 2026

`20261214100200_AddLoyaltyPrograms` adds `LoyaltyProgramDrafts`, `LoyaltyRulePoints`
and `LoyaltyCampaignPoints`, routing/receipt uniqueness indexes and the EF snapshot.
There are now 21 Loyalty tables. Existing foundation rows are not heuristically
assigned participation scopes. Down refuses populated new tables; application
rollback should disable writes and retain additive schema/data. Fresh install,
pre-Loyalty upgrade with an existing shop and empty Down/reapply remain covered.
No production migration was executed.

Executed on Linux, SDK 11.0.101, pinned EF 10.0.5/Npgsql 10.0.1 and isolated
disposable PostgreSQL 17 (internal network, no published port):

- Complete CI solution Release build passed with zero errors; final build reported
  710 analyzer/XML/dependency warnings. No dependency versions changed.
- All 377 Shops domain tests passed, including 5 new lifecycle/snapshot tests.
- 24 HTTP/auth, architecture and generated-handler coverage tests passed, including
  guest/private separation, trusted actors, defaults and oversized-body rejection.
- All 144 Gateway tests passed, including anonymous GET specificity and authenticated writes.
- 37 real PostgreSQL Loyalty tests passed: 11 foundation, 12 access and 14 new
  program cases. New cases cover grouping/publication/join races, immutable terms,
  old/new point scopes, pause, expiry/reservations, user-bound pagination, owner discovery and guarded Down.
- Initial 10-case PostgreSQL run and the expanded runs passed without failures.
  Final HTTP/PostgreSQL reruns verified the snapshot and request-size changes.
- Eighteen new Wolverine adapters and the updated registry were generated and
  compiled. Unrelated existing-adapter generation-order/whitespace churn was excluded.

Original test receipts remain in ignored `TestResults`; sanitized logs are outside
tracked sources. Remote CI/review/merge, live service/POS/mobile/device acceptance,
privacy/retention and production migration rehearsal remain open. Generated-handler
coverage alone is not startup acceptance. Android/iOS application source is unchanged.

## Owner setup in the web admin

Open **Мои кофейни → [точка] → Лояльность** as the current owner. The
single-location editor reuses the owner APIs above; it does not provision
ownership or give platform administrators write access to another café. It
offers present items from the public point menu, using each item's
`drinkDefinitionId`. Saving a draft does not publish it. Publishing and
resuming are explicit actions and use the saved program revision.
