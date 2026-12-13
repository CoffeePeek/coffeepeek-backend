# CoffeePeek newsletter preference
Tracker: [CoffeePeek #78](https://github.com/CoffeePeek/coffeepeek-tracker/issues/78).

GET and PUT `/api/v1/me/notifications/newsletter` use the authenticated
account only. PUT takes `{ "enabled": boolean, "revision": string }`; both
methods return `{ "enabled": boolean, "status": string, "revision": string }`
with no caching. Send the opaque revision from the current account snapshot.

| Account decision | Confirmed address | Response |
| --- | --- | --- |
| None, including every existing account after migration | Either | `true, pending_confirmation` |
| Affirmative action | No | `true, pending_email_verification` |
| Affirmative action | Yes | `true, subscribed` |
| Opted out | Either | `false, unsubscribed` |

Clients must distinguish the recommended default from an actual subscription.
Never send `PUT true` on screen load, registration, or profile read. Only send
it after the user deliberately confirms that they want newsletter email.
A stale revision receives HTTP 409. On conflict or an uncertain write, reload
the account without retrying the mutation and require a fresh user action.
Cancel pending client work on account change.

The Account schema has nullable decision, UTC decision time and optimistic
revision on Users. The migration does not backfill or recognize any previous
account address as consent. Email changes invalidate affirmative agreement;
opt-out survives. Pending agreement can become active when the same address
is confirmed. Missing, blocked and deleted accounts cannot use these routes.
Existing account erasure removes the associated preference with the user row.

**No Resend traffic in this slice.** `subscribed` means a valid app-side
decision on a verified address only; do not assume provider membership or
delivery. The subsequent Resend slice should be disabled by default behind an
operator kill switch, use a dedicated segment, and add tests for account/email
change, provider opt-out, signed/idempotent webhook, out-of-order work and
retries, and account erasure. A queued retry must not undo newer opt-out.
Do not import existing user addresses as newsletter contacts.
