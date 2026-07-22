#!/bin/sh

set -eu

test_dir="$(CDPATH= cd -- "$(dirname "$0")" && pwd)"
backup_dir="$(dirname "$test_dir")"
workspace="$(mktemp -d)"
trap 'rm -rf "$workspace"' EXIT INT TERM

fail() {
    echo "FAIL: $1" >&2
    exit 1
}

assert_log() {
    pattern="$1"
    if ! grep -Fq -- "$pattern" "$TEST_COMMAND_LOG"; then
        echo "Expected command log to contain: $pattern" >&2
        sed -n '1,240p' "$TEST_COMMAND_LOG" >&2
        fail "missing command"
    fi
}

make_fake_commands() {
    fake_bin="$workspace/bin"
    mkdir -p "$fake_bin"

    cat > "$fake_bin/pg_dump" <<'EOF'
#!/bin/sh
printf 'pg_dump %s\n' "$*" >> "$TEST_COMMAND_LOG"
while [ "$#" -gt 0 ]; do
    if [ "$1" = "--file" ]; then
        shift
        printf 'valid dump' > "$1"
        exit 0
    fi
    shift
done
exit 2
EOF

    cat > "$fake_bin/pg_restore" <<'EOF'
#!/bin/sh
printf 'pg_restore %s\n' "$*" >> "$TEST_COMMAND_LOG"
exit 0
EOF

    cat > "$fake_bin/psql" <<'EOF'
#!/bin/sh
printf 'psql %s\n' "$*" >> "$TEST_COMMAND_LOG"
case "$*" in
    *'SELECT "Id", "Bucket", "ObjectKey"'*)
        printf '%b' "${TEST_TOMBSTONE_ROWS:-}"
        ;;
esac
exit 0
EOF

    cat > "$fake_bin/mc" <<'EOF'
#!/bin/sh
printf 'mc %s\n' "$*" >> "$TEST_COMMAND_LOG"
case "$*" in
    *"$TEST_MC_FAIL_MATCH"*)
        exit 9
        ;;
esac
exit 0
EOF

    cat > "$fake_bin/curl" <<'EOF'
#!/bin/sh
printf 'curl %s\n' "$*" >> "$TEST_COMMAND_LOG"
exit 0
EOF

    cat > "$fake_bin/crond" <<'EOF'
