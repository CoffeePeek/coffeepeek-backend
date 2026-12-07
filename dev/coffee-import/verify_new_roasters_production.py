"""Read-only database/object checks plus exact snapshot replay for the seven-source rollout."""

import csv
import hashlib
import io
import json
import os
import subprocess
import sys
from pathlib import Path

from publish_coffees import Publisher
from verify_deployment_smoke import applied_request, rows, storage_probe_url, verify_rows


def sql(database, query):
    command = ["docker", "compose", "exec", "-T", "-e", "PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000",
               "postgres", "psql", "-X", "-q", "-v", "ON_ERROR_STOP=1", "-U", os.environ["POSTGRES_USER"],
               "-d", database, "--csv", "-t", "-c", query]
    return list(csv.reader(io.StringIO(subprocess.check_output(command, text=True, stdin=subprocess.DEVNULL))))


def main():
    backup = Path(sys.argv[1]).resolve()
    if backup.parent != Path("/var/backups/coffeepeek") or not backup.name.startswith("coffee-import-"):
        raise ValueError("Unexpected rollout backup path")
    sources = (backup / "new-sources.txt").read_text().split(",")
    expected = {"coffee-embassy.by", "lovecoffee.by", "blancoti.by", "sbmrne.ru", "camcoffee.ru", "fornax.by", "verleshop.com"}
    if len(sources) != 7 or set(sources) != expected:
        raise ValueError("Unexpected rollout sources")
    state = Path("/var/lib/coffeepeek-coffee-import")
    report = json.loads((state / "last-run.json").read_text())
    if {r["source"] for r in report["sources"]} != expected:
        raise ValueError("Last run is not the seven-source rollout")
    publisher = Publisher.from_environment(state)
    media = sql("cpmediadb", 'SELECT "StorageKey","Id" FROM "Photos" WHERE "StorageKey" LIKE \'coffees/%\'')
    summary = []
    for source in sources:
        imported, request = applied_request(state, source)
        after = sql("cpshopsdb", f'''SELECT s."ExternalProductId",p."Id",p."Status",array_to_json(p."ProtectedFields")
            FROM "CoffeeProductSources" s JOIN "CoffeeProducts" p ON p."Id"=s."CoffeeProductId" WHERE s."SourceKey"='{source}' ''')
        variants = sql("cpshopsdb", f'''SELECT "ExternalVariantId","Price","Currency","WeightGrams","Availability"
            FROM "CoffeeVariants" WHERE "SourceKey"='{source}' ''')
        photos = sql("cpshopsdb", f'''SELECT s."ExternalProductId",p."StorageKey",p."MediaPhotoId" FROM "CoffeeProductPhotos" p
            JOIN "CoffeeProductSources" s ON s."Id"=p."CoffeeProductSourceId" WHERE s."SourceKey"='{source}' ''')
        probe = verify_rows(request["snapshot"], rows(backup / (source + ".before.csv")), after, variants, photos, media)
        replay = publisher.api(publisher.shops_url, "/internal/coffee-import/snapshots", json.dumps(request).encode(), "application/json")
        if {k: v for k, v in replay.items() if k != "appliedAtUtc"} != {k: v for k, v in imported.items() if k != "appliedAtUtc"}:
            raise ValueError(f"Snapshot replay result changed: {source}")
        url = storage_probe_url(os.environ, probe["storageKey"])
        data = subprocess.check_output(["docker", "compose", "exec", "-T", "media", "curl", "--fail", "--silent", "--show-error", "--max-time", "30", url], stdin=subprocess.DEVNULL)
        if len(data) != probe["sizeBytes"] or hashlib.sha256(data).hexdigest() != probe["storageKey"].split("/")[1].split(".")[0]:
            raise ValueError(f"Stored image differs from its metadata: {source}")
        item = {"source": source, "products": imported["products"], "variants": imported["variants"],
                "photos": len(photos), "runId": imported["runId"], "states": sorted({r[2] for r in after})}
        summary.append(item)
        print("VERIFIED", json.dumps(item, ensure_ascii=False), flush=True)
    (backup / "verified.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n")
    print("TOTAL", sum(r["products"] for r in summary), "products", sum(r["variants"] for r in summary), "variants", flush=True)


if __name__ == "__main__":
    main()
