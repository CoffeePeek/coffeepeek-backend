# Administrative user activity — 8 December 2026

The administrative user list exposes independent activity counts, without ranks, points or check-in location proof. Activity does not change ordinary publication moderation or helpful likes.

## User list

`GET /api/admin/users` remains available to Admin and Moderator. Existing `page`, `pageSize`, `search`, `role` and session-`activity` filters are preserved. New parameters:

| Parameter | Values | Default |
| --- | --- | --- |
| `period` | `all`, `week`, `month` | `all` |
| `sortBy` | `createdAtUtc`, `homeCheckIns`, `shopCheckIns`, `addedShops`, `addedRoasters`, `edits` | `createdAtUtc` |
| `sortDirection` | `asc`, `desc` | `desc` |
| `date` | Optional `YYYY-MM-DD` inside the desired week/month, years 2000–2100 | Current local day |

Each user row gains `activity: {homeCheckIns,shopCheckIns,addedShops,addedRoasters,edits}`. The response retains `items`, `totalItems`, `totalPages`, `currentPage`, `pageSize` and adds `activityPeriod: {period,startsAtUtc,endsAtUtc,asOfUtc,timeZone}`. All-time period bounds are null. Missing activity in an older response must be displayed as unavailable, not inferred from the old cached counters.

Search and account filters, then metric ordering, run over the whole user set before `Skip`/`Take`. UUID breaks equal-count ties. Users with no actions remain present with genuine zero counts, including the first pages of ascending activity sorts. Existing account-management privileges and read-only moderator access are unchanged.

## Periods and sources

Week and month are calendar periods in `Europe/Minsk`; weeks start on Monday. Bounds are converted to UTC and interpreted as `[start,end)`, capped at `asOfUtc`. A future calendar period has an empty effective window and returns zero activity. The all-time view includes all retained source records before the same cutoff.

- **Home and shop check-ins:** canonical `Shops.CheckIns`, grouped by `UserId` and `Kind`, counting `CreatedAtUtc` and excluding `DeletedAtUtc != null`. Private home check-ins and pending/rejected shop visits are included. Editable visit/preparation dates, publication status and former GPS eligibility do not change this creation-activity count.
- **Added shops:** published shop records by `CreatorId` and their canonical `CreatedAtUtc` publication date. System/import records without a creator do not produce a user credit.
- **Added roasters:** actual published roaster IDs within the publication-date window, resolved to authors through unique Account `UserRoasterCredits`. Receipt/backfill time of the authorship credit is not the activity date; replay does not add a second credit.
- **Edits:** actually applied shop-change request IDs within the `AppliedAtUtc` window, resolved in Moderation to approved proposals' `SubmittedByUserId`. Failed/rejected changes are excluded. The reviewer is not the author. A proposal counts once; this metric does not claim to include direct administrator/owner edits or an unsupported roaster-edit history.

Shops and Moderation expose narrow `/internal/admin/user-activity` source endpoints secured by the existing trusted gateway/service signature. `/internal/admin/user-activity/public` returns only public activity for the [activity leaderboard](activity-leaderboard.md). They are not mapped through the public Gateway or OpenAPI. Edit IDs are resolved in bounded batches without truncating the full result. Account merges these authoritative aggregates with its user query; the services do not join each other's databases. Source failure or malformed source data makes statistics unavailable rather than replacing unknown values with zero.

These metrics do not publish private home check-ins or alter public profile visibility. Retirement and non-destructive database transition are described in [Activity leaderboard retirement](activity-leaderboard.md).
