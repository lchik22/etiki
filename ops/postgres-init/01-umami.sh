#!/bin/bash
# Runs once on first postgres start: creates a separate database and role for
# umami so analytics data never shares the application database.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<-EOSQL
    CREATE USER umami WITH PASSWORD '${UMAMI_DB_PASSWORD:-umami_dev_password}';
    CREATE DATABASE umami OWNER umami;
EOSQL
