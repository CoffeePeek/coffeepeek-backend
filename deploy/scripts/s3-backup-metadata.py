#!/usr/bin/env python3
"""Capture active S3 payload/metadata/tag integrity, or verify a restored backup offline."""
from __future__ import annotations
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import hmac
import json
import os
from pathlib import Path
import re
import ssl
import stat
import subprocess
import sys
import threading
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET

BUCKETS = ("coffeepeek.shops", "coffeepeek.avatars", "coffeepeek.checkins", "coffeepeek.checkin-variants")
DESTINATION_HOST = "storage-1512.s3hoster.by"
EMPTY_SHA256 = hashlib.sha256(b"").hexdigest()
STANDARD_METADATA = ("content-type", "content-encoding", "content-disposition", "cache-control", "content-language", "expires")

class SafeFailure(Exception):
    def __init__(self, operation, status=None, code=None):
        self.operation, self.status = operation, status
        self.code = code if code and re.fullmatch(r"[A-Za-z0-9._-]{1,80}", str(code)) else "Unspecified"
        super().__init__(operation)
    def record(self):
        return {"operation": self.operation, "status": self.status, "code": self.code}

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise SafeFailure("redirect-refused", code, "RedirectRefused")

def local_name(tag):
    return tag.rsplit("}", 1)[-1]

def child_text(parent, name, default=""):
    for child in parent:
        if local_name(child.tag) == name:
            return child.text or default
    return default

def encoded(value):
    return urllib.parse.quote(str(value), safe="-_.~")

def signing_key(secret, date, region):
    def sign(key, value): return hmac.new(key, value.encode(), hashlib.sha256).digest()
    return sign(sign(sign(sign(("AWS4" + secret).encode(), date), region), "s3"), "aws4_request")

def sign_headers(method, endpoint, bucket, key, query, access_key, secret_key, region, timestamp=None, extra_headers=None, session_token=None, payload_hash=EMPTY_SHA256):
    """No path normalization; object-key slashes, spaces, Unicode and literal percent survive."""
    parsed = urllib.parse.urlsplit(endpoint)
    timestamp = timestamp or dt.datetime.now(dt.timezone.utc)
    amzdate, date = timestamp.strftime("%Y%m%dT%H%M%SZ"), timestamp.strftime("%Y%m%d")
    path = "/" + encoded(bucket)
    if key is not None:
        path += "/" + urllib.parse.quote(key, safe="/-_.~")
    canonical_query = "&".join(f"{encoded(k)}={encoded(v)}" for k, v in sorted(query or [], key=lambda pair: (encoded(pair[0]), encoded(pair[1]))))
    headers = {"host": parsed.netloc, "x-amz-date": amzdate, "x-amz-content-sha256": payload_hash}
    if session_token:
        headers["x-amz-security-token"] = session_token
    headers.update({name.lower(): str(value) for name, value in (extra_headers or {}).items()})
    signed_headers = ";".join(sorted(headers))
    canonical_headers = "".join(name + ":" + " ".join(headers[name].strip().split()) + "\n" for name in sorted(headers))
    canonical = "\n".join((method, path, canonical_query, canonical_headers, signed_headers, payload_hash))
    scope = f"{date}/{region}/s3/aws4_request"
    to_sign = "\n".join(("AWS4-HMAC-SHA256", amzdate, scope, hashlib.sha256(canonical.encode()).hexdigest()))
    signature = hmac.new(signing_key(secret_key, date, region), to_sign.encode(), hashlib.sha256).hexdigest()
    headers["authorization"] = f"AWS4-HMAC-SHA256 Credential={access_key}/{scope}, SignedHeaders={signed_headers}, Signature={signature}"
    return urllib.parse.urlunsplit((parsed.scheme, parsed.netloc, path, canonical_query, "")), headers

