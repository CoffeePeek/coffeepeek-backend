#!/usr/bin/env bash
# Apply EF Core migrations to the four VPS databases.
# CI runs this inside the .NET 11 SDK container; the repository tool manifest
# provides dotnet-ef.
set -euo pipefail
set +x

prepared=false
from_environment=false
for argument in "$@"; do
  case "$argument" in
    --prepared) prepared=true ;;
    --from-environment) from_environment=true ;;
    *) echo "Usage: apply-migrations.sh [--prepared] [--from-environment]" >&2; exit 1 ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${DEPLOY_DIR}/.." && pwd)"

if [[ "$from_environment" == false ]]; then
  if [[ ! -f "${DEPLOY_DIR}/.env" ]]; then
    echo "Missing ${DEPLOY_DIR}/.env"
    exit 1
  fi

  deploy_image_tag="${IMAGE_TAG:-}"
  set -a
  # shellcheck disable=SC1091
  source "${DEPLOY_DIR}/.env"
  set +a
  if [[ -n "$deploy_image_tag" ]]; then
    export IMAGE_TAG="$deploy_image_tag"
  fi
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "dotnet SDK not found."
  exit 1
fi

export ASPNETCORE_ENVIRONMENT=Production
export PG_HOST="${PG_HOST:-localhost}"
export PG_PORT="${PG_PORT:-5432}"

cd "${REPO_ROOT}"
if [[ "${prepared}" == false ]]; then
  dotnet tool restore
fi

apply_migrations() {
  local service="$1" project="$2" startup="$3" context="$4"
  local database="cp${service}db" password="PG_${service^^}_MIGRATOR_PASSWORD"
  local quoted_host="${PG_HOST//\"/\"\"}"
  # Npgsql reads these separately so a password cannot change the connection string.
  export PGUSER="cp_${service}_migrator" PGPASSWORD="${!password:?Missing service migrator password}"
  export PostgresCpOptions__ConnectionString="Host=\"${quoted_host}\";Port=${PG_PORT};Database=${database};SslMode=Disable;GSS Encryption Mode=Disable"
  echo "==> Applying ${database} migrations..."
  local prepared_options=()
  if [[ "${prepared}" == true ]]; then
    # EF --no-build also skips its implicit restore; all tools and assemblies were prepared before downtime.
    prepared_options+=(--no-build)
  fi
  migration_checkpoint "$database" started
  if dotnet ef database update \
    --project "${project}" \
    --startup-project "${startup}" \
    --context "${context}" \
    --configuration Release \
    "${prepared_options[@]}"; then
    migration_checkpoint "$database" completed
  else
    local status=$?
    migration_checkpoint "$database" failed
    return "$status"
  fi
}

migration_checkpoint() {
  if [[ -n "${MIGRATION_JOURNAL:-}" ]]; then
    printf '%s migration %s %s\n' "$(date -u +%FT%TZ)" "$1" "$2" >> "$MIGRATION_JOURNAL"
  fi
}

apply_migrations account CoffeePeek.Account.Persistence CoffeePeek.AccountService CoffeePeek.Account.Persistence.Configuration.AccountDbContext
apply_migrations shops CoffeePeek.Shops.Persistance CoffeePeek.ShopsService CoffeePeek.Shops.Persistance.Configuration.ShopsDbContext
apply_migrations moderation CoffeeShop.Moderation.Persistence CoffeePeek.ModerationService CoffeeShop.Moderation.Persistence.Configuration.ModerationDbContext
apply_migrations media CoffeePeek.MediaService CoffeePeek.MediaService CoffeePeek.MediaService.Data.MediaDbContext

echo "All migrations applied."
