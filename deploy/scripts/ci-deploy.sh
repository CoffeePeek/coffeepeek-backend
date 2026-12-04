#!/usr/bin/env bash
# CI deploy entrypoint on VPS: migrations (docker) + pull/restart app containers.
set -Eeuo pipefail
set +x
requested_image_tag="${DEPLOY_IMAGE_TAG:-}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${DEPLOY_DIR}/.." && pwd)"

cd "${DEPLOY_DIR}"
source "${SCRIPT_DIR}/release-lock.sh"
lock_release
set -a
# shellcheck disable=SC1091
source .env
set +a

# Validate the selected storage before generating secrets, pulling images or stopping writers.
python3 "${SCRIPT_DIR}/validate-storage-provider.py"
bash "${SCRIPT_DIR}/ensure-secrets.sh"
set -a
# Reload generated database/application secrets after the read-only storage gate.
# shellcheck disable=SC1091
source .env
set +a
previous_image_tag="${IMAGE_TAG:?IMAGE_TAG is required}"
if [[ "${SKIP_MIGRATIONS:-}" == "1" ]]; then
  require_no_pending_release
fi

if [[ -n "${requested_image_tag}" ]]; then
  python3 "${SCRIPT_DIR}/persist_image_tag.py" --check .env "${requested_image_tag}"
  export IMAGE_TAG="${requested_image_tag}"
fi
if [[ -e "$release_state/pending" ]]; then
  pending_tag="$(cat "$release_state/pending")"
  if [[ "$pending_tag" != "$IMAGE_TAG" && "${RECOVER_FAILED_RELEASE:-}" != "$pending_tag" ]]; then
    echo "Unfinished release $pending_tag. Retry that release, or set RECOVER_FAILED_RELEASE=$pending_tag after reviewing the migration journal." >&2
    exit 1
  fi
elif [[ -n "${RECOVER_FAILED_RELEASE:-}" ]]; then
  echo "No pending release matches the recovery request." >&2
  exit 1
fi

bash "${SCRIPT_DIR}/check-coffee-import.sh"

# Registry/build/network failures must occur while the old application is still running.
bash "${SCRIPT_DIR}/prepare-images.sh"
if [[ "${STORAGE_PROVIDER:-minio}" == "minio" ]] &&
   [[ -z "$(docker compose ps -a -q minio)" ]] &&
   ! docker image inspect "${MINIO_SERVER_IMAGE:-quay.io/minio/minio:latest}" >/dev/null 2>&1; then
  echo "Preload the approved MinIO server image and set MINIO_SERVER_IMAGE." >&2
  exit 1
fi
if [[ "${SKIP_MIGRATIONS:-}" != "1" ]]; then
  # Resolve once: preparation and applying use the exact same local SDK even if its registry tag moves.
  migration_sdk_image="$(docker image inspect --format '{{.Id}}' mcr.microsoft.com/dotnet/sdk:11.0)"
  if [[ ! "${migration_sdk_image}" =~ ^sha256:[0-9a-f]{64}$ ]]; then
    echo "Migration SDK image is unavailable." >&2
    exit 1
  fi
  echo "==> Preparing EF Core tools and assemblies before writer downtime..."
  docker run --rm --pull=never \
    -v "${REPO_ROOT}:/src" \
    -v /dev/null:/src/deploy/.env:ro \
    -v coffeepeek_migration_nuget:/root/.nuget \
    -v coffeepeek_migration_dotnet:/root/.dotnet \
    -w /src \
    -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    "${migration_sdk_image}" \
    bash deploy/scripts/prepare-migrations.sh
fi
# An interrupted shell leaves the marker behind. The journal is append-only across retries.
(umask 077; touch "$release_state/journal")
if [[ -n "${pending_tag:-}" ]]; then
  release_checkpoint "retry previous_attempt=$pending_tag"
