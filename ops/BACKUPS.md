# Off-VM backups

The staging and production stacks run backups in a dedicated container. The
container can reach PostgreSQL and MinIO over the private compose network, but
the API and other application containers never receive the independent S3
credentials.

Every successful run:

1. creates a PostgreSQL custom-format dump and validates its archive catalog;
2. uploads the dump to `<prefix>/postgres/` in the off-VM bucket;
3. mirrors current objects from MinIO's private `docs` bucket to
   `<prefix>/docs/` without propagating source deletions;
4. permanently removes exact `docs` keys named by pending compliance-deletion
   tombstones and marks those tombstones applied;
5. mirrors current objects from the public `media` bucket to
   `<prefix>/media/` with the same deletion protection;
6. removes PostgreSQL dumps older than `BACKUP_RETENTION_DAYS`; and
7. posts a success message directly to the configured Telegram operations chat.

Any failed step makes the process exit nonzero and send a direct failure alert.
The dump workspace and S3 client configuration live only in container tmpfs.

## Provider setup

Create the backup bucket in an independent S3-compatible provider before
deploying the stack. Do not point `BACKUP_S3_ENDPOINT` at the VM's MinIO
instance. If one provider bucket holds both environments, give each a distinct
prefix such as `staging` and `production`.

Create credentials scoped to the chosen bucket. The runner needs to list, read,
write, list versions, and delete object versions. Delete access is used below
the environment's `postgres/` prefix for dump retention and below `docs/` only
for explicit document-retention tombstones. Bucket creation and account-wide
administration are not needed.

Fill the `BACKUP_*` values documented in `.env.example`, leaving
`COMPOSE_PROFILES` empty during the first manual verification. Keep
`/srv/etiki/.env` owned by the deploy user with mode `600`. The default schedule
is 01:30 UTC every day and the default database-dump retention is 30 days.

`BACKUP_ALERT_TELEGRAM_TOKEN` and `BACKUP_ALERT_TELEGRAM_CHAT_ID` may point to
the existing operations bot and chat, but they are separate environment names
because alerts leave the backup container directly rather than passing through
the application.

## First-run verification

From `/srv/etiki`, use the same compose arguments as deployment:

```bash
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml run --rm storage-init
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml run --rm backup /usr/local/bin/run-backup
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml ps backup
```

The storage initializer creates `docs` and `media` if needed and enables
versioning on `docs`. The manual backup must exit successfully, send the
Telegram success alert, and create all three provider prefixes. In the provider
console, download the new object from `<prefix>/postgres/` and retain it for the
procedure in [`RESTORE.md`](RESTORE.md); do not treat listing the object as
proof that it restores.

After the manual success and failure-alert checks pass, set
`COMPOSE_PROFILES=backup` in `.env` and redeploy. The profile prevents missing
provider credentials from breaking staging before backup storage is provisioned;
it must not remain disabled once the credentials have been verified.

Confirm the scheduled container is running and inspect only bounded recent
logs:

```bash
docker compose --env-file .env --env-file .deploy.env -f compose.staging.yml logs --since 26h backup
```

The scheduler drops every Linux capability except `SETGID`, which BusyBox cron
requires to initialize the root job's supplementary groups. Cron writes its
diagnostics to container stderr so a scheduling failure is visible in these
Compose logs.

Do not enable `BACKUP_RUN_ON_START` for normal deployment. Restarts and deploys
should not produce unscheduled full copies; use the explicit one-shot command
for verification and incident response.

## Failure-alert drill

After a successful run, temporarily replace only `BACKUP_S3_SECRET_KEY` in the
VM `.env` with an invalid placeholder and execute the one-shot backup command.
It must exit nonzero and the operations chat must receive a failure alert. Put
the real value back immediately without printing it or placing it in shell
history, then rerun the backup and require a success alert.

Breaking the object-storage credential leaves PostgreSQL and MinIO untouched.
Never test this path by deleting provider objects, local volumes, or database
data.

## Retention and deletion behavior

Database dump filenames contain a UTC timestamp. Dumps older than the configured
retention window are removed only after the new dump has been validated,
uploaded, and confirmed at the destination.

Object mirrors use overwrite but deliberately omit deletion propagation. A key
removed from MinIO therefore remains recoverable off-VM. If an existing key is
overwritten, the off-VM current value is updated; local `docs` bucket versioning
retains earlier document versions while MinIO remains available.

The exception is a durable `StorageDeletionTombstone` written by a
policy-mandated document deletion. After the normal docs mirror, the runner
validates each pending target, permanently removes every off-VM version of that
exact `docs` key, and then marks the row applied. An absent key is harmless; an
unsafe path, unsupported bucket, provider object lock, or failed version purge
fails the run and leaves the tombstone pending for retry. Ordinary source
deletions never create these rows and therefore remain recoverable.

Provider-side lifecycle, object-lock, or versioning policies may add protection,
but must not shorten the required database retention window, block the runner
from refreshing the environment prefixes, or prevent explicit version purges
below `docs/`.
