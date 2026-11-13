# Account analytics preference

2026-11-13 owner decision: analytics is enabled by default for all accounts. An explicit
choice may disable it. Default enabled is not an explicit consent record.

Account adds Users.AnalyticsEnabled (NOT NULL, DEFAULT TRUE), and nullable
AnalyticsPreferenceUpdatedAtUtc. The migration fills existing rows with true; new
password and external users start enabled. UpdatedAtUtc is null until an explicit
choice/import, and is an EF concurrency token so a stale account writer cannot
restore an older preference.

Authenticated GET /api/Users/me/analytics-preference returns the standard Response
with data { accountId, enabled, updatedAtUtc }. PUT takes { accountId, enabled,
onlyIfUnset: false }. AccountId must equal authenticated identity; mismatch is 409.
ResponseCache is no-store. A missing/blocked/deleted account is rejected.

onlyIfUnset=true imports a legacy client choice only while UpdatedAtUtc is null.
A concurrent decision produces conflict instead of overwriting it. The mobile app
keeps failed writes pending per account, stops local delivery immediately on false,
and retries. Reinstall restores from GET after login. A local choice already erased
by uninstall cannot be recovered.

Registration accepts optional analyticsEnabled. Google/Apple initialize it only
when there is no explicit account decision; older clients may omit it. Existing
handler signatures/registrations remain unchanged, so no Wolverine codegen update
is required. DTO extensions compile against the existing generated handlers.

Deploy migration/API before the mobile client. No production database or PostHog
was touched during implementation. This API does not enable server-side Shops
telemetry, change SDK tokens, or update web clients or published privacy policies.

Verification 2026-11-13: domain 240/240; application 236/236 after nine additional registration/OAuth cases; final
persistence/controller/generated-handler checks 9/9. Earlier runs: application
227/227 and new EF InMemory/controller tests 6/6, all passed.
EF migration generated successfully; actual PostgreSQL execution remains a gate.
Pre-existing NU1903 WebUtilities 8.0.20 warnings remain outside this change.

EF reports no pending model changes. Secret scan passed: 1191 commits, no findings.

Verification after merging main 80da3704 on 2026-11-14: .NET SDK 11.0.100;
domain 247/247, application 240/240, persistence/controller/generated handlers 9/9,
all passed without skips. The unpublished migration was regenerated on the current
parent snapshot and adds only AnalyticsEnabled and AnalyticsPreferenceUpdatedAtUtc.
EF again reports no pending model changes. No database connection or migration
execution was performed. Earlier results above remain historical.
