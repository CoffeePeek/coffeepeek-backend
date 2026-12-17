#!/usr/bin/env python3
"""Bounded attribution configuration/status operator; never creates analytics events."""
import argparse
import datetime
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile
import urllib.request

from persist_image_tag import assignment_indexes

DEPLOY = Path("/opt/coffeepeek/deploy")
BACKUPS = Path("/var/lib/coffeepeek/attribution/backups")
REVISION = re.compile(r"[0-9a-f]{40}\Z")
KEYS = {"ATTRIBUTION_ANALYTICS_ENABLED", "ATTRIBUTION_DELIVERY_ENABLED", "POSTHOG_HOST", "POSTHOG_PROJECT_TOKEN"}
HOST = "https://eu.i.posthog.com"
SQL = """
SET default_transaction_read_only=on;
SET statement_timeout='5s';
SELECT json_build_object(
 'migrations', (SELECT json_agg("MigrationId") FROM "__EFMigrationsHistory" WHERE "MigrationId" LIKE '%AddAttribution%'),
 'outbox', (SELECT coalesce(json_agg(x), '[]'::json) FROM (SELECT "State" AS state, count(*) AS count FROM "AttributionOutbox" GROUP BY "State") x),
 'recentAccepted', (SELECT coalesce(json_agg(x), '[]'::json) FROM (SELECT "Id" AS uuid, "Event" AS event, "OccurredAtUtc" AS occurred_at, "LastOutcomeCode" AS outcome FROM "AttributionOutbox" WHERE "State"='accepted' ORDER BY "CompletedAtUtc" DESC LIMIT 10) x),
 'touches', (SELECT count(*) FROM "AttributionTouches")
);
"""


def replace_values(original, values):
    if not set(values) <= KEYS:
        raise ValueError("Only attribution configuration may be changed.")
    for key, value in values.items():
        if key == "POSTHOG_HOST" and value != HOST:
            raise ValueError("Unexpected ingestion region.")
        if key.endswith("_ENABLED") and value not in ("true", "false"):
            raise ValueError("Invalid collection flag.")
        if key == "POSTHOG_PROJECT_TOKEN" and (not re.fullmatch(r"[A-Za-z0-9_-]{20,256}", value) or value.startswith("phx_")):
            raise ValueError("Expected a project ingestion token.")
        lines = original.splitlines(keepends=True)
        pattern = re.compile(rb"^[ \t]*(?:export[ \t]+)?" + key.encode() + rb"[ \t]*=")
        positions = assignment_indexes(lines, pattern)
        if len(positions) > 1:
            raise ValueError("Duplicate managed assignment.")
        newline = b"\r\n" if b"\r\n" in original else b"\n"
        replacement = key.encode() + b"=" + value.encode("ascii") + newline
        if positions:
            lines[positions[0]] = replacement
        else:
            if lines and not lines[-1].endswith(b"\n"):
                lines.append(newline)
            lines.append(replacement)
        original = b"".join(lines)
    return original


