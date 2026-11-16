# Operational errors exported on 2026-11-16

The export contains 12 unresolved rows: two Google login timeouts (six rows), one
incomplete Shops request (three rows), one expired email-confirmation link, and
the two previously investigated Telegram rows from November 13 UTC.

## Google sign-in

The previous `WaitAsync(10s)` bounded the caller, but did not cancel the Google
SDK's HTTP request. In Google.Apis.Auth 1.73.0, certificate download holds a global
cache semaphore and does not accept cancellation. A slow download can therefore
block subsequent logins. The original network delay cannot be reconstructed from
the export. Source: [Google SDK certificate cache](https://github.com/googleapis/google-api-dotnet-client/blob/v1.73.0/Src/Support/Google.Apis.Auth/SignedTokenVerification.cs).

Google ID tokens now use the existing Microsoft IdentityModel validator and a
dedicated shared Google JWKS cache. Downloads really cancel after three seconds;
transport failures and download timeouts have at most three attempts within a
ten-second login budget. Concurrent callers share the download, but cancel their
own wait independently. Startup/periodic warming refreshes keys before expiry.
Google Cache-Control and Age are respected, with a maximum one-hour cache;
expired keys are never accepted after a failed refresh. Unknown-key refreshes
are throttled to 30 seconds to prevent one fetch per untrusted token.

RS256 signatures, both Google issuers, configured audiences, required subject,
iat/exp and optional hosted domain remain checked. Unsigned, foreign-signature,
expired, future and malformed tokens are rejected. Invalid tokens are not retried.

## Incomplete requests and expired links

The shared exception handler handles disconnects both before and during its JSON
response write. It records an available response as 499 and does not recursively
throw cancellation exceptions. Unrelated server defects and cancellations without
a disconnected request remain visible. Error logging retains the route template
when exception middleware has cleared the selected endpoint.

Only the exact ConfirmEmail domain rejections `Token expired.` and `Invalid token.`
are excluded from operational errors. The ten-minute confirmation lifetime and
HTTP 400 are unchanged; users still need a fresh confirmation link.

## Telegram

Production used the CoffeePeek relay. On November 16 the poller recorded 502s,
timeouts and TLS resets. Three direct `getMe` checks from the VPS succeeded in
0.18–0.35 seconds. The rollout switches `TELEGRAM_MODERATION_RELAY_URL` to empty
to use the official Telegram API directly. Connections have bounded establishment
and recycling. Polling failures back off up to 30 seconds and recovery is logged.

Send operations require a positive `message_id` and the configured recipient chat
in Telegram's response. The submission ID, message ID and final photo count are
logged without credentials. Ambiguous send failures are not immediately resent
inside the HTTP client; existing Wolverine scheduled retries remain in force.
This does not provide exactly-once delivery: a transport reset after Telegram
accepted a message can still make delivery uncertain.

Do not infer delivery of the old November 13 notification merely from an empty
queue or from a successful new probe. Keep those two historical rows open unless
delivery of that particular notification is independently established.

## Rollout and rollback

No database migrations are introduced. Run backend tests, Release build, relay
tests and the secret/dependency scans, then use the normal main CI/CD workflow.
Verify all five image revisions, health checks, deployed Google key loading/cache,
disconnect handling, and one clearly labelled Telegram delivery probe. Mark only
the exact confirmed exported IDs through `PUT /api/admin/logs/resolution`, then
read them back. Do not close unrelated new errors.

The previous compatible image tag is
`sha-6307d829b3317852d73803c612a4215c3794ad7c`. If application rollback is needed,
with no pending release and after reviewing the journal, run from the VPS deploy
directory:

```sh
DEPLOY_IMAGE_TAG=sha-6307d829b3317852d73803c612a4215c3794ad7c bash scripts/update.sh
```

Restore the saved Telegram relay setting only if direct transport is the cause of
the regression. Check health and running image tags after rollback. A pending
release must follow `deployment-recovery.md`, not bypass its release lock.
