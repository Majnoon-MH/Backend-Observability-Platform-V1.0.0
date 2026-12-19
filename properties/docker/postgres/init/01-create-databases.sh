#!/bin/sh
# Runs once, when the PostgreSQL data volume is first created (docker-entrypoint-initdb.d).
# Creates the platform database and Keycloak's database, each owned by its own login role.
# Step 2 splits the platform role into a migration owner and a restricted application role (ARCHITECTURE section 3).
set -eu

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v platform_password="$PLATFORM_DB_PASSWORD" \
  -v keycloak_password="$KEYCLOAK_DB_PASSWORD" <<'EOSQL'
CREATE ROLE observability LOGIN PASSWORD :'platform_password';
CREATE DATABASE observability OWNER observability;

CREATE ROLE keycloak LOGIN PASSWORD :'keycloak_password';
CREATE DATABASE keycloak OWNER keycloak;
EOSQL
