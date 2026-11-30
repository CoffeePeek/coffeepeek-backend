# Editorial collections — verification, 2026-12-01

Scope: Shops + Media backend and moderator admin. Consumer mobile/web discovery
screens, production deployment and real-account authentication are separate gates.

Source: `codex/migration-editorial-collections`, based on backend `db44862f` and
web `3192be44`. A fresh backend fetch confirmed `main == db44862f`; `develop`
was an ancestor, 11 commits behind, with no unique commits.

## Automated results

.NET SDK 11.0.100, PostgreSQL 17 and a private MinIO instance were used in an
isolated local stack. No existing application databases or accounts were changed.

Final combined result: **3,734 passed, 10 skipped, 0 remaining failures** across
the .NET CI solution. The full run found one missing table-ownership inventory
entry; after fixing it and extending the cross-module write guard, the complete
ShopsService test project was rerun: **321 passed**. Other projects' successful
results from the full run were retained.

| Project | Passed | Skipped |
| --- | ---: | ---: |
| Account.Domain.Tests | 264 | 0 |
| Account.Application.Tests | 234 | 0 |
| Account.Infrastructure.Tests | 382 | 0 |
| Shops.Domain.Tests | 354 | 0 |
| Shops.Application.Tests | 400 | 0 |
| Shops.Infrastructure.Tests | 904 | 8 |
| ShopsService.Tests | 321 | 0 |
| MediaService.Tests | 306 | 2 |
| Moderation.Domain.Tests | 203 | 0 |
| Moderation.Application.Tests | 92 | 0 |
| ModerationService.Tests | 133 | 0 |
| Gateway.Tests | 141 | 0 |

The skipped tests are existing isolated fault-worker/full fault-stack scenarios
and two existing imgproxy renderer gates. New editorial PostgreSQL concurrency,
upgrade/rollback and real MinIO reserve → signed PUT → claim → private read tests
all executed. No new editorial tests were skipped.

Final Release build of `CoffeePeek.Backend.ci.slnf` passed. The package audit
reported no vulnerable packages from the configured sources. Existing compiler
and analyzer warnings remain outside this feature's scope.

Admin: TypeScript check, Vite production build, **27 Jest suites / 163 tests**
passed. Existing map chunk-size/dependency annotation warnings remain.

Commands:

```sh
dotnet restore CoffeePeek.Backend.ci.slnf
dotnet tool restore
dotnet build CoffeePeek.Backend.ci.slnf -c Release
dotnet test CoffeePeek.Backend.ci.slnf -c Debug -p:EnableHotReloadInRuntimeConfigDevFile=false
dotnet list CoffeePeek.Backend.ci.slnf package --vulnerable --include-transitive
```

Live PostgreSQL and MinIO tests require their existing opt-in environment
configuration. The Debug test build needs the Hot Reload override with SDK
11.0.100: its browser-tools module otherwise fails to match static-web-assets
endpoints in Web SDK test projects. Test execution used `Testing`, not the
development host environment. No repository-wide build workaround was added.

## Behaviour covered

- Immutable saved documents, manual shop order, RU/optional BE fallback,
  city/global scope and current shop card projection.
- Separate draft/publication pointers; edits cannot change public content;
  hide removes public detail/feed/cover; show restores the prior publication.
- Active shops closed by schedule stay eligible. Hidden, unlisted, deleted,
  business-closed and moved-out-of-city shops do not enter the public projection.
- Feed counts and ordered detail items agree; zero-eligible collections leave
  discovery; cursors are bound to their query/revision.
- Actor-scoped request receipts, retries, concurrent duplicate requests,
  stale writers, failed-create/save rollback, and atomic audit/outbox state.
- Private original + card/thumbnail, validated source bytes, bounded 3:2 crop,
  idempotent upload reservation, purpose/uploader binding and source sealing.
- Editorial media survives personal account/collection deletion events;
  cleanup preserves every saved revision's cover and fails closed on uncertain
  reference lookup.
- Upgrades preserve personal collection/photo data. Downgrades refuse to remove
  populated editorial tables or cover bindings.

Initial test failures were retained in local logs: the wrong-collection mock
returned null, historical photo JSON comparison needed to exclude new nullable
columns, a live shop fixture reused a moderation ID, and the ownership inventory
omitted the five new tables. These were fixed and the affected suites rerun.

## Manual local integration

The admin used a synthetic moderator session and fictional shops. Shops, Media,
Gateway JWT/role checks, PostgreSQL, Redis, RabbitMQ and MinIO were real local
services. The temporary session adapter and fixtures are outside tracked sources.

Verified create → choose shops → upload/crop → save → publish; keyboard reordering;
new draft preserves published title/order; hide returns public 404 and empties
the feed; show restores the older publication. A second tab saved another draft
while the first tab's publication confirmation was open: the older confirmation
returned 409, retained local form content and did not publish the newer draft.
Protected source retrieval for re-cropping and separate saved/public previews
were reviewed. Gateway returned Guest 401, User 403, Moderator/Admin 200 for the
editor; anonymous public reads and published cover reads succeeded.
After restarting on the final Release binaries, saving/publishing a city-scoped
revision through Gateway succeeded; it appeared for that city, disappeared from
the no-city feed, and used RU text when BE was empty.

Light/dark layouts and crop-dialog placement were inspected in the in-app
browser. Its actual viewport varied with the app panel; an explicit viewport
override did not change the measured viewport, so exact phone/desktop breakpoints
and assistive-technology/device acceptance are not certified by this review.
The existing unsaved-form hook uses native `window.confirm`; the in-app browser
could not expose that dialog reliably, so cancellation of that native prompt
remains a normal-browser manual gate. The React conflict/publication/crop dialogs
were exercised. Final dark-theme review fixed low contrast in the new feature's
muted text using the same dark colour as the shared card description.

## Rollout boundary

Apply the Media and Shops migrations before their new service binaries; deploy
backend before admin. Existing private bucket/read identity can serve editorial
objects; no public bucket or fake staff account is required. Generated Wolverine
handlers are included. Keep runtime gateway URLs/credentials in existing
environment configuration. Real account login/refresh, production IAM, consumer
links and Android/iOS/public-web rendering remain release/integration gates.
