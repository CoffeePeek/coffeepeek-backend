# Loyalty V1: paid stamps and cycle rewards (BE-05, internal slice)

[BE-05 #399](https://github.com/CoffeePeek/coffeepeek-backend/issues/399),
based on [BE-04 #411](https://github.com/CoffeePeek/coffeepeek-backend/pull/411)
at `43edab9938d4eb5ae4832e368afd1db5c6735ede`. This is a private application port
and Shops transaction implementation, **not an enabled checkout**. It adds
neither HTTP routes nor a parallel stamp-only command. No deployment, new
migration, flag change, real staff account or payment is required to test it.

## One order, two moments

1. After scanning, the staff workflow supplies a trusted actor, point, request
   and client-order IDs, the opaque presentation and ordered lines. The current
   internal subset accepts an accrual QR with no benefit or one line receiving
   a newly earned gift. Existing-coupon presentations fail closed.
2. Quote locks the business and current work grant, resolves the unbound QR,
   locks the card and validates active drink definitions through Menus. A stale
   hold is expired before the next insertion. The five-minute reservation,
   immutable calculation snapshot, QR binding and receipt commit together.
   A retry never refreshes that deadline. The 60-second QR timer is independent.
3. Only a paid confirmation from the original, still-authorized work actor
   applies the frozen calculation. Credit, threshold debits, cycle coupons,
   optional immediate use of a newly issued gift, progress, order transition
   and response receipt share one database transaction. A lost response can
   be replayed. A different request cannot issue the same order twice.
4. Cancel only releases a pending reservation. A late paid confirmation or
   a changed card / paused program goes to ReviewRequired, with no ledger
   mutation. Revoked grants cannot retrieve receipts or create reviews.
   After an ambiguous response, read the current outcome through BE-04.
   As with other Shops operations use a fresh scoped context after a failure.

## Rule boundaries

Line order is significant for the version boundary and included in the hash.
The server copies the supplied lines, rejects duplicate or missing IDs, invalid
quantities and oversized baskets before execution. Default injected operational
limits: 50 lines and 200 total units. Never accept these limits from the client.

Remove the requested free unit **before** calculating progress. Every other
eligible paid unit can count at most once. Complete the current rule first,
then consider the next rule for remaining units, including a split inside a
single line. Keep each reward's originating rule, drink set and validity period;
the latter starts at confirmation. If the selected gift is not earned by paid
units, reject the quote instead of changing the basket. Use at most one matching
new reward, leaving other cycles available. BE-04 consumes the immutable
`cardAfter` and `rewardRulesByCycle` projection, not today's progress.

## Remaining integration gates

BE-06/07 must extend this same flow for existing coupons, percentage discounts,
selected-coupon holds, unified benefit/revision/line-label transport and
replacement of a cancelled basket. This slice rejects changed input under an
existing client-order identity instead of silently re-quoting it. Public
commands, request throttling, client UI and acceptance on devices remain gated.
No refund, correction, paper transfer or manual review resolution is included.

Validation: ShopsService.Tests (P-01 examples, OpenAPI and architecture) and
Shops.Infrastructure.Tests with the Loyalty filter on disposable PostgreSQL 17.
Tests include two callers competing for a QR, repeated concurrent paid commits,
5/6 + 3 paid crossing to 2/8, frozen terms across publication, revocation,
expiry and interruption just before the final receipt followed by a clean retry.
