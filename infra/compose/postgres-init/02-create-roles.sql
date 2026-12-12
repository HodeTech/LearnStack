-- Postgres init script — runs ONCE on a fresh `postgres-data` volume, after
-- 01-create-keycloak-db.sql. Provisions the four-role baseline plus the confined
-- fifth provider-intake role of ADR-0097 and the confined sixth issuer-rebind role
-- of ADR-0104. The baseline is ADR-0003 Amendment 3, whose canonical definition is
-- docs/standards/05-database.md § Database roles.
--
-- WHY FOUR ROLES AND NOT ONE. The single `POSTGRES_USER` this stack used to run
-- everything as owns every table it creates, and an owner bypasses its own
-- policies unless FORCE ROW LEVEL SECURITY is set — and even under FORCE, a
-- runtime that IS the owner defeats the separation the policies exist to make.
-- Every isolation test would then pass against policies that constrain nothing.
--
-- PASSWORDS COME FROM THE ENVIRONMENT. `\getenv` reads each one from the
-- container env, which infra/compose/dev.yml supplies as `${VAR:-…}` with a
-- matching row in `.env.example`, per Standards 12 § Local Infrastructure —
-- compose files carry no bare credential literals. If a variable is unset the
-- placeholder stays unbound and this script fails, which aborts initdb and stops
-- the container: a loud failure rather than passwordless runtime roles.

\getenv migration_pw LEARNSTACK_MIGRATION_PW
\getenv app_pw       LEARNSTACK_APP_PW
\getenv platform_pw  LEARNSTACK_PLATFORM_PW
\getenv outbox_pw    LEARNSTACK_OUTBOX_PW
\getenv ingress_pw   LEARNSTACK_IDENTITY_INGRESS_PW
\getenv rebind_pw    LEARNSTACK_IDENTITY_REBIND_PW
\getenv db           POSTGRES_DB

-- Idempotent in the shape 01-create-keycloak-db.sql already uses: PostgreSQL has
-- no CREATE ROLE IF NOT EXISTS, so the statement is generated only when the role
-- is absent and executed with \gexec. `format(%L)` quotes the password for SQL;
-- psql has already substituted `:'x'` into a literal, so the value is never
-- concatenated into the statement text unescaped.
SELECT format('CREATE ROLE learnstack_migration LOGIN PASSWORD %L NOBYPASSRLS', :'migration_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_migration')
\gexec

SELECT format('CREATE ROLE learnstack_app LOGIN PASSWORD %L NOBYPASSRLS', :'app_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_app')
\gexec

-- BYPASSRLS on these two is bounded by GRANTs, not by policies: the attribute
-- bypasses policies and nothing else, so a role holding it with no table
-- privilege gets `permission denied for table`. The GRANT matrix in
-- Standards 05 is the whole of that bound, and every grant is written in the
-- migration that creates its table — there is deliberately no
-- ALTER DEFAULT PRIVILEGES, so a new table nobody granted fails loudly instead
-- of silently widening a bypass role.
SELECT format('CREATE ROLE learnstack_platform LOGIN PASSWORD %L BYPASSRLS', :'platform_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_platform')
\gexec

SELECT format('CREATE ROLE learnstack_outbox_admin LOGIN PASSWORD %L BYPASSRLS', :'outbox_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_outbox_admin')
\gexec

SELECT format('CREATE ROLE learnstack_identity_ingress LOGIN NOINHERIT PASSWORD %L NOBYPASSRLS', :'ingress_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_identity_ingress')
\gexec

-- The sixth role belongs to the offline issuer-rebind tool alone (ADR-0104): no API,
-- worker or seeder host is ever given its credential. NOINHERIT and NOBYPASSRLS like
-- the fifth, so its few grants are bounded by policies and nothing is inherited.
SELECT format('CREATE ROLE learnstack_identity_rebind LOGIN NOINHERIT PASSWORD %L NOBYPASSRLS', :'rebind_pw')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'learnstack_identity_rebind')
\gexec

-- Then CONVERGE, unconditionally. The creates above fire only when the role is
-- absent, so on a cluster that already has them — the documented recovery path
-- is "apply this file by hand, it is idempotent" — a changed password in `.env`
-- would have had no effect at all, and `make migrate` would keep failing with
-- `password authentication failed` while the script reported success.
--
-- The bypass attribute is re-asserted for the same reason and a sharper one: it
-- is the security-critical half. A role that acquired BYPASSRLS out of band makes
-- every policy in the database inert, and re-running this file is the cheapest
-- way to put it back. (The runtime refuses to start against such a role anyway —
-- the composition root asks the server `rolbypassrls OR rolsuper` on every
-- physical connection — but this is what fixes it rather than reporting it.)
-- NOSUPERUSER on all six, and it is not decoration: a SUPERUSER bypasses row
-- security whatever `rolbypassrls` says — measured — so a superuser
-- learnstack_app makes every policy in the database inert while the attribute
-- this script converges still reads `f`. NOCREATEDB / NOCREATEROLE /
-- NOREPLICATION for the same reason in miniature: none of the six needs any of
-- them, learnstack_migration owns tables rather than databases or roles, and an
-- attribute nothing needs is one an escalation can use.
ALTER ROLE learnstack_migration    WITH LOGIN PASSWORD :'migration_pw'
    NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE learnstack_app          WITH LOGIN PASSWORD :'app_pw'
    NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE learnstack_platform     WITH LOGIN PASSWORD :'platform_pw'
    BYPASSRLS   NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE learnstack_outbox_admin WITH LOGIN PASSWORD :'outbox_pw'
    BYPASSRLS   NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;

