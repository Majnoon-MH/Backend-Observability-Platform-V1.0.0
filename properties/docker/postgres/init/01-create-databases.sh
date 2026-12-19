#!/bin/sh
# Runs once, when the PostgreSQL data volume is first created (docker-entrypoint-initdb.d). An existing volume
# keeps its roles: recreate it after this file changes (docker compose ... down -v; docs/OPERATIONS.md).
#
# Platform database (D-030): "observability" owns the schema and applies migrations; "observability_app" is the
# least-privilege role the API connects as, with table grants from the migrations. Keycloak gets its own database.
# Only each database's own roles may connect to it.
set -eu

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v platform_password="$PLATFORM_DB_PASSWORD" \
  -v platform_app_password="$PLATFORM_APP_DB_PASSWORD" \
  -v keycloak_password="$KEYCLOAK_DB_PASSWORD" <<'EOSQL'
CREATE ROLE observability LOGIN PASSWORD :'platform_password';
CREATE ROLE observability_app LOGIN PASSWORD :'platform_app_password';
CREATE DATABASE observability OWNER observability;
REVOKE ALL ON DATABASE observability FROM PUBLIC;
GRANT CONNECT ON DATABASE observability TO observability_app;

CREATE ROLE keycloak LOGIN PASSWORD :'keycloak_password';
CREATE DATABASE keycloak OWNER keycloak;
REVOKE ALL ON DATABASE keycloak FROM PUBLIC;
EOSQL
