#!/usr/bin/env bash
# Run the schema command from each exact release image, with its normal service configuration.
set -euo pipefail
set +x

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "${SCRIPT_DIR}/.."

if [[ "$#" -eq 0 ]]; then
  verify_only=false
elif [[ "$#" -eq 1 && "$1" == --verify-only ]]; then
  verify_only=true
else
  echo "Usage: prepare-wolverine-storage.sh [--verify-only]" >&2
  exit 1
fi

for service in account shops moderation media; do
  if [[ "$verify_only" == false ]]; then
    password="PG_${service^^}_MIGRATOR_PASSWORD"
    echo "==> Applying ${service} Wolverine storage schema..."
    PGUSER="cp_${service}_migrator" PGPASSWORD="${!password:?Missing service migrator password}" \
      docker compose run --rm -T --no-deps --pull never -e PGUSER -e PGPASSWORD \
      -e PostgresCpOptions__ManageWolverineStorage=true "${service}" db-apply

    CP_PG_APP_ROLE="cp_${service}_app" PGUSER="cp_${service}_migrator" PGPASSWORD="${!password}" PGDATABASE="cp${service}db" \
      docker compose exec -T -e CP_PG_APP_ROLE -e PGUSER -e PGPASSWORD -e PGDATABASE postgres \
      psql -X -q -v ON_ERROR_STOP=1 -h 127.0.0.1 < postgres/restrict-migration-history.sql
  fi

  # Check schema compatibility using the exact environment and role of the long-running service.
  docker compose run --rm -T --no-deps --pull never "${service}" db-assert

  app_password="PG_${service^^}_APP_PASSWORD"
  PGUSER="cp_${service}_app" PGPASSWORD="${!app_password:?Missing service application password}" PGDATABASE="cp${service}db" \
    docker compose exec -T -e PGUSER -e PGPASSWORD -e PGDATABASE postgres \
    psql -X -q -v ON_ERROR_STOP=1 -h 127.0.0.1 < postgres/verify-service-roles.sql
done