ALTER ROLE learnstack_identity_ingress WITH LOGIN PASSWORD :'ingress_pw'
    NOINHERIT NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;

ALTER ROLE learnstack_identity_rebind WITH LOGIN PASSWORD :'rebind_pw'
    NOINHERIT NOBYPASSRLS NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;

-- And revoke every role MEMBERSHIP the six hold. Attributes were only half of
-- it: `GRANT learnstack_platform TO learnstack_app` leaves learnstack_app's own
-- rolbypassrls false and still lets it `SET ROLE learnstack_platform` — measured,
-- directly and through a bridge role holding the membership on its behalf. None
-- of the six needs to be a member of anything; every privilege they hold is
-- granted to them directly, in the migration that creates each table.
--
-- Generated per membership rather than written as a fixed list of REVOKEs, because the
-- grantor is not knowable in advance and a bridge role has no fixed name. No
-- rows means no statements, so a clean cluster is a no-op.
SELECT format('REVOKE %I FROM %I', granted.rolname, member.rolname)
FROM pg_auth_members am
JOIN pg_roles granted ON granted.oid = am.roleid
JOIN pg_roles member  ON member.oid  = am.member
WHERE granted.rolname IN ('learnstack_identity_ingress', 'learnstack_identity_rebind')
   OR member.rolname IN ('learnstack_migration', 'learnstack_app', 'learnstack_platform',
                         'learnstack_outbox_admin', 'learnstack_identity_ingress', 'learnstack_identity_rebind')
\gexec

-- No `GRANT learnstack_platform TO learnstack_app`, ever. Membership would make
-- BYPASSRLS a standing capability of the application role, reachable from any
-- code path that can execute `SET ROLE` — and a plain SET ROLE survives COMMIT on
-- a PgBouncer transaction-pooled connection, into the next tenant's request.
-- EnterPlatformAdminScope reaches the platform role by a second, separately
-- credentialed connection instead (Standards 05 § How EnterPlatformAdminScope
-- reaches learnstack_platform).

-- PUBLIC holds CONNECT and TEMPORARY on every database by default, so the grant
-- below adds nothing until that default is removed. Revoke first, and the
-- explicit grants become the whole of the reach INTO THIS DATABASE — measured:
-- afterwards `pg_database.datacl` carries no `=Tc` entry for PUBLIC, only the
-- `c` grants and the owner's.
--
-- Scope is exactly one database, and that is worth saying because it is easy to
-- read as more. Measured: `learnstack_app` can still connect to `keycloak` and
-- `postgres`, because PUBLIC's default there is untouched. That is accepted. The
-- `keycloak` database is a dev-only convenience — 01-create-keycloak-db.sql
-- creates it and Keycloak connects to it as POSTGRES_USER (01's own comment says
-- so, and calls the shared role a dev-only convenience) — so it is not a boundary
-- anything relies on here. The boundary that
-- matters is inside `:"db"`, and it is the policies plus the grant matrix, not
-- the ability to open a connection.
--
-- :"db" quotes as an identifier. The database name is POSTGRES_DB, which .env may
-- override, so the literal `learnstack` would name a database that need not
-- exist.
REVOKE CONNECT, TEMPORARY ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"db"
    TO learnstack_migration, learnstack_app, learnstack_platform, learnstack_outbox_admin, learnstack_identity_ingress,
       learnstack_identity_rebind;

-- Transaction-scoped creation receipts belong only to the trigger owner.
REVOKE TEMPORARY ON DATABASE :"db" FROM learnstack_app, learnstack_platform, learnstack_outbox_admin,
    learnstack_identity_ingress, learnstack_identity_rebind;
GRANT TEMPORARY ON DATABASE :"db" TO learnstack_migration;

-- Since PostgreSQL 15 the public schema no longer grants CREATE to PUBLIC, and
-- the schema is owned by pg_database_owner. Without the CREATE grant below the
-- first migration fails with "permission denied for schema public" — and the
-- tempting fix, making the migration role a superuser or the database owner,
-- reinstates exactly the ownership arrangement FORCE ROW LEVEL SECURITY exists
-- to defeat.
REVOKE ALL   ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO learnstack_migration;
GRANT USAGE         ON SCHEMA public
    TO learnstack_app, learnstack_platform, learnstack_outbox_admin, learnstack_identity_ingress,
       learnstack_identity_rebind;

-- No per-table grants here. This script runs at initdb time, before any table
-- exists, and under the entrypoint's ON_ERROR_STOP a single
-- `relation "…" does not exist` aborts the whole init and the container never
-- becomes healthy. Table grants live in the migration that creates each table.

-- ADR-0109. The projection is never a connection principal. Install the cluster
-- role once before the database-local schema and grants in 03-audit-export.sql.
DO $projection$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'learnstack_audit_export') THEN
        CREATE ROLE learnstack_audit_export NOLOGIN NOINHERIT NOBYPASSRLS;
    END IF;
    ALTER ROLE learnstack_audit_export NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE
        NOREPLICATION NOBYPASSRLS PASSWORD NULL;
    IF EXISTS (SELECT 1 FROM pg_auth_members
        WHERE roleid='learnstack_audit_export'::regrole OR member='learnstack_audit_export'::regrole) THEN
        RAISE EXCEPTION 'Remove all audit projection role memberships before deployment.';
    END IF;
END $projection$;
