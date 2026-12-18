using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoffeePeek.Shops.Persistance.Migrations;

// Additive SQL-owned tables/functions; intentionally no EF-managed entity or ModelSnapshot change.
[DbContext(typeof(ShopsDbContext))]
[Migration("20261218163000_AddYandexShopPhotoImportStaging")]
public sealed class AddYandexShopPhotoImportStaging : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public."YandexShopPhotoImportBatches" (
            "Id" text PRIMARY KEY CHECK (length("Id") BETWEEN 1 AND 80 AND ("Id" COLLATE "C") ~ '^[A-Za-z0-9][A-Za-z0-9_.-]*
            "ReviewedBy" uuid NOT NULL CHECK ("ReviewedBy" <> '00000000-0000-0000-0000-000000000000'),
            "ReviewedAtUtc" timestamptz NOT NULL,
            "WithdrawnAtUtc" timestamptz,
            "WithdrawnBy" uuid,
            CHECK (("WithdrawnAtUtc" IS NULL) = ("WithdrawnBy" IS NULL))
        );
        
        -- Rows may only be staged by a future trusted verifier after private immutable media ingest.
        CREATE TABLE public."YandexShopPhotoImportGrants" (
            "BatchId" text NOT NULL REFERENCES public."YandexShopPhotoImportBatches" ("Id"),
            "ShopId" uuid NOT NULL,
            "Position" smallint NOT NULL CHECK ("Position" BETWEEN 1 AND 3),
            "Source" text NOT NULL CHECK ("Source" = 'yandex_maps'),
            "SourceUrl" text NOT NULL CHECK ("SourceUrl" ~ '^https://(www\.)?yandex\.(by|ru|com)/maps/org/[^?#[:space:]]+$'),
            "AssetId" uuid NOT NULL UNIQUE CHECK ("AssetId" <> '00000000-0000-0000-0000-000000000000'),
            "Sha256" text NOT NULL CHECK (length("Sha256") = 64 AND ("Sha256" COLLATE "C") !~ '[^0123456789abcdef]'),
            "Credit" text NOT NULL,
            "EvidenceId" text NOT NULL CHECK (length(btrim("EvidenceId")) > 0),
            "WrittenPermissionForWeb" boolean NOT NULL CHECK ("WrittenPermissionForWeb"),
            "WrittenPermissionForApp" boolean NOT NULL CHECK ("WrittenPermissionForApp"),
            "ValidUntilUtc" timestamptz NOT NULL,
            "ExpiresAtUtc" timestamptz NOT NULL,
            "RevokedAtUtc" timestamptz,
            PRIMARY KEY ("BatchId","ShopId","Position"),
            UNIQUE ("BatchId","Sha256"),
            CHECK ("ExpiresAtUtc" <= "ValidUntilUtc")
        );
        
        -- After verification, a staged asset can only be revoked, never relabelled or extended.
        CREATE FUNCTION public.coffeepeek_preserve_yandex_grant()
        RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        BEGIN
            IF TG_OP = 'UPDATE' THEN
                IF OLD."RevokedAtUtc" IS NULL AND NEW."RevokedAtUtc" IS NOT NULL AND
                        (to_jsonb(OLD) - 'RevokedAtUtc') = (to_jsonb(NEW) - 'RevokedAtUtc') THEN
                    RETURN NEW;
                END IF;
            END IF;
            RAISE EXCEPTION 'Verified Yandex grants cannot be rewritten or removed';
        END;
        $function$;
        CREATE TRIGGER "TR_YandexImports_PreserveGrant"
            BEFORE UPDATE OR DELETE ON public."YandexShopPhotoImportGrants"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_preserve_yandex_grant();
        
        -- The fixed triples are real foreign keys, not a row count a caller can misstate.
        CREATE TABLE public."YandexShopPhotoImportReceipts" (
            "BatchId" text NOT NULL REFERENCES public."YandexShopPhotoImportBatches" ("Id"),
            "ShopId" uuid NOT NULL,
            "PhotoOne" smallint GENERATED ALWAYS AS (1::smallint) STORED,
            "PhotoTwo" smallint GENERATED ALWAYS AS (2::smallint) STORED,
            "PhotoThree" smallint GENERATED ALWAYS AS (3::smallint) STORED,
            "AttachedAtUtc" timestamptz NOT NULL,
            "EndedAtUtc" timestamptz,
            "EndReason" text,
            PRIMARY KEY ("BatchId","ShopId"),
            FOREIGN KEY ("BatchId","ShopId","PhotoOne") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            FOREIGN KEY ("BatchId","ShopId","PhotoTwo") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            FOREIGN KEY ("BatchId","ShopId","PhotoThree") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            CHECK ("EndReason" IS NULL OR "EndReason" IN ('batch_withdrawn', 'ordinary_photo', 'expired', 'grant_revoked')),
            CHECK (("EndedAtUtc" IS NULL) = ("EndReason" IS NULL))
        );
        CREATE UNIQUE INDEX "IX_YandexShopPhotoImportReceipts_ActiveShop"
            ON public."YandexShopPhotoImportReceipts" ("ShopId") WHERE "EndedAtUtc" IS NULL;
        
        CREATE FUNCTION public.coffeepeek_has_existing_shop_photo(p_shop uuid)
        RETURNS boolean LANGUAGE sql VOLATILE SET search_path = pg_catalog, public AS $function$
            SELECT EXISTS (SELECT 1 FROM public."ShopPhotos" WHERE "CoffeeShopId" = p_shop)
                OR EXISTS (
                    SELECT 1 FROM public."CheckIns" c JOIN public."CheckInPhotos" p ON p."CanonicalCheckInId" = c."Id"
                    WHERE c."ShopId" = p_shop
                );
        $function$;
        
        -- Admin-facing projection only. Does not expose evidence, storage keys or the verifier.
        CREATE VIEW public."YandexShopPhotoImportStatus" AS
        SELECT g."BatchId", g."ShopId", g."Position", g."Source", g."SourceUrl", g."AssetId", g."Sha256",
               g."Credit", g."ExpiresAtUtc", r."AttachedAtUtc", r."EndedAtUtc", r."EndReason",
               (s."Id" IS NOT NULL AND NOT s."IsHidden" AND s."Status" = 0 AND r."EndedAtUtc" IS NULL
                   AND NOT public.coffeepeek_has_existing_shop_photo(r."ShopId")
                   AND NOT EXISTS (
                       SELECT 1 FROM public."YandexShopPhotoImportGrants" x
                       WHERE x."BatchId" = r."BatchId" AND x."ShopId" = r."ShopId"
                         AND (x."ExpiresAtUtc" <= statement_timestamp() OR x."ValidUntilUtc" <= statement_timestamp() OR x."RevokedAtUtc" IS NOT NULL)
                   )) AS "DisplayEligible"
        FROM public."YandexShopPhotoImportReceipts" r
        JOIN public."YandexShopPhotoImportGrants" g USING ("BatchId","ShopId")
        LEFT JOIN public."Shops" s ON s."Id" = r."ShopId";
        
        CREATE FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(p_batch text, p_shop uuid,
            p_reviewed_revision bigint, p_reviewed_assets uuid[], p_branch_url text)
        RETURNS text LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_batch public."YandexShopPhotoImportBatches"%ROWTYPE;
            v_shop public."Shops"%ROWTYPE;
            v_now timestamptz;
            v_assets uuid[];
            v_count integer;
        BEGIN
            SELECT * INTO v_batch FROM public."YandexShopPhotoImportBatches" WHERE "Id" = p_batch FOR UPDATE;
            IF NOT FOUND OR v_batch."WithdrawnAtUtc" IS NOT NULL THEN RETURN 'batch_unavailable'; END IF;
            SELECT * INTO v_shop FROM public."Shops" WHERE "Id" = p_shop FOR UPDATE;
            IF NOT FOUND OR v_shop."IsHidden" OR v_shop."Status" <> 0 THEN RETURN 'not_published'; END IF;
            IF public.coffeepeek_has_existing_shop_photo(p_shop) THEN RETURN 'existing_photo'; END IF;
            v_now := clock_timestamp();
            -- Lock the independent reviewed claims and compare with the exact ordered approved asset IDs.
            PERFORM 1 FROM public."YandexShopPhotoImportGrants"
                WHERE "BatchId" = p_batch AND "ShopId" = p_shop ORDER BY "Position" FOR UPDATE;
            SELECT count(*), array_agg("AssetId" ORDER BY "Position") INTO v_count, v_assets
            FROM public."YandexShopPhotoImportGrants"
            WHERE "BatchId" = p_batch AND "ShopId" = p_shop AND "Source" = 'yandex_maps'
              AND "SourceUrl" = p_branch_url AND "RevokedAtUtc" IS NULL
              AND "WrittenPermissionForWeb" AND "WrittenPermissionForApp"
              AND "ExpiresAtUtc" > v_now AND "ValidUntilUtc" > v_now;
            IF v_count <> 3 OR v_assets IS DISTINCT FROM p_reviewed_assets THEN RETURN 'claim_set_mismatch'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "BatchId" = p_batch AND "ShopId" = p_shop AND "EndedAtUtc" IS NOT NULL)
                THEN RETURN 'ended'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "BatchId" = p_batch AND "ShopId" = p_shop)
                THEN RETURN 'already_attached'; END IF;
            IF p_reviewed_revision IS DISTINCT FROM v_shop."ProfileRevision" THEN RETURN 'stale_revision'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "ShopId" = p_shop AND "EndedAtUtc" IS NULL)
                THEN RETURN 'already_has_import'; END IF;
            INSERT INTO public."YandexShopPhotoImportReceipts" ("BatchId","ShopId","AttachedAtUtc")
                VALUES (p_batch,p_shop,v_now);
            RETURN 'attached';
        END;
        $function$;
        
        -- Tombstone, not physical delete. Scope is one import batch and one explicit origin.
        CREATE FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(p_batch text, p_actor uuid)
        RETURNS integer LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_now timestamptz := clock_timestamp();
            v_sets integer;
        BEGIN
            IF p_actor IS NULL OR p_actor = '00000000-0000-0000-0000-000000000000' THEN
                RAISE EXCEPTION 'A verified acting administrator is required';
            END IF;
            UPDATE public."YandexShopPhotoImportBatches"
               SET "WithdrawnAtUtc" = v_now, "WithdrawnBy" = p_actor
               WHERE "Id" = p_batch AND "WithdrawnAtUtc" IS NULL;
            IF NOT FOUND THEN RETURN 0; END IF;
            UPDATE public."YandexShopPhotoImportReceipts" SET "EndedAtUtc" = v_now, "EndReason" = 'batch_withdrawn'
                WHERE "BatchId" = p_batch AND "EndedAtUtc" IS NULL;
            GET DIAGNOSTICS v_sets = ROW_COUNT;
            RETURN v_sets * 3;
        END;
        $function$;
        
        -- Join the same shop-row locking protocol as import without changing ordinary photo bytes or rows.
        CREATE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo()
        RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_shop uuid;
        BEGIN
            IF TG_TABLE_NAME = 'ShopPhotos' THEN
                v_shop := NEW."CoffeeShopId";
            ELSE
                SELECT "ShopId" INTO v_shop FROM public."CheckIns" WHERE "Id" = NEW."CanonicalCheckInId" FOR UPDATE;
            END IF;
            IF v_shop IS NOT NULL THEN
                PERFORM 1 FROM public."Shops" WHERE "Id" = v_shop FOR UPDATE;
                UPDATE public."YandexShopPhotoImportReceipts"
                    SET "EndedAtUtc" = clock_timestamp(), "EndReason" = 'ordinary_photo'
                    WHERE "ShopId" = v_shop AND "EndedAtUtc" IS NULL;
            END IF;
            RETURN NEW;
        END;
        $function$;
        CREATE TRIGGER "TR_YandexImports_OnShopPhoto"
            BEFORE INSERT OR UPDATE OF "CoffeeShopId" ON public."ShopPhotos"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        CREATE TRIGGER "TR_YandexImports_OnCheckInPhoto"
            BEFORE INSERT OR UPDATE OF "CanonicalCheckInId" ON public."CheckInPhotos"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        
        -- No API/other-role access on migration. Keep caller privileges explicit.
        REVOKE ALL ON FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(text,uuid,bigint,uuid[],text) FROM PUBLIC;
        REVOKE ALL ON FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(text,uuid) FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER "TR_YandexImports_OnCheckInPhoto" ON public."CheckInPhotos";
        DROP TRIGGER "TR_YandexImports_OnShopPhoto" ON public."ShopPhotos";
        DROP FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        DROP FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(text,uuid);
        DROP FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(text,uuid,bigint,uuid[],text);
        DROP VIEW public."YandexShopPhotoImportStatus";
        DROP FUNCTION public.coffeepeek_has_existing_shop_photo(uuid);
        DROP TABLE public."YandexShopPhotoImportReceipts";
        DROP TABLE public."YandexShopPhotoImportGrants";
        DROP FUNCTION public.coffeepeek_preserve_yandex_grant();
        DROP TABLE public."YandexShopPhotoImportBatches";
        """);
}
),
            "ReviewedBy" uuid NOT NULL CHECK ("ReviewedBy" <> '00000000-0000-0000-0000-000000000000'),
            "ReviewedAtUtc" timestamptz NOT NULL,
            "WithdrawnAtUtc" timestamptz,
            "WithdrawnBy" uuid,
            CHECK (("WithdrawnAtUtc" IS NULL) = ("WithdrawnBy" IS NULL))
        );
        
        -- Rows may only be staged by a future trusted verifier after private immutable media ingest.
        CREATE TABLE public."YandexShopPhotoImportGrants" (
            "BatchId" text NOT NULL REFERENCES public."YandexShopPhotoImportBatches" ("Id"),
            "ShopId" uuid NOT NULL,
            "Position" smallint NOT NULL CHECK ("Position" BETWEEN 1 AND 3),
            "Source" text NOT NULL CHECK ("Source" = 'yandex_maps'),
            "SourceUrl" text NOT NULL CHECK ("SourceUrl" ~ '^https://(www\.)?yandex\.(by|ru|com)/maps/org/[^?#[:space:]]+$'),
            "AssetId" uuid NOT NULL UNIQUE CHECK ("AssetId" <> '00000000-0000-0000-0000-000000000000'),
            "Sha256" text NOT NULL CHECK ("Sha256" ~ '^[a-f0-9]{64}$'),
            "Credit" text NOT NULL,
            "EvidenceId" text NOT NULL CHECK (length(btrim("EvidenceId")) > 0),
            "WrittenPermissionForWeb" boolean NOT NULL CHECK ("WrittenPermissionForWeb"),
            "WrittenPermissionForApp" boolean NOT NULL CHECK ("WrittenPermissionForApp"),
            "ValidUntilUtc" timestamptz NOT NULL,
            "ExpiresAtUtc" timestamptz NOT NULL,
            "RevokedAtUtc" timestamptz,
            PRIMARY KEY ("BatchId","ShopId","Position"),
            UNIQUE ("BatchId","Sha256"),
            CHECK ("ExpiresAtUtc" <= "ValidUntilUtc")
        );
        
        -- After verification, a staged asset can only be revoked, never relabelled or extended.
        CREATE FUNCTION public.coffeepeek_preserve_yandex_grant()
        RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        BEGIN
            IF TG_OP = 'UPDATE' THEN
                IF OLD."RevokedAtUtc" IS NULL AND NEW."RevokedAtUtc" IS NOT NULL AND
                        (to_jsonb(OLD) - 'RevokedAtUtc') = (to_jsonb(NEW) - 'RevokedAtUtc') THEN
                    RETURN NEW;
                END IF;
            END IF;
            RAISE EXCEPTION 'Verified Yandex grants cannot be rewritten or removed';
        END;
        $function$;
        CREATE TRIGGER "TR_YandexImports_PreserveGrant"
            BEFORE UPDATE OR DELETE ON public."YandexShopPhotoImportGrants"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_preserve_yandex_grant();
        
        -- The fixed triples are real foreign keys, not a row count a caller can misstate.
        CREATE TABLE public."YandexShopPhotoImportReceipts" (
            "BatchId" text NOT NULL REFERENCES public."YandexShopPhotoImportBatches" ("Id"),
            "ShopId" uuid NOT NULL,
            "PhotoOne" smallint GENERATED ALWAYS AS (1::smallint) STORED,
            "PhotoTwo" smallint GENERATED ALWAYS AS (2::smallint) STORED,
            "PhotoThree" smallint GENERATED ALWAYS AS (3::smallint) STORED,
            "AttachedAtUtc" timestamptz NOT NULL,
            "EndedAtUtc" timestamptz,
            "EndReason" text,
            PRIMARY KEY ("BatchId","ShopId"),
            FOREIGN KEY ("BatchId","ShopId","PhotoOne") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            FOREIGN KEY ("BatchId","ShopId","PhotoTwo") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            FOREIGN KEY ("BatchId","ShopId","PhotoThree") REFERENCES public."YandexShopPhotoImportGrants" ("BatchId","ShopId","Position"),
            CHECK ("EndReason" IS NULL OR "EndReason" IN ('batch_withdrawn', 'ordinary_photo', 'expired', 'grant_revoked')),
            CHECK (("EndedAtUtc" IS NULL) = ("EndReason" IS NULL))
        );
        CREATE UNIQUE INDEX "IX_YandexShopPhotoImportReceipts_ActiveShop"
            ON public."YandexShopPhotoImportReceipts" ("ShopId") WHERE "EndedAtUtc" IS NULL;
        
        CREATE FUNCTION public.coffeepeek_has_existing_shop_photo(p_shop uuid)
        RETURNS boolean LANGUAGE sql VOLATILE SET search_path = pg_catalog, public AS $function$
            SELECT EXISTS (SELECT 1 FROM public."ShopPhotos" WHERE "CoffeeShopId" = p_shop)
                OR EXISTS (
                    SELECT 1 FROM public."CheckIns" c JOIN public."CheckInPhotos" p ON p."CanonicalCheckInId" = c."Id"
                    WHERE c."ShopId" = p_shop
                );
        $function$;
        
        -- Admin-facing projection only. Does not expose evidence, storage keys or the verifier.
        CREATE VIEW public."YandexShopPhotoImportStatus" AS
        SELECT g."BatchId", g."ShopId", g."Position", g."Source", g."SourceUrl", g."AssetId", g."Sha256",
               g."Credit", g."ExpiresAtUtc", r."AttachedAtUtc", r."EndedAtUtc", r."EndReason",
               (s."Id" IS NOT NULL AND NOT s."IsHidden" AND s."Status" = 0 AND r."EndedAtUtc" IS NULL
                   AND NOT public.coffeepeek_has_existing_shop_photo(r."ShopId")
                   AND NOT EXISTS (
                       SELECT 1 FROM public."YandexShopPhotoImportGrants" x
                       WHERE x."BatchId" = r."BatchId" AND x."ShopId" = r."ShopId"
                         AND (x."ExpiresAtUtc" <= statement_timestamp() OR x."ValidUntilUtc" <= statement_timestamp() OR x."RevokedAtUtc" IS NOT NULL)
                   )) AS "DisplayEligible"
        FROM public."YandexShopPhotoImportReceipts" r
        JOIN public."YandexShopPhotoImportGrants" g USING ("BatchId","ShopId")
        LEFT JOIN public."Shops" s ON s."Id" = r."ShopId";
        
        CREATE FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(p_batch text, p_shop uuid,
            p_reviewed_revision bigint, p_reviewed_assets uuid[], p_branch_url text)
        RETURNS text LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_batch public."YandexShopPhotoImportBatches"%ROWTYPE;
            v_shop public."Shops"%ROWTYPE;
            v_now timestamptz;
            v_assets uuid[];
            v_count integer;
        BEGIN
            SELECT * INTO v_batch FROM public."YandexShopPhotoImportBatches" WHERE "Id" = p_batch FOR UPDATE;
            IF NOT FOUND OR v_batch."WithdrawnAtUtc" IS NOT NULL THEN RETURN 'batch_unavailable'; END IF;
            SELECT * INTO v_shop FROM public."Shops" WHERE "Id" = p_shop FOR UPDATE;
            IF NOT FOUND OR v_shop."IsHidden" OR v_shop."Status" <> 0 THEN RETURN 'not_published'; END IF;
            IF public.coffeepeek_has_existing_shop_photo(p_shop) THEN RETURN 'existing_photo'; END IF;
            v_now := clock_timestamp();
            -- Lock the independent reviewed claims and compare with the exact ordered approved asset IDs.
            PERFORM 1 FROM public."YandexShopPhotoImportGrants"
                WHERE "BatchId" = p_batch AND "ShopId" = p_shop ORDER BY "Position" FOR UPDATE;
            SELECT count(*), array_agg("AssetId" ORDER BY "Position") INTO v_count, v_assets
            FROM public."YandexShopPhotoImportGrants"
            WHERE "BatchId" = p_batch AND "ShopId" = p_shop AND "Source" = 'yandex_maps'
              AND "SourceUrl" = p_branch_url AND "RevokedAtUtc" IS NULL
              AND "WrittenPermissionForWeb" AND "WrittenPermissionForApp"
              AND "ExpiresAtUtc" > v_now AND "ValidUntilUtc" > v_now;
            IF v_count <> 3 OR v_assets IS DISTINCT FROM p_reviewed_assets THEN RETURN 'claim_set_mismatch'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "BatchId" = p_batch AND "ShopId" = p_shop AND "EndedAtUtc" IS NOT NULL)
                THEN RETURN 'ended'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "BatchId" = p_batch AND "ShopId" = p_shop)
                THEN RETURN 'already_attached'; END IF;
            IF p_reviewed_revision IS DISTINCT FROM v_shop."ProfileRevision" THEN RETURN 'stale_revision'; END IF;
            IF EXISTS (SELECT 1 FROM public."YandexShopPhotoImportReceipts" WHERE "ShopId" = p_shop AND "EndedAtUtc" IS NULL)
                THEN RETURN 'already_has_import'; END IF;
            INSERT INTO public."YandexShopPhotoImportReceipts" ("BatchId","ShopId","AttachedAtUtc")
                VALUES (p_batch,p_shop,v_now);
            RETURN 'attached';
        END;
        $function$;
        
        -- Tombstone, not physical delete. Scope is one import batch and one explicit origin.
        CREATE FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(p_batch text, p_actor uuid)
        RETURNS integer LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_now timestamptz := clock_timestamp();
            v_sets integer;
        BEGIN
            IF p_actor IS NULL OR p_actor = '00000000-0000-0000-0000-000000000000' THEN
                RAISE EXCEPTION 'A verified acting administrator is required';
            END IF;
            UPDATE public."YandexShopPhotoImportBatches"
               SET "WithdrawnAtUtc" = v_now, "WithdrawnBy" = p_actor
               WHERE "Id" = p_batch AND "WithdrawnAtUtc" IS NULL;
            IF NOT FOUND THEN RETURN 0; END IF;
            UPDATE public."YandexShopPhotoImportReceipts" SET "EndedAtUtc" = v_now, "EndReason" = 'batch_withdrawn'
                WHERE "BatchId" = p_batch AND "EndedAtUtc" IS NULL;
            GET DIAGNOSTICS v_sets = ROW_COUNT;
            RETURN v_sets * 3;
        END;
        $function$;
        
        -- Join the same shop-row locking protocol as import without changing ordinary photo bytes or rows.
        CREATE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo()
        RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public AS $function$
        DECLARE
            v_shop uuid;
        BEGIN
            IF TG_TABLE_NAME = 'ShopPhotos' THEN
                v_shop := NEW."CoffeeShopId";
            ELSE
                SELECT "ShopId" INTO v_shop FROM public."CheckIns" WHERE "Id" = NEW."CanonicalCheckInId" FOR UPDATE;
            END IF;
            IF v_shop IS NOT NULL THEN
                PERFORM 1 FROM public."Shops" WHERE "Id" = v_shop FOR UPDATE;
                UPDATE public."YandexShopPhotoImportReceipts"
                    SET "EndedAtUtc" = clock_timestamp(), "EndReason" = 'ordinary_photo'
                    WHERE "ShopId" = v_shop AND "EndedAtUtc" IS NULL;
            END IF;
            RETURN NEW;
        END;
        $function$;
        CREATE TRIGGER "TR_YandexImports_OnShopPhoto"
            BEFORE INSERT OR UPDATE OF "CoffeeShopId" ON public."ShopPhotos"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        CREATE TRIGGER "TR_YandexImports_OnCheckInPhoto"
            BEFORE INSERT OR UPDATE OF "CanonicalCheckInId" ON public."CheckInPhotos"
            FOR EACH ROW EXECUTE FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        
        -- No API/other-role access on migration. Keep caller privileges explicit.
        REVOKE ALL ON FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(text,uuid,bigint,uuid[],text) FROM PUBLIC;
        REVOKE ALL ON FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(text,uuid) FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER "TR_YandexImports_OnCheckInPhoto" ON public."CheckInPhotos";
        DROP TRIGGER "TR_YandexImports_OnShopPhoto" ON public."ShopPhotos";
        DROP FUNCTION public.coffeepeek_end_yandex_set_on_ordinary_photo();
        DROP FUNCTION public.coffeepeek_withdraw_yandex_shop_photo_batch(text,uuid);
        DROP FUNCTION public.coffeepeek_attach_yandex_shop_photo_set(text,uuid,bigint,uuid[],text);
        DROP VIEW public."YandexShopPhotoImportStatus";
        DROP FUNCTION public.coffeepeek_has_existing_shop_photo(uuid);
        DROP TABLE public."YandexShopPhotoImportReceipts";
        DROP TABLE public."YandexShopPhotoImportGrants";
        DROP FUNCTION public.coffeepeek_preserve_yandex_grant();
        DROP TABLE public."YandexShopPhotoImportBatches";
        """);
}
