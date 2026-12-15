# Telegram notifications for moderation submissions

The Moderation service sends a Telegram message when a new user submission enters a moderation queue: coffee shops, roasters, shop changes, shop issue reports, check-ins (including a new content revision), and complaints about check-ins. Anonymous shop and roaster submissions are included. Admin imports and moderator decisions do not create notifications.

Private-chat notifications use Russian labels, not database IDs or raw API URLs. The **Открыть заявку** button opens the submitted shop, roaster or change request; check-ins and reports open the corresponding admin queue. Message previews of user-supplied links are disabled. Owner editorial proposals compare the supplied baseline and proposal (coffee wave, number of tags added/removed). Other shop changes show proposed totals at submission, not a before/after diff; menu examples show up to two available drinks with catalog names and submitted prices. No contact values, uploaded file keys, or description text are copied from shop-change payloads. An authenticated, non-redirecting internal Shops name lookup is limited to two seconds. Missing names or older events without summaries still produce a usable link.

**Group chats now get only the notification type and a regular HTTPS admin link**. They do not receive authors, submitted text or photos, per-request callbacks or Telegram Web Apps. No recipient is added.

### Mini App launch

Deploy the admin web routes and verify sign-in, return navigation and role checks before rolling out the production Compose default. If `TELEGRAM_MODERATION_MINI_APP_PATH` is absent from the production environment, Compose sets it to `/telegram`. An explicit empty value (`TELEGRAM_MODERATION_MINI_APP_PATH=` in `deploy/.env`) keeps ordinary admin links; recreate only the `moderation` container for the setting to take effect on new messages. The local .NET/dev Compose default does not launch a Mini App. Previously sent messages are not rewritten.

