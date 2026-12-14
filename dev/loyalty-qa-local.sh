#!/usr/bin/env bash
# Explicitly local, disposable Loyalty API. Never bind this fixture publicly.
set -euo pipefail
umask 077
if [[ "${1:-}" != --isolated-local-fixture || $# != 1 ]]; then
  echo "Usage: bash dev/loyalty-qa-local.sh --isolated-local-fixture" >&2
  exit 2
fi
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
command -v docker >/dev/null
command -v dotnet >/dev/null
command -v openssl >/dev/null
# Do not route Docker or databases through an inherited remote connection.
if [[ -n "${DOCKER_HOST:-}${DOCKER_CONTEXT:-}${COFFEEPEEK_LIVE_PG:-}${PGHOST:-}${PGSERVICE:-}${PostgresCpOptions__ConnectionString:-}${ConnectionStrings__cpshopsdb:-}" ]]; then
  echo "Refusing inherited Docker or database connection settings." >&2
  exit 2
fi
if [[ "$(docker context inspect --format '{{.Endpoints.docker.Host}}')" != unix://* ]]; then
  echo "A local Unix-socket Docker context is required." >&2
  exit 2
fi
session="$(mktemp -d)"
container="coffeepeek-loyalty-qa-$(openssl rand -hex 8)"
owned_container=
cleanup() {
  if [[ -n "$owned_container" ]]; then
    docker rm --force --volumes "$owned_container" >/dev/null 2>&1 || true
  fi
  rm -f -- "$session/fixture.json" "$session/pgpass"
  rmdir -- "$session"
}
trap cleanup EXIT
password="$(openssl rand -hex 24)"
POSTGRES_PASSWORD="$password" docker container create --rm \
  --name "$container" --publish 127.0.0.1::5432 \
  --env POSTGRES_PASSWORD postgres:17-alpine >/dev/null
owned_container="$container"
docker start "$container" >/dev/null
binding="$(docker port "$container" 5432/tcp)"
if [[ ! "$binding" =~ ^127\.0\.0\.1:([0-9]+)$ ]]; then
  echo "PostgreSQL was not bound exclusively to loopback." >&2
  exit 2
fi
port="${BASH_REMATCH[1]}"
for attempt in {1..30}; do
  if docker exec "$container" pg_isready -h 127.0.0.1 -U postgres >/dev/null 2>&1; then break; fi
  sleep 1
done
docker exec "$container" pg_isready -h 127.0.0.1 -U postgres >/dev/null
cd "$root"
printf 'Private fixture file (appears after seeding): %s\n' "$session/fixture.json"
printf '127.0.0.1:%s:*:postgres:%s\n' "$port" "$password" > "$session/pgpass"
unset password
# Only this temporary PostgreSQL is passed in. No appsettings/environment from production.
env -i HOME="$HOME" PATH="$PATH" DOTNET_ROOT="${DOTNET_ROOT:-}" \
  DOTNET_CLI_TELEMETRY_OPTOUT=1 VSTEST_TELEMETRY_OPTEDIN=0 OTEL_SDK_DISABLED=true \
  COFFEEPEEK_LIVE_PG="Host=127.0.0.1;Port=$port;Database=postgres;Username=postgres;SslMode=Disable" \
  PGPASSFILE="$session/pgpass" \
  COFFEEPEEK_LIVE_PG_ALLOW_SUPERUSER=1 \
  COFFEEPEEK_LOYALTY_FIXTURE_FILE="$session/fixture.json" \
  COFFEEPEEK_LOYALTY_FIXTURE_SECONDS=600 \
  dotnet test CoffeePeek.Shops.Infrastructure.Tests -c Release \
  --filter 'FullyQualifiedName~ManualLoyaltyApiFixtureSession'
