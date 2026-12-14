# Loyalty V1: reserve an unpaid basket

POST `/api/loyalty/work/orders/quotes`, using authenticated work access at
`pointId`. Requires the same off-by-default switches as [confirm/cancel](loyalty-order-decisions.md).
Rate limit: 60 per actor per minute per instance, independent from confirmation and cancellation.
Body limit: 12 KiB, at most 50 lines and 200 units. JSON:

```json
{
  "requestId": "19ca837a-ace1-4dcc-bfff-98cda17327f7",
  "clientOrderId": "af72e21c-679d-47dc-9e03-b5224159d4db",
  "pointId": "de747173-abeb-44b3-8cee-c3dd0619cca8",
  "presentationToken": "<opaque QR token>",
  "lines": [{
    "lineId": "30f06769-c75b-475b-b698-c4744e060f9d",
    "drinkDefinitionId": "80de2704-e367-4a14-9e13-a28b70d8a645",
    "quantity": 2
  }],
  "selectedBenefit": { "kind": "None" }
}
```

`ExistingCoupon` requires `couponId` and `lineId`, plus a matching
Redeem QR. `EarnedReward` requires only `lineId` plus an Accrual QR.
`None` also uses an Accrual QR. Do not send irrelevant fields (even null),
prices, role or discount percent.

The `Response<LoyaltyWorkQuoteDto>` data contains the reservation IDs and
revision, times, point, `Reserved` state, rule snapshots, normalized units,
stamp progress, reward cycles, preview and expected use of the selected
benefit. Discount is a percentage, not a monetary value. Every rule reference
is a UUID `ruleVersionId`; snapshots also carry `number` for rule ordering.
The client uses menu drink identities for display, not invented server labels.
`cycles[].issuedRewardCount` includes an immediately applied earned reward;
`issuedRewardPreview` only counts rewards that would be left available if
confirmed. Preview contains rule IDs, drink IDs and validity days, never a new
coupon ID or an actual expiry timestamp. Quote does not charge, accrue or redeem.

* **Initial request timed out:** do not accept payment. While the hold is
  valid, retry with the identical request ID and payload. The order and quote
  identities, revision and expiry stay the same; only `serverTime` advances.
  An expired retry returns `QUOTE_EXPIRED`, not a renewed quote.
* **Staff changes an unpaid basket:** cancel the known original first and
  verify release. Use a fresh request ID, a fresh client order ID and a new QR.
  A changed basket with the original identity conflicts; the original QR
  cannot bind the replacement. The server cannot infer lineage between
  independent client order IDs. Same-order multi-revision requote is deferred.
* **Payment or confirmation may have occurred:** read the exact known order
  with GET `/api/loyalty/work/orders/{orderId}`. Do not replace it; only the
  original quote can be confirmed. A late paid confirmation of a cancelled
  or expired order goes to review without mutating the newer reservation.
