# Activity leaderboard

`GET /api/v1/activity-leaderboard?period=month&city=Минск` is public. A valid token adds the caller's own row and hides
people in a mutual block. The rule was approved by the product owner on 2 January 2027; the
[previous ranking](#previous-ranking-retired--8-december-2026) with points and location proof stays retired.

| Parameter | Values | Default |
| --- | --- | --- |
| `period` | `week`, `month`, `all`; calendar periods in `Europe/Minsk`, weeks start on Monday | `month` |
| `city` | Profile city, ignoring letter case, up to 100 characters | Everyone |

The response has no envelope: `{period,startsAtUtc,endsAtUtc,totalCount,items,me}`. A row is
`{rank,userName,avatarUrl,address,actions,checkIns,additions,edits}`.

- `actions = checkIns + additions + edits`; every action counts as one.
- **Check-ins:** accepted public check-ins of both kinds by `VisitedAt`; those of hidden shops do not count.
- **Additions:** shops that are not hidden and roasters, by publication date. **Edits:** applied shop changes.
  Sources and authorship are the same as in [administrative activity](admin-user-activity.md).
- Equal `actions` share a rank (1, 1, 3). `items` holds the first 100 rows; `me` is the caller's row even below them,
  or `null` for a guest, without actions or in another city.
- Deleted and blocked accounts take no place. People in a mutual block are only hidden from each other, ranks do not move.
- Counts are reused for up to a minute. An unavailable source returns 503, an invalid `period` or `city` returns 400.

`leaderboardRank` of the [public profile](profiles.md) uses the same rule for the current month and the profile city.

## Previous ranking: retired — 8 December 2026

The former activity leaderboard and its points system have been retired. `GET /api/v1/leaderboard` is no longer exposed by Account or Gateway.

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
