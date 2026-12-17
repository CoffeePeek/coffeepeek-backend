# Media memory and operational error remediation — local acceptance

Prepared on 2026-12-07 in `codex/media-memory-and-error-hardening` (backend) and
`codex/error-hardening` (customer frontend), starting from backend `36d01271`.
No deployment, production application request, production bucket mutation or push
to main was performed. Live storage tests used the existing isolated smoke buckets
at hoster and local Docker applications only. No paid resource was provisioned.

## Confirmed SDK defect and bounded workaround

`dev/MediaMemoryProbe` reproduces the normal private-policy audit response using the
actual pinned Minio 7.0.0 package and a loopback-only synthetic HTTP server. Each
comparison runs in a fresh .NET 11 process with five warm-up requests, 1,000 measured
requests and full collection/finalization before the samples.

| Result | Previous SDK path | Fixed application factory |
| --- | ---: | ---: |
| Dynamic assemblies before / after | 10 / 2,010 | 0 / 0 |
| Dynamic assembly growth | **2,000** | **0** |
| Private process bytes before / after | 122,101,760 / 231,292,928 | 117,612,544 / 136,716,288 |
| Measured duration | 5,267 ms | 304 ms |

The stub observes SigV4 Authorization headers; it does not validate their HMAC.
Separate real hoster tests validate signing. Private process memory includes JIT
and runtime warm-up: these results establish removal of the repeated serializer
assembly generation, not a guarantee of flat RSS or proof that this was the only
contributor to the historical production OOM kills.

The application factory now inserts a narrow HTTP handler for an exact bucket
`GET ?policy` / `?policy=` response: only a real HTTP 404 and bounded, well-formed
XML containing the exact `NoSuchBucketPolicy` code bypass SDK XML deserialization.
The handler throws the existing SDK exception with the real response; it does not
rewrite status to 200. The application accepts that exception only when both the
code and real 404 match. A misleading 403 cannot become a successful private audit.

XML is limited to 64 KiB, DTDs/entities are disabled, and malformed, ambiguous,
oversized or unexpected-namespace responses fail closed. Signing, cancellation,
client ownership, success-response streaming, other status codes and permission
failures remain SDK-controlled. The package version remains 7.0.0. Other unexpected
SDK XML-error paths are intentionally unchanged and can still use the upstream
uncached serializer; this workaround removes the constant healthy audit path.

See [the reproducible probe](../dev/MediaMemoryProbe/README.md),
[the pinned SDK parser](https://github.com/minio/minio-dotnet/blob/7.0.0/Minio/Helper/Utils.cs#L1017-L1057)
and [Microsoft's serializer assembly-caching documentation](https://learn.microsoft.com/en-us/dotnet/api/system.xml.serialization.xmlserializer?view=net-11.0#dynamically-generated-assemblies).

## S3 compatibility acceptance

1. Two actual fixed-SDK smoke runs passed 12 checks each in a private isolated
   hoster bucket: absent-policy audit, server upload, GET/HEAD/SHA-256/MIME, tags,
   copy, multipart upload above 5 MiB and anonymous-read denial.
2. Actual Chrome uploaded an 8,749,448-byte PNG from synthetic customer and admin
   origins. Both returned HTTP 200 with a readable ETag. Each run then passed six
   verification/cleanup checks; all eight exact SDK/browser keys were absent.
   No logged-in production page was visited.
3. A local Gateway/Account/Shops/Media/PostgreSQL/RabbitMQ/Redis/renderer stack was
   started with the previous application images and isolated hoster identities.
   A private synthetic HOME photo was reserved, browser-uploaded and attached,
   exercising the normal authorization and message-bus flow. Owner read succeeded;
   anonymous and foreign-user reads returned 404; all six WebP/JPEG variants decoded
   with the expected MIME and geometry.
4. The local applications were replaced with newly published fixed binaries.
   The same pre-existing synthetic original and all six variants had identical
   full SHA-256, sizes, MIME and ETags after replacement. The 44 lifecycle/privacy
   checks were repeated successfully against the existing fixture.
5. A second fresh browser upload and complete 44-check lifecycle passed on the
   fixed stack. Both fixture HOME records and original objects were removed through
   normal APIs (five cleanup checks each). All 12 exact recorded synthetic variant
   artifacts were then hash-verified and removed after read-only database ownership,
   deletion/tombstone, cancelled-job and source/recipe checks. Cleanup passed 109
   checks, made no SQL writes and touched no unrelated keys.
6. All eight local test containers were stopped. Their local volumes were retained;
   no background test polling remains.

These tests cover synthetic compatibility fixtures. Production photo contents were
not read or modified for this change, and the production fix has not been rolled out.

## Other findings addressed

| Finding | Prepared behavior | Limits |
| --- | --- | --- |
| Occupied chosen username | Availability check plus database-race mapping to `409 / USERNAME_TAKEN`; no repeated permanent input conflict | Unique index remains authoritative. |
| Provisional OAuth / slug / other transient write race | Existing retry behavior retained | Raw 23505 is not globally disabled. |
| Expected username and expired observer denials | Narrow command/type/status/code logging filters | Unexpected failures remain visible. |
| Expired attribution observer | Observer 401 does not refresh JWT; touch/share/claim use only a live observer | The independent 30-day receipt remains usable for download after the 24-hour observer expires. Consent withdrawal and account isolation remain enforced. |
| S3 privacy audit failure | Safe bounded failure kind, socket enum, HTTP status and allowlisted S3 code appear in Error/health; successful audit clears the failure | Original fail-closed policy and 15/10/5/30-second startup/interval/deadline/lease behavior are unchanged. Historical exception details cannot be recovered. |
| Generic Moderation transaction error | Safe transaction action, exception type and SQLSTATE are retained via an interceptor following the existing Shops pattern | The original event has no saved exception; its historical cause is not claimed repaired. |
| Gateway transient connection failure | Existing bounded connect-only retries are covered by regression tests | External network availability is not guaranteed; mid-stream POST retries are not added. |
| Gemini/relay 503 | Existing bounded HTTP retries, Retry-After budget and stored failed-result idempotency are covered by regression tests | External provider outages are not hidden or claimed eliminated; no extra paid OCR retry was added. |

## Validation

- Complete backend Release build: zero errors (634 analyzer/compiler warnings).
- Complete backend Release test run: **3,534 passed, 385 environment-dependent cases
  skipped**, zero failed. Fourteen actual isolated PostgreSQL 17.11 cases also passed
  in the dedicated Account run; its temporary container/network were removed.
- Customer frontend: **654 tests across 88 suites**, typecheck and production build
  passed. The receipt/observer lifetime regression was found in independent review,
  corrected and covered before acceptance.
- Backend dependency audit: no vulnerable packages reported by configured sources.
- Independent reviews checked the SDK handler's privacy/streaming/disposal behavior
  and the frontend's receipt lifetime, auth-refresh and account-switch behavior.
- No handler parameter list changed; Wolverine-generated adapters do not require
  regeneration. No database migration or package-version change was introduced.

The initial Debug test attempt encountered the .NET 11 HotReload static-web-assets
build issue. Release validation passed without changing application csproj settings
or adding a source workaround. These results do not replace a later explicitly
approved production rollout and observation period.
