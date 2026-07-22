# Backup restore

This runbook validates and restores PostgreSQL custom-format dumps and the
`docs` and `media` object prefixes copied to independent S3-compatible storage.
Treat every dump as sensitive: it contains the complete database, including
account and operational data.

Never restore over a running database or reuse the live database name. A drill
uses a network-disabled scratch container. A real recovery uses new, empty
database and object-storage targets and is cut over only after validation.

## Prerequisites

- Docker with the Compose plugin.
- `/srv/etiki/.env` and `.deploy.env` for access to the independent backup
  bucket. Do not print either file or put credentials into shell history.
- The PostgreSQL container major version matching the dump. Current backups use
  PostgreSQL 16.
- The exact object name selected from
  `<BACKUP_S3_PREFIX>/postgres/` in the provider console.

## Retrieve a database dump

From `/srv/etiki`, create a private temporary directory and name the selected
object. The object name is not a secret.

```bash
umask 077
RESTORE_WORK_DIR="$(mktemp -d)"
RESTORE_OBJECT=etiki-YYYYMMDDTHHMMSSZ.dump
export RESTORE_WORK_DIR RESTORE_OBJECT
```

Download the object with the backup image. The container receives credentials
from `.env`, writes only to the private bind mount, and does not start or depend
on the live application services.

```bash
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml \
  run --rm --no-deps \
  --env RESTORE_OBJECT \
  --volume "$RESTORE_WORK_DIR:/restore" \
  backup /bin/sh -c '
    set -eu
    export MC_CONFIG_DIR=/tmp/mc-restore
    mc --quiet alias set offsite \
      "$BACKUP_S3_ENDPOINT" \
      "$BACKUP_S3_ACCESS_KEY" \
      "$BACKUP_S3_SECRET_KEY" \
      --api S3v4 \
      --path "$BACKUP_S3_PATH_STYLE"
    mc --quiet cp \
      "offsite/$BACKUP_S3_BUCKET/$BACKUP_S3_PREFIX/postgres/$RESTORE_OBJECT" \
      "/restore/$RESTORE_OBJECT"
  '
```

A provider-console download is also acceptable. Move it into the private
temporary directory, set mode `600`, and keep it outside the repository.

Validate the archive catalog before creating a database. This detects a
truncated or incompatible archive without reading staging data into a live
service.

```bash
docker run --rm --network none \
  --volume "$RESTORE_WORK_DIR:/restore:ro" \
  postgres:16-alpine \
  pg_restore --list "/restore/$RESTORE_OBJECT"
```

Require a zero exit status and confirm that the header names the expected
database, PostgreSQL major version, and custom dump format.

## Scratch restore drill

The scratch server stores its database in memory, publishes no port, and has no
network interface. Trust authentication is acceptable only inside this
network-disabled, disposable container.

```bash
docker run --detach --rm \
  --name etiki-restore-drill \
  --network none \
  --tmpfs /var/lib/postgresql/data:rw,noexec,nosuid,size=1g \
  --env POSTGRES_HOST_AUTH_METHOD=trust \
  postgres:16-alpine

docker exec etiki-restore-drill pg_isready --username postgres
docker cp "$RESTORE_WORK_DIR/$RESTORE_OBJECT" etiki-restore-drill:/tmp/backup.dump
docker exec etiki-restore-drill createdb --username postgres etiki_restore
docker exec etiki-restore-drill pg_restore \
  --username postgres \
  --dbname etiki_restore \
  --no-owner \
  --no-privileges \
  --exit-on-error \
  /tmp/backup.dump
```

If the first readiness check runs during PostgreSQL initialization, repeat it
after a second. Do not continue until it reports that it is accepting
connections.

Validate restored structure and aggregate counts without selecting row data:

