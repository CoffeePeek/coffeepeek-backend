# Actual Minio SDK policy-audit memory probe

This console probe uses the repository-pinned **Minio 7.0.0** package and links the
actual `MinioClients` factory. It starts an HTTP listener bound only to an ephemeral
`127.0.0.1` port; it does not accept a remote endpoint or production credentials.
Every response is a synthetic `404 NoSuchBucketPolicy` with the same empty-namespace
XML shape used by the private-policy audit. Only `GET /coffeepeek-test-private/?policy=`
is accepted. Counts of requests carrying the SDK SigV4 Authorization header are reported without printing credentials or URLs; the loopback stub does not validate the HMAC.

Run each mode in a **fresh process** with .NET 11:

```sh
dotnet run --project dev/MediaMemoryProbe -c Release -- legacy 1000
dotnet run --project dev/MediaMemoryProbe -c Release -- factory 1000
```

`legacy` constructs the pre-fix SDK client directly and measures its error parser
against the fixed local 404 response. `factory` uses the real application factory and
its strict missing-policy adapter. The probe performs five warm-up requests, forces
full collection/finalization, samples the baseline, runs the requested iteration
count, forces collection again and reports dynamic-assembly counts, managed bytes,
private process bytes and elapsed time. The default is 200 iterations; the maximum
is 1000 with a two-minute total deadline. It creates no buckets or objects.

## Observed local result, 2026-12-07

Actual SDK assembly version: `7.0.0.0`; runtime: `11.0.0`. Each process made 1005
requests carrying the SDK SigV4 Authorization header (five warm-ups plus 1000
measured requests). The separate isolated hoster tests validate actual signatures.

| Measurement | Legacy SDK | Application factory |
| --- | ---: | ---: |
| Dynamic assemblies before | 10 | 0 |
| Dynamic assemblies after | 2010 | 0 |
| Dynamic assembly growth | **2000** | **0** |
| Managed bytes before / after GC | 722744 / 1268000 | 240672 / 233384 |
| Private process bytes before / after | 122101760 / 231292928 | 117612544 / 136716288 |
| Measured elapsed milliseconds | 5267 | 304 |

Private process memory includes JIT/runtime startup effects; the factory result is
not a claim that RSS cannot grow. The stable assembly count demonstrates removal
of the specific repeated serializer-code generation. These isolated results do not
replace a production heap profile or prove that this was the only contributor to
historical Media OOM kills.

## Deliberately narrow compatibility boundary

The adapter intercepts only an exact GET bucket-policy request whose real status is
404 and whose bounded, well-formed XML has the exact `NoSuchBucketPolicy` code.
It throws the existing SDK `ErrorResponseException` with the real response; it does
not rewrite 404 to HTTP 200. The application accepts missing policy only when both
that code and the real 404 status are present. Permission errors, missing buckets,
network errors, cancellation and nonempty policies cannot become successful privacy
checks. DTDs, unexpected namespaces, ambiguous codes and oversized policy-error
bodies fail closed. Upload signing and success-response streaming remain SDK-owned.

Other, unexpected SDK XML-error paths are intentionally unchanged and can still use
the upstream uncached serializer. This removes the constant healthy audit path,
not every possible SDK XML allocation. The latest published compatible package
checked for this work remained 7.0.0; no package version was changed.

Primary references: [SDK XML parser](https://github.com/minio/minio-dotnet/blob/7.0.0/Minio/Helper/Utils.cs),
[SDK error type](https://github.com/minio/minio-dotnet/blob/7.0.0/Minio/Exceptions/ErrorResponse.cs),
[Microsoft XmlSerializer assembly-caching documentation](https://learn.microsoft.com/en-us/dotnet/api/system.xml.serialization.xmlserializer?view=net-11.0#dynamically-generated-assemblies).
