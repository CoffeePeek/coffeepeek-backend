# Temporary shop covers: offline review gate (tracker #79)

This tool only reads files and writes a JSON report to stdout. It has **no apply mode, network access, database connection, Media upload or delete operation**. Do not commit any real manifest, rights ledger, download, or output: review privately first. The issue's production lifecycle is separate.

```sh
python3 dev/temporary-covers/temporary_covers.py \
  --batch pilot-79 --as-of 2026-12-18T12:00:00+03:00 \
  --manifest /review/manifest.csv --inventory /review/inventory.json \
  --rights /review/permissions.json --assets /review/staged > /review/report.json
python3 -B -m unittest discover -s dev/temporary-covers -v
```

All inputs use UTF-8. CSV files have headers; JSON files contain arrays of objects, not a single envelope. Production access is not needed. Do not use a public search result without an image as proof the shop has no permanent cover. Obtain a fresh authoritative inventory; if coverage is unknown mark it `unknown`.

- **Manifest**, one row per photo: `shopId` (non-zero UUID), `file` (relative staged file; optional for a URL-only lead), `sha256`, `sourceUrl` (public https URL; no embedded credentials, query or fragment), `credit`, `rightsId`, `expiresAt` (ISO 8601 timestamp with timezone). Prepare URLs offline by hand; this command never fetches a supplied URL. If the bytes are missing or have changed, a row cannot be a candidate. Supports JPEG, PNG, WebP by file signature, 25 MiB max. A signature is not complete image validation.
- **Inventory**, unique rows: `shopId`, `coverState` = `none` / `permanent` / `temporary` / `unknown`. Active temporary records additionally need `temporaryBatchId` and `temporarySha256`. Existing permanent covers and unknown shops are skipped. A different temporary cover is a conflict, never an implicit overwrite.
- **Rights ledger**, separately supplied **JSON** under control of the rights reviewer, not a claim scraped from a candidate URL: unique `rightsId`, `shopId`, `sha256`, `sourceUrl`, private `evidenceUrl`, `web: true`, `app: true`, `requiredCredit` (exact required string or empty if expressly not required), `validUntil` (timezone required). Use a conservative end date. A URL alone or an affirmative string instead of a JSON Boolean is insufficient. Verify the holder, license/evidence, applicability to these bytes and credit yourself before writing this ledger. Empty ledger: `[]`. The tool does not verify signatures, interpret a license, or grant rights.
- **Output**: `schemaVersion: 1`, `mode: "dry-run"`, `batchId`, UTC `asOf`, status counts `summary`, ordered `rows`. Each row includes 1-based `row`, normalized `shopId`, `status`, machine-readable `reason`, `sha256`, public `sourceUrl`, `credit`, `expiresAt`. Does not disclose evidence URL or local path. `candidate` means **ready for human review**, never authorization to publish. Remaining status values: `skip`, `duplicate`, `conflict`, `unconfirmed`, `invalid`. Different records for one UUID block every such row. The same image claimed at multiple shops requires manual resolution. Duplicate inventory/rights keys abort the entire report (exit 2). A successfully classified batch exits 0 even if all rows were excluded. Never gate publication on this process exit code.

## Operational boundaries

Re-running the same review against identical snapshots and a fixed `--as-of` produces the same result and no writes. This is **not** transactional import idempotency. Before a future apply, the server must recheck the current shop/cover, approvals and term inside a transaction, enforce a unique batch+shop key and a persistent withdrawn/revoked history, segregate temporary assets, and audit changes. Publication requires trusted Media ingest/decoding, permanent-cover priority, expiry on every read (including cached responses), and verified object/variant removal without affecting gallery or check-in photos. Do not enable a public write route on the strength of this script.
