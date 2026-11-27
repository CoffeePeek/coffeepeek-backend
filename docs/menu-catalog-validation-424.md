# Menu change requests and the active drink catalog — 2026-11-27

Fixes CoffeePeek/coffeepeek-cross-mobile#424. Based on backend main
`3c1ea2368b574b795827b90d411fc1b1a1ca877b`.

## Cause and ownership

The mobile menu editor reads `/api/menu/drinks` and submits the returned slugs.
Shops serves that endpoint from active `CoffeeDrinkDefinitions`, including drinks
added after the original seed. Moderation's change-request validation called
`MenuDraftMapper.ToDraftItems`, whose whitelist is the static
`StandardCoffeeDrinks.All`. A valid active `siphon` row therefore failed before
submission with `Coffee drink 'siphon' was not found.`

Moderation now reads the same active Shops catalog through its own narrow
`IActiveMenuDrinkCatalog` port. Infrastructure reuses the existing configured,
bounded Shops lookup HTTP client. Create and update handlers validate before
adding or editing a request. Non-menu changes and empty menu item lists need no
catalog request. HTTP errors, rejected or malformed envelopes, and cancellation
propagate without saving a request. No fallback to an obsolete catalog is used.

The pure payload validator keeps section, revision, duplicate, photo and shared
`MenuItemValues` checks. Active slugs are canonicalized before serialization;
validation runs again so case/whitespace aliases cannot evade duplicate checks.
Unknown and inactive drinks are rejected. Existing public DTOs, request auth,
moderator authorization, media ownership and revision contracts are unchanged.

Approval emits the stored payload through `ShopChangeRequestApprovedV1`.
`ShopChangeRequestApprovedHandler` delegates menu changes to
`ApplyApprovedShopMenuChangeService`, which resolves active definitions from the
Shops database and checks the revision again. That path does not use the static
draft mapper. The existing apply regression also covers an active `siphon` row.
Draft/import menu editors are a separate path and are not changed here.

## Verification plan and results

Use the repository-pinned .NET SDK 11.0.100 on Windows. Run Moderation Application
unit tests, non-live Moderation Service tests (including the real static Wolverine
bootstrap check), and Shops menu-approval regressions. Compile the backend CI
solution, audit dependencies, scan secrets and check the scoped diff. No production
API calls, database migrations, live-account writes or deployment are part of this
verification.

The machine initially had only SDK 10.0.401, so the first invocation stopped at
SDK resolution; no tests ran. SDK 11.0.100 was installed in a task-local directory
from official Microsoft release metadata and its SHA-512 matched before execution.
No framework, global.json or system SDK change was made.

`dotnet run --no-launch-profile -c Debug -- codegen write` succeeded with only fake
configuration and unreachable loopback infrastructure. The two affected Wolverine
adapters are generated output. Thirteen unrelated whitespace-only generator
changes were restored, and whitespace in the retained adapters was normalized.

Moderation Application: 97 tests passed, zero failures/errors/skips, including 16
new create/update cases for dynamic drinks, canonical slugs, unknown/inactive
values, lookup errors, cancellation, non-menu sections, prices and duplicates.
The earlier run before the final duplicate cases passed 95 tests.

The first Moderation Service test build stopped before execution in SDK 11's
StaticWebAssets JS module target: the Debug browser Hot Reload module had no
matching endpoint when the test web project referenced the service web project.
The original build failure is retained separately from test outcomes. A scoped
command-line `EnableHotReloadInRuntimeConfigDevFile=false` is used for local
backend test verification; it controls the SDK's unused browser development
module, changes no repository setting and excludes no tests.

Standard Release verification also passed without any Hot Reload override:

| Executed Release suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Moderation Application | 97 | 0 | 0 |
| Moderation Service, non-live selection | 130 | 0 | 1 |
| Shops approved change handler | 16 | 0 | 0 |
| Total | 243 | 0 | 1 |

The skipped case is the pre-existing PostgreSQL branch of
`ModerationMineRepositoryFilterTests.OutOfRangePageDoesNotWrapToAnEarlierPage`;
no live PostgreSQL was configured. Other live-category cases were excluded.
The service suite includes the real production static-handler startup guard.
The prior Debug test-only Hot Reload invocation also passed 130/1 with the same
non-live test selection. These configuration runs are not summed together.

`dotnet build CoffeePeek.Backend.ci.slnf -c Release -m:6` passed with zero errors.
It reports 877 existing warnings; none is on the exact changed-source paths.
All Release tests above execute that compiled solution with `--no-build`.
Dependency audit covered all 18 CI projects including transitive packages and
reported zero vulnerabilities. Gitleaks 8.30.1, verified against its pinned
archive checksum, scanned 1206 reachable commits and reported no leaks. The
existing `.githooks` configuration was left intact. The staged new patch was also scanned before publication with no findings;
history scanning alone was not treated as coverage of uncommitted additions.

Runtime bootstrap tests regenerate some unrelated whitespace in handler files.
After the final suites, only the 13 verified whitespace-only outputs were
restored again. The two actual catalog-aware generated adapters are retained.
`git diff --check` passes. No repository configuration or package version changed.
Real gateway/device and production rollout remain separate acceptance gates.

The bounded security review covers C# HTTP menu input into Moderation, the fixed
service-discovery catalog request, and authoritative Shops application on approval
(ASVS V4/V5/V11/V13). Validation stays on the server, unknown values fail closed,
request cancellation is preserved, and no new credential or caller-controlled URL
is introduced. This is a scoped review, not a full security certification.
