#!/usr/bin/env python3
"""Read-only, offline temporary shop-cover preflight (tracker #79)."""
import argparse
import csv
import hashlib
import json
import re
import sys
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit
from uuid import UUID

STATUSES = ("candidate", "skip", "duplicate", "conflict", "unconfirmed", "invalid")
MAX_IMAGE = 25 * 1024 * 1024


def text(value):
    return value.strip() if isinstance(value, str) else ""


def shop_id(value):
    try:
        ident = UUID(text(value))
        return str(ident) if ident.int else None
    except ValueError:
        return None


def timestamp(value):
    try:
        dt = datetime.fromisoformat(text(value).replace("Z", "+00:00"))
        return dt.astimezone(timezone.utc) if dt.utcoffset() is not None else None
    except (ValueError, OverflowError):
        return None


def url(value, public=False):
    """No fetching. Only print public, credential-free sources in reports."""
    v = text(value)
    try:
        p = urlsplit(v)
        if (p.scheme == "https" and p.hostname and not p.username and not p.password
                and not any(c.isspace() or ord(c) < 32 for c in v)
                and (not public or not (p.query or p.fragment))):
            return v
    except ValueError:
        pass
    return None


def digest(value):
    v = text(value).lower()
    return v if re.fullmatch(r"[a-f0-9]{64}", v) else None


def objects(p):
    def no_duplicate_keys(pairs):
        result = {}
        for k, v in pairs:
            if k in result:
                raise ValueError(f"duplicate JSON field: {k}")
            result[k] = v
        return result

    with p.open(encoding="utf-8-sig", newline="") as stream:
        if p.suffix.lower() == ".csv":
            reader = csv.DictReader(stream)
            fields = reader.fieldnames or []
            if not fields or len(set(fields)) != len(fields):
                raise ValueError("CSV headers missing or duplicate")
            rows = list(reader)
            if any(None in r for r in rows):
                raise ValueError("unexpected CSV columns")
        elif p.suffix.lower() == ".json":
            rows = json.load(stream, object_pairs_hook=no_duplicate_keys)
        else:
            raise ValueError("expected a .json or .csv file")
    if not isinstance(rows, list) or not all(isinstance(r, dict) for r in rows):
        raise ValueError("expected an array of records")
    return rows


def trusted_index(rows, key):
    result = {}
    for r in rows:
        k = key(r)
        if not k or k in result:
            raise ValueError("empty or duplicate key in inventory/rights ledger")
        result[k] = r
    return result


def file_digest(root, relative):
    name = text(relative)
    rel = Path(name)
    if not name or rel.is_absolute() or ".." in rel.parts:
        return None
    try:
        root = root.resolve(strict=True)
        path = (root / rel).resolve(strict=True)
        if not path.is_relative_to(root) or not path.is_file() or path.stat().st_size > MAX_IMAGE:
            return None
        h = hashlib.sha256()
        with path.open("rb") as f:
            start = f.read(12)
            if not (start.startswith(b"\xff\xd8\xff") or start.startswith(b"\x89PNG\r\n\x1a\n")
                    or start.startswith(b"RIFF") and start[8:12] == b"WEBP"):
                return None
            h.update(start)
            size = len(start)
            for block in iter(lambda: f.read(65536), b""):
                size += len(block)
                if size > MAX_IMAGE:
                    return None
                h.update(block)
        return h.hexdigest()
    except (OSError, RuntimeError, ValueError):
        return None


def classify_asset(row, sid, sha, source, expires, at, ledger, read_digest):
    if not source:
        return "invalid", "public-source-required"
    if not expires:
        return "invalid", "expiry-with-timezone-required"
    if expires <= at:
        return "skip", "expired"
    auth = ledger.get(text(row.get("rightsId")))
    if not auth or auth.get("web") is not True or auth.get("app") is not True or not url(auth.get("evidenceUrl")):
        return "unconfirmed", "web-and-app-permission-unverified"
    if (shop_id(auth.get("shopId")) != sid or digest(auth.get("sha256")) != sha
            or text(auth.get("sourceUrl")) != source):
        return "unconfirmed", "permission-does-not-match-asset"
    until = timestamp(auth.get("validUntil"))
    if not until or until < expires:
        return "unconfirmed", "permission-does-not-cover-term"
    required = auth.get("requiredCredit")
    if not isinstance(required, str) or required and text(row.get("credit")) != required:
        return "unconfirmed", "credit-unverified"
    if not text(row.get("file")):
        return "unconfirmed", "source-not-staged"
    if read_digest(row.get("file")) != sha:
        return "invalid", "staged-image-missing-or-mismatched"
    return "candidate", "ready-for-human-review"


