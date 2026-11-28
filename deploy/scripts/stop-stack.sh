#!/usr/bin/env bash
# Drain application listeners while their PostgreSQL/RabbitMQ dependencies are still running.
set -euo pipefail
set +x
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "${SCRIPT_DIR}/.."
source "${SCRIPT_DIR}/release-lock.sh"
lock_release
set -a
source .env
set +a
COMPOSE=(docker compose)
if [[ "${USE_HTTPS:-1}" == "1" ]]; then COMPOSE+=(--profile https); fi

"${COMPOSE[@]}" stop --timeout 15 gateway
"${COMPOSE[@]}" stop --timeout 45 shops moderation account media
# A failed drain must not proactively stop the database underneath the remaining writers.
"${COMPOSE[@]}" stop --timeout 30
