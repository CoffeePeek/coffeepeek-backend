import csv
import hashlib
import io
import json
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

from temporary_covers import main

SID = "abe91912-9dfe-4fd8-b48f-075cc7b1ee47"
OTHER = "7a2adb44-6086-41f0-9783-322a98ef91f7"
PHOTO = bytes.fromhex("89504e470d0a1a0a0000000d4948445200000001000000010804000000b51c0c02"
                      "0000000b4944415478da6364f80f00010501012718e3660000000049454e44ae426082")
SHA = hashlib.sha256(PHOTO).hexdigest()


class Review(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.assets = self.root / "staging"
        self.assets.mkdir()
        (self.assets / "a.png").write_bytes(PHOTO)
        self.row = dict(shopId=SID, file="a.png", sha256=SHA, sourceUrl="https://cafe.example/photo",
                        credit="Photo: Author", rightsId="permit1", expiresAt="2027-01-15T00:00:00Z")
        self.permit = dict(rightsId="permit1", shopId=SID, sha256=SHA, sourceUrl=self.row["sourceUrl"],
                           evidenceUrl="https://private.example/proof", web=True, app=True,
                           requiredCredit="Photo: Author", validUntil="2027-02-01T00:00:00Z")

    def run_cli(self, rows=None, covers=None, rights=None, csv_manifest=False, profile="single-cover"):
        rows = [self.row] if rows is None else rows
        p = self.root / ("manifest.csv" if csv_manifest else "manifest.json")
        if csv_manifest:
            with p.open("w", newline="") as stream:
                writer = csv.DictWriter(stream, fieldnames=list(self.row))
                writer.writeheader()
                writer.writerows(rows)
        else:
            p.write_text(json.dumps(rows))
        inventory, ledger = self.root / "inventory.json", self.root / "rights.json"
        inventory.write_text(json.dumps([{"shopId": SID, "coverState": "none"}] if covers is None else covers))
        ledger.write_text(json.dumps([self.permit] if rights is None else rights))
        out = io.StringIO()
        with redirect_stdout(out):
            self.assertEqual(main(["--batch", "pilot-79", "--manifest", str(p), "--assets", str(self.assets),
                                   "--inventory", str(inventory), "--rights", str(ledger),
                                   "--as-of", "2026-12-18T12:00:00+03:00", "--profile", profile]), 0)
        return json.loads(out.getvalue())

    def test_csv_json_identical_deterministic_private_proof_stays_private(self):
        report = self.run_cli()
        self.assertEqual(report, self.run_cli(csv_manifest=True))
        self.assertEqual(report["summary"]["candidate"], 1)
        self.assertEqual(self.run_cli(), report)
        self.assertNotIn("private.example", json.dumps(report))
        self.assertNotIn("a.png", json.dumps(report))
        self.assertEqual((self.assets / "a.png").read_bytes(), PHOTO)

    def test_unverified_rights_never_accepted(self):
        for update in ({"app": False}, {"web": "true"}, {"sourceUrl": "https://other.example/img"},
                       {"evidenceUrl": ""}, {"shopId": OTHER}, {"sha256": "0"*64},
                       {"validUntil": "2027-01-01T10:00:00Z"}, {"requiredCredit": "Other"}):
            with self.subTest(update=update):
                self.assertEqual(self.run_cli(rights=[dict(self.permit, **update)])["rows"][0]["status"], "unconfirmed")
        self.assertEqual(self.run_cli(rights=[])["summary"]["candidate"], 0)

    def test_unknown_existing_expired_and_replay(self):
        cases = [([], "shop-not-in-inventory"), ([dict(shopId=SID, coverState="unknown")], "unknown-cover-state"),
                 ([dict(shopId=SID, coverState="permanent")], "permanent-cover"),
                 ([dict(shopId=SID, coverState="temporary", temporaryBatchId="pilot-79", temporarySha256=SHA)], "already-in-batch"),
                 ([dict(shopId=SID, coverState="temporary", temporaryBatchId="older", temporarySha256=SHA)], "another-temporary-cover")]
        for inv, reason in cases:
            with self.subTest(reason=reason):
                self.assertEqual(self.run_cli(covers=inv)["rows"][0]["reason"], reason)
        self.assertEqual(self.run_cli(rows=[dict(self.row,expiresAt="2026-12-18T09:00:00Z")])["rows"][0]["reason"], "expired")

    def test_dedup_quarantines_conflicts_even_if_reordered(self):
        r = self.run_cli(rows=[self.row, self.row])
        self.assertEqual((r["summary"]["candidate"], r["summary"]["duplicate"]), (1,1))
        conflict = dict(self.row, file="different.png")
        for rows in ([self.row,conflict], [conflict,self.row]):
            self.assertEqual(self.run_cli(rows=rows)["summary"]["conflict"], 2)
        r = self.run_cli(rows=[self.row,dict(self.row,shopId=OTHER)],
                         covers=[dict(shopId=s,coverState="none") for s in (SID,OTHER)])
        self.assertEqual(r["summary"]["conflict"], 2)

    def test_staged_bytes_and_safe_paths(self):
        (self.root / "outside.png").write_bytes(PHOTO)
        (self.assets / "escape.png").symlink_to(self.root / "outside.png")
        (self.assets / "not-photo").write_text("not an image")
        for file in ("../outside.png", str(self.root / "outside.png"), "escape.png", "missing", "not-photo"):
            self.assertEqual(self.run_cli(rows=[dict(self.row,file=file)])["rows"][0]["status"], "invalid")
        (self.assets / "a.png").write_bytes(PHOTO + b"changed")
        self.assertEqual(self.run_cli()["rows"][0]["status"], "invalid")

    def test_url_only_must_be_staged_manually(self):
        r = self.run_cli(rows=[dict(self.row,file="")])
        self.assertEqual(r["rows"][0]["reason"], "source-not-staged")
        for url in ("file:///tmp/x", "https://user:secret@example.com/x", "https://example.com/x?signature=hidden"):
            report = self.run_cli(rows=[dict(self.row,sourceUrl=url)])
            self.assertEqual(report["rows"][0]["status"], "invalid")
            self.assertIsNone(report["rows"][0]["sourceUrl"])


class YandexThreeReview(unittest.TestCase):
    setUp = Review.setUp
    run_cli = Review.run_cli
    def group(self):
        rows, rights = [], []
        link = "https://yandex.by/maps/org/sample/123456/"
        for i in range(1, 4):
            path, raw = f"synthetic-{i}.png", PHOTO + str(i).encode("ascii")
            (self.assets / path).write_bytes(raw)
            sha = hashlib.sha256(raw).hexdigest()
            rows.append(dict(self.row, file=path, sha256=sha, sourceUrl=link, rightsId=f"proof-{i}",
                             source="yandex_maps", position=i))
            rights.append(dict(self.permit, rightsId=f"proof-{i}", sha256=sha, sourceUrl=link, source="yandex_maps"))
        return rows, rights, dict(shopId=SID, coverState="none", published=True, existingPhotoCount=0, yandexMapsUrl=link)

    def test_exact_three_provenance(self):
        rows, rights, cafe = self.group()
        r = self.run_cli(rows=rows+[rows[0]],covers=[cafe],rights=rights,profile="yandex-three")
        self.assertEqual(r["profile"], "yandex-three")
        self.assertEqual(r["summary"]["candidate"], 3)
        self.assertEqual(r["summary"]["duplicate"], 1)
        self.assertEqual([x["position"] for x in r["rows"] if x["status"]=="candidate"],[1,2,3])
        self.assertEqual({x["source"] for x in r["rows"]},{"yandex_maps"})
        self.assertNotIn("private.example",json.dumps(r))

    def test_incomplete_or_unverified_group_never_candidates(self):
        rows, rights, cafe = self.group()
        for bad_rows, bad_rights in [(rows[:2],rights), (rows,rights[:2]), (rows,[]),
                                     (rows[:2]+[dict(rows[2],sha256=rows[1]["sha256"])],rights),
                                     (rows[:2]+[dict(rows[2],source="unknown")],rights),
                                     (rows[:2]+[dict(rows[2],file="missing.png")],rights),
                                     (rows[:2]+[dict(rows[2],position=2)],rights),
                                     (rows[:2]+[dict(rows[2],sourceUrl="https://yandex.by/maps/org/other/98765/")],rights),
                                     (rows[:2]+[dict(rows[2],sourceUrl="https://yandex.by.example.test/maps/org/sample/123456/")],rights),
                                     (rows+[dict(rows[2],file="different.png")],rights)]:
            with self.subTest(rows=bad_rows, count=len(bad_rights)):
                r = self.run_cli(rows=bad_rows,covers=[cafe],rights=bad_rights,profile="yandex-three")
                self.assertEqual(r["summary"]["candidate"], 0)

    def test_only_confirmed_published_zero_photo_branch(self):
        rows, rights, cafe = self.group()
        for changes in ({"published":False}, {"published":"true"}, {"existingPhotoCount":1},
                        {"existingPhotoCount":None}, {"existingPhotoCount":False}, {"coverState":"unknown"},
                        {"coverState":"permanent"}, {"coverState":"temporary"},
                        {"yandexMapsUrl":"https://yandex.by/maps/org/other/222/"}):
            with self.subTest(changes=changes):
                r = self.run_cli(rows=rows,covers=[dict(cafe,**changes)],rights=rights,profile="yandex-three")
                self.assertEqual(r["summary"]["candidate"],0)


if __name__ == "__main__":
    unittest.main()