#!/bin/sh
printf 'crond %s\n' "$*" >> "$TEST_COMMAND_LOG"
exit 0
EOF

    chmod 0755 "$fake_bin"/*
}

run_backup() {
    PATH="$workspace/bin:$PATH" \
    PGHOST=postgres \
    PGPORT=5432 \
    PGUSER=etiki \
    PGPASSWORD=test-password \
    PGDATABASE=etiki \
    MINIO_ENDPOINT=http://minio:9000 \
    MINIO_ROOT_USER=minio-user \
    MINIO_ROOT_PASSWORD=minio-password \
    BACKUP_S3_ENDPOINT=https://s3.example.test \
    BACKUP_S3_ACCESS_KEY=backup-user \
    BACKUP_S3_SECRET_KEY=backup-password \
    BACKUP_S3_BUCKET=etiki-backups \
    BACKUP_S3_PREFIX=staging \
    BACKUP_S3_PATH_STYLE=auto \
    BACKUP_RETENTION_DAYS=30 \
    BACKUP_ALERT_TELEGRAM_TOKEN=test-token \
    BACKUP_ALERT_TELEGRAM_CHAT_ID=-100123 \
    BACKUP_ENVIRONMENT=staging \
    "$backup_dir/run-backup.sh"
}

export TEST_COMMAND_LOG="$workspace/commands.log"
export TEST_MC_FAIL_MATCH="never-match"
export TEST_TOMBSTONE_ROWS='17|docs|driver-docs/retired.pdf\n'
make_fake_commands

: > "$TEST_COMMAND_LOG"
run_backup >/dev/null
assert_log "pg_dump --format=custom --no-owner --no-privileges --file"
assert_log "pg_restore --list"
assert_log "mc --quiet cp"
assert_log "/staging/postgres/etiki-"
assert_log "mc --quiet mirror --overwrite --retry local/docs offsite/etiki-backups/staging/docs"
assert_log "mc --quiet rm --versions --force offsite/etiki-backups/staging/docs/driver-docs/retired.pdf"
assert_log "UPDATE \"StorageDeletionTombstones\" SET \"OffsiteDeletedAtUtc\" = CURRENT_TIMESTAMP WHERE \"Id\" = 17"
assert_log "mc --quiet mirror --overwrite --retry local/media offsite/etiki-backups/staging/media"
assert_log "mc --quiet rm --recursive --force --older-than 30d offsite/etiki-backups/staging/postgres"
assert_log "ETIKI backup SUCCEEDED"

: > "$TEST_COMMAND_LOG"
export TEST_MC_FAIL_MATCH="mirror --overwrite --retry local/docs"
if run_backup >/dev/null 2>&1; then
    fail "a failed object mirror must fail the backup"
fi
assert_log "ETIKI backup FAILED"
if grep -Fq "mirror --overwrite --retry local/media" "$TEST_COMMAND_LOG"; then
    fail "media mirroring must not continue after docs mirroring fails"
fi

: > "$TEST_COMMAND_LOG"
export TEST_MC_FAIL_MATCH="rm --versions --force"
if run_backup >/dev/null 2>&1; then
    fail "a failed explicit document deletion must fail the backup"
fi
assert_log "ETIKI backup FAILED"
if grep -Fq 'UPDATE "StorageDeletionTombstones" SET "OffsiteDeletedAtUtc"' "$TEST_COMMAND_LOG"; then
    fail "a failed offsite deletion must remain pending"
fi

: > "$TEST_COMMAND_LOG"
if PATH="$workspace/bin:$PATH" \
    BACKUP_ALERT_TELEGRAM_TOKEN=test-token \
    BACKUP_ALERT_TELEGRAM_CHAT_ID=-100123 \
    BACKUP_ENVIRONMENT=staging \
    "$backup_dir/run-backup.sh" >/dev/null 2>&1; then
    fail "missing backup configuration must fail before any data operation"
fi
assert_log "ETIKI backup FAILED"
assert_log "Step: validating configuration"

: > "$TEST_COMMAND_LOG"
export TEST_MC_FAIL_MATCH="never-match"
PATH="$workspace/bin:$PATH" \
MINIO_ENDPOINT=http://minio:9000 \
MINIO_ROOT_USER=minio-user \
MINIO_ROOT_PASSWORD=minio-password \
"$backup_dir/ensure-storage.sh"
assert_log "mc --quiet mb --ignore-existing local/docs"
assert_log "mc --quiet mb --ignore-existing local/media"
assert_log "mc --quiet version enable local/docs"
assert_log "mc --quiet version info local/docs"

: > "$TEST_COMMAND_LOG"
crontab_path="$workspace/crontab"
PATH="$workspace/bin:$PATH" \
BACKUP_CRON="15 2 * * *" \
BACKUP_CRONTAB_PATH="$crontab_path" \
"$backup_dir/backup-entrypoint.sh" schedule
if [ "$(cat "$crontab_path")" != "15 2 * * * /usr/local/bin/run-backup" ]; then
    fail "the scheduler wrote an unexpected crontab"
fi
assert_log "crond -f -d 2 -c"

if PATH="$workspace/bin:$PATH" \
    BACKUP_CRON="15 2 * * *; touch /tmp/no" \
    BACKUP_CRONTAB_PATH="$crontab_path" \
    "$backup_dir/backup-entrypoint.sh" schedule >/dev/null 2>&1; then
    fail "the scheduler accepted shell metacharacters"
fi

echo "backup scripts passed"
