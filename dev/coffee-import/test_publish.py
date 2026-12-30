import hashlib
import json
import os
import tempfile
import unittest
from contextlib import redirect_stderr
from io import BytesIO, StringIO
from pathlib import Path
from unittest.mock import MagicMock, patch
from urllib.error import HTTPError

from bs4 import BeautifulSoup
from catalogues import card_images
from import_coffees import run
from publish_coffees import MEDIA_FAILURES, MEDIA_PAUSE, Publisher, check_image_url, image_format, normalize_image
from roast_by import ParseError


class PublisherCheck(unittest.TestCase):
    def test_private_api_validation_error_includes_bounded_details_without_credentials(self):
        token = "private-import-token-" + "a" * 32
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", token)
            cases = [({"message": "Invalid coffee kind, form or composition."}, "Invalid coffee kind, form or composition."),
                     ({"errors": {"Snapshot.Products[0].ProductForm": ["Unsupported value"]}},
                      "Snapshot.Products[0].ProductForm: Unsupported value"),
                     ({"detail": token + "\nprivate error"}, "[redacted] private error"),
                     ({"message": "x" * 1600}, "x" * 1200)]
            for body, expected in cases:
                error = HTTPError("http://localhost:5243/internal/coffee-import/snapshots", 400, "Bad Request", {},
                                  BytesIO(json.dumps(body).encode()))
                with patch.object(publisher.services, "open", side_effect=error):
                    with self.assertRaises(ParseError) as caught:
                        publisher.api(publisher.shops_url, "/internal/coffee-import/snapshots", b"{}", "application/json")
                self.assertIn(expected, str(caught.exception))
                self.assertNotIn(token, str(caught.exception))
            for body in (b"<html>Bad Gateway</html>", b"x" * 8193, b"[]"):
                error = HTTPError("http://localhost:5243", 400, "Bad Request", {}, BytesIO(body))
                with patch.object(publisher.services, "open", side_effect=error):
                    with self.assertRaisesRegex(ParseError, r"\(HTTP 400\)$"):
                        publisher.api(publisher.shops_url, "/internal/coffee-import/snapshots", b"{}", "application/json")

    def test_missing_photo_preserves_gallery_and_does_not_block_other_products(self):
        good, missing, other = ("https://roast.by/" + name + ".png" for name in ("good", "missing", "other"))
        for code in (404, 410, 500):
            with self.subTest(code=code), tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
                publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
                snapshot = {"source": "https://roast.by/", "products": [
                    {"sourceUrl": "https://roast.by/one/", "imageUrls": [good, missing]},
                    {"sourceUrl": "https://roast.by/two/", "imageUrls": [other]}]}
                photos = [{"sourceUrl": good}, HTTPError(missing, code, "Unavailable", None, None), {"sourceUrl": other}]
                self.addCleanup(photos[1].close)
                with patch.object(publisher, "photo", side_effect=photos), patch.object(publisher, "api", return_value={"status": "Applied"}) as api:
                    self.assertEqual("Applied", publisher.publish(snapshot)["status"])
                    products = json.loads(api.call_args.args[2])["snapshot"]["products"]
                    self.assertEqual([], products[0]["storedPhotos"])
                    self.assertEqual([good, missing], products[0]["imageUrls"])
                    self.assertIn(f"photo_unavailable:{code}", products[0]["reviewWarnings"])
                    self.assertEqual([{"sourceUrl": other}], products[1]["storedPhotos"])

    def test_unavailable_media_is_not_retried_for_every_gallery(self):
        data = b"\x89PNG\r\n\x1a\nphoto"
        with tempfile.TemporaryDirectory() as folder:
            publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
            snapshot = {"source": "https://roast.by/", "products": [
                {"sourceUrl": "https://roast.by/one/", "imageUrls": ["/first.png"]},
                {"sourceUrl": "https://roast.by/two/", "imageUrls": ["/second.png"]}]}
            def api(base, path, body, content_type, attempts=3):
                if path == "/internal/coffee-photos":
                    raise TimeoutError("Media timeout")
                request = json.loads(body)
                self.assertTrue(all(not p["storedPhotos"] for p in request["snapshot"]["products"]))
                return {"status": "Applied"}
            with patch.object(publisher, "image", return_value=data) as image, patch.object(publisher, "api", side_effect=api) as calls:
                self.assertEqual("Applied", publisher.publish(snapshot)["status"])
                self.assertEqual(2, calls.call_count)
                self.assertEqual(1, image.call_count)
                self.assertTrue(all("photo_import_failed:MediaUnavailable" in p["reviewWarnings"] for p in snapshot["products"]))

    def test_media_gets_one_probe_per_pause_and_later_sources_recover(self):
        data = b"\x89PNG\r\n\x1a\nphoto"
        stored = {"storageKey": "coffees/" + hashlib.sha256(data).hexdigest() + ".png", "contentType": "image/png", "sizeBytes": len(data)}
        for outage, recovered in ((1, True), (99, False)):
            with self.subTest(outage=outage), tempfile.TemporaryDirectory() as folder:
                publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
                now, attempts, last = [1000.0], [], []
                def api(base, path, body, content_type, **kw):
                    if path != "/internal/coffee-photos":
                        return {"status": "Applied"}
                    attempts.append(kw.get("attempts", 3))
                    if len(attempts) <= outage:
                        raise TimeoutError("Media timeout")
                    return stored
                with (patch.object(publisher, "image", return_value=data), patch.object(publisher, "api", side_effect=api),
                      patch("publish_coffees.time.monotonic", side_effect=lambda: now[0])):
                    for source in range(8):
                        snapshot = {"source": f"https://s{source}.by/", "products": [
                            {"sourceUrl": f"https://s{source}.by/{n}/", "imageUrls": [f"/{n}a.png", f"/{n}b.png"]} for n in range(3)]}
                        self.assertEqual("Applied", publisher.publish(snapshot)["status"])
                        last = snapshot["products"]
                        # A gallery is sent whole or not at all: an empty one leaves the stored gallery in place.
                        self.assertTrue(all(len(p["storedPhotos"]) in (0, 2) for p in last))
                        if source == 0:
                            self.assertEqual(1, len(attempts))
                        now[0] += MEDIA_PAUSE
                self.assertEqual(recovered, all(p["storedPhotos"] for p in last))
                self.assertEqual([3, 1], attempts[:2])
                if not recovered:
                    self.assertEqual(MEDIA_FAILURES, len(attempts))

    def test_photos_are_uploaded_before_catalogue_and_keep_source_provenance(self):
        data = b"\x89PNG\r\n\x1a\nphoto"
        url = "https://roast.by/photo.png"
        expected = "coffees/" + hashlib.sha256(data).hexdigest() + ".png"
        with tempfile.TemporaryDirectory(dir=Path(__file__).parent) as folder:
            publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
            snapshot = {"source": "https://roast.by/", "products": [{"sourceUrl": "https://roast.by/coffee/",
                "imageUrls": ["/photo.png", "/photo.png"]}]}
            def api(base, path, body, content_type, attempts=3):
                if path == "/internal/coffee-photos":
                    self.assertIn(data, body)
                    return {"id": "00000000-0000-0000-0000-000000000001", "storageKey": expected,
                            "fileName": "photo.png", "contentType": "image/png", "sizeBytes": len(data)}
                request = json.loads(body)
                self.assertEqual(url, request["snapshot"]["products"][0]["storedPhotos"][0]["sourceUrl"])
                self.assertEqual(expected, request["snapshot"]["products"][0]["storedPhotos"][0]["storageKey"])
                return {"status": "Applied"}
            with patch.object(publisher, "image", return_value=data) as image, patch.object(publisher, "api", side_effect=api) as calls:
                self.assertEqual("Applied", publisher.publish(snapshot)["status"])
                self.assertEqual(2, calls.call_count)
                image.assert_called_once_with(url)
            self.assertEqual(1, len(list((Path(folder) / "history" / "roast.by").glob("*.json"))))
            cache = Path(folder) / ".images"
            cache.mkdir()
            key = hashlib.sha256(url.encode()).hexdigest()
            (cache / (key + ".bin")).write_bytes(data)
            (cache / (key + ".json")).write_text("{", encoding="utf-8")
            response = MagicMock(url=url, headers={})
            response.read.return_value = data
            response.__enter__.return_value = response
            with patch("publish_coffees.check_image_url"), patch.object(publisher.images, "open", return_value=response):
                self.assertEqual(data, publisher.image(url))
            self.assertEqual(url, json.loads((cache / (key + ".json")).read_text())["url"])
        self.assertEqual(["/real.png"], card_images(BeautifulSoup('<img src="data:image/gif;base64,x" data-src="/real.png">', "html.parser")))
        self.assertEqual(url, normalize_image("/photo.png", "https://roast.by/coffee/"))
        unicode_url = normalize_image("/кофе 1.jpg", "https://kcr.by/")
        self.assertEqual("https://kcr.by/%D0%BA%D0%BE%D1%84%D0%B5%201.jpg", unicode_url)
        self.assertEqual(unicode_url, normalize_image(unicode_url, "https://kcr.by/"))
        with self.assertRaises(ParseError): image_format(b"<svg/>")
        with self.assertRaises(ParseError): check_image_url("https://127.0.0.1/private.png")

    @staticmethod
    def write_cache(folder, url, data, meta):
        cache = Path(folder) / ".images"
        cache.mkdir(exist_ok=True)
        key = hashlib.sha256(url.encode()).hexdigest()
        (cache / (key + ".bin")).write_bytes(data)
        (cache / (key + ".json")).write_bytes(meta)
        return cache / (key + ".bin"), cache / (key + ".json")

    @staticmethod
    def shop(data, requests):
        """A source that answers 304 to any conditional request and 200 otherwise."""
        def respond(request, timeout):
            requests.append(request)
            if request.has_header("If-none-match") or request.has_header("If-modified-since"):
                raise HTTPError(request.full_url, 304, "Not Modified", {}, BytesIO())
            response = MagicMock(url=request.full_url, headers={"ETag": '"new"'})
            response.read.return_value = data
            response.__enter__.return_value = response
            return response
        return respond

    def test_damaged_photo_metadata_is_a_cache_miss_and_every_product_is_sent(self):
        data = b"\x89PNG\r\n\x1a\nphoto"
        first, second = "https://roast.by/first.png", "https://roast.by/second.png"
        for meta in (b"null", b"[]", b'"text"', b'{"url": ', b"\xff\xfe"):
            with self.subTest(meta=meta), tempfile.TemporaryDirectory() as folder:
                publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
                _, meta_path = self.write_cache(folder, first, data, meta)
                snapshot = {"source": "https://roast.by/", "products": [
                    {"sourceUrl": "https://roast.by/one/", "imageUrls": [first]},
                    {"sourceUrl": "https://roast.by/two/", "imageUrls": [second]}]}
                sent, requests = [], []
                def api(base, path, body, content_type, attempts=3):
                    if path == "/internal/coffee-photos":
                        return {"storageKey": "coffees/" + hashlib.sha256(data).hexdigest() + ".png",
                                "contentType": "image/png", "sizeBytes": len(data)}
                    sent.extend(json.loads(body)["snapshot"]["products"])
                    return {"status": "Applied"}
                with patch("publish_coffees.check_image_url"), patch("publish_coffees.time.sleep"), \
                        patch.object(publisher.images, "open", side_effect=self.shop(data, requests)), \
                        patch.object(publisher, "api", side_effect=api):
                    self.assertEqual("Applied", publisher.publish(snapshot)["status"])
                self.assertEqual([first, second], [p["storedPhotos"][0]["sourceUrl"] for p in sent])
                self.assertEqual([first, second], [r.full_url for r in requests])
                self.assertEqual(first, json.loads(meta_path.read_text())["url"])

    def test_damaged_cached_photo_is_downloaded_once_and_then_revalidated(self):
        data, url = b"\x89PNG\r\n\x1a\nphoto", "https://roast.by/photo.png"
        digest = hashlib.sha256(data).hexdigest()
        with tempfile.TemporaryDirectory() as folder:
            publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
            path, meta_path = self.write_cache(folder, url, b"damaged", json.dumps(
                {"url": url, "sha256": digest, "etag": '"old"', "modified": "Mon, 01 Jan 2024 00:00:00 GMT"}).encode())
            requests = []
            with patch("publish_coffees.check_image_url"), patch("publish_coffees.time.sleep"), \
                    patch.object(publisher.images, "open", side_effect=self.shop(data, requests)):
                self.assertEqual(data, publisher.image(url))
                self.assertEqual(1, len(requests))
                self.assertFalse(requests[0].has_header("If-none-match") or requests[0].has_header("If-modified-since"))
                self.assertEqual(digest, hashlib.sha256(path.read_bytes()).hexdigest())
                self.assertEqual((digest, '"new"'), tuple(json.loads(meta_path.read_text())[k] for k in ("sha256", "etag")))
                # The repaired copy is used again through the ordinary 304 path.
                self.assertEqual(data, publisher.image(url))
                self.assertEqual('"new"', requests[1].get_header("If-none-match"))
                self.assertEqual(2, len(requests))

    def test_unexpected_not_modified_without_a_cache_is_not_retried(self):
        with tempfile.TemporaryDirectory() as folder:
            publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
            error = HTTPError("https://roast.by/photo.png", 304, "Not Modified", {}, BytesIO())
            self.addCleanup(error.close)
            with patch("publish_coffees.check_image_url"), patch("publish_coffees.time.sleep"), \
                    patch.object(publisher.images, "open", side_effect=error) as opened:
                with self.assertRaises(HTTPError):
                    publisher.image("https://roast.by/photo.png")
                opened.assert_called_once()

    def test_history_cleanup_failure_keeps_the_applied_result(self):
        for method in ("stat", "unlink"):
            with self.subTest(method=method), tempfile.TemporaryDirectory() as folder:
                publisher = Publisher(folder, "http://localhost:5243", "http://localhost:5025", "a" * 32)
                old = Path(folder) / "history" / "roast.by" / "old.json"
                old.parent.mkdir(parents=True)
                old.write_text("{}", encoding="utf-8")
                os.utime(old, (0, 0))
                snapshot = {"source": "https://roast.by/", "collectedAtUtc": "2026-01-01T00:00:00Z",
                            "products": [], "excluded": []}
                original, sent, output = getattr(Path, method), [], StringIO()
                def refuse(path, *args, **kwargs):
                    if path.name == "old.json":
                        raise PermissionError("denied")
                    return original(path, *args, **kwargs)
                def api(base, path, body, content_type, attempts=3):
                    sent.append((path, json.loads(body)))
                    return {"status": "Applied", "snapshotId": sent[0][1]["snapshotId"]}
                with patch("import_coffees.SOURCES", {"roast": ("roast", ("roast.by",), lambda fetcher: snapshot)}), \
                        patch("import_coffees.write_exports"), patch.object(publisher, "api", side_effect=api), \
                        patch.object(Path, method, refuse), redirect_stderr(output):
                    self.assertEqual(0, run(Path(folder), ["roast"], publisher=publisher))
                results = json.loads((Path(folder) / "last-run.json").read_text(encoding="utf-8"))["sources"]
                self.assertEqual(["/internal/coffee-import/snapshots"], [path for path, _ in sent])
                self.assertEqual("ok", results[0]["status"])
                self.assertEqual({"status": "Applied", "snapshotId": sent[0][1]["snapshotId"]}, results[0]["import"])
                self.assertIn(sent[0][1]["snapshotId"], output.getvalue())
                self.assertIn("HISTORY CLEANUP FAILED roast.by", output.getvalue())


if __name__ == "__main__":
    unittest.main()
