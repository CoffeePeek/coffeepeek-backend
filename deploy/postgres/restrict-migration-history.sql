\getenv app_role CP_PG_APP_ROLE
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE public."__EFMigrationsHistory" FROM :"app_role";
