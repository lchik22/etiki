#!/bin/sh

set -eu

if [ -z "${BACKUP_ALERT_TELEGRAM_TOKEN:-}" ]; then
    echo "BACKUP_ALERT_TELEGRAM_TOKEN is required" >&2
    exit 1
fi

if [ -z "${BACKUP_ALERT_TELEGRAM_CHAT_ID:-}" ]; then
    echo "BACKUP_ALERT_TELEGRAM_CHAT_ID is required" >&2
    exit 1
fi

if [ -z "${BACKUP_ENVIRONMENT:-}" ]; then
    echo "BACKUP_ENVIRONMENT is required" >&2
    exit 1
fi

case "$BACKUP_ENVIRONMENT" in
    ''|*[!A-Za-z0-9._-]*)
        echo "BACKUP_ENVIRONMENT contains an unsupported character" >&2
        exit 1
        ;;
esac

work_dir=""
current_step="validating configuration"
finished=false

send_alert() {
    outcome="$1"
    detail="$2"
    message="ETIKI backup $outcome
Environment: $BACKUP_ENVIRONMENT
$detail"

    curl --fail --silent --show-error --max-time 20 --retry 2 \
        --request POST \
        --data-urlencode "chat_id=$BACKUP_ALERT_TELEGRAM_CHAT_ID" \
        --data-urlencode "text=$message" \
        "https://api.telegram.org/bot${BACKUP_ALERT_TELEGRAM_TOKEN}/sendMessage" \
        >/dev/null
}

finish() {
    exit_code=$?
    trap - EXIT INT TERM
    if [ -n "$work_dir" ]; then
        rm -rf "$work_dir" || true
    fi

    if [ "$finished" != "true" ]; then
        if ! send_alert "FAILED" "Step: $current_step"; then
            echo "Backup failed during $current_step; the failure alert could not be delivered" >&2
        else
            echo "Backup failed during $current_step" >&2
        fi
    fi

    exit "$exit_code"
}

trap finish EXIT
trap 'exit 130' INT TERM

require_value() {
    variable_name="$1"
    variable_value="$2"
    if [ -z "$variable_value" ]; then
        echo "$variable_name is required" >&2
        return 1
    fi
}

require_value PGHOST "${PGHOST:-}"
require_value PGUSER "${PGUSER:-}"
require_value PGPASSWORD "${PGPASSWORD:-}"
require_value PGDATABASE "${PGDATABASE:-}"
require_value MINIO_ENDPOINT "${MINIO_ENDPOINT:-}"
require_value MINIO_ROOT_USER "${MINIO_ROOT_USER:-}"
require_value MINIO_ROOT_PASSWORD "${MINIO_ROOT_PASSWORD:-}"
require_value BACKUP_S3_ENDPOINT "${BACKUP_S3_ENDPOINT:-}"
require_value BACKUP_S3_ACCESS_KEY "${BACKUP_S3_ACCESS_KEY:-}"
require_value BACKUP_S3_SECRET_KEY "${BACKUP_S3_SECRET_KEY:-}"
require_value BACKUP_S3_BUCKET "${BACKUP_S3_BUCKET:-}"
require_value BACKUP_S3_PREFIX "${BACKUP_S3_PREFIX:-}"

PGPORT="${PGPORT:-5432}"
BACKUP_RETENTION_DAYS="${BACKUP_RETENTION_DAYS:-30}"
BACKUP_S3_PATH_STYLE="${BACKUP_S3_PATH_STYLE:-auto}"
export PGPORT PGPASSWORD

case "$PGPORT" in
    ''|*[!0-9]*)
        echo "PGPORT must be a positive integer" >&2
        exit 1
        ;;
esac

if [ "$PGPORT" -le 0 ]; then
    echo "PGPORT must be a positive integer" >&2
    exit 1
fi

case "$BACKUP_RETENTION_DAYS" in
    ''|*[!0-9]*)
        echo "BACKUP_RETENTION_DAYS must be a positive integer" >&2
        exit 1
        ;;
esac

if [ "$BACKUP_RETENTION_DAYS" -le 0 ]; then
    echo "BACKUP_RETENTION_DAYS must be a positive integer" >&2
    exit 1
fi

