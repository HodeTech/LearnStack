-- Postgres init script — runs ONCE on a fresh `postgres-data` volume.
-- Creates the `keycloak` database the Keycloak service uses to store its
-- realm + user state. Keycloak shares the `learnstack` Postgres role + the
-- same Postgres instance (dev-only convenience; production isolates Keycloak
-- in its own Postgres cluster per Standards 12 § Database Operations).
--
-- Existing volumes skip this script. If the database is missing on a
-- retained development volume, run the statement below as its owner.

SELECT 'CREATE DATABASE keycloak OWNER learnstack'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'keycloak')
\gexec