def atomic_write(path, contents):
    if path.is_symlink() or not path.is_file():
        raise ValueError("Expected a regular configuration file.")
    metadata = path.stat()
    fd, temporary = tempfile.mkstemp(prefix=".attribution-", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as output:
            output.write(contents)
            output.flush()
            os.fsync(output.fileno())
        os.chmod(temporary, stat.S_IMODE(metadata.st_mode) & 0o600)
        if hasattr(os, "chown"):
            os.chown(temporary, metadata.st_uid, metadata.st_gid)
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def run(arguments, timeout=30):
    completed = subprocess.run(arguments, cwd=DEPLOY, capture_output=True, text=True, timeout=timeout)
    if completed.returncode:
        raise RuntimeError("Production command failed; raw output suppressed.")
    return completed.stdout.strip()


def compose(*arguments, timeout=30):
    return run(["docker", "compose", *arguments], timeout)


def inspect(expected):
    if not REVISION.fullmatch(expected) or os.environ.get("IMAGE_TAG") != "sha-" + expected:
        raise ValueError("Deployed revision differs from the reviewed rollout.")
    container = compose("ps", "-q", "shops")
    if not re.fullmatch(r"[0-9a-f]{12,64}", container):
        raise RuntimeError("Expected exactly one Shops container.")
    details = json.loads(run(["docker", "inspect", container]))[0]
    if not details["Config"]["Image"].endswith(":sha-" + expected):
        raise RuntimeError("Running image does not match persisted revision.")
    environment = dict(item.split("=", 1) for item in details["Config"]["Env"] if "=" in item)
    sql = compose("exec", "-T", "postgres", "psql", "-X", "-q", "-A", "-t", "-v", "ON_ERROR_STOP=1",
                  "-U", os.environ["POSTGRES_USER"], "-d", "cpshopsdb", "-c", SQL)
    database = json.loads(sql)
    migrations = database.get("migrations") or []
    if not any(x.endswith("_AddAttributionCore") for x in migrations) or not any(x.endswith("_AddAttributionDeliveryRetention") for x in migrations):
        raise RuntimeError("Required attribution migrations are missing.")
    return {
        "readOnly": True, "revision": expected, "health": details["State"].get("Health", {}).get("Status"),
        "collection": environment.get("Attribution__AnalyticsEnabled", "false").lower() == "true",
        "delivery": environment.get("AttributionDelivery__Enabled", "false").lower() == "true",
        "retention": environment.get("AttributionRetention__Enabled", "true").lower() == "true",
        "host": environment.get("AttributionDelivery__Host", ""),
        "tokenConfigured": bool(environment.get("AttributionDelivery__ProjectToken")),
        "tokenMatchesConfig": bool(environment.get("AttributionDelivery__ProjectToken")) and environment.get("AttributionDelivery__ProjectToken") == os.environ.get("POSTHOG_PROJECT_TOKEN"),
        "database": database,
    }


def restart():
    compose("up", "-d", "--no-deps", "--pull", "never", "--wait", "--wait-timeout", "180", "shops", timeout=210)


def capabilities():
    port = os.environ.get("GATEWAY_PORT") or "8080"
    if not re.fullmatch(r"[0-9]{1,5}", port) or not 1 <= int(port) <= 65535:
        raise ValueError("Invalid gateway port.")
    with urllib.request.urlopen(f"http://127.0.0.1:{int(port)}/api/v1/attribution/capabilities", timeout=10) as response:
        return json.load(response)["data"]["analyticsEnabled"]


def configure(operation, expected, config):
    before = inspect(expected)
    if before["health"] != "healthy" or not before["retention"]:
        raise RuntimeError("Shops health/retention preflight failed.")
    values = {"ATTRIBUTION_ANALYTICS_ENABLED": "false", "ATTRIBUTION_DELIVERY_ENABLED": "false"}
    if operation == "enable":
        if config.get("projectId") != 306763:
            raise ValueError("Unexpected PostHog project.")
        values.update(ATTRIBUTION_ANALYTICS_ENABLED="true", ATTRIBUTION_DELIVERY_ENABLED="true",
                      POSTHOG_HOST=config["host"], POSTHOG_PROJECT_TOKEN=config["token"])
    path = DEPLOY / ".env"
    if path.is_symlink():
        raise ValueError("Symlink configuration requires review.")
    original = path.read_bytes()
    updated = replace_values(original, values)
    previous = {key: os.environ.get(key) for key in values}
    backup_dir = BACKUPS
    backup_dir.mkdir(parents=True, exist_ok=True, mode=0o700)
    backup = backup_dir / (datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%S%fZ") + ".env")
    with backup.open("xb") as output:
        os.chmod(backup, 0o600)
        output.write(original)
    try:
        atomic_write(path, updated)
        os.environ.update(values)
        restart()
        after = inspect(expected)
        enabled = operation == "enable"
        if after["collection"] != enabled or after["delivery"] != enabled or capabilities() != enabled:
            raise RuntimeError("Effective configuration did not match rollout.")
        if enabled and (after["host"] != HOST or not after["tokenMatchesConfig"]):
            raise RuntimeError("Effective configuration did not match rollout.")
        after.update(readOnly=False, operation=operation, changedAtUtc=datetime.datetime.now(datetime.timezone.utc).isoformat())
        return after
    except Exception:
        atomic_write(path, original)
        for key, value in previous.items():
            if value is None:
                os.environ.pop(key, None)
            else:
                os.environ[key] = value
        restart()
        raise RuntimeError("Rollout failed; previous configuration restored.") from None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("preflight", "status", "enable", "disable"))
    parser.add_argument("expected_revision")
    parser.add_argument("--configuration")
    args = parser.parse_args()
    try:
        configuration = {}
        if args.operation == "enable":
            with open(args.configuration, encoding="utf-8") as source:
                configuration = json.load(source)
        report = configure(args.operation, args.expected_revision, configuration) if args.operation in ("enable", "disable") else inspect(args.expected_revision)
        print(json.dumps(report, indent=2))
        return 0
    except Exception as error:
        print(json.dumps({"ok": False, "error": type(error).__name__, "message": "Attribution operation failed; no secret-bearing diagnostics emitted."}))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
