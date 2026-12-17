# Owner editorial changes

`POST /api/ShopChangeRequests/owner-editorial/{shopId}` accepts a bearer-authenticated account that currently owns this exact shop. The server verifies ownership against Shops before recording a Pending review. It does not publish the proposal. Type and coffee focus are not part of this contract.

Submit both `baseline` and `proposed`, each with `coffeeWave` (1–4 or null) and `tagIds` (only active editorial GUIDs). Factual and inactive tags are never edited by this proposal. Example:

```json
{
  "baseline": {"coffeeWave": 2, "tagIds": []},
  "proposed": {"coffeeWave": 3, "tagIds": ["e7385da7-6b16-493f-83e4-d3fb295f0036"]}
}
```

- `201`: saved to the existing review queue as `OwnerEditorial` (9), with `payload.ownerEditorial`.
- `400`: malformed, unchanged, or contains a disallowed tag.
- `404`: shop not owned by the caller or not found.
- `409`: editorial baseline does not match the current profile, or the proposal
  changes an offering that now belongs to direct owner edits.
- `503`: Shops could not verify the submission.

Use the authenticated existing `GET /api/ShopChangeRequests/mine?shop={slug}&section=9` to see the caller's proposals. A moderator other than the submitter decides in the existing queue. The proposal is immutable. Before recording approval, Moderation checks the live baseline again. A stale or invalid proposal stays pending and approval returns `409`. Application is asynchronous; an approval decision is not a publication receipt. The Shops consumer checks continued ownership and the same editorial baseline before committing. A permanent failure is returned to the queue with its reason. Concurrent unrelated profile edits are not replaced, and accepted changes invalidate public caches through the normal outbox.

Existing proposals may carry unchanged copies of offerings now classified
as factual. These copies are ignored on both sides: approval preserves the
shop's actual current selection. If a proposal adds or removes such a tag,
reject it and ask the owner to save the offering directly and resubmit only
the editorial changes. No partial approval is applied.
