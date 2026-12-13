# Branch stock suggestions

The branch shelf is separate from the roaster catalog and from a user's personal shelf. Only an authenticated user can submit a change. Reading does not reserve a branch or mutate any state.

1. GET /api/CoffeeShops/{slug}/coffee-shelf using the active shop’s canonical slug. The opaque data.shelfVersion is scoped to the shop and current snapshot. Never calculate it in a client.
2. POST /api/ShopChangeRequests:

    {
      "shop": "corner",
      "section": "CoffeeShelf",
      "payload": {
        "coffeeShelf": {
          "shelfVersion": "<64 lowercase hex characters from GET>",
          "items": [{"coffeeSlug": "guji", "weightGrams": 250, "isAvailable": true}]
        }
      }
    }

    Supply 1–100 distinct deltas, not an entire replacement. True adds (or restores) a pack; false marks an available pack unavailable. An unrelated pack is never deleted. An authenticated preflight to Shops checks visibility, shop identity, version and published weights. 201 means Pending only. Invalid/no-op 400, unauthenticated 401, inaccessible 404, stale 409, unable to verify 503. A stale snapshot requires reloading and a new user decision.
3. Existing moderator/admin queue: PUT /api/ShopChangeRequests/{id}/status with status Rejected and non-empty comment, or Approved. Nobody can edit a shelf suggestion or approve their own. Approval returns 202, not proof of publication. In GET details, Pending with isApplying=true is read-only. Do not retry the decision; refresh status.
4. Moderation uses xmin and its transactional outbox to reserve the decision and send ApplyShopCoffeeShelfChangeV1. Shops locks the branch, checks the current snapshot and packs again, then commits the stock delta, profile revision, cache invalidation and first outcome receipt in one transaction. Permanent failures yield a negative receipt with no inventory write. Duplicate deliveries return the same outcome, including a previous rejection.
5. The Shops outbox delivers ShopCoffeeShelfChangeResultV1. Only a scoped receipt for the reserved decision can set Approved/Rejected and publish the user decision event. Read rejectionReason for a stale/invalid suggestion. Broker or infrastructure failures are not business rejections; inspect the durable queues/dead letters before redriving. Do not manually set Approved. There is no distributed transaction across the two databases.

## Rollout

Apply the additive Shops migration first, then deploy both application services with their generated handlers before enabling the submission UI. Check actual broker routing, delayed receipt, replay, and authenticated gateway behavior in staging. Avoid rolling a service back with in-flight applications. No online prices or offer availability are changed.
