# Device push notifications

Account owns device registrations, preferences, activity timestamps and the persistent push delivery queue.
Android and iOS use Firebase Cloud Messaging (FCM HTTP v1), project `coffeepeek`. There are no mobile projects in this repository.

## Configuration

Apply Account migrations before starting the service. Delivery is disabled by default:

```text
PushNotifications__Enabled=true
PushNotifications__ProjectId=coffeepeek
PushNotifications__InactiveDays=7
PushNotifications__ReminderRepeatDays=7
GOOGLE_APPLICATION_CREDENTIALS=/absolute/path/to/service-account.json
```

Use a service account authorized to send FCM messages in `coffeepeek` (Firebase Cloud Messaging API enabled,
and the Firebase Cloud Messaging API Admin role or an equivalent narrow custom role). Credentials are loaded
through Google Application Default Credentials and the existing Google.Apis.Auth package; no Firebase database is needed.
Keep the JSON key outside the checkout and images. Never send it to mobile clients.

For the supported local helper, put machine-specific environment overrides in the ignored
`dev/dev.local.env`; `dev/run-services.sh` loads this after `dev/dev.env`:

```sh
export GOOGLE_APPLICATION_CREDENTIALS='/absolute/path/to/service-account.json'
export PushNotifications__Enabled=true
export PushNotifications__ProjectId=coffeepeek
```

On Windows the credential path can use forward slashes (`C:/Users/.../service-account.json`).
The local setup stores the key under `%LOCALAPPDATA%/CoffeePeek/firebase/`, outside the checkout.

For Docker Compose, place the credential in `/etc/coffeepeek/firebase/service-account.json`, readable by
the application container's non-root user. `FIREBASE_CREDENTIALS_DIR` changes the host directory; the mount is read-only.
Set `PUSH_NOTIFICATIONS_ENABLED=true` in the deployment environment after configuring it. With delivery disabled,
the service still accepts registrations and queues events; pending messages retain their original expiry.

FCM must be configured in both mobile applications. iOS additionally needs an APNs authentication key or certificate
in the Firebase project and the application's Push Notifications capability.

## Mobile contract

All endpoints go through Gateway with `Authorization: Bearer <access-token>`. User identity always comes
from the authenticated context; these endpoints do not accept another user's ID.

| Method | Gateway path | Body / behavior |
| --- | --- | --- |
| PUT | `/api/v1/me/notifications/city` | `{"citySlug":"minsk"}` or `{"citySlug":null}`; sets/clears this account's new-shop city, returns 204 |
| PUT | `/api/v1/me/notifications/devices/{installationId}` | `{"token":"FCM_REGISTRATION_TOKEN"}`; returns 204 |
| DELETE | `/api/v1/me/notifications/devices/{installationId}` | Unregister this account's installation; idempotent 204 |
| GET | `/api/v1/me/notifications/preferences` | Returns `{"moderation":true,"inactivity":false,"custom":true}` by default |
| PUT | `/api/v1/me/notifications/preferences` | Same object; replaces category preferences, returns 204 |
| POST | `/api/v1/me/notifications/activity` | No body; records an application visit using server time, returns 204 |

Generate a random UUID `installationId` once per app installation and keep it in local app storage.
Ask for the OS notification permission, obtain the **FCM registration token** (also on iOS), and register it
after login. Repeat registration when FCM refreshes its token and on foreground entry (at most once per day is sufficient).
One installation belongs to one account; registering after an account switch replaces the previous binding.
An account can have up to ten installations. Never log device tokens.

Call the activity endpoint whenever the authenticated application enters the foreground, even when OS notifications
are denied or disabled. A token refresh alone is not a reliable app activity signal. Device registrations expire after
30 days without renewal. **Unregister before logout**. Native clients also disable automatic FCM initialization and
revoke the provider token on logout/account switching, retrying failed revocation before registering another token.
Offline logout remains local and cannot recall a push already accepted by the provider. Account deletion cascades
registrations and queued messages.

The push contains a visible title/body and string-valued data:

