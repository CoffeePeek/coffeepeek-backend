#!/usr/bin/env bash
set -euo pipefail
set +x
umask 077

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$script_dir/.."

: "${RESTIC_REPOSITORY:?Configure an offsite restic repository}"
: "${RESTIC_PASSWORD_FILE:?Configure a restic password file}"
case "$RESTIC_REPOSITORY" in
  s3:*|b2:*|sftp:*|rest:https://*) ;;
  *) echo "Use an offsite S3, B2, SFTP, or HTTPS restic repository." >&2; exit 1 ;;
esac
test -r "$RESTIC_PASSWORD_FILE"
restic cat config >/dev/null

staging="$(mktemp -d "${STATE_DIRECTORY:-${TMPDIR:-/tmp}}/coffeepeek-backup.XXXXXXXX")"
trap 'rm -rf -- "$staging"' EXIT

(
  source "$script_dir/release-lock.sh"
  if [[ ! -f "$release_state/lock" ]]; then
    echo "Initialize the release lock as the VPS deploy user before enabling backups." >&2
    exit 1
  fi
  lock_release
  require_no_pending_release
  set -a
  source .env
  set +a

  storage_provider="${STORAGE_PROVIDER:-minio}"
  case "$storage_provider" in
    minio) ;;
    s3)
      : "${S3_ENDPOINT:?Configure the active S3 endpoint}"
      : "${S3_BACKUP_ACCESS_KEY:?Configure the dedicated S3 backup identity}"
      : "${S3_BACKUP_SECRET_KEY:?Configure the dedicated S3 backup secret}"
      case "$S3_ENDPOINT" in
        https://storage-1512.s3hoster.by|https://storage-1512.s3hoster.by/) ;;
        *) echo "S3 backup endpoint is outside the authorized hoster account." >&2; exit 1 ;;
      esac
      ;;
    *) echo "Unsupported storage provider; backup not published." >&2; exit 1 ;;
  esac
  export STORAGE_PROVIDER="$storage_provider"
  if [[ "$storage_provider" == s3 || -n "${S3_ENDPOINT:-}" ]]; then
    # Fail closed if a rollback/partial rollout selected a different live object store.
    python3 "$script_dir/s3-backup-metadata.py" provider-check --expected-provider "$storage_provider"
  fi

  mkdir -p "$staging/databases" "$staging/config/deploy" "$staging/objects"
  cp .env docker-compose.yml Caddyfile "$staging/config/deploy/"
  cp -r minio imgproxy postgres coffee-import "$staging/config/deploy/"
  printf '%s\n' "${IMAGE_TAG:?IMAGE_TAG is required}" > "$staging/image-tag"
  printf '%s\n' "$storage_provider" > "$staging/config/storage-provider"

  for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
    echo "Backing up $database."
    docker compose exec -T postgres sh -ec '
      export PGUSER="$POSTGRES_USER" PGPASSWORD="$POSTGRES_PASSWORD"
      export PGOPTIONS="-c lock_timeout=5000"
      exec pg_dump --format=custom --no-password --dbname="$1"
    ' sh "$database" > "$staging/databases/$database.dump"
    docker compose exec -T postgres pg_restore --list < "$staging/databases/$database.dump" >/dev/null
  done

  echo "Backing up active $storage_provider objects."
  # The old image remains useful for rollback, but S3 backups do not require it to run.
  minio="$(docker compose ps -q minio)"
  if [[ -n "$minio" ]]; then
    docker inspect --format '{{.Image}}' "$minio" > "$staging/config/minio-image-id"
  elif [[ "$storage_provider" == minio ]]; then
    echo "Active MinIO is unavailable; backup not published." >&2
    exit 1
  fi
  # Pass variable names, not credential values, in argv. Capture raw mc errors privately.
  if ! docker compose run -T --rm --no-deps --pull never \
    --user "$(id -u):$(id -g)" --volume "$staging/objects:/backup" \
    -e STORAGE_PROVIDER -e S3_ENDPOINT -e S3_REGION -e S3_BACKUP_ACCESS_KEY -e S3_BACKUP_SECRET_KEY \
    --entrypoint /bin/sh minio-init -ec '
      umask 077
      export MC_CONFIG_DIR="$(mktemp -d)"
      trap '\''rm -rf -- "$MC_CONFIG_DIR"'\'' EXIT
      cd /backup
      case "${STORAGE_PROVIDER:-minio}" in
        minio)
          mc alias set source http://minio:9000 "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null
          mc admin cluster bucket export source >/dev/null
          test -s source-bucket-metadata.zip
          ;;
        s3)
          mc alias set source "$S3_ENDPOINT" "$S3_BACKUP_ACCESS_KEY" "$S3_BACKUP_SECRET_KEY" >/dev/null
          # Scope every provider metadata request to one of the four application buckets.
          for bucket in coffeepeek.shops coffeepeek.avatars coffeepeek.checkins coffeepeek.checkin-variants; do
            mkdir -p "/backup/bucket-metadata/$bucket/source"
            (cd "/backup/bucket-metadata/$bucket"; mc admin cluster bucket export "source/$bucket" >/dev/null)
          done
          ;;
        *) exit 2 ;;
      esac
      for bucket in coffeepeek.shops coffeepeek.avatars coffeepeek.checkins coffeepeek.checkin-variants; do
        mkdir -p "/backup/$bucket"
        if [ "${STORAGE_PROVIDER:-minio}" = s3 ]; then
          mc mirror --quiet --retry --max-workers 4 "source/$bucket" "/backup/$bucket" >/dev/null
        else
          mc mirror --quiet --retry "source/$bucket" "/backup/$bucket" >/dev/null
        fi
      done
    ' > "$staging/object-capture.log" 2>&1; then
    echo "Active object capture failed; backup not published." >&2
    exit 1
  fi
  if [[ "$storage_provider" == s3 ]]; then
    # Plain filesystem objects alone cannot restore Content-Type, user metadata or tags.
    python3 "$script_dir/s3-backup-metadata.py" capture --root "$staging/objects" \
      --manifest "$staging/objects/object-metadata.json" --workers 4
  fi
  if [[ -d /var/www/coffeepeek-downloads ]]; then
    cp -a /var/www/coffeepeek-downloads "$staging/config/"
  fi
)

# Use relative paths so the restored data is rooted directly at the restore target.
# Restic can leave a snapshot when some source files are unreadable. Report the
# snapshot ID only after a successful backup.
cd "$staging"
restic backup --json --tag coffeepeek-production databases config objects image-tag > backup-result.jsonl
snapshot="$(python3 -c '
import json, re
from pathlib import Path

for line in reversed(Path("backup-result.jsonl").read_text(encoding="utf-8").splitlines()):
    result = json.loads(line)
    if result.get("message_type") == "summary":
        snapshot = result.get("snapshot_id", "")
        if re.fullmatch(r"[0-9a-f]{8,64}", snapshot):
            print(snapshot)
            break
else:
    raise SystemExit("Successful backup did not report a snapshot ID.")
')"
echo "Verified backup upload completed. Restore snapshot $snapshot."
