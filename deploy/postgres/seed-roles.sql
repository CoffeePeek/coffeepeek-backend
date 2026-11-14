BEGIN;
LOCK TABLE "Roles" IN SHARE ROW EXCLUSIVE MODE;
INSERT INTO "Roles" ("Id", "Name", "CreatedAtUtc")
SELECT gen_random_uuid(), role.name, now()
FROM (VALUES ('User'), ('Admin'), ('Moderator'), ('Owner'), ('Employee'), ('Roaster')) AS role(name)
WHERE NOT EXISTS (SELECT 1 FROM "Roles" WHERE "Name" = role.name);
COMMIT;
