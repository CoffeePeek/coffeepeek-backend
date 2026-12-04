# Hoster S3 migration

Production switched to hoster S3 on 2026-12-04. Acceptance completed at
16:04 UTC (19:04 Europe/Minsk); normal public reads and writes are open. The
original MinIO container, image, credentials and volume remain unchanged for
recovery. The isolated verification sections below record earlier stages.

## Retained MinIO stopped

On 2026-12-04 at 16:43 UTC (19:43 Europe/Minsk), the retained MinIO server was
stopped and its Docker restart policy changed to `no`. Its existing container,
image, credentials and `coffeepeek_minio_data` volume were preserved. Docker
reported 215.3 MiB memory use immediately before stopping. The retained photo copy
still occupies disk space; it is not continuously synchronized after the cutover.

S3-mode CI deployment and host-startup scripts now skip starting or provisioning
MinIO. Default and explicit MinIO mode continue to start it for a reviewed rollback.
The manual initial `deploy.sh` bootstrap is a separate operator action and still
starts the full local stack. Do not invoke that bootstrap merely to restart the
S3 production deployment; use the supported update/CI lifecycle.

Stopping MinIO does not change rollback reconciliation requirements below. Explicitly
start the retained server when needed for a reviewed rollback, after pausing writers
and draining direct S3 uploads; preserve its volume and reconcile current S3 data
before selecting MinIO again. Stop/runtime/health proofs are retained privately at
`/var/lib/coffeepeek/s3-migration/20261204-minio-stopped/`.

## Completed production cutover

- Immutable application release: `sha-e9724221205d12f09ba07d1ca90d8316f780e8fc`.
- Four existing bucket names and public/protected URL shapes were preserved.
- Final reconciliation with application writers stopped: 4,618 objects,
  2,144,973,083 bytes, zero missing/extra keys, size conflicts or metadata drift.
  The two delta passes copied 23 files created after the initial 4,595-object copy.
  Prior full SHA-256 proofs were reused only for unchanged exact identities;
  every newly copied payload was independently verified.
- Twelve historical image resources passed full SHA-256 checks through actual
  Caddy with CDN bypass and through the public endpoints. Twelve negative-access
  checks passed, including private originals and variants.
- The real production Gateway/Media/Shops/RabbitMQ flow passed a fresh synthetic
  browser PUT from `https://coffeepeek.by`, original read and all six decoded
  WebP/JPEG variants, owner access and anonymous/foreign-user denial. Reservation,
  verification and API cleanup passed 2, 44 and 5 checks respectively.
- Synthetic original and HOME record were removed through normal APIs; all six
  individually verified synthetic variant objects were then removed. The exact
  artifact cleanup passed 76 checks and made no SQL writes or unrelated-key edits.
- All five application services were healthy. The temporary public write gate was
  removed and its probes returned normal HTTP 404 rather than maintenance 503.
  The release operation marker was cleared only after all acceptance proofs passed.
- Four pre-switch database dumps were retained. All four passed an actual isolated
  PostgreSQL 17.11 restore rehearsal. The original temporary rehearsal report was
  lost when local `/tmp` was cleared; the exact historical tool-output summary was
  recovered and is explicitly marked as historical evidence.

Protected operator evidence and rollback instructions are retained on the VPS at
`/var/lib/coffeepeek/s3-migration/20261204-cutover/`. The directory contains the
complete `pre-switch.env`, database archives, final-delta and policy manifests,
read/lifecycle/cleanup proofs, `acceptance-verified.marker`, `cutover-summary.json`
and `ROLLBACK.md`. Credentials and signed upload URLs are never stored in this repo.

MinIO is a pre-cutover recovery source, not a continuously updated replica. Any
rollback after S3 accepts writes must pause writers, drain already-issued direct
hoster PUT URLs (currently valid for 600 seconds) and in-flight requests, reconcile
new/deleted objects, privacy, metadata and tags against current database references,
and restore a complete coherent MinIO environment. An endpoint-only rollback can
strand new photos or resurrect deleted public objects. Offsite Restic remains
unconfigured; this cutover did not provision a paid backup service.

## Verified endpoint and scope

- HTTPS endpoint: `https://storage-1512.s3hoster.by`.
- Tested SigV4 region: `us-east-1`; bucket-location response was the default/empty region.
  The control-panel label `A1` is not used as a signing region.
- Isolated bucket: `coffeepeek-s3-smoke-20261204-9ad287de`.
- Only synthetic files under `aws-smoke/`, `browser-smoke/` and `sdk-smoke/` were used.
- Credentials and presigned URLs were kept out of the repository and reports.
- Final state: test objects removed, test bucket retained empty and private.

## Live results

