# Menu photo recognition providers

`MenuVision:Provider` selects `OpenAI` (the existing default) or `Gemini` at service
startup. Both return the same `IMenuVisionParser` result: drink name, nullable BYN
price and confidence. Matching, moderation and menu publication remain unchanged.
Wolverine's generated menu handlers resolve this interface through DI, so production
does not bake in whichever provider was selected during code generation.

For Gemini, set `MENU_VISION_PROVIDER=Gemini` and `GEMINI_API_KEY` in the VPS `.env`.
The default model is `gemini-3.8-flash`. Google no longer accepts `gemini-2.5-flash`
for new users (verified 2026-11-15). Configuration also exposes `GEMINI_BASE_URL`
and `GEMINI_TIMEOUT_SECONDS` (30–180 seconds, default 90).

The official base URL is `https://generativelanguage.googleapis.com/v1beta`; direct
requests use the `x-goog-api-key` header. The existing trusted CoffeePeek Worker
uses `https://coffeepeek-proxy.goloologo.workers.dev/v1beta` and needs
`GEMINI_API_KEY_IN_QUERY=true`, because its legacy route forwards the query string
but does not forward the API-key header. Use query credentials only with a trusted
relay and owner authorization; infrastructure URL logs can contain them. HttpClient
loggers and outbound tracing are disabled for these requests; application logs and
user-visible errors do not include raw upstream bodies or exception messages. A
rejected request keeps only the provider's machine-readable codes, for example
`Gemini HTTP 400 (INVALID_ARGUMENT, API_KEY_INVALID).`
Redirects and automatic retries of billed requests are disabled.

The backend opts into streaming with `x-coffeepeek-gemini-stream: 1`. The updated
Worker maps that request to `streamGenerateContent?alt=sse` and forwards its body
without buffering. The parser joins non-thought text chunks and still requires a
terminal `STOP`; interrupted or blocked streams never publish a partial menu.
The same overall request deadline covers response headers, chunks and 429/503
retries. Legacy clients and relays retain the ordinary JSON response during a
rolling update. Publish `deploy/cloudflare/coffeepeek-proxy.mjs` to the existing
Worker as well as deploying the backend; copying the file onto the VPS does not
update Cloudflare. A 524 remains a failure and is never blindly replayed.

The parser sends at most four inline images, requests structured JSON and accepts
only a complete `STOP` response. Blocked, truncated or malformed model output is a
failure, never an empty successful menu. Caller cancellation propagates.

The three menu OCR handlers have a 300-second Wolverine execution budget so photo
downloads and a provider call of up to 180 seconds can finish. The framework's
default 60-second handler timeout would otherwise cancel a valid Gemini request.
Unrelated message handlers retain their default timeout.

A correct key and a published relay do not prove service availability. Verify from
the VPS before marking historic OCR incidents resolved. On 2026-11-15 the direct
Google API rejected the VPS location; use a supported egress or a working trusted
relay. OpenAI and Gemini credentials are configured separately.
