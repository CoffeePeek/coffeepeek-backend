-- Isolated PostgreSQL service, all fixtures & roles rolled back.
\set ON_ERROR_STOP 1
BEGIN;
\i dev/temporary-covers/media-receipts.sql
\i dev/temporary-covers/media-review-bytes.sql
CREATE ROLE review_fixture;
GRANT USAGE ON SCHEMA media_import_staging TO review_fixture;
GRANT EXECUTE ON FUNCTION media_import_staging.stage_triple(uuid,text,bytea[],text[]), media_import_staging.read_review(uuid,text,smallint) TO review_fixture;
INSERT INTO media_import_staging.receipts(asset_id,shop_id,batch_id,position,content_sha256,expires_at)
SELECT gen_random_uuid(),'00000000-0000-4000-8000-000000000100','fixture',pos,encode(sha256(convert_to(pos::text,'UTF8')),'hex'),now()+ interval '1 day' FROM generate_series(1,3) pos;
DO $D$ BEGIN IF (SELECT count(*) FROM media_import_staging.receipts WHERE source='yandex_maps')<>3 THEN RAISE EXCEPTION 'missing per-photo provenance'; END IF; END $D$;
SET LOCAL ROLE review_fixture;
DO $$ BEGIN
 IF media_import_staging.stage_triple('00000000-0000-4000-8000-000000000100','fixture',ARRAY['1','2','3']::bytea[],ARRAY['image/png','image/png','image/png'])
 THEN RAISE EXCEPTION 'receipt alone gave upload access'; END IF;
 IF has_table_privilege(current_user,'media_import_staging.private_review_grants','INSERT') OR
    has_table_privilege(current_user,'media_import_staging.private_review_bytes','SELECT')
 THEN RAISE EXCEPTION 'private tables directly accessible'; END IF;
END $$;
RESET ROLE;
INSERT INTO media_import_staging.private_review_grants SELECT asset_id,'fixture-rights','branch-revision-1' FROM media_import_staging.receipts;
SET LOCAL ROLE review_fixture;
DO $$ DECLARE s uuid:='00000000-0000-4000-8000-000000000100'; t text[]:=ARRAY['image/png','image/png','image/png']; BEGIN
 IF media_import_staging.stage_triple(s,'other',ARRAY['3','1','2']::bytea[],t) OR
    media_import_staging.stage_triple(gen_random_uuid(),'fixture',ARRAY['3','1','2']::bytea[],t) OR
    media_import_staging.stage_triple(s,'fixture',ARRAY['1','1','2']::bytea[],t) OR
    media_import_staging.stage_triple(s,'fixture',ARRAY['1','2','4']::bytea[],t)
 THEN RAISE EXCEPTION 'invalid set accepted'; END IF;
 IF EXISTS(SELECT 1 FROM media_import_staging.read_review(s,'fixture',1::smallint)) THEN RAISE EXCEPTION 'partial set visible'; END IF;
 IF NOT media_import_staging.stage_triple(s,'fixture',ARRAY['3','1','2']::bytea[],t)
 OR NOT media_import_staging.stage_triple(s,'fixture',ARRAY['2','3','1']::bytea[],t)
 THEN RAISE EXCEPTION 'valid set or replay failed'; END IF;
 FOR i IN 1..3 LOOP
 IF (SELECT convert_from(body,'UTF8') FROM media_import_staging.read_review(s,'fixture',i::smallint)) IS DISTINCT FROM i::text THEN RAISE EXCEPTION 'wrong bytes for position'; END IF;
 END LOOP;
END $$;
RESET ROLE;
UPDATE media_import_staging.receipts SET revoked_at=now() WHERE position=2;
DO $$ BEGIN IF EXISTS(SELECT 1 FROM media_import_staging.private_review_bytes) THEN RAISE EXCEPTION 'revoked set retained'; END IF; END $$;
-- Model physically retained bytes just after TTL passes, before the scheduled purge.
INSERT INTO media_import_staging.receipts(asset_id,shop_id,batch_id,position,content_sha256,created_at,expires_at)
SELECT gen_random_uuid(),'00000000-0000-4000-8000-000000000101','expired',pos,encode(sha256(convert_to(pos::text,'UTF8')),'hex'),now()-interval '2 days',now()-interval '1 day' FROM generate_series(1,3) pos;
INSERT INTO media_import_staging.private_review_grants SELECT asset_id,'synthetic-only','v1' FROM media_import_staging.receipts WHERE batch_id='expired';
INSERT INTO media_import_staging.private_review_bytes SELECT asset_id,convert_to(position::text,'UTF8'),'image/png' FROM media_import_staging.receipts WHERE batch_id='expired';
DO $expiry$ BEGIN
 IF EXISTS(SELECT 1 FROM media_import_staging.read_review('00000000-0000-4000-8000-000000000101','expired',1::smallint)) THEN RAISE EXCEPTION 'expired review readable'; END IF;
 IF media_import_staging.purge_expired_review() <> 3 THEN RAISE EXCEPTION 'expired bytes not removed'; END IF;
END $expiry$;
ROLLBACK;
