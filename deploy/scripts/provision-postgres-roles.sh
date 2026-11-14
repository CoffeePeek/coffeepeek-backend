#!/usr/bin/env bash
# Run after PostgreSQL is ready and before migrations, with application writers stopped.
set -euo pipefail
set +x

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "${SCRIPT_DIR}/.."
: "${POSTGRES_USER:?POSTGRES_USER is required}"
: "${POSTGRES_PASSWORD:?POSTGRES_PASSWORD is required}"

passwords=("${POSTGRES_PASSWORD}")
for service in account shops moderation media; do
  for role in APP MIGRATOR; do
    key="PG_${service^^}_${role}_PASSWORD"
    password="${!key:?Missing PostgreSQL role password}"
    for configured in "${passwords[@]}"; do
      if [[ "$configured" == "$password" ]]; then
        echo "PostgreSQL password for ${key} must be unique." >&2
        exit 1
      fi
    done
    passwords+=("$password")
  done
done

docker compose exec -T postgres psql -X -q -v ON_ERROR_STOP=1 -U "${POSTGRES_USER}" -d postgres <<'SQL'
REVOKE CONNECT ON DATABASE postgres, template1 FROM PUBLIC;
SQL

for service in account shops moderation media; do
  database="cp${service}db"
  app_password="PG_${service^^}_APP_PASSWORD"
  migrator_password="PG_${service^^}_MIGRATOR_PASSWORD"
  echo "==> Provisioning PostgreSQL roles for ${service}..."
  CP_PG_APP_PASSWORD="${!app_password}" CP_PG_MIGRATOR_PASSWORD="${!migrator_password}" \
    docker compose exec -T -e CP_PG_APP_PASSWORD -e CP_PG_MIGRATOR_PASSWORD postgres \
    psql -X -q -v ON_ERROR_STOP=1 -U "${POSTGRES_USER}" -d "${database}" \
    -v "database=${database}" -v "app_role=cp_${service}_app" -v "migrator_role=cp_${service}_migrator" \
    < postgres/provision-service-roles.sql
done