def review(rows, shops, permissions, batch, at, read_digest, profile="single-cover"):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,79}", batch) or not at or at.utcoffset() is None:
        raise ValueError("a batch ID and timezone-aware review time are required")
    inventory = trusted_index(shops, lambda r: shop_id(r.get("shopId")))
    ledger = trusted_index(permissions, lambda r: text(r.get("rightsId")))
    if profile == "yandex-three":
        return review_yandex_three(rows, inventory, ledger, batch, at, read_digest)
    groups, reuse, seen = defaultdict(set), defaultdict(set), set()
    normalized = []
    for row in rows:
        sid, sha = shop_id(row.get("shopId")), digest(row.get("sha256"))
        signature = tuple(text(row.get(k)) for k in ("file", "sourceUrl", "credit", "rightsId", "expiresAt")) + (sha,)
        if sid:
            groups[sid].add(signature)
            if sha:
                reuse[sha].add(sid)
        normalized.append((row, sid, sha, signature))

    def classify(row, sid, sha, source, expires):
        if not sid:
            return "invalid", "invalid-shop-id"
        if len(groups[sid]) > 1:
            return "conflict", "multiple-records-for-shop"
        if sid not in inventory:
            return "skip", "shop-not-in-inventory"
        shop = inventory[sid]
        state = shop.get("coverState")
        if state == "permanent":
            return "skip", "permanent-cover"
        if state == "temporary":
            if sha and shop.get("temporaryBatchId") == batch and digest(shop.get("temporarySha256")) == sha:
                return "skip", "already-in-batch"
            return "conflict", "another-temporary-cover"
        if state != "none":
            return "skip", "unknown-cover-state"
        if not sha:
            return "unconfirmed", "asset-hash-missing"
        if len(reuse[sha]) > 1:
            return "conflict", "same-photo-multiple-shops"
        return classify_asset(row, sid, sha, source, expires, at, ledger, read_digest)

    results = []
    for n, (row, sid, sha, signature) in enumerate(normalized, 1):
        source, expires = url(row.get("sourceUrl"), public=True), timestamp(row.get("expiresAt"))
        key = (sid, signature)
        if sid and key in seen and len(groups[sid]) == 1:
            status, reason = "duplicate", "same-record"
        else:
            status, reason = classify(row, sid, sha, source, expires)
        seen.add(key)
        results.append(dict(row=n, shopId=sid, sha256=sha, sourceUrl=source, credit=text(row.get("credit")) or None,
                            expiresAt=expires.isoformat() if expires else None, status=status, reason=reason))
    counts = Counter(r["status"] for r in results)
    return dict(schemaVersion=1, mode="dry-run", batchId=batch, asOf=at.astimezone(timezone.utc).isoformat(),
                summary={s: counts[s] for s in STATUSES}, rows=results)


YANDEX_MAP_HOSTS = frozenset(("yandex.by", "yandex.ru", "yandex.com", "www.yandex.by", "www.yandex.ru", "www.yandex.com"))


def yandex_maps_source(value):
    clean = url(value, public=True)
    if clean:
        p = urlsplit(clean)
        if p.hostname in YANDEX_MAP_HOSTS and p.netloc.lower() == p.hostname and p.path.startswith("/maps/org/"):
            return clean
    return None