class S3Reader:
    def __init__(self, options, label, timeout=60, retries=2):
        self.endpoint = options["endpoint"].rstrip("/")
        parsed = urllib.parse.urlsplit(self.endpoint)
        if parsed.scheme not in ("http", "https") or not parsed.hostname or parsed.username or parsed.password or parsed.path or parsed.query or parsed.fragment:
            raise SafeFailure("configuration", code="InvalidEndpoint")
        if label == "destination" and (parsed.scheme != "https" or parsed.hostname != DESTINATION_HOST or parsed.port not in (None, 443)):
            raise SafeFailure("configuration", code="UnexpectedDestination")
        self.access = options["accessKey"]
        self.secret = options["secretKey"]
        self.region = options.get("region", "us-east-1")
        self.session_token = options.get("sessionToken")
        self.timeout, self.retries, self.label = timeout, retries, label
        self._counter_lock, self.requests = threading.Lock(), 0
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(), urllib.request.HTTPSHandler(context=ssl.create_default_context()))

    def _open(self, method, bucket, key=None, query=None, headers=None):
        if method not in ("GET", "HEAD") or bucket not in BUCKETS:
            raise SafeFailure("scope", code="ReadOnlyScopeViolation")
        url, signed = sign_headers(method, self.endpoint, bucket, key, query, self.access, self.secret, self.region,
                                   extra_headers=headers, session_token=self.session_token)
        request = urllib.request.Request(url, method=method, headers=signed)
        with self._counter_lock:
            self.requests += 1
        try:
            return self.opener.open(request, timeout=self.timeout)
        except urllib.error.HTTPError as error:
            code = None
            try:
                root = ET.fromstring(error.read(64 * 1024))
                code = child_text(root, "Code")
            except Exception:
                pass
            raise SafeFailure(self.label + ":" + method, error.code, code) from None
        except SafeFailure:
            raise
        except Exception as error:
            raise SafeFailure(self.label + ":" + method, code=type(error).__name__) from None

    def _attempt(self, operation):
        for attempt in range(self.retries + 1):
            try:
                return operation()
            except SafeFailure as error:
                transient = error.status in (408, 429, 500, 502, 503, 504) or error.code in ("URLError", "TimeoutError", "ConnectionResetError", "IncompleteRead")
                if attempt == self.retries or not transient:
                    raise
                time.sleep(0.3 * 2 ** attempt)

    def list(self, bucket, allow_missing=False):
        objects, token, seen_tokens = {}, None, set()
        while True:
            query = [("list-type", "2"), ("encoding-type", "url"), ("max-keys", "1000")]
            if token is not None:
                query.append(("continuation-token", token))
            def page():
                with self._open("GET", bucket, query=query) as response:
                    return response.read()
            try:
                root = ET.fromstring(self._attempt(page))
            except SafeFailure as error:
                if allow_missing and error.status == 404:
                    return {"missingBucket": True, "objects": {}}
                raise
            except ET.ParseError:
                raise SafeFailure(self.label + ":LIST", code="MalformedXml") from None
            encoding = child_text(root, "EncodingType")
            for node in root:
                if local_name(node.tag) != "Contents":
                    continue
                key = child_text(node, "Key")
                if encoding == "url":
                    key = urllib.parse.unquote(key, encoding="utf-8", errors="strict")
                if key in objects:
                    raise SafeFailure(self.label + ":LIST", code="DuplicateObjectKey")
                objects[key] = {"size": int(child_text(node, "Size", "0")), "etag": child_text(node, "ETag"), "lastModified": child_text(node, "LastModified")}
            if child_text(root, "IsTruncated").lower() != "true":
                return {"missingBucket": False, "objects": objects}
            token = child_text(root, "NextContinuationToken")
            if not token or token in seen_tokens:
                raise SafeFailure(self.label + ":LIST", code="InvalidContinuationToken")
            seen_tokens.add(token)

    def head(self, bucket, key):
        def read():
            with self._open("HEAD", bucket, key) as response:
                headers = {k.lower(): v for k, v in response.headers.items()}
                return {"size": int(headers.get("content-length", "-1")), "etag": headers.get("etag", ""),
                        "metadata": {k: headers[k] for k in STANDARD_METADATA if k in headers},
                        "userMetadata": {k[11:]: v for k, v in headers.items() if k.startswith("x-amz-meta-")}}
        return self._attempt(read)

    def tags(self, bucket, key):
        def read():
            with self._open("GET", bucket, key, [("tagging", "")]) as response:
                return response.read()
        try:
            root = ET.fromstring(self._attempt(read))
        except ET.ParseError:
            raise SafeFailure(self.label + ":TAGS", code="MalformedXml") from None
        result = {}
        for node in root.iter():
            if local_name(node.tag) == "Tag":
                name, value = child_text(node, "Key"), child_text(node, "Value")
                if name in result:
                    raise SafeFailure(self.label + ":TAGS", code="DuplicateTag")
                result[name] = value
        return result

    def digest(self, bucket, key, expected):
        def read():
            digest, size = hashlib.sha256(), 0
            with self._open("GET", bucket, key, headers={"if-match": expected["etag"]}) as response:
                if response.headers.get("ETag", "") != expected["etag"]:
                    raise SafeFailure(self.label + ":HASH", code="ObjectChanged")
                while chunk := response.read(1024 * 1024):
                    digest.update(chunk)
                    size += len(chunk)
            if size != expected["size"]:
                raise SafeFailure(self.label + ":HASH", code="ObjectSizeChanged")
            return {"sha256": digest.hexdigest(), "bytes": size}
        return self._attempt(read)

def private_json(path, value):
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, 'O_NOFOLLOW', 0)
    with os.fdopen(os.open(path, flags, 0o600), 'w', encoding='utf-8') as output:
        json.dump(value, output, ensure_ascii=False, indent=2)
        output.write('\n')

