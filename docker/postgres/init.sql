-- Kreiranje aplikacijske uloge koja nije superuser kako bi PostgreSQL RLS bio strogo primijenjen
DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'finizv_app') THEN
        CREATE ROLE finizv_app LOGIN PASSWORD 'finizv_app_password' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
    END IF;
END
$$;

GRANT CONNECT ON DATABASE finizv TO finizv_app;
GRANT USAGE ON SCHEMA public TO finizv_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO finizv_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO finizv_app;
