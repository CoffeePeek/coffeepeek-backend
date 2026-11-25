# Session token refresh

Browser clients use `PUT /api/tokens` with credentials included. Native clients use
`PUT /api/tokens/native` with `{ "refreshToken": "..." }`. Both endpoints are anonymous:
an expired access token is not needed to identify the refresh session.

The existing 90-day idle lifetime and 365-day absolute session deadline are preserved.
Rotation and replay never extend the absolute deadline.

Each successful rotation consumes the predecessor once and persists its replacement
and rotation time in the same Account database transaction. `IsRevoked` is an EF
concurrency token. A competing update rolls back, including any inserted replacement;
Wolverine's existing conflict policy retries the command with a fresh context.
The generated adapter commits before returning the response.

A retry within **30 seconds of the original rotation**, with the same user agent and
verified client IP, returns the existing active successor. If the successor was itself
rotated, the retry returns the current active descendant. The window is anchored to
the presented predecessor and cannot be extended by repeating it. This is bounded
bearer-token replay tolerance, not cryptographic device binding. Clients should still
coordinate refreshes across requests/tabs and persist native refresh tokens before
reusing them.

Retries preserve the persisted refresh expiry in both browser `Set-Cookie` and native
`refreshTokenExpiresAt`; they do not extend the session. The access token may be newly
issued. A logged-out or revoked successor is never made active by a retry.
Logout and targeted administrative session revocation follow replacement links, so
using a stale predecessor to log out also revokes its current descendant.

An expired token returns **401**, with `Refresh token has expired. Please sign in again.`, and leaves other
sessions untouched. Unknown tokens return **401**. Reuse outside the window, from a
different client/IP, or after logout returns **401** and revokes only that token's
descendant refresh chain. This path does not write a user-wide Redis access-token
revocation marker; already issued access tokens retain their normal expiry, as with
ordinary session logout. Administrative account blocking, password changes and
explicit global revocation retain their existing behavior.

Token APIs accept both `/api/tokens` and the existing `/api/Tokens` directly, without
redirecting to change the path casing. Mobile clients do not need redirect support for login, Apple/Google
sign-in or refresh. Browser responses synchronize identical Secure, HttpOnly,
SameSite=Strict refresh cookies at these two narrow paths; either URL casing sends
one applicable cookie. Refresh failure and logout clear both path variants.

## Deployment and verification

Apply Account migration `AddRefreshTokenRotation` before deploying the new Account
binary. It adds two nullable columns and preserves existing tokens. Existing active
tokens rotate normally; historical revoked tokens without replacement metadata cannot
use the replay window. Roll back the application before reverting this migration.
Deploy Account as a single version; older writers do not enforce the new concurrency
condition or persist replacement metadata.

Coverage includes domain replay/expiry/revocation rules, handler responses, persisted
expiry, both cookie paths and mobile requests with redirects disabled, and EF concurrency conflicts. PostgreSQL tests in
`RefreshTokenRotationLiveTests` verify transaction rollback, competing consumption and
replay after reloading. They require the repository's `COFFEEPEEK_LIVE_PG` test setup.
The existing PostgreSQL CI gate includes this class.
