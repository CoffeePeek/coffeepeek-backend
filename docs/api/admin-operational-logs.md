# Administrative operational logs

The gateway exposes log reads and resolution changes only to a JWT with the `Admin` role. The endpoints do not proxy to an individual service and never accept a file path from the client.

## List

`GET /api/admin/logs`

| Query parameter | Meaning |
| --- | --- |
| `service` | Exact service: `gateway`, `account`, `shops`, `moderation`, or `media` |
| `level` | Exact level: `Information`, `Warning`, `Error`, or `Fatal` |
| `resolution` | `open` or `resolved`. Both values restrict results to `Error` and `Fatal`. Omit to keep the original behavior. |
| `q` | Case-insensitive text search in message, category, exception, or correlation ID; up to 200 characters |
| `from`, `to` | Inclusive ISO 8601 timestamps. The reader only exposes the last seven days. |
| `sort` | `desc` (default, newest first) or `asc` |
| `page`, `pageSize` | Defaults `1` and `50`; maximum `1000` and `200`, with `page * pageSize <= 10000` |

Response:

```json
{
  "items": [
    {
      "timestampUtc": "2026-11-12T10:00:00Z",
      "service": "shops",
      "level": "Error",
      "category": "CoffeePeek.ShopsService.ImportWorker",
      "eventId": 42,
      "message": "Import failed for batch 17",
      "exception": "System.InvalidOperationException: ...",
      "correlationId": "request-id",
      "traceId": "trace-id",
      "id": "opaque-error-id",
      "resolution": {
        "resolvedAtUtc": "2026-11-12T11:15:00Z",
        "resolvedBy": "45bfbcc2-f010-4772-b2c5-2c901f0eaef6"
      }
    }
  ],
  "total": 1,
  "page": 1,
  "pageSize": 50,
  "totalPages": 1
}
```

An invalid query returns HTTP 400 with `errorCode: INVALID_LOG_QUERY`. Responses use `Cache-Control: no-store`.

## Resolve or reopen

`PUT /api/admin/logs/resolution` accepts `{ "ids": ["<id from the list>"], "resolved": true }`.
Use `false` to reopen. Only `Error` and `Fatal` entries have an ID. An open entry has `resolution: null`.
The request accepts 1–200 IDs, applies them together, and returns HTTP 204. Repeating the same action preserves the existing resolution time and admin. If an entry has expired or the ID does not match the archive, the request returns HTTP 404 with `errorCode: LOG_ERROR_NOT_FOUND` and applies no changes.

Status applies to individual archived occurrences. A repeat gets its own ID and starts open. The gateway persists status on the operational log volume so it survives gateway restarts.

## Export

`GET /api/admin/logs/export` accepts the same filters and sort, plus `format=csv` (default) or `format=jsonl`. It downloads all matching records, up to 10,000. A larger result returns HTTP 422 with `errorCode: LOG_EXPORT_TOO_LARGE`; narrow the time range or other filters and retry. CSV flattens resolution to `resolvedAtUtc` and `resolvedBy`, protects spreadsheet formula cells, and uses UTF-8 with BOM.

## What is recorded

- `correlationId` is the `X-Correlation-Id` response header. Search for it with `q` to find a client's request in every service. The gateway keeps a client value of up to 128 letters, digits, `-`, `_`, `.` or `:`, and replaces anything else. Background message handlers have no correlation ID.
- `Service started` and `Service stopping` carry the deployed image tag.
- The gateway records responses with status 5xx, 403 or 429, and other requests that take 2 seconds or longer. Realtime connections are excluded. A slow client connection also counts toward the duration.
- Attribution rejections name the operation and the failed rule or fields, without request values.
- Private storage outages are recorded when they start, when the reason changes, every 5 minutes while they last, and when they end.
- Telegram polling network failures take one line. The third failure in a row includes the stack trace.
- Anonymous requests to protected endpoints and RabbitMQ sender setup are not recorded.

The log writer stores one JSON entry per line in daily, service-specific files. The writer removes files after seven days; the reader also excludes older entries before cleanup runs. The configured `OperationalLogs:Path` must be a shared directory visible to Gateway and the services.