```bash
docker exec etiki-restore-drill psql \
  --username postgres \
  --dbname etiki_restore \
  --set ON_ERROR_STOP=1 \
  --command '\dt public.*'

docker exec etiki-restore-drill psql \
  --username postgres \
  --dbname etiki_restore \
  --set ON_ERROR_STOP=1 \
  --command 'SELECT count(*) AS migrations FROM "__EFMigrationsHistory";'

docker exec etiki-restore-drill psql \
  --username postgres \
  --dbname etiki_restore \
  --set ON_ERROR_STOP=1 \
  --command "SELECT count(*) AS foreign_keys FROM pg_constraint WHERE contype = 'f';"

docker exec etiki-restore-drill psql \
  --username postgres \
  --dbname etiki_restore \
  --set ON_ERROR_STOP=1 \
  --command "SELECT count(DISTINCT trigger_name) AS public_triggers FROM information_schema.triggers WHERE trigger_schema = 'public';"
```

The restore is successful only when `pg_restore --exit-on-error` exits zero,
the migration history is nonempty, and the expected tables, foreign keys, and
triggers exist.

Remove the scratch server immediately after validation. Because its data
directory is a container tmpfs and the container uses `--rm`, stopping it
removes the restored database.

```bash
docker stop etiki-restore-drill
```

Securely remove the downloaded dump and temporary directory after the recovery
work is complete. Do not remove the independent provider object.

## Full recovery

Use this sequence only in a declared recovery incident or an approved recovery
exercise.

1. Provision a new recovery stack with empty PostgreSQL and MinIO volumes. Pin
   the application images to the intended git SHA. Do not attach the recovery
   services to public DNS and do not start the API yet.
2. Start only PostgreSQL and MinIO, then run `storage-init` so `docs` and
   `media` exist and `docs` versioning is enabled.
3. Retrieve and validate the selected database dump using the procedure above.
4. Create a new database with a recovery-specific name. Copy the dump into the
   new PostgreSQL container and run `pg_restore` with `--no-owner`,
   `--no-privileges`, and `--exit-on-error`. Never use `--clean` against an
   existing database.
5. Restore object data into the empty MinIO buckets with the backup image. The
   source is the independent provider and the destination is local MinIO:

```bash
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml \
  run --rm --no-deps backup /bin/sh -c '
    set -eu
    export MC_CONFIG_DIR=/tmp/mc-restore
    mc --quiet alias set local \
      "$MINIO_ENDPOINT" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" \
      --api S3v4 --path auto
    mc --quiet alias set offsite \
      "$BACKUP_S3_ENDPOINT" \
      "$BACKUP_S3_ACCESS_KEY" \
      "$BACKUP_S3_SECRET_KEY" \
      --api S3v4 \
      --path "$BACKUP_S3_PATH_STYLE"
    mc --quiet mirror --overwrite --retry \
      "offsite/$BACKUP_S3_BUCKET/$BACKUP_S3_PREFIX/docs" local/docs
    mc --quiet mirror --overwrite --retry \
      "offsite/$BACKUP_S3_BUCKET/$BACKUP_S3_PREFIX/media" local/media
    mc --quiet version enable local/docs
    mc --quiet stat local/docs
    mc --quiet stat local/media
  '
```

6. Validate the restored database and objects without starting the API. A
   rehearsal stops here: starting the API can resume pending outbox work,
   payment operations, messages, and recurring jobs from the restored point.
7. Compare the selected dump timestamp with the restricted erasure-case
   register. Before the restored environment is exposed or side effects are
   enabled, reapply every traveler erasure completed after that timestamp and
   run the verification in `ops/ERASURE.md`. A pre-erasure dump temporarily
   restores the old personal data even though the live database no longer has it.
8. In a real incident, first ensure that the previous API cannot resume and
   that no second stack can process the same work. Point the recovery
   environment at the new database, configure its operational credentials, and
   explicitly elect it as the system of record. Starting the API is the
   side-effect cutover; migration-on-start may apply migrations newer than the
   selected backup.
9. After API health checks pass, start the remaining services and verify
   administrative sign-in, representative catalog and booking reads, private
   document access controls, public media, background jobs, and the operations
   alert channel. Record the selected database object, image SHA, validation
   results, and any recovery point gap before public DNS or traffic cutover.

## Verification record

On 2026-07-21, a PostgreSQL 16.14 custom-format staging dump was downloaded from
the independent provider and restored into the network-disabled, memory-backed
scratch container above. `pg_restore --exit-on-error` completed successfully.
Aggregate validation found 51 public/Hangfire base tables, 18 applied
migrations, 39 foreign keys, and 6 public triggers. The scratch container was
then removed.
