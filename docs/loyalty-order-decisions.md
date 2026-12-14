# Loyalty V1: staff decisions on an existing reservation

These are protected Shops routes under `/api/loyalty/work/orders/{orderId}`.
The authenticated gateway supplies the actor. The order must belong to that
actor, with the original grant and access revision still valid at the point.
The store checks access **before** replaying a receipt. Do not retry under a
different actor, order or request ID after a timeout.

| POST suffix | JSON fields | Result |
| --- | --- | --- |
| `/confirm` | `requestId` UUID, `quoteId` UUID, positive integer `quoteRevision`, `paymentConfirmed: true` | The existing order outcome. Only `Committed` confirms settlement; `ReviewRequired` needs intervention, not another payment. |
| `/cancel` | `requestId` UUID, positive integer `quoteRevision` | Released (`Cancelled` or `Expired`); a committed order or open review returns 409 `ORDER_BUSY`. |

Unknown body fields are rejected. Cancellation resolves the quote ID from
the authorized immutable snapshot inside the transaction. Confirmation
requires an explicit matching ID. The fingerprint includes the resolved ID
for both paths. No snapshot, grant, token or internal quote plan is returned.
Recover via `GET /api/loyalty/work/orders/{orderId}` after a conflict or
uncertain response. A 403 does not exclude an earlier successful commit.

Off by default: requires all four `Loyalty` switches (`OrdersEnabled`,
`PresentationsEnabled`, `AccessEnabled`, `ProgramsEnabled`). The recovery
read retains its existing switches. The preliminary per-instance ceiling is
60 requests per actor per action per minute (429 with `Retry-After`), 4 KiB
per request. Validate distributed throttling and the conflict mapping before
rollout. No deployment configuration changes are included.

See [the quote contract](loyalty-order-quotes.md) for reservation creation
and replacing an unpaid basket. No POS integration or separate credit, debit
or coupon-redemption endpoint is introduced.
