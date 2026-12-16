# Coffee waves

`coffeeWave` is an optional classification independent of coffee focus (`type`), price, roasting ownership and tags. Values are integers 1–4. A stored `null` means unclassified. There is no numeric sentinel for unknown.

## Reads and editing

The property is exposed on the full published shop response (`GET /api/CoffeeShops/{slug}`), shop summaries and discovery cards, map markers, admin published shop lists/details, and moderation shop lists/details. Owner profile responses share the admin DTO; owner writes cannot alter the classification.

`PUT /api/admin/shops/{id}` and the moderator-authorized `PUT /api/ModerationShops` accept `coffeeWave`. Omitting the property preserves the existing value for old clients. Sending `null` explicitly clears it. Sending 0, 5 or any value outside 1–4 is invalid. The published profile write follows the existing shared profile revision and `If-Match` handling; it increments that revision and emits the existing profile cache invalidation request. Approval copies the moderator's value to the new published shop. Public submissions (POST /api/ModerationShops) may propose a coffeeWave from 1 to 4. Missing or null means unclassified. The proposal is saved only on the pending submission and can be changed or cleared by the moderator before approval.

## Filters

- `POST /api/v1/coffee-shops/search` and `POST /api/v1/coffee-shops/map`: JSON `filters.coffeeWave`.
- `GET /api/admin/shops`: query parameter `coffeeWave`.
- `GET /api/ModerationShops`: query parameter `coffeeWave`.
- Active legacy map `GET /api/Map`: query parameter `coffeeWave`.

Omitted or `null` JSON filters impose no restriction. A selected integer matches that exact stored wave and excludes unclassified shops. Filtering precedes counts, ordering, pagination, map bounds, clustering and zone counts. Filtered maps omit zones with no matching shops. Invalid values return 400. The deprecated coffee-shop picker `GET /api/CoffeeShops` retains its restricted parameters and rejects this advanced filter; use discovery search instead.

## Initial approved data and deployment

The source manifest is [approved-coffee-waves-2026-12-07.json](data/approved-coffee-waves-2026-12-07.json). The user approved all populated classifications: 248 unique public slugs, 68 in wave 2 and 180 in wave 3. The other 130 audited rows have no assignment. The initial classification does not store confidence or hypothesis labels.

Apply both service migrations before deploying the new service binaries:

- Shops: `20261207194847_AddCoffeeWave`, including the approved data backfill.
- Moderation: `20261207194907_AddModerationCoffeeWave`.

Both columns are nullable and constrained to 1–4 when set. The backfill updates only existing shops with an exact public slug match and a null wave; it increments `ProfileRevision` for affected rows. It creates no shops, leaves non-null administrative choices intact and does not infer a wave for unmatched or unclassified records. A fresh empty database remains empty. No production database operation is performed by preparing these migrations.

Discovery and full public shop reads use current database projections. Administrative edits use the existing invalidation message; no cache-wide purge or new cache policy is introduced.