case "$BACKUP_S3_BUCKET" in
    ''|*[!a-z0-9.-]*)
        echo "BACKUP_S3_BUCKET must be a lowercase S3 bucket name" >&2
        exit 1
        ;;
esac

case "$BACKUP_S3_PREFIX" in
    /*|*/|*..*|*[!A-Za-z0-9._/-]*)
        echo "BACKUP_S3_PREFIX must be a relative object prefix" >&2
        exit 1
        ;;
esac

case "$PGDATABASE" in
    ''|*[!A-Za-z0-9._-]*)
        echo "PGDATABASE contains an unsupported character" >&2
        exit 1
        ;;
esac

case "$BACKUP_S3_PATH_STYLE" in
    auto|on|off) ;;
    *)
        echo "BACKUP_S3_PATH_STYLE must be auto, on, or off" >&2
        exit 1
        ;;
esac

current_step="creating temporary workspace"
work_dir="$(mktemp -d)"
export MC_CONFIG_DIR="$work_dir/mc"

current_step="configuring object storage"
mc --quiet alias set local "$MINIO_ENDPOINT" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" --api S3v4 --path auto
mc --quiet alias set offsite "$BACKUP_S3_ENDPOINT" "$BACKUP_S3_ACCESS_KEY" "$BACKUP_S3_SECRET_KEY" --api S3v4 --path "$BACKUP_S3_PATH_STYLE"
mc --quiet stat "offsite/$BACKUP_S3_BUCKET"
mc --quiet stat local/docs
mc --quiet stat local/media

timestamp="$(date -u +%Y%m%dT%H%M%SZ)"
dump_name="${PGDATABASE}-${timestamp}.dump"
dump_file="$work_dir/$dump_name"
destination="offsite/$BACKUP_S3_BUCKET/$BACKUP_S3_PREFIX"

current_step="creating PostgreSQL dump"
pg_dump --format=custom --no-owner --no-privileges --file "$dump_file"

current_step="validating PostgreSQL dump"
pg_restore --list "$dump_file" >/dev/null

current_step="uploading PostgreSQL dump"
mc --quiet cp "$dump_file" "$destination/postgres/$dump_name"
mc --quiet stat "$destination/postgres/$dump_name"

current_step="mirroring docs bucket"
mc --quiet mirror --overwrite --retry local/docs "$destination/docs"

current_step="loading explicit document deletions"
deletion_file="$work_dir/storage-deletions.txt"
psql --set=ON_ERROR_STOP=1 --tuples-only --no-align --field-separator='|' \
    --command='SELECT "Id", "Bucket", "ObjectKey" FROM "StorageDeletionTombstones" WHERE "OffsiteDeletedAtUtc" IS NULL ORDER BY "Id";' \
    > "$deletion_file"

while IFS='|' read -r tombstone_id bucket object_key; do
    if [ -z "$tombstone_id" ]; then
        continue
    fi
    case "$tombstone_id" in
        *[!0-9]*)
            echo "Storage deletion id is not numeric" >&2
            exit 1
            ;;
    esac
    if [ "$bucket" != "docs" ]; then
        echo "Storage deletion targets an unsupported bucket" >&2
        exit 1
    fi
    case "$object_key" in
        ''|/*|*/|*..*|*[!A-Za-z0-9._/-]*)
            echo "Storage deletion object key is unsafe" >&2
            exit 1
            ;;
    esac

    current_step="deleting an explicitly retired document copy"
    mc --quiet rm --versions --force "$destination/docs/$object_key"
    psql --set=ON_ERROR_STOP=1 \
        --command="UPDATE \"StorageDeletionTombstones\" SET \"OffsiteDeletedAtUtc\" = CURRENT_TIMESTAMP WHERE \"Id\" = $tombstone_id AND \"OffsiteDeletedAtUtc\" IS NULL;" \
        >/dev/null
done < "$deletion_file"

current_step="mirroring media bucket"
mc --quiet mirror --overwrite --retry local/media "$destination/media"

current_step="enforcing PostgreSQL dump retention"
mc --quiet rm --recursive --force --older-than "${BACKUP_RETENTION_DAYS}d" "$destination/postgres"

current_step="sending success alert"
send_alert "SUCCEEDED" "Database object: $BACKUP_S3_PREFIX/postgres/$dump_name"
finished=true
echo "Backup completed for $BACKUP_ENVIRONMENT"