```json
{
  "notificationId": "uuid",
  "category": "Moderation",
  "type": "CheckInModeration",
  "userId": "recipient-user-uuid",
  "entityType": "CheckIn",
  "entityId": "moderation-submission-uuid",
  "status": "Approved"
}
```

`entityType`, `entityId`, and `status` are present for moderation notifications. Entity types are `CheckIn`, `Shop`,
`Roaster`, `ShopChange`, `ShopIssue`, `CheckInReport`; IDs refer to the respective submission/report/change request.
Treat this as a navigation hint and reload the current state from the API. On account switching, discard data
for another `userId`; the OS can still display a previously accepted push after logout.
Deduplicate foreground handling by `notificationId`; Android notification tags and APNs collapse IDs also use this ID.

## Inbox and master push switch

Apply Account migration AddNotificationInbox before deploying the updated mobile app.
Deploy Account before the updated Shops producers and mobile clients so the new durable
consumers are bound before shop publication events are emitted.
Existing notification rows and category preferences are preserved; existing accounts default
to PushEnabled=true. ReadAtUtc starts null. The existing purge policy (30 days after push expiry)
also limits inbox retention. OS permission and the account switch are independent.

All paths below require the current user's authenticated context, return no-store responses,
and never accept a recipient user ID:

| Method | Path under /api/v1/me/notifications | Behavior |
| --- | --- | --- |
| GET | /?pageSize=30&before={id} | items, nextCursor, unreadCount; newest first; page size 1–100 |
| GET | /{id}/destination | Resolve the owned notification to a current destination; 204 when none applies |
| PUT | /{id}/read | Mark one owned notification read; idempotent 204 |
| PUT | /read | {"throughId":"newest-visible-id"}; mark that snapshot and older rows read |
| GET | /push | {"enabled":true} |
| PUT | /push | Explicit required enabled boolean; returns 204 |

Inbox DTOs contain id, type, title, body, createdAtUtc, readAtUtc, entityType, entityId and status.
The before cursor must identify a row belonging to the same user. Time/ID ordering makes tied
timestamps stable; a read-all snapshot leaves notifications arriving afterward unread.
Foreign notification IDs return 404 for pagination and read operations.

Destination resolution is also owner-scoped, read-only and available for already-read rows.
It returns `{"kind":"Shop","value":"current-public-slug"}` for NewShop by resolving the
published shop UUID through Shops' trusted internal public-address API. Hidden/deleted shops
return 404; renames use the current slug. Clients must not put the UUID into a slug route.
Account requires the existing Shops service-discovery endpoint and gateway trust configuration;
no schema migration or notification backfill is required for this endpoint.

Other destination kinds preserve the identity of the original subject:

| kind | value / client behavior |
| --- | --- |
| ShopChange | Correction request UUID; read the owned change and open its current shop slug |
| ShopSubmission | Submission UUID; find its publishedShopSlug in owned submissions, otherwise open own submissions |
| RoasterSubmission | Submission UUID; open own roaster submissions |
| CheckIns | Moderation submission UUID; open own check-in history |

General, inactivity, missing metadata and unrecognized type/entity combinations return 204.
Foreign or missing notification IDs return 404 before any entity lookup. Resolution never marks
the notification read; successful client navigation uses the existing read endpoint separately.
Deploy this additive Account endpoint before the Android navigation client. Existing inbox,
push delivery, category switches and older clients continue using their current contracts.

Types are ShopApproved, ShopRejected, RoasterApproved, RoasterRejected, CheckInModeration,
CorrectionModeration, NewShop, Inactivity and General. Existing category/entity/status fields
determine the type, so previously queued moderation decisions also have specific types without
rewriting their text. The same type is included in the FCM data payload.

The master switch gates every category at enqueue and claim time. Disabling also cancels
pending deliveries so re-enabling does not resend the old queue; an already accepted/in-flight
FCM message cannot be recalled. Inbox rows are saved even with push disabled or no devices.
Legacy category PUTs do not reset the master switch. They remain available for older web clients.
Reading history or changing read state does not change push delivery eligibility.

