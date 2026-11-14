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

  mkdir -p "$staging/databases" "$staging/config/deploy" "$staging/objects"
  cp .env docker-compose.yml Caddyfile "$staging/config/deploy/"
  cp -r minio imgproxy postgres coffee-import "$staging/config/deploy/"
  printf '%s\n' "${IMAGE_TAG:?IMAGE_TAG is required}" > "$staging/image-tag"

  for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
    echo "Backing up $database."
    docker compose exec -T postgres sh -ec '
      export PGUSER="$POSTGRES_USER" PGPASSWORD="$POSTGRES_PASSWORD"
      export PGOPTIONS="-c lock_timeout=5000"
      exec pg_dump --format=custom --no-password --dbname="$1"
    ' sh "$database" > "$staging/databases/$database.dump"
    docker compose exec -T postgres pg_restore --list < "$staging/databases/$database.dump" >/dev/null
  done

  echo "Backing up MinIO objects."
  # Keep Docker from creating a root-owned directory or leaving a client configuration on the host.
  minio="$(docker compose ps -q minio)"
  test -n "$minio"
  docker inspect --format '{{.Image}}' "$minio" > "$staging/config/minio-image-id"
  docker compose run -T --rm --no-deps --pull never \
    --user "$(id -u):$(id -g)" --volume "$staging/objects:/backup" \
    --entrypoint /bin/sh minio-init -ec '
      umask 077
      export MC_CONFIG_DIR="$(mktemp -d)"
      mc alias set source http://minio:9000 "$MINIO_ROOT_USER" "$MINIO_ROOT_PASSWORD" >/dev/null
      cd /backup
      mc admin cluster bucket export source >/dev/null
      test -s source-bucket-metadata.zip
      for bucket in coffeepeek.shops coffeepeek.avatars coffeepeek.checkins coffeepeek.checkin-variants; do
        mkdir -p "/backup/$bucket"
        mc mirror --quiet --retry "source/$bucket" "/backup/$bucket" >/dev/null
      done
    '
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
