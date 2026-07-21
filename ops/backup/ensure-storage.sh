#!/bin/sh

set -eu

: "${MINIO_ENDPOINT:?MINIO_ENDPOINT is required}"
: "${MINIO_ROOT_USER:?MINIO_ROOT_USER is required}"
: "${MINIO_ROOT_PASSWORD:?MINIO_ROOT_PASSWORD is required}"

work_dir="$(mktemp -d)"
trap 'rm -rf "$work_dir"' EXIT
trap 'exit 130' INT TERM
export MC_CONFIG_DIR="$work_dir/mc"

mc --quiet alias set local "$MINIO_ENDPOINT" "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" --api S3v4 --path auto
mc --quiet mb --ignore-existing local/docs
mc --quiet mb --ignore-existing local/media
mc --quiet version enable local/docs
mc --quiet version info local/docs