def review_yandex_three(rows, inventory, ledger, batch, at, read_digest):
    groups, reuse, parsed = defaultdict(set), defaultdict(set), []
    for row in rows:
        sid, sha = shop_id(row.get("shopId")), digest(row.get("sha256"))
        source, position = text(row.get("source")), row.get("position")
        position = str(position) if type(position) is int else text(position)
        position = int(position) if position in ("1", "2", "3") else None
        signature = tuple(text(row.get(k)) for k in ("file", "sourceUrl", "credit", "rightsId", "expiresAt")) + (sha, source, position)
        if sid:
            groups[sid].add(signature)
            if sha:
                reuse[sha].add(sid)
        parsed.append((row, sid, sha, source, position, signature))

    def classify(row, sid, sha, source, link, position, expires):
        if not sid:
            return "invalid", "invalid-shop-id"
        if sid not in inventory:
            return "skip", "shop-not-in-inventory"
        shop = inventory[sid]
        if shop.get("published") is not True:
            return "skip", "shop-not-confirmed-published"
        photos = shop.get("existingPhotoCount")
        if type(photos) is not int or photos < 0:
            return "skip", "photo-count-unverified"
        if photos > 0 or shop.get("coverState") in ("permanent", "temporary"):
            return "skip", "shop-already-has-photos"
        if shop.get("coverState") != "none":
            return "skip", "unknown-cover-state"
        signatures = groups[sid]
        if len(signatures) != 3 or {s[-1] for s in signatures} != {1, 2, 3}:
            return "conflict", "requires-exactly-three-photo-positions"
        if len({s[-3] for s in signatures}) != 3:
            return "conflict", "shop-photos-must-have-unique-bytes"
        if source != "yandex_maps" or not position or not link:
            return "invalid", "yandex-maps-source-and-position-required"
        branch = yandex_maps_source(shop.get("yandexMapsUrl"))
        if not branch or branch.rstrip("/") != link.rstrip("/"):
            return "unconfirmed", "yandex-maps-branch-unverified"
        if not sha:
            return "unconfirmed", "asset-hash-missing"
        if len(reuse[sha]) > 1:
            return "conflict", "same-photo-multiple-shops"
        auth = ledger.get(text(row.get("rightsId")))
        if not auth or auth.get("source") != "yandex_maps":
            return "unconfirmed", "source-permission-unverified"
        return classify_asset(row, sid, sha, link, expires, at, ledger, read_digest)

    results, seen, accepted = [], set(), Counter()
    for n, (row, sid, sha, source, position, signature) in enumerate(parsed, 1):
        link, expires = yandex_maps_source(row.get("sourceUrl")), timestamp(row.get("expiresAt"))
        key = (sid, signature)
        status, reason = classify(row, sid, sha, source, link, position, expires)
        if status == "candidate" and key in seen:
            status, reason = "duplicate", "same-record"
        seen.add(key)
        if status == "candidate":
            accepted[sid] += 1
        results.append(dict(row=n, shopId=sid, sha256=sha, sourceUrl=link, credit=text(row.get("credit")) or None,
                            expiresAt=expires.isoformat() if expires else None, status=status, reason=reason,
                            source="yandex_maps" if source == "yandex_maps" else None, position=position))

    # Every candidate for a café must be valid; no partial success is a candidate.
    for row in results:
        if row["status"] in ("candidate", "duplicate") and accepted[row["shopId"]] != 3:
            row.update(status="unconfirmed", reason="shop-photo-set-not-ready")

    counts = Counter(r["status"] for r in results)
    return dict(schemaVersion=1, mode="dry-run", profile="yandex-three", batchId=batch,
                asOf=at.astimezone(timezone.utc).isoformat(), summary={s: counts[s] for s in STATUSES}, rows=results)


def main(argv=None):
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--batch", required=True)
    cli.add_argument("--profile", choices=("single-cover", "yandex-three"), default="single-cover")
    for name in ("manifest", "inventory", "rights", "assets"):
        cli.add_argument("--" + name, required=True, type=Path)
    cli.add_argument("--as-of", help="ISO 8601 timestamp, timezone required (defaults to UTC now)")
    args = cli.parse_args(argv)
    try:
        at = timestamp(args.as_of) if args.as_of is not None else datetime.now(timezone.utc)
        report = review(objects(args.manifest), objects(args.inventory), objects(args.rights), args.batch,
                        at, lambda p: file_digest(args.assets, p), args.profile)
    except (OSError, ValueError, csv.Error, UnicodeError) as e:
        cli.exit(2, f"preflight failed: {e}\n")
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
