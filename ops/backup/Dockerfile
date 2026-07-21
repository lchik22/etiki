FROM minio/minio:latest AS minio

FROM postgres:16-alpine

RUN apk add --no-cache ca-certificates curl

COPY --from=minio /usr/bin/mc /usr/local/bin/mc
COPY ops/backup/backup-entrypoint.sh /usr/local/bin/backup-entrypoint
COPY ops/backup/ensure-storage.sh /usr/local/bin/ensure-storage
COPY ops/backup/run-backup.sh /usr/local/bin/run-backup

RUN chmod 0555 \
    /usr/local/bin/backup-entrypoint \
    /usr/local/bin/ensure-storage \
    /usr/local/bin/run-backup

ENTRYPOINT ["/usr/local/bin/backup-entrypoint"]
CMD ["schedule"]