fi
release_checkpoint "begin target=$IMAGE_TAG last_verified=$previous_image_tag"
printf '%s\n' "$IMAGE_TAG" > "$release_state/pending.new"
mv -f "$release_state/pending.new" "$release_state/pending"
trap 'echo "Release unfinished. Inspect deploy/.release-state/journal before retrying with migrations enabled." >&2' ERR

release_checkpoint "starting-infrastructure"
echo "==> Ensuring infrastructure is up..."
infrastructure=(postgres redis rabbitmq)
if [[ "${STORAGE_PROVIDER:-minio}" == "minio" ]]; then
  infrastructure+=(minio)
fi
docker compose up -d --no-recreate "${infrastructure[@]}"
for ((attempt = 1; ; attempt++)); do
  if docker compose exec -T postgres pg_isready -U "${POSTGRES_USER}" >/dev/null 2>&1; then
    break
  fi
  if ((attempt == 60)); then
    echo "PostgreSQL did not become ready in time." >&2
    exit 1
  fi
  sleep 2
done

if [[ "${SKIP_MIGRATIONS:-}" != "1" ]]; then
  release_checkpoint "stopping-writers"
  echo "==> Stopping application writers for schema migrations..."
  # Stop ingress first, then let each Wolverine host release its inbox leases
  # before the next host starts using connections to the same PostgreSQL server.
  for service in gateway shops moderation account media; do
    docker compose stop "$service"
  done
  release_checkpoint "provisioning-postgres-roles"
  bash "${SCRIPT_DIR}/provision-postgres-roles.sh"
  # A disconnected deploy can leave its Docker client dead while EF is still running.
  # Docker's name reservation prevents a retry from overlapping that migration container.
  # On failure keep writers stopped; rerun ci-deploy.sh to finish and restart.
  release_checkpoint "applying-migrations"
  echo "==> Applying EF Core migrations via Docker..."
  docker run --rm --pull=never --name coffeepeek-ef-migrations \
    --network coffeepeek_default \
    -v "${REPO_ROOT}:/src" \
    -v /dev/null:/src/deploy/.env:ro \
    -v coffeepeek_migration_nuget:/root/.nuget \
    -v coffeepeek_migration_dotnet:/root/.dotnet \
    -w /src \
    -e PG_ACCOUNT_MIGRATOR_PASSWORD \
    -e PG_SHOPS_MIGRATOR_PASSWORD \
    -e PG_MODERATION_MIGRATOR_PASSWORD \
    -e PG_MEDIA_MIGRATOR_PASSWORD \
    -e IMAGE_TAG \
    -e PG_HOST=postgres \
    -e PG_PORT=5432 \
    -e ASPNETCORE_ENVIRONMENT=Production \
    -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    -e MIGRATION_JOURNAL=/src/deploy/.release-state/journal \
    "${migration_sdk_image}" \
    bash deploy/scripts/apply-migrations.sh --prepared --from-environment
  release_checkpoint "seeding-account-roles"
  PGPASSWORD="${PG_ACCOUNT_MIGRATOR_PASSWORD}" docker compose exec -T -e PGPASSWORD postgres \
    psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -U cp_account_migrator -d cpaccountdb \
    < postgres/seed-roles.sql
  release_checkpoint "backfilling-roaster-counts"
  bash "${REPO_ROOT}/dev/backfill-profile-roaster-counts.sh"
  release_checkpoint "preparing-wolverine-storage"
  bash "${SCRIPT_DIR}/prepare-wolverine-storage.sh"
else
  bash "${SCRIPT_DIR}/prepare-wolverine-storage.sh" --verify-only
fi

# Images were prepared before the writer stop; do not require a registry round-trip during downtime.
release_checkpoint "starting-services"
DEPLOY_IMAGE_TAG="$IMAGE_TAG" bash "${SCRIPT_DIR}/update.sh" --images-prepared
release_checkpoint "smoke-passed"
if [[ -n "$requested_image_tag" ]]; then
  python3 "${SCRIPT_DIR}/persist_image_tag.py" .env "$requested_image_tag"
fi
rm -- "$release_state/pending"
release_checkpoint "verified target=$IMAGE_TAG"
