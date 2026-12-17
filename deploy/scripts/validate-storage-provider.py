#!/usr/bin/env python3
"""Fail closed on mixed MinIO/S3 deployment configuration; never print values."""

import os
import re
import sys
from collections.abc import Mapping
from urllib.parse import urlsplit


APP_ROLES = (
    ("S3_ACCESS_KEY", "S3_SECRET_KEY"),
    ("S3_CHECKIN_READ_ACCESS_KEY", "S3_CHECKIN_READ_SECRET_KEY"),
    ("S3_VARIANT_WRITE_ACCESS_KEY", "S3_VARIANT_WRITE_SECRET_KEY"),
    ("S3_VARIANT_READ_ACCESS_KEY", "S3_VARIANT_READ_SECRET_KEY"),
)
BACKUP_ROLE = ("S3_BACKUP_ACCESS_KEY", "S3_BACKUP_SECRET_KEY")
BUCKETS = {
    "S3_SHOP_BUCKET": "coffeepeek.shops",
    "S3_AVATAR_BUCKET": "coffeepeek.avatars",
    "S3_CHECKIN_BUCKET": "coffeepeek.checkins",
    "S3_VARIANT_BUCKET": "coffeepeek.checkin-variants",
}
S3_SETTINGS = {
    "S3_ENDPOINT", "S3_UPLOAD_ENDPOINT", "S3_PUBLIC_READ_ENDPOINT",
    "S3_PUBLIC_HOST", "S3_REGION", *BUCKETS,
    *(name for role in (*APP_ROLES, BACKUP_ROLE) for name in role),
}


class ConfigurationError(ValueError):
    pass


def required(env: Mapping[str, str], name: str) -> str:
    value = env.get(name, "")
    if not value or value != value.strip() or any(c in value for c in "\r\n\x00"):
        raise ConfigurationError(f"{name} must be explicitly configured without surrounding whitespace")
    return value


def https_origin(env: Mapping[str, str], name: str) -> str:
    value = required(env, name)
    try:
        url = urlsplit(value)
        port = url.port
        valid = (
            url.scheme == "https" and url.hostname and not url.username and not url.password
            and not url.path and not url.query and not url.fragment
            and url.netloc == url.netloc.lower() and "\\" not in value
            and re.fullmatch(r"[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?(?::[0-9]+)?", url.netloc)
            and port is None
        )
    except ValueError:
        valid = False
    if not valid:
        raise ConfigurationError(f"{name} must be a canonical HTTPS origin without path, credentials or trailing slash")
    return value


def validate(env: Mapping[str, str]) -> str:
    provider = env.get("STORAGE_PROVIDER") or "minio"
    if provider not in ("minio", "s3"):
        raise ConfigurationError("STORAGE_PROVIDER must be minio or s3")
    provision = env.get("MINIO_PROVISION_ENABLED") or "true"
    if provision not in ("true", "false"):
        raise ConfigurationError("MINIO_PROVISION_ENABLED must be true or false")

    if provider == "minio":
        if any(value for name, value in env.items() if name.startswith("S3_")):
            raise ConfigurationError("MinIO mode forbids active S3 settings; restore the complete MinIO environment")
        if (env.get("STORAGE_RENDERER_NETWORK") or "renderer-isolated") != "renderer-isolated":
            raise ConfigurationError("MinIO mode requires the isolated renderer network")
        # A temporary read-through write gate can replace the internal origin. It cannot
        # silently redirect MinIO credentials to an external host.
        endpoint = env.get("MINIO_ENDPOINT") or "http://minio:9000"
        upstream = env.get("MINIO_PROXY_UPSTREAM") or "minio:9000"
        if endpoint not in ("http://minio:9000", "http://minio-gate:9000"):
            raise ConfigurationError("MINIO_ENDPOINT must use the local MinIO service or reviewed write gate")
        if upstream not in ("minio:9000", "minio-gate:9000"):
            raise ConfigurationError("MINIO_PROXY_UPSTREAM must use the local MinIO service or reviewed write gate")
        if endpoint != f"http://{upstream}":
            raise ConfigurationError("MinIO application endpoint and public proxy upstream must select the same origin")
        return provider

    if any(value for name, value in env.items() if name.startswith("S3_") and name not in S3_SETTINGS):
        raise ConfigurationError("Unknown active S3 setting; check the supported deployment variable names")
    origin = https_origin(env, "S3_ENDPOINT")
    if any(https_origin(env, name) != origin for name in ("S3_UPLOAD_ENDPOINT", "S3_PUBLIC_READ_ENDPOINT")):
        raise ConfigurationError("S3 endpoint, upload endpoint and public read endpoint must use the same origin")
    if required(env, "S3_PUBLIC_HOST") != urlsplit(origin).netloc:
        raise ConfigurationError("S3_PUBLIC_HOST must match the configured HTTPS storage origin")
    if not re.fullmatch(r"[a-z0-9][a-z0-9-]*", required(env, "S3_REGION")):
        raise ConfigurationError("S3_REGION has an unsupported format")
    if (env.get("STORAGE_RENDERER_NETWORK") or "renderer-isolated") != "storage-egress":
        raise ConfigurationError("S3 mode requires the private renderer storage-egress network")
    if provision != "false":
        raise ConfigurationError("S3 mode requires MINIO_PROVISION_ENABLED=false to preserve rollback storage")
    if env.get("MINIO_ENDPOINT") or env.get("MINIO_PROXY_UPSTREAM"):
        raise ConfigurationError("Remove temporary MinIO endpoint/proxy overrides before S3 deployment")
    identities = []
    for access_name, secret_name in (*APP_ROLES, BACKUP_ROLE):
        identities.append(required(env, access_name))
        required(env, secret_name)
    if len(set(identities)) != len(identities):
        raise ConfigurationError("All four S3 application roles and the backup role must use distinct identities")
    # Existing public URLs and database keys contain these bucket names. Renaming them
    # is a separate migration, not an endpoint-only cutover.
    for name, original in BUCKETS.items():
        if (env.get(name) or original) != original:
            raise ConfigurationError("S3 cutover must retain all four original bucket names")
    return provider


def main() -> int:
    try:
        validate(os.environ)
    except ConfigurationError as error:
        print(f"Storage configuration rejected: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
