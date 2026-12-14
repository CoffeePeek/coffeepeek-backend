# Loyalty V1: one order, one benefit (BE-07)

[BE-07 #401](https://github.com/CoffeePeek/coffeepeek-backend/issues/401) extends
[BE-05](loyalty-accrual.md) and [BE-06](loyalty-claims.md) inside Shops. No new
route, payment service, migration, production switch or additional workflow.

## Implemented transactional semantics

- A Redeem presentation is mandatory for a previously issued coupon. Quote
  binds its exact coupon and chosen line. A second coupon, an earned gift
  together with an existing coupon, wrong member, point or drink fails.
  Both campaign and card rewards retain their own published point scope.
- One active order holds the card and selected coupon. Quoting does not spend
  the coupon. The deadline is the earlier of five minutes after the quote and
  the original coupon expiry. A retry after the QR expires may recover the
  same live quote, never renew the reservation. A cancelled or expired hold
  no longer blocks a fresh order. There is no background-cleanup dependency.
- Lock order: current business/work access, card, selected coupon. A server-only
  snapshot records coupon origin, revision, terms, points and expiry. Recheck
  identity, privileges, scope, status, snapshot and deadline before use.
  A payment confirmation changes coupon status, writes one redemption event,
  credits only eligible units, issues any earned rewards, settles the order
  and saves its receipt in the same PostgreSQL transaction.
- Stopping campaign issuance does not void grants. A coupon presented during
  a pause still works, with zero accrual. Pausing an active quote invalidates
  it. A late or invalidated paid confirmation by an authorized actor creates
  one review and no new ledger activity. Revoked actors cannot settle or read
  the receipt. Recover the result with the original BE-04 order read.
- The selected unit is first on its specified line. A gift or 100% discount
  is free; a partial percentage applies to one paid unit. The active unit's
  rule governs discounted accrual. Two eligible drinks at 20% off one give
  one stamp by default or two with discounted accrual enabled. A single
  gift can be redeemed for zero stamps. The exact percentage is retained;
  the register handles pricing and currency rounding, not the loyalty server.

## Contract review before exposing P-03 writes

These are the original BE-07 proposals, not wire DTOs. The subsequent
[quote](loyalty-order-quotes.md) and [decision](loyalty-order-decisions.md)
contracts are the current HTTP specification. Same-order multi-revision
requote remains deferred; the internal records are not public API.

1. For POST `/api/loyalty/work/orders/quotes`, confirm the encoding of the
   selected benefit. Suggested tagged objects: `{"kind":"None"}`,
   `{"kind":"ExistingCoupon","couponId":"<uuid>","lineId":"<uuid>"}` or
   `{"kind":"EarnedReward","lineId":"<uuid>"}`. Reject inconsistent fields.
   Confirm the display-label source and integer versus UUID `ruleVersion`
   in `cycles`. Suggested `issuedRewardPreview`: an array grouped by earning
   rule with count, drink labels and validity days (actual expiry starts at
   confirmation). Suggested `expectedCouponOutcome`: None, UseExisting or
   UseEarned with the selected line, never a spendable pre-confirmation grant.
2. Keep the P-03 confirm/cancel paths and response recovery. Confirm requires
   the immutable quote ID, revision and affirmative payment confirmation.
   Cancel takes request ID and revision only: resolve the correct server-side
   quote ID by order/revision, and map an already committed result to conflict,
   never to a successful cancellation. Agree limits and throttling before release.
3. One snapshot and one bound QR per order are enforced today. Do not replace
   either in place. Suggested requote model: immutable child records keyed by
   order and quote revision, each with a fresh QR binding, fingerprint, snapshot
   and receipt. After explicit cancellation of revision 1, use a fresh request
   for revision 2 under the same client order identity. A late paid revision 1
   must not settle revision 2. Agree review ownership and recovery semantics,
   then add a forward-only migration plus upgrade and concurrency tests. Until
   then changed baskets under an existing client order are rejected.

No standalone redeem endpoint, manual correction, coupon restoration, POS
integration, deployment or device acceptance is included.