Shops emits ShopPublished only after a new moderated/imported shop has map coordinates.
The event shares the existing publication transaction/outbox and is skipped for duplicate
publication attempts and drafts without coordinates. The event snapshots the shop's city UUID.
Account selects active accounts whose notification city matches, in durable batches of 200.
Per-shop/per-recipient deterministic IDs make retries idempotent;
blocked/deleted accounts are excluded. Every recipient gets an inbox entry; push delivery
also respects the master and existing custom-category preferences.

## New-shop city audience

The authenticated account owns one notification city. `PUT /api/v1/me/notifications/city`
requires the `citySlug` property: a canonical public city slug selects the city; explicit
null clears it. A missing property, malformed slug or UUID in place of a slug returns 400;
a valid but unknown city returns 404. Account resolves slugs (including existing aliases)
through Shops' trusted internal public-address client and stores only the UUID, without a
cross-database foreign key. Lookup failures return 503 without changing the previous city.
The last successful account write applies to all its installations.

The city is independent of device registration, OS permission, the master push switch and
category preferences. Older `/devices`, `/push` and `/preferences` requests do not change it.
New-shop history is created only for matching active accounts, including accounts without
push permission or devices. No city means no new-shop announcements; it never means all cities.
Other notification categories retain their existing audiences and preference behavior.

The recipient's city is rechecked under its account lock at enqueue and again at delivery
claim. Changing or clearing a city suppresses queued announcements for the previous city;
already accepted or in-flight provider requests cannot be recalled. Existing inbox history
is retained. Pre-upgrade publication events, batch messages and queued notifications without
a city are skipped instead of using the former global audience. No city is inferred or
backfilled from account activity, IP addresses, check-ins or device tokens.

Apply the additive Account migration `AddNotificationCityAudience` before starting updated
Account consumers. Deploy Account before the updated Shops producers, then deploy clients
that synchronize their city. Old clients keep all other notification behavior and receive
new-shop announcements only after a notification city has been set for their account.
No provider push is required to verify this contract; unit/HTTP tests use synthetic data.

## Triggers

- Moderation: actual decision changes for check-ins, shops, roasters, shop corrections, shop issue reports and
  check-in complaints. The submitter/reporter receives the notification. Identical no-op decisions do not emit one.
  An approved correction that later fails to apply emits a further status change. Check-in notifications are
  emitted after Shops accepts the current decision, so obsolete revisions do not generate pushes.
- Inactivity: after explicit `inactivity=true`, both the last app visit and the last newly created check-in
  must be at least seven days old. Home and coffee-shop check-ins count. Repeat at most every seven days;
  both intervals are configurable. A worker checks eligible accounts every 15 minutes. Recent activity or an
  opt-out suppresses an already queued reminder before sending. Existing activity is not reconstructed from
  session refreshes or old statistics: tracking starts with this API and new check-in events.
- Custom: an administrator queues a message to one account using the endpoint below.

Moderation producers use Wolverine's transactional RabbitMQ outbox. Account deduplicates notifications by ID and
persists one delivery per registered installation. A leased PostgreSQL queue retries transient failures, honors
FCM `Retry-After`, and survives process restarts. Retry delays grow to one hour; at most eight attempts are made.
Expired, disabled, removed or rebound devices are skipped. Only an FCM `UNREGISTERED` error removes a token;
malformed payloads and authentication failures do not erase registrations. Raw provider responses and credentials
are not logged. Delivery outcomes are stored in `PushDeliveries` (`Accepted`, `Skipped`, `Rejected`, `Exhausted`,
or a pending `Retry`); notification rows are purged 30 days after expiry.

Moderation messages expire after seven days; custom messages and reminders after one day. Successful FCM acceptance
does not prove that the OS displayed a message. A crash between FCM acceptance and saving the outcome can cause
a repeated send; platform collapse IDs and client deduplication reduce duplicates. A send already in flight cannot
be recalled by an opt-out or device reassignment.

## Custom messages

Admin role required:

