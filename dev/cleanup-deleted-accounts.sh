#!/usr/bin/env bash
# One-time erasure of Shops data left by accounts deleted before the deletion event was published for them.
# See dev/DeletedAccountCleanup/README.md. "preview" changes nothing and prints only counts.
set -euo pipefail

usage() {
  echo "Usage: bash dev/cleanup-deleted-accounts.sh [--dev] preview" >&2
  echo "       bash dev/cleanup-deleted-accounts.sh [--dev] apply --min-users N --confirm N" >&2
  exit 2
}

TASK_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEV=0
if [[ "${1:-}" == "--dev" ]]; then
  DEV=1
  shift
fi
[[ "${1:-}" == "preview" || "${1:-}" == "apply" ]] || usage

set -a
if [[ "$DEV" == 1 ]]; then
  # shellcheck disable=SC1091
  source "${TASK_ROOT}/dev/dev.env"
  ACCOUNT_DB="${ConnectionStrings__cpaccountdb}"
  SHOPS_DB="${ConnectionStrings__cpshopsdb}"
  set +a
  exec dotnet run --project "${TASK_ROOT}/dev/DeletedAccountCleanup" -- "$@"
fi

# shellcheck disable=SC1091
source "${TASK_ROOT}/deploy/.env"
ACCOUNT_DB="Host=postgres;Database=cpaccountdb;SslMode=Disable;Username=cp_account_app;Password=${PG_ACCOUNT_APP_PASSWORD:?PG_ACCOUNT_APP_PASSWORD is required}"
SHOPS_DB="Host=postgres;Database=cpshopsdb;SslMode=Disable;Username=cp_shops_app;Password=${PG_SHOPS_APP_PASSWORD:?PG_SHOPS_APP_PASSWORD is required}"
RabbitMqOptions__HostName=rabbitmq
RabbitMqOptions__Port=5672
RabbitMqOptions__Username="${RABBITMQ_USER:?RABBITMQ_USER is required}"
RabbitMqOptions__Password="${RABBITMQ_PASSWORD:?RABBITMQ_PASSWORD is required}"
RabbitMqOptions__VirtualHost="${RABBITMQ_VHOST:-/}"
set +a

IMAGE=coffeepeek-deleted-account-cleanup
docker build --quiet --file "${TASK_ROOT}/dev/DeletedAccountCleanup/Cleanup.Dockerfile" --tag "$IMAGE" "$TASK_ROOT" >/dev/null
# Variables are passed by name, so no password appears in the process list.
docker run --rm --network coffeepeek_default --memory 512m -e ACCOUNT_DB -e SHOPS_DB \
  -e RabbitMqOptions__HostName -e RabbitMqOptions__Port -e RabbitMqOptions__Username \
  -e RabbitMqOptions__Password -e RabbitMqOptions__VirtualHost "$IMAGE" "$@"
