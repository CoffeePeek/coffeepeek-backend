# Loyalty V1 — staff access (BE-02)

Issue: [BE-02 #396](https://github.com/CoffeePeek/coffeepeek-backend/issues/396).
Parent checkpoint: `d663e6cbfa3e656c751fb80a598f553c9759c09f`, [BE-01 #405](https://github.com/CoffeePeek/coffeepeek-backend/pull/405).

## Runtime boundary

The authenticated gateway forwards `/api/loyalty/**` to Shops. All five endpoints
require the signed gateway identity and return `Cache-Control: no-store`.
An actor supplied in JSON/query parameters never replaces that identity. A global
Owner/Employee role is neither required nor sufficient: permission is resource-scoped.

The controller dispatches Wolverine commands to the application port. The Loyalty
persistence store owns its transactions; generated adapters resolve the scoped port
without an outer EF transaction. The new read-only Shops adapter returns ownership
bindings, never tracked shop entities. Neither Loyalty nor its HTTP controller writes
Shops, Menus or Account tables. Account existence uses the existing narrow lookup.

**The API is disabled by default.** `Loyalty:AccessEnabled=true` is an explicit host
setting, not added by this change. Enable only in the agreed test/pilot environment
after migration, privacy/retention and operator prerequisites. No business/group
creation, enrollment, stamps, coupons or mobile UI is implemented in this slice.
Group/point setup remains the next program-configuration slice (BE-03).

| Endpoint under `/api/loyalty` | Input / result |
| --- | --- |
| GET `/work/access` | Current owner's/staff's valid points, role, capabilities, grant identity and revision |
| GET `/owner/businesses/{id}/staff` | Owner-only invitation status/scope and grant status/revision; no tokens or token hashes |
| POST `/owner/businesses/{id}/invitations` | requestId, recipientUserId, pointIds, expiresAtUtc → invitation metadata and opaque token |
| POST `/invitations/{id}/accept` | businessId, requestId, oneTimeToken → grant and scope |
| POST `/owner/grants/{id}/revoke` | businessId, requestId, expectedRevision → revoked grant |

Existing `Response<T>`/`ErrorResponse` envelopes are retained. The API uses 401 for
missing/untrusted identity, 404 for inaccessible businesses/foreign points/wrong
invitation recipient or token, 403 `WORK_ACCESS_REVOKED` for stale resource access,
409 for already consumed invitations/revision conflicts and
`IDEMPOTENCY_CONFLICT` for changed request identity. Disabled endpoints return
503 `FEATURE_DISABLED`. All request times must be UTC.

## Invitations, scope and revocation

- An invitation targets one existing account, one business and 1–50 distinct points.
  Its positive validity is at most seven days. The account lookup happens only
  after owner and point authorization; failure rolls back the operation.
- A cryptographically random 256-bit token is sent in the request body on acceptance.
  Its SHA-256 hash validates acceptance in constant time. The recoverable copy is
  protected with a purpose-specific ASP.NET Data Protection protector. No plaintext
  token is stored in the invitation table, operation receipt or list DTO.
- Persist the existing protected Data Protection key ring/certificate before enabling
  the API. Losing its keys prevents recovery of unaccepted invitation tokens. Issuing
  a replacement invitation supersedes pending invitations for that recipient.
  No email, push or external invitation delivery occurs in this slice.
- The invitation is consumed once. The same acceptance request returns the same
  active grant; another request cannot consume it again. A revoked grant cannot
  be restored by replaying the old invitation. Tokens are cleared on acceptance
  or cancellation; expired/consumed creation replays return metadata without a token.
- Invitation creation request IDs are unique per creator/business. Acceptance and
  revocation request IDs are also unique per actor/business/operation. Changing
  the target/payload with the same request ID conflicts, including across grants.
- There is one active grant per business/account. Changing scope means revoking it
  and issuing a new invitation. Revocation records the actor, time, request and an
  advanced revision; it also cancels pending invitations for that recipient.
- Staff receive only `quote`/`confirm` capabilities at their invited points. Owner
  management, corrections and paper import remain owner-only capabilities.

The four new tables are `LoyaltyStaffInvitations`, `LoyaltyInvitationPoints`,
`LoyaltyStaffGrants` and `LoyaltyGrantPoints`. Composite FKs reject foreign-business
scopes and grants for a different invitation recipient. Unique indexes preserve
once-only acceptance and active-grant invariants even outside the application port.

## Current ownership and atomic authorization

Every access result checks the shop's current owner, visibility and binding epoch.
The epoch is the count of Shops' retained `BusinessOwnershipChanges` for that shop,
not the profile revision: ordinary profile edits must not revoke staff. Bind new
points to the epoch returned by `ILoyaltyShopAccess`, not a guessed zero. Existing
ownership changes are an audit history and must be retained for these bindings.
A transfer away and back advances the epoch, so old grants remain unusable.

Work-access reads are snapshots, not permission to mutate. Future quote/confirm
writers must begin a Shops transaction and call `ILoyaltyWorkAuthorization.RequirePointAsync`
on the same scoped context before applying their mutation. It locks the business,
then the shops in stable ID order, and checks current grant/scope/ownership. These
locks remain until the caller commits or rolls back. Invites/accept/revoke use the
same business lock. Thus an operation may finish before a competing revocation,
but cannot pass authorization after that revocation has committed. V1 serializes
mutations within a business; changing this lock granularity requires race tests.

Ownership transfer invalidates access without deleting balances/history. The
owner staff-list requires a consistent active point group; a transferred point
can require support to repair grouping. Old groups are not silently reassigned.

## Migration and verification — 12 December 2026

`20261212144159_AddLoyaltyStaffAccess` adds only the four access tables and their
indexes/FKs. Its Down refuses populated access tables. Empty Down/reapply and the
pre-Loyalty upgrade remain covered by the foundation migration test. No production
migration or live-account operation was performed.

Executed on Linux with SDK 11.0.101 and isolated disposable PostgreSQL 17:

- Complete CI solution Release build passed with zero errors; analyzer/XML warnings
  and the previously recorded dependency advisory remain separate from test success.
- All 372 Shops domain tests passed, including 5 new invitation/revocation cases.
- 17 HTTP, architecture and generated-handler coverage tests passed. The pre-generated
  coverage tests do not certify a running production service.
- All 143 Gateway tests passed, including the authenticated Loyalty route.
- All 23 real PostgreSQL Loyalty tests passed: 11 foundation and 12 staff-access
  cases covering recipient/token/expiry/supersession, idempotency, concurrent accept,
  owner transfer/back, cross-tenant/account FKs, revocation serialization and guarded Down.
- Original first-run failures remain in ignored test receipts/outside-source logs:
  17 passed and 2 failed due to incorrect expectations about the unaffected owner
  point and the driver's lock-timeout wrapper. The corrected 19-test run and final
  expanded 23-test run both passed without skips.

Generated Wolverine code was produced using the repository command. Existing
adapter constructor-order/whitespace churn was excluded; the five new adapters and
updated registry are retained. The PR CI branch filter now includes the Loyalty
checkpoint stack so its child PR runs checks; push/release targets are unchanged.
Remote CI/review/merge, live service/POS/mobile acceptance and R-01 privacy gates
remain outstanding. Android/iOS application source is untouched.
