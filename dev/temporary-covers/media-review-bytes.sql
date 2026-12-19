-- Operator-applied ONLY to an isolated review database after media-receipts.sql.
-- Run as schema owner inside a transaction. No GRANT to any application or PUBLIC.
-- Receipts alone never authorize saving or reading bytes.
ALTER TABLE media_import_staging.receipts
 ADD COLUMN source text GENERATED ALWAYS AS ('yandex_maps'::text) STORED NOT NULL;
CREATE TABLE media_import_staging.private_review_grants (
 asset_id uuid PRIMARY KEY REFERENCES media_import_staging.receipts(asset_id) ON DELETE CASCADE,
 evidence_reference text NOT NULL CHECK (length(trim(evidence_reference)) BETWEEN 1 AND 256),
 shop_revision text NOT NULL CHECK (length(trim(shop_revision)) BETWEEN 1 AND 128)
);
CREATE TABLE media_import_staging.private_review_bytes (
 asset_id uuid PRIMARY KEY REFERENCES media_import_staging.private_review_grants(asset_id) ON DELETE CASCADE,
 body bytea NOT NULL CHECK (octet_length(body) BETWEEN 1 AND 2097152),
 mime text NOT NULL CHECK (mime IN ('image/png','image/jpeg','image/webp'))
);
CREATE FUNCTION media_import_staging.freeze_review_binding() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF (to_jsonb(NEW) - 'revoked_at' - 'source') IS DISTINCT FROM (to_jsonb(OLD) - 'revoked_at' - 'source')
 OR (OLD.revoked_at IS NOT NULL AND NEW.revoked_at IS DISTINCT FROM OLD.revoked_at) THEN
   RAISE EXCEPTION 'immutable receipt';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER freeze_review_binding BEFORE UPDATE ON media_import_staging.receipts
FOR EACH ROW EXECUTE FUNCTION media_import_staging.freeze_review_binding();

CREATE FUNCTION media_import_staging.drop_revoked_review_bytes() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF TG_OP='DELETE' THEN
   DELETE FROM media_import_staging.private_review_bytes WHERE asset_id IN
    (SELECT r.asset_id FROM media_import_staging.receipts r WHERE r.shop_id=OLD.shop_id AND r.batch_id=OLD.batch_id);
   RETURN OLD;
 END IF;
 IF NEW.revoked_at IS NOT NULL THEN
   DELETE FROM media_import_staging.private_review_bytes
   WHERE asset_id IN (SELECT r.asset_id FROM media_import_staging.receipts r WHERE r.shop_id=NEW.shop_id AND r.batch_id=NEW.batch_id);
 END IF;
 RETURN NULL;
END $$;
CREATE TRIGGER drop_deleted_review BEFORE DELETE ON media_import_staging.receipts
FOR EACH ROW EXECUTE FUNCTION media_import_staging.drop_revoked_review_bytes();
CREATE TRIGGER drop_revoked_review AFTER UPDATE OF revoked_at ON media_import_staging.receipts
FOR EACH ROW EXECUTE FUNCTION media_import_staging.drop_revoked_review_bytes();

