-- Experimental Media schema contract, not registered as a runtime migration.
-- Existence of a receipt is not a permission grant or a publication decision.
CREATE SCHEMA media_import_staging;
REVOKE ALL ON SCHEMA media_import_staging FROM PUBLIC;
CREATE TABLE media_import_staging.receipts (
    asset_id uuid PRIMARY KEY CHECK (asset_id <> '00000000-0000-0000-0000-000000000000'),
    shop_id uuid NOT NULL,
    batch_id text NOT NULL CHECK (batch_id ~ '^[A-Za-z0-9][A-Za-z0-9_.-]{0,79}$'),
    position smallint NOT NULL CHECK (position BETWEEN 1 AND 3),
    content_sha256 text NOT NULL CHECK (content_sha256 ~ '^[0-9a-f]{64}$'),
    created_at timestamptz NOT NULL DEFAULT statement_timestamp(),
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz,
    CHECK (expires_at > created_at AND expires_at <= created_at + interval '7 days'),
    UNIQUE (shop_id, batch_id, position),
    UNIQUE (shop_id, batch_id, content_sha256)
);
REVOKE ALL ON media_import_staging.receipts FROM PUBLIC;
-- Fixed object path is derived internally from asset_id; no URL/key stored or projected.
CREATE VIEW media_import_staging.active_receipts AS
    SELECT asset_id, shop_id, batch_id, position, expires_at
      FROM media_import_staging.receipts
     WHERE revoked_at IS NULL AND expires_at > statement_timestamp();
REVOKE ALL ON media_import_staging.active_receipts FROM PUBLIC;
