-- Verify runtime access after both EF and Wolverine schemas have been provisioned.
\getenv app_role PGUSER
\getenv database PGDATABASE

BEGIN;

SELECT current_user = :'app_role' AND current_database() = :'database'
   AND has_table_privilege(current_user, 'public."__EFMigrationsHistory"', 'SELECT')
   AND NOT has_table_privilege(current_user, 'public."__EFMigrationsHistory"', 'INSERT,UPDATE,DELETE,TRUNCATE')
   AND has_table_privilege(current_user, 'wolverine.wolverine_incoming_envelopes', 'INSERT')
   AND has_table_privilege(current_user, 'wolverine.wolverine_outgoing_envelopes', 'INSERT')
   AND NOT has_schema_privilege(current_user, 'public', 'CREATE')
   AND NOT has_schema_privilege(current_user, 'wolverine', 'CREATE')
   AND NOT has_database_privilege(current_user, current_database(), 'CREATE')
   AND NOT EXISTS (
       SELECT FROM pg_database d
       WHERE d.datname IN ('cpaccountdb', 'cpshopsdb', 'cpmoderationdb', 'cpmediadb', 'postgres', 'template1')
         AND d.datname <> current_database() AND has_database_privilege(current_user, d.oid, 'CONNECT')
   ) AS privileges_ok
\gset
\if :privileges_ok
ROLLBACK;
\else
\echo Runtime PostgreSQL privileges do not match the service boundary.
SELECT 1 / 0;
\endif
