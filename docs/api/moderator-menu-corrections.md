# Correct a proposed menu price and approve

For **Moderator** and **Admin**, `GET /api/ShopChangeRequests` and
`GET /api/ShopChangeRequests/{id}` expose an opaque `menuReviewToken` for pending
Menu proposals. A client must use the token from the proposal the reviewer saw.
Without the token, don't offer a corrected approval.

Send only changed prices, not a replacement menu:

```http
PUT /api/ShopChangeRequests/{id}/approve-menu
Content-Type: application/json

{"menuReviewToken":"<from GET>","prices":[{"slug":"latte","price":6.50}]}
```

- Existing `Present` drinks only; unique slugs, positive BYN values up to
  99999999.99, at most two fractional digits. Other fields, unavailable drinks,
  missing catalog entries and unchanged prices are rejected (400).
- 401/403: existing gateway authentication and moderator policy. 404: unknown
  request. 409: changed or decided proposal. Reload before another decision;
  never retry via plain approval or by replacing the proposal.
- 200 means **decision accepted**, not confirmed publication. The existing
  Wolverine transaction records the decision, audit row and outbound change.
  Shops still checks menu revision and drink/photo ownership, and deduplicates
  by request ID. A later application failure changes the request to `Rejected`
  with `rejectionReason`. There is no positive publication receipt for Menu.
- The moderator GET retains `payload.menu.items` as reviewed, with server-owned
  `menuCorrections: [{"slug":"latte","originalPrice":65,"price":6.50}]`
  alongside the reviewer and decision time. These deltas remain on application
  failure. They are stored in the same JSONB document, never accepted as public
  input and not included in the outbound event. Only the corrected menu travels
  to Shops. Existing standalone PUT edits made before this decision are not
  revision history and cannot be reconstructed.