```http
PUT /api/admin/notifications/89a0506b-11dc-4bb8-826c-a9e210ba3e86
Authorization: Bearer <admin-access-token>
Content-Type: application/json

{"userId":"recipient-uuid","title":"Новости CoffeePeek","body":"У нас появились новые кофейни!"}
```

Returns 202 with `notificationId`. Reuse the same UUID for HTTP retries; reusing it with different content returns 409.
Title and body limits are 120 and 500 characters. The recipient's custom preference is respected. The creator's
user ID is stored for audit. A 202 means the request is recorded, even if the account has no devices or has opted out.
New shop publications are limited to active accounts with the same selected notification city.

### Custom broadcast

The Admin-authorized endpoints use the same notification inbox and device delivery queue as individual messages.

| Method | Path | Behavior |
| --- | --- | --- |
| GET | `/api/admin/notifications/broadcasts/audience` | Returns `{ "users": 123, "pushUsers": 85 }`. Counts active accounts and those with a registered device and enabled custom push. |
| PUT | `/api/admin/notifications/broadcasts/{id}` | Accepts `{ "title": "…", "body": "…" }`, returns HTTP 202 with the persisted broadcast. |
| GET | `/api/admin/notifications/broadcasts` | Returns the latest 20 broadcasts with `totalUsers`, `queuedUsers`, timestamps and `completedAtUtc`. |

The administrator supplies a UUID and reuses it on retry. Reusing it with different text or another administrator returns 409.
The worker creates notifications in batches of 200 and commits each batch together with its recipient cursor.
It resumes after a restart. Accounts created after the broadcast, blocked accounts and deleted accounts are excluded.
Every eligible account receives an inbox entry. Device push follows existing preferences and device registration.
The title is limited to 120 characters and the body to 500. Whitespace-only messages are rejected.
Preparation expires after one day. `queuedUsers` counts inbox entries, not accepted FCM deliveries or device displays.
The Account migration `AddNotificationBroadcasts` must be applied before starting the updated worker.

## Editable automatic templates

Admin role required:

- `GET /api/admin/notifications/templates` returns the Moderation, Inactivity and NewShop templates, with defaults when not overridden.
- `PUT /api/admin/notifications/templates/Moderation`, `/Inactivity` or `/NewShop` accepts `{"title":"…","body":"…"}` and returns 204.
- NewShop supports `{name}` for the published shop name (up to 300 characters). Validation reserves that maximum length before saving. Changes affect new notifications; replays preserve already queued text.
- Moderation supports `{subject}` (чекина, кофейни, обжарщика, исправления, жалобы) and `{status}` (localized decision).
  Inactivity has no placeholders. Unknown placeholders and text exceeding 120/500 characters after expansion are rejected.
- Changes affect newly queued notifications. Queued messages and retries of the same event keep their original text.
  Template updates store the administrator's user ID and UTC update time.

The web admin has **System → Уведомления** (`/notifications`), with a preview, template forms and custom messages
to one user or all users. Broadcasts show audience counts, require confirmation and display preparation progress
in the latest-broadcast list. **Уведомление** on a user row opens the individual form with the recipient prefilled.
After an ambiguous send failure, retry uses the original ID and payload. It reports queue acceptance rather than
claiming delivery.

The customer website has account-wide category switches in Settings and reports foreground activity. It does not
register a browser for push; delivery targets Android/iOS app installations. The updated mobile client exposes one master switch and the notification inbox instead of category switches.

## Native clients and verification

The companion `coffeepeek-cross-mobile` project contains shared session/preferences/device coordination, Android
Firebase Messaging integration and an iOS native delegate. The feed notification panel requests permission on explicit enabling (opens OS settings after a denial), displays foreground
notifications and uses system FCM display in the background. The Android navigation follow-up resolves
inbox/system taps through the owned destination endpoint; the iOS tap behavior is unchanged.
iOS source activation additionally requires FirebaseCore/FirebaseMessaging in Xcode, the configuration
plist in application resources, Push Notifications entitlement and an APNs credential uploaded to Firebase.
See that repository's `docs/push-notifications.md` for setup and device checks.

