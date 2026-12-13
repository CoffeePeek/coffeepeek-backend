# Loyalty V1: claiming a campaign coupon (BE-06)

[Issue #400](https://github.com/CoffeePeek/coffeepeek-backend/issues/400). Stacked on BE-05.
No new migration, activation, rollout or order flow.

`POST /api/loyalty/campaigns/{id}/claims` is an authenticated, non-cacheable write.
Body: `{"requestId":"<uuid>"}`. The user is derived from trusted authentication;
the campaign determines the business/program. A staff grant or ownership does
not substitute for membership. The user must already have joined that program.
The gateway's private Loyalty catch-all covers this route. The service requires
`Loyalty:AccessEnabled`, `Loyalty:ProgramsEnabled`, `Loyalty:PresentationsEnabled`
and `Loyalty:ClaimsEnabled`. Missing settings deny the operation.

The success envelope contains the original grant receipt in `data`:
`couponId, membershipId, campaignId, name, kind, discountPercent, drinkIds,
pointIds, serverTime, expiresAt`. Times are UTC. `serverTime` is the time of
issuance, including on exact retry. Read the wallet for **current** status.
Never infer availability or restart the countdown from a replay.

The business lock orders claims against publishing, pause and stop. A campaign
row lock and guarded counter update serialize capacity. Current ownership and
drinks are checked under their existing shared locks. The transaction stores
one coupon, one zero-stamp RewardIssued history entry, one capacity increment
and one actor/business/command/request receipt. Issuance does not edit the
terms revision. Published campaign points remain immutable across rule changes.
Stop, use, void and expiry do not free a slot; expiry is the original campaign
end, not a duration since claim. The existing unique index covers every status.

A different request for the same grant returns `ALREADY_CLAIMED`; a reused
request targeting a different published campaign in the same scope returns
`IDEMPOTENCY_CONFLICT`. Other eligible members can see `CAMPAIGN_LIMIT_REACHED`,
`COUPON_UNAVAILABLE` or `PROGRAM_PAUSED`. Hidden/draft campaigns, missing
membership and invalid ownership do not expose private identities.
Issuance never consumes a presentation or starts an order. Redemption remains
part of the unified quote/confirm protocol in BE-07, not a new claim endpoint.
