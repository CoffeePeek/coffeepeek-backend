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

**Provider synchronization is off by default.** `subscribed` means a valid
app-side decision on a verified address only; do not assume immediate
provider membership or delivery. Nothing in this feature sends a broadcast.

## Optional Resend adapter

Use **only** a new, empty, dedicated segment owned exclusively by this
worker. Never target all contacts. Do not populate it via CSV or another
writer; the worker reconciles only tracked memberships, not an arbitrary
segment. Use a separate test workspace before enabling anything live.

* Apply Account migrations, including NewsletterMembership. Supply
  `Newsletter__ApiKey`, `Newsletter__SegmentId` and `Newsletter__WebhookSecret`
  through secret configuration. No fallback to the transactional mail key.
  Set `Newsletter__Enabled=true` only after review. Stop broadcasts before
  switching it off: that stops reconciliation and webhook intake too.
  VPS Compose maps these settings from `NEWSLETTER_API_KEY`,
  `NEWSLETTER_SEGMENT_ID`, `NEWSLETTER_WEBHOOK_SECRET` and
  `NEWSLETTER_ENABLED` (defaults to false) on the Account service only.
* Configure Resend to POST `contact.updated` and `contact.deleted` to
  `/api/v1/webhooks/resend/newsletter` at the gateway. The endpoint is
  independent of user sessions. Svix HMAC over the original bytes and
  a five-minute timestamp window are required. Only matching contact ID,
  email, decision revision and a non-stale event can revoke a subscription.
  A duplicate cannot reapply the same revision. Provider opt-in is ignored.
* A single PostgreSQL advisory lock serializes worker steps across replicas.
  The worker re-reads current consent and address before create or add.
  It records the contact ID before attempting membership and stores no
  address or profile copy. Failures back off; lost eligibility preempts an
  add retry. Unconfirmed, blocked, deleted, changed and obsolete rows leave
  the segment. Local opt-out removes only that membership: **never** delete
  the global contact or reset a provider suppression. Explicit local re-opt-in
  still cannot override a global provider opt-out. Rechecks run daily to
  detect missed global opt-outs.
* DELETE repeats after 15 minutes even after success/404, keeping the IDs and
  delaying reuse to compensate for a late POST. This is a bounded safeguard,
  not atomicity across systems. A provider write may already be in flight
  during deletion. A global contact created immediately before revocation
  may remain outside the segment; global erasure requires separate ownership
  checks. Before any real campaign verify the dedicated segment against
  current consent, resolve outstanding removals/retries and test delayed
  writes, webhook delivery, duplicate membership responses and suppression
  semantics with synthetic contacts. Do not send while inconsistent.

References: [Contacts](https://resend.com/docs/api-reference/contacts/get-contact),
[segment membership](https://resend.com/docs/api-reference/contacts/add-contact-to-segment),
[webhook signatures](https://docs.svix.com/receiving/verifying-payloads/how-manual).
