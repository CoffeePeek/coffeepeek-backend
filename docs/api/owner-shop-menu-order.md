# Owner menu drink order

`GET /api/owner/coffee-shops/{id}/menu` returns the menu in display order.
Use the menu's `inputRevision` as `If-Match` on PUT.

```http
PUT /api/owner/coffee-shops/{id}/menu
If-Match: "9"
Content-Type: application/json

{"orderedSlugs":["latte","espresso"]}
```

Only the owner can save. Send every active, present drink once, excluding
`other`. An order-only write needs no `items`; sparse price and availability
edits may still be included and the order is validated against the resulting
menu before committing either change. The existing price/currency values are
unchanged when only the order is sent. A stale revision yields HTTP 409.

Leaving out `orderedSlugs` preserves the stored order. Existing menus with
no saved order use the default catalog order. New drinks not yet in a saved
order appear after the ranked drinks, in catalog order. Catalog placeholders
and `other` are never ranked.
