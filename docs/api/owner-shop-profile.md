# Owner shop profile

`PUT /api/owner/coffee-shops/{id}` accepts optional `priceRange`,
`factualTagIds` and `status` alongside the existing profile fields.
An authenticated caller must own the exact coffee shop. A non-owner gets 404.
When sending any of the new fields, use `If-Match: <profileRevision>`
from the owner detail response; a stale revision is rejected with 409.

- `priceRange` is a price tier, not a monetary average: 1 (Cheap), 2
  (Moderate) or 3 (Expensive). Omitting it preserves the current value,
  including legacy values.
- `factualTagIds` selects active factual tags by UUID. An empty array
  clears only the factual tags that are editable; omitting the field
  leaves all tags unchanged. Editorial and inactive assignments are preserved.
- `status` is Active (0) or TemporarilyClosed (1). Owners cannot set
  PermanentlyClosed, change the status of an already permanently closed
  shop, or change the status of a hidden shop. Visibility is separate.

`GET /api/owner/coffee-shops/{id}/catalogs` includes `data.tags` with
`id`, `name`, `slug` and `policy` (Factual / Editorial) for each active
shop tag. Do not send Editorial tags in `factualTagIds`. These writes
cannot change the coffee wave, owner, or visibility.
