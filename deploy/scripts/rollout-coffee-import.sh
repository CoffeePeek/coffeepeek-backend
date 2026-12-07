#!/usr/bin/env bash
# Bounded collector-only rollout. Does not rebuild applications or apply database migrations.
set -Eeuo pipefail
set +x
umask 077
release_dir="$(realpath "${1:?versioned release directory is required}")"
expected_tag="${2:?inspected application image tag is required}"
operation="${3:-rollout}"
[[ "$operation" == rollout || "$operation" == resume ]]
[[ "$release_dir" =~ ^/opt/coffeepeek-coffee-import/releases/[0-9a-f]{40}$ ]]
[[ "$expected_tag" =~ ^sha-[0-9a-f]{40}$ ]]
repo=/opt/coffeepeek
cd "$repo/deploy"
source scripts/release-lock.sh
lock_release
require_no_pending_release
set -a
source .env
set +a
[[ "$IMAGE_TAG" == "$expected_tag" ]]
python3 scripts/validate-storage-provider.py
bash scripts/check-coffee-import.sh
state="$(systemctl show coffeepeek-coffee-import.service -p ActiveState --value)"
[[ "$state" == inactive || "$state" == failed ]]
python3 - <<'PY'
import json, os, subprocess
for service in ('shops','media'):
    identifier=subprocess.check_output(['docker','compose','ps','-q',service],text=True).strip()
    container=json.loads(subprocess.check_output(['docker','inspect',identifier]))[0]
    env=dict(value.split('=',1) for value in container['Config']['Env'])
    assert env.get('CoffeeImportAuthOptions__Token') == os.environ['COFFEE_IMPORT_TOKEN'], 'Running import token differs; reconcile before collector rollout'
    assert container['Config']['Image'].endswith(':'+os.environ['IMAGE_TAG']), 'Running application image differs from inspected tag'
PY
if [[ "$operation" == resume ]]; then
  python3 - <<'PY'
import json, sys
from pathlib import Path
sys.path.insert(0,'/opt/coffeepeek/dev/coffee-import')
from validate_deployment import read_env, validate_job
from verify_deployment_smoke import fingerprint
expected=['coffee-embassy.by','lovecoffee.by','blancoti.by','sbmrne.ru','camcoffee.ru','fornax.by','verleshop.com']
backup=Path(Path('/opt/coffeepeek-coffee-import/latest-rollout-backup').read_text().strip()).resolve()
assert backup.parent==Path('/var/backups/coffeepeek') and backup.name.startswith('coffee-import-'), 'Unexpected backup path'
assert (backup/'new-sources.txt').read_text().split(',')==expected, 'Unexpected resume sources'
marker=json.loads(Path('/etc/coffeepeek/coffee-import-smoke.json').read_text())
assert marker['fingerprint']==fingerprint('/etc/coffeepeek/roaster-mapping.json','/etc/coffeepeek/coffee-import.env','/opt/coffeepeek/dev/coffee-import/requirements.txt'), 'Configuration changed after successful smoke'
override=read_env('/run/coffeepeek/coffee-import-override.env')
assert override=={'COFFEE_IMPORT_SOURCES':','.join(expected)}, 'Unexpected transient source override'
print('Resuming verified rollout',str(backup))
PY
  cp -a "$release_dir/dev/coffee-import/." "$repo/dev/coffee-import/"
  systemctl start --no-block coffeepeek-coffee-import.service
  echo 'Seven-source import resumed through the regular unit.'
  exit 0
fi
[[ ! -e /run/coffeepeek/coffee-import-override.env ]]
backup="/var/backups/coffeepeek/coffee-import-$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$backup"
cp -a /etc/coffeepeek/roaster-mapping.json /etc/coffeepeek/coffee-import.env "$backup/"
cp -a .env "$backup/deploy.env"
if [[ -f /etc/coffeepeek/coffee-import-smoke.json ]]; then cp -a /etc/coffeepeek/coffee-import-smoke.json "$backup/"; fi
tar -czf "$backup/collector.tar.gz" -C "$repo" dev/coffee-import deploy/scripts/smoke-coffee-import.sh
printf '%s\n' "$backup" > /opt/coffeepeek-coffee-import/latest-rollout-backup

