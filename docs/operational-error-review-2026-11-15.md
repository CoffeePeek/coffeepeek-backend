# Operational errors exported on 2026-11-15

Scope: 32 CSV entries from 2026-11-13 through 2026-11-15. Resolution flags must be
written through `PUT /api/admin/logs/resolution` for the exact exported IDs and
verified by reading the log API. Do not close unrelated or newly arriving errors.

| Entries | Cause | Remediation / evidence |
| --- | --- | --- |
| 12 | Known registration, email-confirmation, external-account linking and check-in cooldown rejections | Exclude only the exact known request/category/exception combinations from operational errors. Business validation and HTTP failures are preserved. Missing roles, wrapped infrastructure failures and event-consumer failures remain visible. |
| 3 | YARP response/request copying cancelled by a disconnected caller | Suppress only when `RequestAborted` is cancelled, the cause is cancellation and the forwarder identifies a cancelled operation. Upstream failures and internal timeouts remain errors. |
| 5 | EF transaction cancellation logged as an infrastructure failure | Suppress only cancellation associated with an actually cancelled token. Retain unexplained cancellations and SQLSTATE diagnostics. |
| 2 | Google public-key fetch failed during TLS handshake | Retry transient transport failures at most three times, bound the SDK wait, propagate request cancellation and return HTTP 503 when validation infrastructure is unavailable. Invalid JWTs are never retried or accepted. Regenerate the Wolverine handler and document 503 in OpenAPI. |
| 2 | Approved shop publication failed because `lungo` was absent | Verified in production: active Lungo entry, published shop for moderation ID `9fc5b0e8-c67b-410b-b296-a3a3b1e32eb7`, and no corresponding dead letter. These entries were marked resolved through the admin API. No data repair was repeated. |
| 6 | GPT parser configured with Gemini `/v1beta` base URL | Retain the OpenAI configuration guard and add a separate, configurable Gemini parser. The owner-selected Gemini key works through the trusted CoffeePeek relay: a synthetic menu image returned both drinks with correct prices in 120 seconds. Use a 180-second HTTP budget and 300-second Wolverine budgets for the three menu handlers; the framework's default 60 seconds would cancel the valid response. Verify the deployed parser and runtime settings before closing these entries. See `menu-vision-providers.md`. |
| 2 | Telegram notification transport reset followed by durable rescheduling | **Still open:** the envelope is no longer in incoming/dead-letter storage, but that alone does not prove delivery. Do not replay without determining whether the recipient already received it. |

The log-only changes do not weaken validation, account-linking protection or
check-in cooldowns. Historic log entries are retained; resolution flags are reversible.

Verification includes transport retry/cancellation tests, preservation of actionable
log errors, gateway cancellation controls, transaction SQLSTATE controls, OCR
configuration checks and the backend test suites. The local .NET 11 SDK requires
`-p:EnableHotReloadInRuntimeConfigDevFile=false` for the three Web SDK test projects
to avoid a browser Hot Reload static-asset manifest failure. This does not disable tests.
