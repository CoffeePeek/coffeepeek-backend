\getenv app_password CP_PG_APP_PASSWORD
\getenv migrator_password CP_PG_MIGRATOR_PASSWORD

BEGIN;

SELECT format('CREATE ROLE %I', role_name)
FROM (VALUES (:'app_role'), (:'migrator_role')) AS roles(role_name)
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = role_name)
\gexec

SET LOCAL password_encryption = 'scram-sha-256';
ALTER ROLE :"app_role" WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT PASSWORD :'app_password';
ALTER ROLE :"migrator_role" WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT PASSWORD :'migrator_password';

-- Do not reuse pre-existing role memberships that can grant access through SET ROLE.
SELECT format('REVOKE %I FROM %I', granted.rolname, member.rolname)
FROM pg_auth_members membership
JOIN pg_roles granted ON granted.oid = membership.roleid
JOIN pg_roles member ON member.oid = membership.member
WHERE member.rolname IN (:'app_role', :'migrator_role')
\gexec

-- Strip default cross-database access while keeping the bootstrap/maintenance role usable.
REVOKE ALL PRIVILEGES ON DATABASE :"database" FROM PUBLIC, :"app_role";
ALTER DATABASE :"database" OWNER TO :"migrator_role";
GRANT CONNECT ON DATABASE :"database" TO :"app_role";

CREATE SCHEMA IF NOT EXISTS wolverine AUTHORIZATION :"migrator_role";
ALTER SCHEMA wolverine OWNER TO :"migrator_role";
REVOKE ALL PRIVILEGES ON SCHEMA public, wolverine FROM PUBLIC, :"app_role";
GRANT USAGE, CREATE ON SCHEMA public TO :"migrator_role";
GRANT USAGE ON SCHEMA public, wolverine TO :"app_role";

-- Existing releases created objects under the cluster bootstrap role. Transfer only the
-- objects in the service schemas, leaving shared objects and extension members with their owner.
SELECT format('ALTER %s %I.%I OWNER TO %I',
              CASE c.relkind WHEN 'S' THEN 'SEQUENCE' WHEN 'v' THEN 'VIEW'
                             WHEN 'm' THEN 'MATERIALIZED VIEW' ELSE 'TABLE' END,
              n.nspname, c.relname, :'migrator_role')
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname IN ('public', 'wolverine') AND c.relkind IN ('r', 'p', 'S', 'v', 'm')
  AND c.relowner <> (SELECT oid FROM pg_roles WHERE rolname = :'migrator_role')
  AND NOT EXISTS (SELECT FROM pg_depend d WHERE d.classid = 'pg_class'::regclass
                  AND d.objid = c.oid AND d.deptype = 'e')
ORDER BY c.relkind = 'S', c.oid
\gexec

SELECT format('ALTER ROUTINE %I.%I(%s) OWNER TO %I',
              n.nspname, p.proname, pg_get_function_identity_arguments(p.oid), :'migrator_role')
FROM pg_proc p
JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname IN ('public', 'wolverine') AND p.prokind IN ('f', 'p')
  AND p.proowner <> (SELECT oid FROM pg_roles WHERE rolname = :'migrator_role')
  AND NOT EXISTS (SELECT FROM pg_depend d WHERE d.classid = 'pg_proc'::regclass
                  AND d.objid = p.oid AND d.deptype = 'e')
\gexec

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public, wolverine TO :"app_role";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public, wolverine TO :"app_role";
GRANT EXECUTE ON ALL ROUTINES IN SCHEMA public, wolverine TO :"app_role";
ALTER DEFAULT PRIVILEGES FOR ROLE :"migrator_role" IN SCHEMA public, wolverine
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO :"app_role";
ALTER DEFAULT PRIVILEGES FOR ROLE :"migrator_role" IN SCHEMA public, wolverine
    GRANT USAGE, SELECT ON SEQUENCES TO :"app_role";
ALTER DEFAULT PRIVILEGES FOR ROLE :"migrator_role" IN SCHEMA public, wolverine
    GRANT EXECUTE ON ROUTINES TO :"app_role";

COMMIT;