| Check | Result |
| --- | --- |
| HTTPS, bucket creation and location | Passed |
| Server PUT, GET and HEAD | Passed; bytes, SHA-256, size and Content-Type verified |
| User metadata and `is_permanent=False/true/false` tags | Passed |
| Server copy | Passed; bytes, metadata and tags preserved |
| Actual backend Minio SDK 7.0.0 | Passed; actual `MinioClients.cs` used |
| Private-bucket policy audit and removal of an absent policy | Passed with the supplied test identity |
| Anonymous access to private objects | HTTP 403 |
| Browser PUT using Minio SDK presigned URL | HTTP 200 from all three tested origins |
| Browser origins | `http://127.0.0.1:8788`, `https://coffeepeek.by`, `https://platform-admin.coffeepeek.by` |
| Browser response ETag | Readable |
| Real PNG, 1920 × 1440, 8,749,448 bytes | SDK multipart PUT and browser PUT passed; GET/HEAD/SHA-256 and upload tag verified |
| Public image read | HTTP 200 for one explicitly approved synthetic object only; another object remained HTTP 403 |
| Public-policy rollback | Policy removed; previously public object returned HTTP 403 |
| Test-object cleanup | Passed; empty bucket retained |

`PutBucketCors` returned HTTP 501 `NotImplemented`. CORS nevertheless worked at
the service level: a real preflight returned HTTP 204 with the requesting origin,
PUT, and `content-type,x-amz-tagging` allowed. Browser tests used isolated contexts
and synthetic pages with the production origins, not logged-in production sessions.
Do not make bucket-level CORS provisioning a requirement for this provider. Repeat
the browser test before deployment because service-level policy is provider-controlled.

The protocol smoke checks do not replace a full Media/Gateway/imgproxy integration
test. In particular, restricted service identities, existing-photo delivery and
image variants have not yet been switched to or tested through the production stack.

## Application preparation

Media now accepts these optional deployment settings while preserving existing defaults:

```text
MinIOOptions__Endpoint=https://storage-1512.s3hoster.by
MinIOOptions__UploadEndpoint=https://storage-1512.s3hoster.by
MinIOOptions__Region=us-east-1
```

These are examples for the later isolated integration environment, not settings
already applied to production. Keep access and secret keys in protected runtime
configuration, never in these examples or frontend `VITE_*` variables.

Browser presigning selects `UploadEndpoint`, then the existing
`MediaPublicUrlOptions.PublicEndpoint`, then `MinIOOptions.Endpoint`.
All Media SDK clients receive the configured signing region. Public image URL
generation and protected Gateway photo routes are unchanged. Public reads need
their own configured delivery/proxy route; setting UploadEndpoint alone does not
move existing images.

The official .NET SDK 11.0.100 was subsequently downloaded into an isolated
`/tmp` directory and verified against its published SHA-512. Real Media and Gateway
builds succeeded; 301 non-live Media tests and 141 Gateway tests passed on .NET 11,
including the new configuration tests. System SDK selection, repository target
frameworks and package versions were not changed. The complete isolated HTTP flow
still needs separate valid hoster identities; these local regression tests are not
an end-to-end S3 acceptance result.

Existing Minio 7 `WithHeaders` behavior is preserved. Its generated upload URL signs
`host` and includes metadata query values that do not match the requested header
values. The live test verifies the actual frontend headers and resulting stored
metadata; it does not claim cryptographic binding of those headers. Review this
pre-existing SDK behavior separately before relying on such a guarantee.

## Current production volume and hoster budget

Observed read-only on 2026-12-04 at approximately 12:44 UTC (15:44 Europe/Minsk).
The inventory used `mc du --json --depth 1` for the four working MinIO buckets and
repeated it with `--versions`. No photo contents were downloaded and no object,
bucket, service setting or deployment was changed. The temporary client config
was removed. Both passes returned the same byte/object totals:

| Bucket | Objects | Current bytes | Decimal GB |
| --- | ---: | ---: | ---: |
| coffeepeek.shops | 2,149 | 1,384,604,427 | 1.385 |
| coffeepeek.avatars | 89 | 104,802,319 | 0.105 |
| coffeepeek.checkins | 528 | 491,626,467 | 0.492 |
| coffeepeek.checkin-variants | 1,829 | 156,763,633 | 0.157 |
| Total | 4,595 | 2,137,796,846 | 2.138 |

Hoster consumption in the owner's panel shows **50 GB allocated**, billed by the
minute, with 1 unit = 1 BYN. The cost is based on that allocated capacity; estimating
the owner's bill from just a few test-file megabytes would be incorrect.

At the published fast-storage rate of 0.00000273 BYN per GB-minute, 50 GB costs
0.00819 BYN/hour, 0.19656 BYN/day, about 6 BYN for a full month (5.90 for 30 days,
6.09 for 31 days). The current 2.138 GB of live content would use approximately
4.3% of a decimal 50 GB allocation, leaving about 47.9 GB. This estimate includes
all current image variants. The allocation accommodates roughly 23 times the
present data volume; it is not a forecast of months of growth.