sql() {
  docker compose exec -T -e PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=15000' postgres \
    psql -X -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d cpshopsdb -c "$1"
}
sql 'SELECT COALESCE(json_agg(json_build_object('\''id'\'',"Id",'\''name'\'',"Name",'\''site'\'',"SiteLink")), '\''[]'\'') FROM "Roasters"' > "$backup/roasters.json"
python3 - "$release_dir" "$backup" <<'PY'
import json, sys
from pathlib import Path
from urllib.parse import urlsplit
sys.path.insert(0,sys.argv[1]+'/dev/coffee-import')
from validate_deployment import EXPECTED, validate_mapping
sources=['coffee-embassy.by','lovecoffee.by','blancoti.by','sbmrne.ru','camcoffee.ru','fornax.by','verleshop.com']
backup=Path(sys.argv[2])
mapping=validate_mapping(backup/'roaster-mapping.json')
rows=json.loads((backup/'roasters.json').read_text())
for source in sources:
    matches=[]
    for row in rows:
        site=(row['site'] or '').strip()
        host=urlsplit(site if '://' in site else 'https://'+site).hostname or ''
        if host.encode('idna').decode('ascii').removeprefix('www.') == source:
            matches.append(row)
    assert len(matches)==1, f'Expected one existing roaster with site {source}; found {len(matches)}'
    brand,=EXPECTED[source]
    value={brand:matches[0]['id']}
    assert source not in mapping or mapping[source]==value, f'Existing mapping conflict: {source}'
    mapping[source]=value
    print('MAPPED',source,matches[0]['name'],matches[0]['id'])
candidate=backup/'reviewed-roaster-mapping.json'
candidate.write_text(json.dumps({'CoffeeImportOptions':{'Roasters':mapping}},ensure_ascii=False,indent=2)+'\n')
validate_mapping(candidate)
(backup/'new-sources.txt').write_text(','.join(sources))
PY
IFS=',' read -r -a new_sources < "$backup/new-sources.txt" || true
for source_key in "${new_sources[@]}"; do
  docker compose exec -T -e PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=15000' postgres \
    psql -X -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d cpshopsdb --csv -t \
    -c "SELECT s.\"ExternalProductId\",p.\"Id\",p.\"Status\",array_to_json(p.\"ProtectedFields\") FROM \"CoffeeProductSources\" s JOIN \"CoffeeProducts\" p ON p.\"Id\"=s.\"CoffeeProductId\" WHERE s.\"SourceKey\"='$source_key'" \
    > "$backup/$source_key.before.csv"
done

systemctl stop coffeepeek-coffee-import.timer
trap 'echo "Collector rollout interrupted; timer remains stopped. Backup: $backup" >&2' ERR
cp -a "$release_dir/dev/coffee-import/." "$repo/dev/coffee-import/"
install -m 0755 "$release_dir/deploy/scripts/smoke-coffee-import.sh" "$repo/deploy/scripts/smoke-coffee-import.sh"
/opt/coffeepeek-coffee-import/.venv/bin/python -X utf8 -m unittest discover -s "$repo/dev/coffee-import" -p 'test_*.py' -q
bash "$repo/deploy/scripts/setup-coffee-import.sh" --mapping "$backup/reviewed-roaster-mapping.json"
# Only Shops binds the replaced mapping. The token and application images were verified above.
docker compose up -d --no-deps --force-recreate --no-build --pull never shops
for attempt in $(seq 1 60); do
  shops_id="$(docker compose ps -q shops)"
  if [[ -n "$shops_id" && "$(docker inspect --format '{{.State.Health.Status}}' "$shops_id")" == healthy ]]; then break; fi
  [[ "$attempt" != 60 ]]
  sleep 2
done
bash "$repo/deploy/scripts/smoke-coffee-import.sh" --source coffee-embassy.by
install -d -m 0755 /run/coffeepeek
printf 'COFFEE_IMPORT_SOURCES="%s"\n' "$(cat "$backup/new-sources.txt")" > /run/coffeepeek/coffee-import-override.env
chmod 0600 /run/coffeepeek/coffee-import-override.env
systemctl start --no-block coffeepeek-coffee-import.service
echo "New-source import started through the regular unit. Backup: $backup"
