# Owner check-in gallery editing

Base: main `f7fde7f7f0da141480d80a8d3433f2c1a53b9f64`, 2026-12-02.
Development branch: `codex/checkin-editing-parity`. Apply backend before the
corresponding mobile client. Production rollout uses the existing main workflow;
this change requires no new database migrations.

Both owner PUT contracts accept optional `photoEdits` and `photoRevision`:

```json
{
  "photoRevision": 7,
  "photoEdits": [
    { "photoId": "11111111-1111-4111-8111-111111111111" },
    { "storageKey": "new-upload-key" }
  ]
}
```

Omitting edits preserves the current gallery for older clients and untouched
forms. An explicit list replaces gallery order; an empty list clears gallery
photos. Existing references must belong to this same gallery and user. Special
bag cards are excluded and preserved independently. A retired drink cutout is
detached if its last original is removed. No ML/cutout creation is restored.

Validate the complete references, duplicates, five-photo limit and source revision
before changing content. New keys must first resolve as unused Pending uploads,
then use the existing Media claim and trusted metadata. This prevents a detached
key from being reattached while its deletion event is still in flight. A manual
retry uses fresh uploads after a failed/ambiguous claim; reservations are never
released as compensation for an uncertain commit. Retained rows preserve photo
IDs, keys and protected URLs. Changes use the existing aggregate RowVersion and outbox transaction. Detach/attach events,
moderation snapshots and cache invalidation follow the updated gallery. No schema
migration or handler signature/codegen change is needed.

An applied replacement is explicitly acknowledged by `photoEditsApplied: true`
in the update response. It is omitted from ordinary reads and untouched updates.
This lets new clients reject false success when an older server ignores edits.

Verification: 89 Application tests for check-ins passed, including ownership,
stale revision, invalid/duplicate references, ordered retained/new photos, failed
claim, rejection of previously attached uploads, clearing and retaining a Home
bag card. One EF change-tracker test passed
without opening a database connection: removals Deleted, new Media IDs Added,
retained order Modified, existing RowVersion concurrency preserved. Full service
build and further verification results are recorded with the mobile checkpoint.
Actual PostgreSQL/MinIO delivery and physical client UI remain separate gates.

Final verification on 2026-12-02: `dotnet test` with `FullyQualifiedName~CheckIn`
passed 89/89 (0 skipped); the pure EF tracking test passed 1/1.
`dotnet build CoffeePeek.ShopsService --no-restore --maxcpucount:6` passed,
0 errors, 424 existing compiler/documentation warnings. No services were started,
no migrations were added, and no database/storage/production writes were made.