The observed 0.00440-unit daily consumption is 0.44 kopeck. A separate 0.86-unit
balance change cannot be attributed to test traffic from that screenshot; at the
50 GB fast-storage rate it is equivalent to approximately 4.4 days of allocation.
This is a storage-only budget, not a quotation for VPS, databases or other services.

## Isolated imgproxy integration

The exact production-pinned public imgproxy and private renderer images were run
in a new local Compose project with loopback-only ports and independent networking.
Two synthetic 640 x 960 PNG sources were 5,637 bytes each. The private source used
`coffeepeek-s3-smoke-20261204-9ad287de-checkins`; public access was limited to the
previously explicitly approved `aws-smoke/public.png` in the original smoke bucket.
The allocated 50 GB capacity was not changed.

All 11 renderer checks passed: private WebP and JPEG resize, public WebP resize,
complete decoding/MIME/geometry checks, unsigned and invalid signatures, disallowed
buckets/sources and arbitrary processing. The private original stayed private.
Afterward the temporary public policy and both source files were removed, both
buckets were verified empty, and only the isolated containers/network were removed.

This confirms the imgproxy -> hoster path. The provided general test key was used
for this renderer compatibility check, so production least-privilege separation
is not established by this result. A full real Media startup and variant lifecycle
still require the separate original-reader, variant-writer and variant-reader keys.
The prepared HTTP lifecycle runner also does not replace the Shops authorization
path or RabbitMQ transport verification; these remain acceptance work.

## Repeat the SDK smoke check

Create a separate empty test bucket with a name beginning `coffeepeek-` and containing
`test` or `smoke`. The tool refuses the normal application bucket names and only
writes to its own random `sdk-smoke/` prefix. It refuses to modify an existing bucket
policy, verifies that private objects reject anonymous reads, and removes its own
uploaded objects after the SDK checks.

Supply a mode-0600 JSON file outside the checkout with fields `endpoint`, `region`,
`bucket`, `accessKey` and `secretKey`. With .NET 11 installed, run:

```bash
dotnet run --project dev/S3SmokeProbe -- --config /protected/s3-test-config.json --output /protected/s3-browser-upload.json
```

The output path must not already exist. It receives a mode-0600 JSON artifact with
an expiring browser upload URL and a synthetic PNG; it is not a public report.
Never commit or log that artifact. The tool does not upload the browser object;
a subsequent browser check must verify its contents/tags and remove that object.
Console output contains only bounded check names and non-secret diagnostic fields.
The tool never enables public access. Public-read validation needs separate explicit
operator authorization and rollback, as performed for the one-file test above.

## Initial production-data copy completed

Completed on 2026-12-04 at 13:29:25 UTC (16:29 Europe/Minsk), with production
continuing to use MinIO. Four matching bucket names were created at hoster:
`coffeepeek.shops`, `coffeepeek.avatars`, `coffeepeek.checkins` and
`coffeepeek.checkin-variants`.

All **4,595 objects / 2,137,796,846 bytes** were copied and fully verified against
the live MinIO source. Four small canary objects were copied first; the bulk pass
created the other 4,591 and independently reverified the four existing copies.
Every object passed streaming SHA-256, byte length, standard delivery metadata,
user metadata and object-tag comparisons. A final HEAD/tag pass and complete
source/destination inventories found zero errors, mismatches, missing objects,
extra objects or source changes during the operation.

The per-bucket counts and bytes match the production-volume table above. Source
clients were restricted to GET/HEAD. Destination writes used `If-None-Match: *`;
provider enforcement was proven with a disposable sentinel in each bucket before
copying actual data. No original photo was deleted or overwritten. Source bucket
policies were saved privately for later review and were not applied to hoster.

All four hoster buckets remain private: no bucket policies are present and
anonymous reads of real copied objects return HTTP 403. Production `.env`, Compose,
Caddy and renderer configuration hashes, and the IDs/images/start times of all
12 running containers, matched their pre-copy fingerprints. No DNS, frontend URL,
Media database row or service setting was switched.

Private object-level manifests, source policy snapshots, the exact copy tool and
sanitized reports are archived on the VPS at:
`/var/lib/coffeepeek/s3-migration/20261204T130854Z/` (directory 0700, files 0600).
Temporary source/destination credential files used for the operation were removed.
The copy manifest SHA-256 is
`b3ae46f01b772a164647643d653fe53c83f92e3bd7b8cf938c2fd8678d1a345a`.
The copy helper also passed 13 local safety tests and independent review before
running; the actual operation's full-object comparisons provide the data-integrity
acceptance evidence.

