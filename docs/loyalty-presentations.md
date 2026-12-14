# Loyalty V1: QR presentations and order reads (BE-04)

[BE-04 #398](https://github.com/CoffeePeek/coffeepeek-backend/issues/398)
is stacked on [BE-03 #407](https://github.com/CoffeePeek/coffeepeek-backend/pull/407)
at `741599614a578f9d09e3235fe6eb1a4be8eed630`. No client, POS, payment,
check-in, claim, quote, confirm, cancellation, ledger or correction writer is added.

## Private HTTP contract

All routes use the signed gateway account and the existing response envelope.
Responses are non-cacheable. These are never public URLs containing a QR value.

| Under `/api/loyalty` | Input | Result |
| --- | --- | --- |
| POST `/presentations` | requestId, membershipId, purpose, couponId? | Only the card holder gets token, serverTime and expiresAt. |
| POST `/work/presentations/resolve` | token, pointId | Authorized point worker or owner gets membershipId, programId, purpose, progress, applicable rules, selected eligible coupon (if any), canAccrue and timing. |
| GET `/me/orders/{orderId}` | Server order id | Only the card holder can read the outcome. |
| GET `/work/orders/{orderId}` | Server order id | Only the original worker with current point access or the current authorized owner can read it. |

- `Accrual` must omit a coupon. `Redeem` requires one available coupon for the
  same member. Published campaign points and the original reward rule determine
  scope; a paused program cannot accrue, but already-issued benefits can still
  be presented. Resolving a QR neither spends nor reserves anything.
- A fresh request replaces the last unbound QR for that card. Identical retries
  for the same actor/business/request return the same live QR **without** extending
  its 60-second lifetime. Changed parameters conflict. Revoked, bound, stale
  membership revision and expired QR values cannot be issued again on retry.
- The opaque value is HMAC-SHA256 of a server-generated random nonce with a
  dedicated secret. Only a SHA-256 digest, nonce and scoped receipt are stored.
  Keep bearer values out of analytics, logs, URLs and request/response capture.
- Outcomes include state, server time and expiry. Reserved orders whose deadline
  passed read as Expired without overwriting stored state. Committed outcomes
  project original ledger IDs and benefits plus the historical card snapshot;
  neither staff metadata, raw snapshots nor a later wallet state are returned.

## Boundary with subsequent order work

The future quote writer must lock the work/business scope before inserting its
reservation and invoke `ILoyaltyPresentationBinding.BindAsync` inside the same
Shops transaction, **before committing**. Roll back the entire transaction on
failure. The binding compares the persisted actor, point, member, selected coupon,
server order id and basket fingerprint. A retry of that exact bound order is safe
even after the QR expires; it is not permission to extend the separate five-minute
reservation or to confirm an expired quote. No binding route is public.

Terminal writers must supply typed snapshot fields:
`cardAfter: {ruleVersionId, progress, threshold}` and
`rewardRulesByCycle: {"1": "<rule-version-guid>"}` keyed by issued cycle.
Unknown reward origins fail closed rather than using today's rules. The
subsequent writers, client QR flows and on-device acceptance remain outstanding.

## Rollout and verification

All three switches (`Loyalty:PresentationsEnabled`, `Loyalty:ProgramsEnabled`,
`Loyalty:AccessEnabled`) must be enabled; defaults remain off. Provision
`Loyalty:PresentationKey` as a dedicated random 32-byte Base64 secret shared
across instances, not as a checked-in setting. Missing/invalid keys prevent
issuance. On rotation allow old presentations to expire; a fresh request is
needed if the issuer can no longer recreate the original QR. Authenticated
limits are 10 issue and 60 resolve attempts per actor per minute **per instance**;
429 includes Retry-After. A multi-instance rollout needs a coordinated edge
budget. Review privacy, retention and logging before enabling any real writes.

Migration `20261214100300_AddLoyaltyPresentations` adds the presentation table
and a global unique order-id lookup. Down refuses a populated table. Prefer
disabling the switches rather than deleting receipts. No production migration
or configuration is part of this change.

Run ShopsService.Tests (HTTP, generated handlers and OpenAPI) and
Shops.Infrastructure.Tests with the Loyalty filter against an isolated
PostgreSQL 17 fixture. Cases cover replay, simultaneous issuance, exact expiry,
key failure, rotation, stale membership, revoked staff, reward origins, purpose,
foreign accounts and points, binding rollback, repeated orders and read privacy.
