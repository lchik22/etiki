#!/bin/sh

set -eu

command_name="${1:-schedule}"

if [ "$command_name" != "schedule" ]; then
    exec "$@"
fi

schedule="${BACKUP_CRON:-30 1 * * *}"

case "$schedule" in
    *'
'*)
        echo "BACKUP_CRON must be a single line" >&2
        exit 1
        ;;
esac

set -f
set -- $schedule
if [ "$#" -ne 5 ]; then
    echo "BACKUP_CRON must contain exactly five fields" >&2
    exit 1
fi

for field in "$@"; do
    case "$field" in
        ''|*[!0-9*/,-]*)
            echo "BACKUP_CRON contains an unsupported character" >&2
            exit 1
            ;;
    esac
done

crontab_path="${BACKUP_CRONTAB_PATH:-/etc/crontabs/root}"
umask 077
printf '%s /usr/local/bin/run-backup\n' "$schedule" > "$crontab_path"

if [ "${BACKUP_RUN_ON_START:-false}" = "true" ]; then
    /usr/local/bin/run-backup
fi

exec crond -f -d 2 -c "$(dirname "$crontab_path")"