def object_file(root, bucket, key):
    if bucket not in BUCKETS or not isinstance(key, str) or not key or key.startswith('/') or '\\' in key:
        raise SafeFailure('filesystem', code='InvalidObjectPath')
    if any(part in ('', '.', '..') for part in key.split('/')):
        raise SafeFailure('filesystem', code='NonPortableObjectPath')
    path = root / bucket / key
    # Do not silently restore normalized paths or follow a copied symlink outside staging.
    if root.resolve() not in path.resolve().parents or not stat.S_ISREG(path.lstat().st_mode):
        raise SafeFailure('filesystem', code='ObjectFileMissingOrUnsafe')
    return path

def file_digest(path):
    before = path.stat()
    value = hashlib.sha256()
    size = 0
    with path.open('rb') as source:
        while chunk := source.read(1024 * 1024):
            value.update(chunk)
            size += len(chunk)
    after = path.stat()
    if (before.st_ino, before.st_size, before.st_mtime_ns) != (after.st_ino, after.st_size, after.st_mtime_ns):
        raise SafeFailure('filesystem', code='ObjectChangedDuringRead')
    return {'sha256': value.hexdigest(), 'bytes': size}

def bucket_archives(root):
    archives = {}
    import zipfile
    for bucket in BUCKETS:
        files = sorted((root / 'bucket-metadata' / bucket).rglob('*.zip'))
        if len(files) != 1 or not files[0].is_file() or files[0].is_symlink():
            raise SafeFailure('bucketMetadata', code='ExpectedOneScopedMetadataArchive')
        try:
            with zipfile.ZipFile(files[0]) as archive:
                if archive.testzip() is not None:
                    raise ValueError('Corrupt archive')
        except Exception:
            raise SafeFailure('bucketMetadata', code='InvalidMetadataArchive') from None
        archives[bucket] = {'path': files[0].relative_to(root).as_posix(), **file_digest(files[0])}
    return archives

def snapshot(client):
    return {bucket: client.list(bucket)['objects'] for bucket in BUCKETS}

def require_local_inventory(root, expected):
    for bucket in BUCKETS:
        directory = root / bucket
        if not directory.is_dir() or directory.is_symlink():
            raise SafeFailure('filesystem', code='MissingBucketDirectory')
        keys = set()
        for path in directory.rglob('*'):
            if path.is_symlink():
                raise SafeFailure('filesystem', code='SymlinkInBackup')
            if path.is_file(): keys.add(path.relative_to(directory).as_posix())
        if keys != set(expected[bucket]):
            raise SafeFailure('filesystem', code='LocalInventoryMismatch')

def capture_one(client, root, bucket, key, expected):
    head, tags = client.head(bucket, key), client.tags(bucket, key)
    if head['size'] != expected['size'] or head['etag'] != expected['etag']:
        raise SafeFailure('source', code='ObjectChangedBeforeRead')
    local = file_digest(object_file(root, bucket, key))
    remote = client.digest(bucket, key, expected)
    if local != remote:
        raise SafeFailure('source', code='BackupPayloadMismatch')
    if client.head(bucket, key) != head or client.tags(bucket, key) != tags:
        raise SafeFailure('source', code='MetadataChangedDuringRead')
    return {'bucket': bucket, 'key': key, 'sizeBytes': local['bytes'], 'sha256': local['sha256'],
            'head': head, 'tags': tags}

def final_one(client, record):
    if client.head(record['bucket'], record['key']) != record['head'] or client.tags(record['bucket'], record['key']) != record['tags']:
        raise SafeFailure('source', code='MetadataChangedAfterCapture')

def capture(root, output, client, workers=4):
    if output.exists():
        raise SafeFailure('output', code='RefusingToOverwrite')
    archives = bucket_archives(root)
    before = snapshot(client)
    require_local_inventory(root, before)
    records = []
    work = [(bucket, key, expected) for bucket in BUCKETS for key, expected in before[bucket].items()]
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        for record in pool.map(lambda item: capture_one(client, root, *item), work):
            records.append(record)
            if len(records) % 100 == 0:
                print(json.dumps({'stage':'backup-metadata','verifiedObjects':len(records),'totalObjects':len(work)}), flush=True)
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        list(pool.map(lambda record: final_one(client, record), records))
    after = snapshot(client)
    if before != after:
        raise SafeFailure('source', code='SourceInventoryChangedDuringBackup')
    result = {'schemaVersion':1,'provider':'s3','endpoint':client.endpoint,
              'capturedAtUtc':dt.datetime.now(dt.timezone.utc).isoformat(),
              'objects':records,'bucketMetadataArchives':archives,
              'verifiedObjects':len(records),'verifiedBytes':sum(record['sizeBytes'] for record in records)}
    private_json(output, result)
    return {'verifiedObjects':result['verifiedObjects'],'verifiedBytes':result['verifiedBytes']}

