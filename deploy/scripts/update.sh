#!/usr/bin/env bash
# Pull latest app images and restart services (used by CI and manual updates).
set -euo pipefail
set +x
requested_image_tag="${DEPLOY_IMAGE_TAG:-}"
if [[ "${1:-}" != "" && "${1:-}" != "--images-prepared" && "${1:-}" != "--existing-images" ]]; then
  echo "Unsupported update argument" >&2
  exit 1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "${DEPLOY_DIR}"
source "${SCRIPT_DIR}/release-lock.sh"
if [[ "${1:-}" == "--images-prepared" ]]; then
  # ci-deploy.sh holds the inherited lock and commits the tag after this script succeeds.
  if [[ ! -e "$release_state/pending" || "$(cat "$release_state/pending")" != "$requested_image_tag" ]]; then
    echo "Prepared update requires the matching CI deployment attempt." >&2
    exit 1
  fi
else
  lock_release
  require_no_pending_release
fi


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

if [[ "${1:-}" == "--existing-images" ]]; then
  if [[ -n "$requested_image_tag" || ! "${IMAGE_TAG:-}" =~ ^sha-[0-9a-f]{40}$ ]]; then
    echo "Host startup requires the last verified immutable IMAGE_TAG, without an override." >&2
    exit 1
  fi
fi

if [[ -n "${requested_image_tag}" && "${1:-}" != "--images-prepared" ]]; then
  python3 "${SCRIPT_DIR}/persist_image_tag.py" --check .env "${requested_image_tag}"
  export IMAGE_TAG="${requested_image_tag}"
fi

bash "${SCRIPT_DIR}/check-coffee-import.sh"

COMPOSE=(docker compose)
if [[ "${USE_HTTPS:-1}" == "1" ]]; then
  COMPOSE+=(--profile https)
fi

if [[ "${1:-}" == "--existing-images" ]]; then
  # Boot must not depend on the registry or replace the last verified release.
  existing_images="$("${COMPOSE[@]}" config --images)"
  while IFS= read -r image; do
    [[ -z "$image" ]] || docker image inspect "$image" >/dev/null
  done <<< "$existing_images"
elif [[ "${1:-}" != "--images-prepared" ]]; then
  bash "${SCRIPT_DIR}/prepare-images.sh"
fi
if [[ -n "${requested_image_tag}" ]]; then
  export IMAGE_TAG="$requested_image_tag"
fi

wait_for_backend() {
  local service="$1"
  local path="${2:-/health}"
  local attempts="${3:-40}"

  echo "==> Waiting for ${service} (${path})..."
  for ((i = 1; i <= attempts; i++)); do
    if "${COMPOSE[@]}" exec -T "$service" curl --connect-timeout 2 --max-time 3 \
      -sf "http://${service}:8080${path}" >/dev/null 2>&1; then
      echo "${service} is ready"
      return 0
    fi
    sleep 3
  done

  echo "${service} did not become ready in time"
  echo "==> Recent ${service} logs..."
  "${COMPOSE[@]}" logs --no-color --tail 100 "$service" || true
  "${COMPOSE[@]}" ps -a "$service"
  local container_id
  container_id="$("${COMPOSE[@]}" ps -a -q "$service")"
  if [[ -n "$container_id" ]]; then
    docker inspect --format 'Status={{.State.Status}} ExitCode={{.State.ExitCode}} OOMKilled={{.State.OOMKilled}} RestartCount={{.RestartCount}} Error={{.State.Error}}' "$container_id"
  fi
  return 1
}

# Retained MinIO stays stopped in S3 mode, including host startup and later deployments.
if [[ "${STORAGE_PROVIDER:-minio}" == "minio" ]]; then
  echo "==> Starting local photo storage..."
  "${COMPOSE[@]}" up -d --no-recreate minio
fi
"${COMPOSE[@]}" up -d --no-recreate --wait --wait-timeout 120 postgres redis rabbitmq
if [[ "${1:-}" != "--images-prepared" ]]; then
  bash "${SCRIPT_DIR}/prepare-wolverine-storage.sh" --verify-only
fi
# Run current provisioning only for the active local provider.
if [[ "${STORAGE_PROVIDER:-minio}" == "minio" ]]; then
  echo "==> Provisioning private photo storage and the read-only reader..."
  "${COMPOSE[@]}" run --rm --no-deps --pull never minio-init
fi
"${COMPOSE[@]}" up -d --no-deps checkin-renderer
"${COMPOSE[@]}" up -d --no-deps --no-build coffee-cutout

# Start one backend at a time to avoid simultaneous initialization spikes.
for service in account media shops moderation; do
  if [[ -n "${COFFEE_IMPORT_TOKEN:-}" && ( "${service}" == "media" || "${service}" == "shops" ) ]]; then
    # A single-file bind mount can retain the old inode after an atomic mapping update.
    # Recreate the import hosts even when their image tag and mount path did not change.
    "${COMPOSE[@]}" up -d --no-deps --no-build --force-recreate "$service"
  else
    "${COMPOSE[@]}" up -d --no-deps --no-build "$service"
  fi
  wait_for_backend "$service" /health
done
wait_for_backend shops /api/Catalogs/cities

echo "==> Starting gateway..."
# Backends were already updated and checked; do not recreate dependencies here.
"${COMPOSE[@]}" up -d --no-deps --no-build gateway
wait_for_backend gateway /health
"${COMPOSE[@]}" up -d --no-deps imgproxy
if [[ "${USE_HTTPS:-1}" == "1" ]]; then
  # Caddyfile is a single-file bind mount: rsync swaps in a new inode, so a running container keeps
  # the old file (and `caddy reload` would re-read it). Recreate only when the contents differ.
  if "${COMPOSE[@]}" exec -T caddy cat /etc/caddy/Caddyfile 2>/dev/null | cmp -s - Caddyfile; then
    "${COMPOSE[@]}" up -d --no-deps caddy
  else
    echo "==> Caddyfile changed, recreating caddy..."
    "${COMPOSE[@]}" up -d --no-deps --force-recreate caddy
  fi
fi

echo "==> Health check..."
curl --connect-timeout 2 --max-time 10 -sf "http://localhost:${GATEWAY_PORT:-8080}/api/Catalogs/cities" >/dev/null
echo "OK — gateway can reach shops"
if [[ "${USE_HTTPS:-1}" == "1" ]]; then
  # Route through local Caddy while preserving the public hostname, SNI and certificate validation.
  curl --connect-timeout 2 --max-time 10 --retry 4 --retry-delay 3 --retry-connrefused -fsS \
    --noproxy '*' --resolve "${DOMAIN:?DOMAIN is required}:443:127.0.0.1" \
    "https://$DOMAIN/api/Catalogs/cities" >/dev/null
  echo "OK — HTTPS through Caddy"
fi

"${COMPOSE[@]}" ps
if [[ -n "$requested_image_tag" && "${1:-}" != "--images-prepared" ]]; then
  python3 "${SCRIPT_DIR}/persist_image_tag.py" .env "$requested_image_tag"
fi