This is an initial verified copy at the recorded time, not continuous replication.
New uploads/deletions can continue in MinIO; a reviewed final synchronization and
complete application/identity acceptance checks remain necessary before cutover.

## Remaining work before production cutover

1. The .NET 11 Media/Gateway regression checks above have passed. Use `dev/S3SmokeProbe`
   tool to repeat provider checks with a dedicated test bucket and protected local
   config; never point smoke tests at the four working buckets.
2. Provision least-privilege identities for Media, private-original reads, variant
   writes and variant reads using hoster-supported access management. Preserve
   their separation and test private-bucket readiness checks. `mc admin` provisioning
   belongs to the old MinIO deployment and cannot simply be reused.
3. Configure an isolated Media/Gateway/imgproxy environment against test buckets.
   Verify upload/confirm/delete, private photos, public galleries and all image variants.
   The private renderer needs controlled outbound access; its current network is internal.
4. Prepare delivery through `media.coffeepeek.by` and existing protected Gateway
   URLs. Adapt Caddy and imgproxy origins, TLS/SNI/Host handling, source allowlists
   and backups. Test old URL shapes before changing DNS or live configuration.
5. The initial four-bucket data copy above is complete and verified. Before cutover,
   review delivery policies separately, preserving historical object-specific denies;
   then synchronize changes made since the recorded copy. Preserve Media photo IDs
   and database metadata.
6. During final synchronization, handle new uploads and deletions explicitly;
   then verify the complete flow and switch reads and writes together.
   Keep the original MinIO and a tested configuration rollback until acceptance.

References: [hoster API methods](https://hoster.by/help/s3/kakie-api-metody-podderzhivaet-obektnoe-khranilishche-s3/),
[hoster AWS CLI connection guide](https://hoster.by/help/s3/kak-podklyuchitsya-k-khranilishchu-s3-s-pomoshchyu-konsolnogo-klienta-aws-cli/).

## Cutover acceptance and operator sequence, 2026-12-04

The complete isolated production-image stack subsequently passed 44 checks using
four real, distinct hoster service identities: Gateway JWT validation, Media upload
reservation, actual browser PUT, private HOME creation through Shops, RabbitMQ
claim/attachment, permanent tags, owner original read with SHA-256, denial for an
anonymous/foreign user, and all six generated WebP/JPEG variants with decoded
format and dimensions. Four cleanup checks passed: detach through Shops, original
object disappearance through the actual broker consumer, HOME deletion and denied
protected reads. Synthetic variant artifacts were tracked separately for cleanup.
These results supersede the earlier outstanding isolated-integration gates.

The initial copy remains independently SHA-256 verified. A later live inventory
found 4,597 source objects versus 4,595 destination objects (two new files, no extra
destination keys or size conflicts). A final delta and metadata/tag recheck must
run under the write pause; that live observation alone does not establish a cutover.

Deployment supports two complete configurations. The default retains MinIO and
existing URLs. S3 requires all four separate application identities and an explicit
backup identity; a validator refuses mixed provider settings before deploy actions.
The private renderer gains its own egress network; unsigned public imgproxy keeps
no private credentials and allows only shop/avatar HTTP sources. MinIO provisioning
is disabled in S3 mode, preserving its original service, volume and credentials.

Operator sequence:

1. Release the new immutable application images with the existing MinIO environment.
2. Hold the release lock, save the pre-switch environment/runtime and database dumps.
3. Reject writes at both public Caddy sites; gracefully stop all application writers.
   Keep MinIO, PostgreSQL, RabbitMQ, Redis and public image reads available. Protected
   API reads have a short maintenance interval while the application hosts stop.
4. Reconcile new objects and check every object's metadata/tags. Reuse an earlier
   independently calculated SHA-256 only when both exact object identities remain
   unchanged; fully hash new/changed payloads. Abort on conflicts or destination-only
   keys until separately reconciled. Preserve current public-policy deny statements.
5. Atomically install the complete S3 environment, retain every MinIO setting, start
   the same verified release and test historical public/protected delivery plus a
   fresh private upload/claim/read/delete lifecycle before reopening writes.
6. Record provider/runtime proofs and recovery instructions privately on the VPS.

The active-source backup script now captures scoped bucket metadata exports,
filesystem payloads, exact metadata/tags and remote/local SHA-256 comparisons for
S3. Restore rehearsal verifies that capture without claiming a completed remote
S3 restore. The current VPS has no configured offsite Restic repository/service;
this release does not provision a paid backup service implicitly.

Retained MinIO is the pre-cutover recovery source. After accepting writes on S3,
rollback must pause writers again and reconcile S3-only uploads, tags, policies and
deletions against current database references before restoring the complete MinIO
configuration. Changing only an endpoint would strand newer photos. Do not delete
MinIO or its private recovery material until that retention decision is explicit.