CREATE FUNCTION media_import_staging.stage_triple(s uuid,b text, bodies bytea[], types text[]) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE n int := 0; rec record; i int; hashes text[];
BEGIN
 IF cardinality(bodies) IS DISTINCT FROM 3 OR cardinality(types) IS DISTINCT FROM 3 OR
    array_lower(bodies,1) IS DISTINCT FROM 1 OR array_lower(types,1) IS DISTINCT FROM 1 OR
    EXISTS (SELECT 1 FROM unnest(bodies) v WHERE v IS NULL OR octet_length(v) NOT BETWEEN 1 AND 2097152) OR
    EXISTS (SELECT 1 FROM unnest(types) v WHERE v IS NULL OR v NOT IN ('image/png','image/jpeg','image/webp')) THEN RETURN false; END IF;
 SELECT array_agg(encode(sha256(v),'hex') ORDER BY ord) INTO hashes FROM unnest(bodies) WITH ORDINALITY AS u(v,ord);
 IF (SELECT count(DISTINCT h) FROM unnest(hashes) h) <> 3 THEN RETURN false; END IF;
 -- Lock all three permissions and receipts in stable order before writing anything.
 FOR rec IN SELECT r.content_sha256 FROM media_import_staging.receipts r
   JOIN media_import_staging.private_review_grants g USING(asset_id)
   WHERE r.shop_id=s AND r.batch_id=b AND r.revoked_at IS NULL AND r.expires_at>clock_timestamp()
   ORDER BY r.position FOR UPDATE OF r,g LOOP
   IF NOT (rec.content_sha256 = ANY(hashes)) THEN RETURN false; END IF;
   n := n+1;
 END LOOP;
 IF n <> 3 OR (SELECT count(DISTINCT g.shop_revision) FROM media_import_staging.receipts r JOIN media_import_staging.private_review_grants g USING(asset_id) WHERE r.shop_id=s AND r.batch_id=b) <> 1 THEN RETURN false; END IF;
 INSERT INTO media_import_staging.private_review_bytes(asset_id,body,mime)
 SELECT r.asset_id,bodies[array_position(hashes,r.content_sha256)],types[array_position(hashes,r.content_sha256)]
 FROM media_import_staging.receipts r WHERE r.shop_id=s AND r.batch_id=b
 ON CONFLICT(asset_id) DO NOTHING;
 RETURN true;
END $$;
CREATE FUNCTION media_import_staging.read_review(s uuid,b text,p smallint) RETURNS TABLE(body bytea,mime text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
 WITH allowed AS (
  SELECT r.asset_id,r.position FROM media_import_staging.receipts r
  JOIN media_import_staging.private_review_grants g USING(asset_id)
  JOIN media_import_staging.private_review_bytes a USING(asset_id)
  WHERE r.shop_id=s AND r.batch_id=b AND r.revoked_at IS NULL AND r.expires_at>statement_timestamp()
 )
 SELECT a.body,a.mime FROM allowed ok JOIN media_import_staging.private_review_bytes a USING(asset_id)
 WHERE ok.position=p AND (SELECT count(*) FROM allowed)=3;
$$;
CREATE FUNCTION media_import_staging.protect_review_grant() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
 IF TG_OP='UPDATE' THEN RAISE EXCEPTION 'immutable grant'; END IF;
 DELETE FROM media_import_staging.private_review_bytes a
 USING media_import_staging.receipts r,media_import_staging.receipts sibling
 WHERE r.asset_id=OLD.asset_id AND r.shop_id=sibling.shop_id AND r.batch_id=sibling.batch_id AND a.asset_id=sibling.asset_id;
 RETURN OLD;
END $$;
CREATE TRIGGER protect_review_grant BEFORE DELETE OR UPDATE ON media_import_staging.private_review_grants
FOR EACH ROW EXECUTE FUNCTION media_import_staging.protect_review_grant();
-- Owner/maintenance caller only: remove the entire set when a receipt has expired.
CREATE FUNCTION media_import_staging.purge_expired_review() RETURNS bigint
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $$
DECLARE affected bigint;
BEGIN
 DELETE FROM media_import_staging.private_review_bytes a USING media_import_staging.receipts r
 WHERE a.asset_id=r.asset_id AND EXISTS (SELECT 1 FROM media_import_staging.receipts sibling
   WHERE sibling.shop_id=r.shop_id AND sibling.batch_id=r.batch_id AND
   (sibling.revoked_at IS NOT NULL OR sibling.expires_at <= statement_timestamp()));
 GET DIAGNOSTICS affected=ROW_COUNT;
 RETURN affected;
END $$;
REVOKE ALL ON ALL TABLES IN SCHEMA media_import_staging FROM PUBLIC;
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA media_import_staging FROM PUBLIC;
-- Explicitly grant the dedicated review login USAGE on the schema and EXECUTE on
-- stage_triple(uuid,text,bytea[],text[]) and read_review(uuid,text,smallint) only.
-- It must NOT own any schema, table or function, mint permissions or inherit other roles.