Firebase CLI login permits project management and downloading client configuration; it does **not** configure
backend Application Default Credentials. Delivery stays disabled until a server credential is installed and
`PushNotifications__Enabled=true` is set. Never put a server credential into client configuration.

Verified locally: Account notification tests including fresh PostgreSQL migrations, concurrent registration,
enqueueing/claims/reminders, template changes and retention; admin form validation, previews, template save and
idempotent send retry; both web production builds; Android Direct APK/Play compilation and shared notification tests.
On 2026-10-20, actual Android delivery was verified on a Pixel 9 (API 37), using an isolated
`com.coffeepeek.pushdebug` app so the differently signed existing installation and its data were preserved.
Two custom messages were submitted from the real local web admin through Gateway → Account → PostgreSQL queue → FCM.
Both were accepted on attempt one and appeared as Android system notifications: one while the app was open
(also confirmed by the device owner), one after the owner sent it to the background. The automatic moderation
template was also edited and saved from the admin UI against the real local API. No production deployment was performed.
APNs delivery and an Xcode build still require the macOS/APNs environment.

The supplied service-account credential was checked against `coffeepeek` using an authenticated FCM HTTP v1
`validate_only=true` request: HTTP 200. This confirms server authorization and API access without sending a
notification, and does not prove device registration, OS display or APNs delivery.

The local test infrastructure includes PostgreSQL, RabbitMQ, Redis, Account (5353) and Gateway (8080).
The dev launcher supplies service discovery endpoints so YARP resolves those host-run services correctly.
Shops/Moderation/Media are not running in that limited test setup; their unrelated pages can return 502.

The earlier full .NET suite had two existing Gateway Dockerfile assertions failing (Account/Media explicit
`ASPNETCORE_URLS` expectations); these files were unchanged. The focused notification tests and Release build pass.