The private-chat [Web App button](https://core.telegram.org/bots/webapps#inline-button-mini-apps) uses the configured HTTPS admin origin and does not require setting the bot's menu button or a Main Mini App in BotFather. There are no Telegram identity claims, tokens or access grants in these URLs. Use CoffeePeek authentication and authorization on every read and decision. The route and query are navigation hints only.

| Submission | Mini App query | Regular admin link |
| --- | --- | --- |
| Shop change | `?request=<submission-id>` | `/shop-change-requests/<submission-id>` |
| New shop | `?shop=<submission-id>` | `/shops/<submission-id>` |
| New roaster | `?roaster=<submission-id>` | `/roasters/<submission-id>` |
| Shop issue | `?queue=shop-reports` | `/shop-reports` |
| Check-in | `?queue=check-ins` | `/check-ins` |
| Check-in report | `?queue=check-in-reports` | `/check-in-reports` |

### Private-chat check-ins

Check-in messages include the review text, author, status, revision and photo count. Private check-in photos are downloaded from Media through its internal authenticated endpoint and sent as Telegram attachments; the media URLs and bot token are not exposed in the message. Pending check-ins have **Approve** and **Reject** buttons. The bot polls Telegram callbacks and applies a decision through the existing moderation command and audit log. Buttons work only in the configured private chat, where the sender ID equals `TELEGRAM_MODERATION_CHAT_ID`, and require `TELEGRAM_MODERATION_MODERATOR_USER_ID` to identify the moderator in the audit log. This must be the UUID of a CoffeePeek moderator account. Rejection records the fixed reason “Отклонено модератором Telegram”. Already-decided submissions cannot be changed through a stale button. An empty public check-in that was automatically approved has no decision buttons.

Set `TELEGRAM_MODERATION_BOT_TOKEN` and `TELEGRAM_MODERATION_CHAT_ID` in `deploy/.env` before deploying. Docker Compose maps them to `TelegramModeration__BotToken` and `TelegramModeration__ChatId` on the Moderation service. Set `TELEGRAM_MODERATION_MODERATOR_USER_ID` to the moderator UUID; this deployment defaults to the configured CoffeePeek moderator account. For local runs, set the matching `TelegramModeration__...` .NET environment variables directly. Create a bot using [BotFather](https://core.telegram.org/bots/tutorial) and open a private conversation with it. Keep the token only in the environment file or secret store; do not commit it. Group chats can still receive notifications, but inline decisions are disabled there.

Each submission emits a `ModerationSubmissionCreated` message through Wolverine's transactional outbox. The Moderation service consumes it and calls Telegram's [`sendMessage`](https://core.telegram.org/bots/api#sendmessage). A failed send throws so Wolverine retains the failure for retry/error-queue handling; it does not roll back the user's accepted submission. If delivery is retried after Telegram has accepted a message but before Wolverine records success, a duplicate Telegram message is possible. The delivery log correlates the submission and Telegram message IDs.

Both settings may be empty during development; in that state notifications cannot be delivered. Set both before relying on the feature. Setting only one is rejected at startup.

## Optional Cloudflare relay

When the VPS cannot reach Telegram directly, deploy `deploy/cloudflare/coffeepeek-proxy.mjs` to the existing `coffeepeek-proxy` Worker. Its Gemini `/v1beta/models/...:generateContent` route is preserved. In Cloudflare, open the Worker's **Settings > Variables and Secrets**, add a **Secret** named `TELEGRAM_MODERATION_BOT_TOKEN` with the same value as on the VPS, and deploy. Do not put the token in source code.

Set this additional value in the VPS `deploy/.env` and recreate only Moderation after deploying the updated backend:

```dotenv
TELEGRAM_MODERATION_RELAY_URL=https://coffeepeek-proxy.goloologo.workers.dev/telegram/sendMessage
```

Compose maps it to `TelegramModeration__RelayUrl`. This must be a trusted HTTPS endpoint without user credentials, query, or fragment. Empty keeps direct delivery. The client sends the existing bot token in the `Authorization: Bearer` header. The Worker verifies the token against its secret and forwards only the six allowlisted Telegram methods: `sendMessage`, `sendPhoto`, `sendDocument`, `getUpdates`, `answerCallbackQuery`, and `editMessageReplyMarkup`. Redirects are disabled, upstream errors retain their status, and network errors return a generic 502 without the secret URL. Do not log Authorization headers or request bodies in the Worker. No IPv6 or host-network changes are required.

Test the Worker locally without credentials or external calls with `node --test deploy/cloudflare/coffeepeek-proxy.test.mjs`. The live route should return 401 to an unauthenticated POST once its secret is configured (503 means the secret is missing; 404 means the route has not been deployed). Successful live delivery still requires checking the authenticated request and the application's durable queue. Failed notifications already in Wolverine's dead-letter table require a deliberate replay; enabling the relay does not replay them automatically.

The same Worker supports the current GPT menu parser at `POST /v1/chat/completions`. Set `OPENAI_BASE_URL=https://coffeepeek-proxy.goloologo.workers.dev/v1` in `deploy/.env`; keep the existing `OPENAI_API_KEY` and `OPENAI_MODEL`. Leave `OPENAI_PROXY_URL` empty when using this HTTPS relay. `/v1beta` is the legacy Gemini path and cannot be used as the GPT base URL. The Worker forwards the OpenAI Authorization header, model, menu photos, structured-output request, and API response; it does not translate between Gemini and OpenAI. The old Gemini route remains available for existing callers. OpenAI keys are supplied by the caller, so no additional OpenAI secret is needed in Cloudflare.

Production verification on 2026-10-12: Telegram delivery through the Worker succeeded, and the one explicitly approved failed notification reached Wolverine's `Handled` state. The other failed notifications were left unchanged. The Worker is placed near `aws:eu-central-1` (Frankfurt). GPT requests from the VPS still returned OpenAI `403 unsupported_country_region_territory`, including a control request with an invalid key, despite `cf-placement: local-FRA`. Therefore the VPS GPT configuration was not switched to this relay. Work on an alternative AI Gateway was stopped at the owner's request; no gateway was created. Do not treat Worker publication or a Frankfurt placement alone as proof that GPT parsing works from the VPS.

The Bot API request path starts with `/bot`: real bot tokens contain `:`, so a path without the leading slash is interpreted as a URI scheme instead of a path on `api.telegram.org`. HTTP failures and timeouts are retried through the durable queue after 10, 60 and 300 seconds; exhausted failures remain in the error queue.

New public check-in revisions without text (including whitespace) and without photos are approved automatically. The decision uses the normal revision-checked publication flow, and the Telegram notification identifies the automatic approval. Adding text or submitting photos still requires moderation. Existing submissions are not backfilled.
