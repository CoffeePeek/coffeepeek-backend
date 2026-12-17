#!/usr/bin/env bash
# Restore a specific successful snapshot into disposable local resources.
set -euo pipefail
set +x
umask 077

snapshot="${1:-}"
if [[ ! "$snapshot" =~ ^[0-9a-f]{8,64}$ ]]; then
  echo "Usage: rehearse-restore.sh SNAPSHOT_ID" >&2
  exit 2
fi

scratch="$(mktemp -d "${TMPDIR:-/tmp}/coffeepeek-restore.XXXXXXXX")"
postgres=""
cleanup() {
  if [[ -n "$postgres" ]]; then
    docker stop "$postgres" >/dev/null || true
  fi
  rm -rf -- "$scratch"
}
trap cleanup EXIT

restic restore "$snapshot" --target "$scratch" --verify
test -s "$scratch/config/deploy/.env"
test -s "$scratch/image-tag"
storage_provider="$(cat "$scratch/config/storage-provider" 2>/dev/null || printf minio)"
case "$storage_provider" in
  minio) test -s "$scratch/objects/source-bucket-metadata.zip" ;;
  s3)
    python3 "$(dirname "${BASH_SOURCE[0]}")/s3-backup-metadata.py" verify \
      --root "$scratch/objects" --manifest "$scratch/objects/object-metadata.json"
    ;;
  *) echo "Unsupported restored storage provider." >&2; exit 1 ;;
esac
for bucket in coffeepeek.shops coffeepeek.avatars coffeepeek.checkins coffeepeek.checkin-variants; do
  test -d "$scratch/objects/$bucket"
done
for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
  test -s "$scratch/databases/$database.dump"
done

# The scratch server has no network and never mounts a production volume.
postgres="$(docker run --rm -d --network none -e POSTGRES_HOST_AUTH_METHOD=trust \
  -e POSTGRES_USER=coffeepeek_restore "${COFFEEPEEK_RESTORE_POSTGRES_IMAGE:-postgres:17-alpine}")"
for ((attempt = 1; ; attempt++)); do
  # TCP checks avoid the temporary server used by the Docker image during initialization.
  if docker exec "$postgres" pg_isready -h 127.0.0.1 -U coffeepeek_restore >/dev/null 2>&1; then
    break
  fi
  if ((attempt == 60)); then
    echo "Scratch PostgreSQL did not become ready in time." >&2
    exit 1
  fi
  sleep 1
done

for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
  docker exec "$postgres" createdb -U coffeepeek_restore "$database"
  docker exec -i "$postgres" pg_restore -U coffeepeek_restore --exit-on-error --no-owner --no-acl \
    --dbname="$database" < "$scratch/databases/$database.dump"
  docker exec "$postgres" psql -X -v ON_ERROR_STOP=1 -U coffeepeek_restore -d "$database" \
    -c 'SELECT count(*) FROM "__EFMigrationsHistory";' >/dev/null
  echo "Restored $database."
done
echo "Snapshot $snapshot restored and verified. Object files are readable in the restored snapshot."
