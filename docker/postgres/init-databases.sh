#!/bin/sh

# The PostgreSQL entrypoint can either source this file or execute it.
(
    set -eu

    : "${POSTGRES_USER:?Set POSTGRES_USER}"
    : "${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD}"
    : "${DEALDROP_DB_USER:?Set DEALDROP_DB_USER}"
    : "${DEALDROP_DB_PASSWORD:?Set DEALDROP_DB_PASSWORD}"
    : "${DEALDROP_MIGRATION_DB_USER:?Set DEALDROP_MIGRATION_DB_USER}"
    : "${DEALDROP_MIGRATION_DB_PASSWORD:?Set DEALDROP_MIGRATION_DB_PASSWORD}"
    : "${PAYMENT_MOCK_DB_USER:?Set PAYMENT_MOCK_DB_USER}"
    : "${PAYMENT_MOCK_DB_PASSWORD:?Set PAYMENT_MOCK_DB_PASSWORD}"
    : "${PAYMENT_MOCK_MIGRATION_DB_USER:?Set PAYMENT_MOCK_MIGRATION_DB_USER}"
    : "${PAYMENT_MOCK_MIGRATION_DB_PASSWORD:?Set PAYMENT_MOCK_MIGRATION_DB_PASSWORD}"
    bootstrap_database="${POSTGRES_DB:-postgres}"

    require_distinct() {
        message="$1"
        shift
        while [ "$#" -gt 1 ]; do
            candidate="$1"
            shift
            for other in "$@"; do
                if [ "$candidate" = "$other" ]; then
                    printf '%s\n' "$message" >&2
                    exit 1
                fi
            done
        done
    }

    require_distinct 'Use distinct bootstrap, runtime, and migration account names.' \
        "$POSTGRES_USER" "$DEALDROP_DB_USER" "$DEALDROP_MIGRATION_DB_USER" \
        "$PAYMENT_MOCK_DB_USER" "$PAYMENT_MOCK_MIGRATION_DB_USER"
    require_distinct 'Use different passwords for all five PostgreSQL accounts.' \
        "$POSTGRES_PASSWORD" "$DEALDROP_DB_PASSWORD" "$DEALDROP_MIGRATION_DB_PASSWORD" \
        "$PAYMENT_MOCK_DB_PASSWORD" "$PAYMENT_MOCK_MIGRATION_DB_PASSWORD"

    case "$bootstrap_database" in
        dealdrop_db|payment_mock_db)
            printf '%s\n' 'POSTGRES_DB must differ from the two application databases.' >&2
            exit 1
            ;;
    esac

    PGHOSTADDR= psql --no-psqlrc --no-password --host=/var/run/postgresql \
        --username="$POSTGRES_USER" --dbname=postgres \
        --set=ON_ERROR_STOP=1 --set=VERBOSITY=terse \
        --set=bootstrap_database="$bootstrap_database" <<'SQL'
\getenv dealdrop_runtime DEALDROP_DB_USER
\getenv dealdrop_runtime_password DEALDROP_DB_PASSWORD
\getenv dealdrop_migration DEALDROP_MIGRATION_DB_USER
\getenv dealdrop_migration_password DEALDROP_MIGRATION_DB_PASSWORD
\getenv payment_mock_runtime PAYMENT_MOCK_DB_USER
\getenv payment_mock_runtime_password PAYMENT_MOCK_DB_PASSWORD
\getenv payment_mock_migration PAYMENT_MOCK_MIGRATION_DB_USER
\getenv payment_mock_migration_password PAYMENT_MOCK_MIGRATION_DB_PASSWORD

-- Avoid logging bootstrap statements that contain passwords.
SET log_statement = 'none';
SET log_min_error_statement = 'panic';

BEGIN;
CREATE ROLE :"dealdrop_runtime" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'dealdrop_runtime_password';
CREATE ROLE :"dealdrop_migration" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'dealdrop_migration_password';
CREATE ROLE :"payment_mock_runtime" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'payment_mock_runtime_password';
CREATE ROLE :"payment_mock_migration" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
    PASSWORD :'payment_mock_migration_password';
COMMIT;

CREATE DATABASE dealdrop_db;
CREATE DATABASE payment_mock_db;

REVOKE ALL ON DATABASE dealdrop_db, payment_mock_db, postgres, template1 FROM PUBLIC;
REVOKE ALL ON DATABASE :"bootstrap_database" FROM PUBLIC;
GRANT CONNECT ON DATABASE dealdrop_db TO :"dealdrop_runtime", :"dealdrop_migration";
GRANT CONNECT ON DATABASE payment_mock_db TO :"payment_mock_runtime", :"payment_mock_migration";

-- Migrations grant runtime privileges explicitly for each object they create.
\connect dealdrop_db
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO :"dealdrop_migration";
GRANT USAGE ON SCHEMA public TO :"dealdrop_runtime";

\connect payment_mock_db
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO :"payment_mock_migration";
GRANT USAGE ON SCHEMA public TO :"payment_mock_runtime";
SQL
)