Sources: [FCM HTTP v1 authorization and sending](https://firebase.google.com/docs/cloud-messaging/send/v1-api),
[FCM error codes](https://firebase.google.com/docs/cloud-messaging/error-codes),
[Apple client setup](https://firebase.google.com/docs/cloud-messaging/ios/get-started).

### City audience verification — 2026-11-26

Source: `codex/migration-412-notification-city`, based on main `98589e8534ce89e8712d4a47de70f6aec2166193`.
.NET SDK 11.0.100; MSBuild concurrency limited to two workers.

- CI solution Release build passed with zero errors; existing nullable/XML/xUnit warnings remain.
- Account notification unit and local Gateway HTTP contracts: 70 passed, zero failed/skipped.
  Coverage includes required/null/invalid city bodies, authenticated ownership with forged
  headers, unavailable lookups, city-only recipient batches, replay, legacy messages,
  city changes before claim, history retention and unchanged other categories.
- Import/moderation shop publication unit tests: 14 passed, zero failed/skipped;
  emitted events carry the actual shop city, and duplicate/unmapped publications stay suppressed.
- EF generated the additive migration and upgrade SQL; model/snapshot consistency passed.
  The SQL adds two nullable UUID columns and the city/recipient index. It was not applied.
- Account and Shops Wolverine `codegen write` completed with synthetic configuration;
  unrelated whitespace, declaration ordering and equivalent scope-factory numbering were excluded.
- NuGet vulnerability audit of the CI solution (including transitive dependencies) reported no vulnerable packages.
- Secret scan of all 1,204 reachable commits found no leaks. Changed code preserves
  cancellation, uses authenticated account identity and does not log tokens or location data.

The first test build failed on a namespace collision in the new lookup fixture; it was
corrected before the passing runs. The first codegen attempt stopped on an unset dummy
Redis port; the corrected isolated configuration succeeded. No test case failed.
Live PostgreSQL migration/concurrency tests, running-service OpenAPI, real accounts and
FCM/APNs delivery were not exercised. No database update, provider request or deployment ran.

## Daily check-in streak notifications

Mobile registers optional `streak` metadata on the existing authenticated `PUT /api/v1/me/notifications/devices/{installationId}` body.

```json
{"token":"FCM_TOKEN","streak":{"platform":"ios","timeZone":"Europe/Minsk","language":"ru","pushToStartToken":"ACTIVITYKIT_HEX","activityToken":null,"activityDate":null}}
```

Android omits ActivityKit tokens. On iOS 17.2+ the app registers the push-to-start token and later the live activity's update token and date. The ordinary push preference and installation ownership still apply. The authenticated `GET /api/v1/me/notifications/streak?timeZone=Europe%2FMinsk` returns `days`, `checkedInToday`, `localDate`, and `deadlineUnixSeconds`. Shops counts distinct **creation dates** of non-deleted home and shop check-ins in the installation's calendar zone. Private check-ins count for their owner; the response never contains individual check-ins.

Account schedules 09:00, 20:00, 23:00 and 23:55 local time, with an expiry at local midnight. Successful check-in events wake the registered devices so the server can cancel the ongoing notification. Android uses data-only FCM payloads with type `check_in_streak` and stage 1–5. iOS uses an alert with category `CHECK_IN_STREAK` then ActivityKit start/update/end payloads where supported. Devices without a start token receive ordinary alerts. The existing `PushNotifications__Enabled` controls delivery and `PushNotifications__StreakEnabled=false` independently pauses the sequence. Apply the Account migration and deploy the Shops internal read endpoint before enabling delivery on updated clients.

Reminder titles and bodies follow a distinct sequence in Russian (`ru`), Belarusian (`be`) and English (`en`, also the fallback). They use the actual `days` from the device-zone Shops snapshot, with localized day plurals; the morning reminder also calculates the next day as `days + 1`. Reminders are sent only for an active streak without a check-in today. These server texts apply to Android data payloads, ordinary iOS alerts and the alert that starts an iOS Live Activity. ActivityKit updates retain their existing `days`, `deadline`, `stage` and `language` state for the native widget.

The following examples use a seven-day streak; the count and next day are not fixed values.

| Time | Language | Title | Body |
| --- | --- | --- | --- |
| 09:00 | ru | У твоей серии большие планы ☕ | Уже 7 дней подряд! Сегодняшняя чашка — повод начать 8-й день. Добавь чекин. |
| 09:00 | be | У тваёй серыі вялікія планы ☕ | Ужо 7 дзён запар! Сённяшні кубак — нагода пачаць дзень №8. Дадай чэк-ін. |
| 09:00 | en | Your streak has big plans ☕ | 7 days in a row! Today's cup is your chance to start day 8. Add a check-in. |
| 20:00 | ru | Кофе сегодня был? 👀 | Осталось добавить его в историю. До продолжения твоей серии — один чекин. |
| 20:00 | be | Сёння ўжо была кава? 👀 | Засталося дадаць яе ў гісторыю. Каб працягнуць серыю, патрэбны адзін чэк-ін. |
| 20:00 | en | Had coffee today? 👀 | Add it to your story. You're one check-in away from keeping your streak going. |
| 23:00 | ru | 7 дней подряд. Продолжим? 🔥 | Полночь всё ближе. Добавь сегодняшний чекин, чтобы огонёк горел и завтра. |
| 23:00 | be | 7 дзён запар. Працягнем? 🔥 | Поўнач усё бліжэй. Дадай сённяшні чэк-ін, каб агеньчык гарэў і заўтра. |
| 23:00 | en | 7 days in a row. Keep it going? 🔥 | Midnight is getting closer. Add today's check-in to keep your flame burning tomorrow. |
| 23:55 | ru | Огонёк ещё можно спасти 🔥 | Последние минуты до полуночи. Успей добавить чекин и сохранить серию! |
| 23:55 | be | Агеньчык яшчэ можна выратаваць 🔥 | Апошнія хвіліны да поўначы. Паспей дадаць чэк-ін і захаваць серыю! |
| 23:55 | en | There's still time to save your flame 🔥 | Just minutes until midnight. Add a check-in before the day ends to save your streak! |

ActivityKit requires a mobile widget extension and APNs/Firebase delivery configuration. Remote notification processing, locked-device delivery, account transfer and second-device cancellation require a real test installation with authorization; mock sender tests do not certify delivery.
