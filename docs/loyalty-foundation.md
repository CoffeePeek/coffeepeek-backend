# Loyalty V1: persistence foundation (BE-01)

Source baseline: `516df77f78c066ded9c51a9960bb773a261df1cc`. Issue: [BE-01](https://github.com/CoffeePeek/coffeepeek-backend/issues/395).
Product/API decisions: [P-01](https://github.com/CoffeePeek/coffeepeek-cross-mobile/issues/318), [P-03](https://github.com/CoffeePeek/coffeepeek-tracker/issues/72).
The owner explicitly authorized implementation before the remaining mobile legacy-exit gates in [P-04](https://github.com/CoffeePeek/coffeepeek-tracker/issues/73).

## Ownership and scope

Loyalty is a business module inside ShopsService. Its domain models live in
`CoffeePeek.Shops.Domain/Aggregates/LoyaltyAggregate`; its EF configuration and
technical JSON snapshots/receipts live in `CoffeePeek.Shops.Persistance`.
It shares `ShopsDbContext` as the transaction/migration boundary. No new service,
database, package dependency, HTTP route, handler or production writer is introduced.
Account identity and Menus drink definitions remain owned by their current modules.
UUID arrays hold stable drink-definition identities, not menu prices or POS totals.

| Tables | Responsibility |
| --- | --- |
| `LoyaltyBusinesses`, `LoyaltyPoints` | Explicit business grouping and historical shop bindings |
| `LoyaltyPrograms`, `LoyaltyRuleVersions` | Program lifecycle, current version and immutable-by-domain rule snapshots |
| `LoyaltyMemberships` | Account participation, current card/version, progress and revision |
| `LoyaltyCampaigns`, `LoyaltyCoupons` | Campaign cap/terms and issued coupon snapshots/origins |
| `LoyaltyOrders`, `LoyaltyOrderSnapshots` | Reservation identity/state and persistence-only quote payload |
| `LoyaltyLedgerEntries` | Append-only operation journal |
| `LoyaltyPaperTransfers`, `LoyaltyCouponRestorations`, `LoyaltyReviewCases` | Once-only import/restoration markers and paid-order review cases |
| `LoyaltyOperationReceipts` | Actor/business/command/request idempotency receipts |

## Database guarantees and writer obligations

Tenant-scoped composite keys/FKs reject cross-business references. Membership/user
and order/coupon membership FKs also prevent assigning a coupon to another account's
card. There is one live program per business, one membership per program/account,
one active point binding per shop and one reserved order per membership/coupon.
Campaign/account and reward-origin/cycle uniqueness survive coupon consumption.
Paper import is unique per membership; restoration is unique per redemption origin.
Progress stays within the card threshold. SQL checks reject invalid coupon origins,
null/invalid percentage discounts and invalid journal delta directions.

The journal rejects UPDATE, DELETE and TRUNCATE using PostgreSQL triggers, including
raw SQL outside EF. Corrections must append compensating entries. Revision properties
are EF concurrency tokens; future domain transitions must advance them explicitly.
Private setters alone do not provide authorization or a complete lifecycle protocol.

BE-02 adds current-owner/staff access checks. BE-03 onward adds publication, terms
immutability, campaign-cap locking, reservation expiry, calculation, one coupon per
order and actual atomic writers. Before inserting a new reservation, the writer must
expire a stale reserved row in the same transaction; background cleanup is insufficient.
The confirmation transaction must persist balances, coupons, journal, order state and
receipt together. A unique receipt is not itself a request-fingerprint comparison.
Restoration writers must verify that the origin is a redemption of the selected coupon
and that original validity/entitlement still applies; the FK only guarantees scoped existence.

No retention/deletion worker exists here. R-01 must settle account deletion,
pseudonymization and receipt tombstones before production loyalty data is written.
Do not delete journal rows or silently disable its triggers as a privacy workaround.

## Migration and rollback

`20261214100000_AddLoyaltyFoundation` adds only 14 Loyalty tables, their indexes/FKs
and the journal triggers. Existing shop/profile/menu data is neither backfilled nor
rewritten. The EF snapshot is updated and has no pending model changes.

The unreleased Loyalty migrations follow the deployed shop shelf and receipt migrations.
The rollback boundary for the foundation is ShopCoffeeShelfChangeReceipts, not
AddCoffeeCutoutProjection. Recreate disposable development databases that ran the
old draft IDs. Do not apply to a persistent database containing draft IDs until
its migration history and data have been reconciled separately.

Apply through the existing Shops deployment migration step before any future writer
is enabled. This change has been applied only to disposable local PostgreSQL databases.
Existing application versions do not reference the new tables and remain compatible.
Inspect migration duration/locks against a staging-sized database before release.

Down is supported only while **all** Loyalty tables are empty. It checks every table
before dropping triggers/tables; populated rollback raises an exception and preserves
the schema, migration history and data. After writes begin, disable the feature and
roll back application code while retaining the additive schema. Use a reviewed forward
repair for data/schema changes; restoring a backup is an operator procedure, not an
automatic migration rollback.

## Executed verification — 12 December 2026

Linux Docker SDK 11.0.101, repository-pinned EF 10.0.5/Npgsql 10.0.1, isolated
PostgreSQL 17 (`tmpfs`, internal network, no published port), synthetic accounts/data.

- All 367 Shops domain tests passed, zero skipped, including 15 new Loyalty cases: validation, defensive snapshots,
  coupon origins, discount range, UTC/expiry and journal delta direction.
- 11 real PostgreSQL tests passed, zero skipped, including a final rerun after
  cancellation-token cleanup. They exercise tenant/account FKs, claim/import/receipt
  uniqueness, competing reservations, atomic rollback, journal triggers, live-program
  and point-binding constraints, restoration uniqueness and EF array round trips.
- The migration test upgrades a pre-Loyalty database with a shop, verifies preserved
  data/model agreement, rejects populated Down and executes empty Down/reapply.
- 10 ShopsService architecture tests passed, zero skipped; table-owner inventory
  includes every new table. These inventory checks do not certify unimplemented writers.
- The complete CI solution built in Release with zero errors and 153 warnings.

Original test receipts remain in the checkout's ignored `TestResults` directories;
sanitized build/test logs remain outside tracked sources. Existing analyzer/dependency
warnings were observed; no dependency was upgraded in this slice. No live account,
device, Android/iOS runtime, gateway acceptance or production migration was exercised.