def verify_local(root, manifest):
    if stat.S_IMODE(manifest.stat().st_mode) & 0o077:
        raise SafeFailure('manifest', code='ManifestMustBePrivate')
    value = json.loads(manifest.read_text())
    if value.get('schemaVersion') != 1 or value.get('provider') != 's3':
        raise SafeFailure('manifest', code='UnexpectedManifestSchema')
    if bucket_archives(root) != value.get('bucketMetadataArchives'):
        raise SafeFailure('bucketMetadata', code='MetadataArchiveMismatch')
    seen = set()
    expected_inventory = {bucket:{} for bucket in BUCKETS}
    for record in value['objects']:
        identity = (record['bucket'], record['key'])
        if identity in seen:
            raise SafeFailure('manifest', code='DuplicateObject')
        seen.add(identity)
        if record['bucket'] not in BUCKETS:
            raise SafeFailure('manifest', code='UnexpectedBucket')
        expected_inventory[record['bucket']][record['key']] = {}
        for field in ('metadata','userMetadata'):
            if not isinstance(record['head'].get(field), dict) or not all(isinstance(k,str) and isinstance(v,str) for k,v in record['head'][field].items()):
                raise SafeFailure('manifest', code='InvalidMetadata')
        if not isinstance(record['tags'], dict) or not all(isinstance(k,str) and isinstance(v,str) for k,v in record['tags'].items()):
            raise SafeFailure('manifest', code='InvalidTags')
        expected = {'sha256':record['sha256'],'bytes':record['sizeBytes']}
        if file_digest(object_file(root, *identity)) != expected:
            raise SafeFailure('filesystem', code='RestoredPayloadMismatch')
    if len(seen) != value['verifiedObjects'] or sum(record['sizeBytes'] for record in value['objects']) != value['verifiedBytes']:
        raise SafeFailure('manifest', code='TotalsMismatch')
    require_local_inventory(root, expected_inventory)
    return {'verifiedObjects':value['verifiedObjects'],'verifiedBytes':value['verifiedBytes']}

def provider_check(expected_provider, endpoint):
    if expected_provider not in ('minio','s3'):
        raise SafeFailure('provider',code='UnknownProvider')
    expected_endpoint = 'http://minio:9000' if expected_provider=='minio' else endpoint.rstrip('/')
    if expected_provider=='s3' and expected_endpoint!='https://'+DESTINATION_HOST:
        raise SafeFailure('provider',code='UnexpectedEndpoint')
    container = subprocess.check_output(['docker','compose','ps','-q','media'],stderr=subprocess.DEVNULL,text=True).strip()
    if not re.fullmatch(r'[a-f0-9]{12,64}',container):
        raise SafeFailure('provider',code='ActiveMediaUnavailable')
    observed = json.loads(subprocess.check_output(['docker','inspect',container],stderr=subprocess.DEVNULL))[0]
    labels = observed['Config']['Labels']
    if labels.get('com.docker.compose.project')!='coffeepeek' or labels.get('com.docker.compose.service')!='media' or not observed['State']['Running']:
        raise SafeFailure('provider',code='UnexpectedMediaContainer')
    values = dict(item.split('=',1) for item in observed['Config']['Env'] if '=' in item)
    if values.get('MinIOOptions__Endpoint','').rstrip('/')!=expected_endpoint:
        raise SafeFailure('provider',code='ActiveMediaEndpointMismatch')
    return {'runtimeProviderConfirmed':expected_provider}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=('capture','verify','provider-check'))
    parser.add_argument('--root', type=Path)
    parser.add_argument('--manifest', type=Path)
    parser.add_argument('--expected-provider', choices=('minio','s3'))
    parser.add_argument('--workers', type=int, choices=range(1,5), default=4)
    args = parser.parse_args()
    try:
        if args.mode == 'provider-check':
            result = provider_check(args.expected_provider,os.environ.get('S3_ENDPOINT',''))
        elif not args.root or not args.manifest:
            raise SafeFailure('configuration',code='RootAndManifestRequired')
        elif args.mode == 'capture':
            options = {'endpoint':os.environ['S3_ENDPOINT'],'region':os.environ.get('S3_REGION','us-east-1'),
                       'accessKey':os.environ['S3_BACKUP_ACCESS_KEY'],'secretKey':os.environ['S3_BACKUP_SECRET_KEY']}
            result = capture(args.root, args.manifest, S3Reader(options,'destination'), args.workers)
        else:
            result = verify_local(args.root,args.manifest)
        print(json.dumps({'ok':True,**result}))
        return 0
    except Exception as error:
        result = {'ok':False,'errorType':type(error).__name__}
        if isinstance(error,SafeFailure): result['error']=error.record()
        print(json.dumps(result))
        return 1

if __name__ == '__main__':
    raise SystemExit(main())
