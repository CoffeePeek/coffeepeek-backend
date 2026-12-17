# Activity leaderboard retired — 8 December 2026

The activity leaderboard and its points system have been retired. `GET /api/v1/leaderboard` is no longer exposed by Account or Gateway.

Check-in creation no longer accepts a location-proof field in its current contract. Legacy JSON properties are ignored by normal deserialization; they are not evaluated, collected or stored. Public, owner and moderator check-in responses no longer contain leaderboard eligibility, geo-proof, distance or manual-override fields. Normal publication moderation, helpful likes, shop ratings and check-in photo ownership remain independent features.

Moderation only decides the publication status. It no longer creates manual leaderboard inclusion/exclusion decisions. Historical audit action values remain readable so existing audit records keep their meaning.

Legacy `ActivityScoreChanged` messages can still arrive from a durable outbox after deployment. Their compatibility consumer acknowledges them without reading a store or awarding points. No current producer publishes these messages.

## Database transition

Apply the retirement migration in each service before deploying the complete new service set:

- Account: `RetireActivityLeaderboard`.
- Shops: `RetireCheckInLocationAndLeaderboard`.
- Moderation: `RetireCheckInLeaderboardDecisions`.

These migrations update the EF model snapshots without dropping the historical `ActivityScores` table or old geo/override columns. Those records are archived database data only; the application no longer maps, reads or writes them. Both migration directions intentionally contain no physical DDL, so rollback does not need to recreate missing historical columns. Historical migrations must remain in the repository for fresh database creation and upgrades.

Per-user administrative activity statistics use separate home-check-in, shop-check-in, added-shop, added-roaster and edit counts rather than points or geo eligibility. Their source filters and periods are described by the current admin users contract.
