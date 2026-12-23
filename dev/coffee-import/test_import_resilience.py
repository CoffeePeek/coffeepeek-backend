"""Regression cases based on observed December 23 catalogue changes."""
import gzip
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import MagicMock, patch

from bs4 import BeautifulSoup
from catalogues import bitrix_selected_price, collect_singlestep, html_pages, tilda_product
from import_coffees import run
from new_roasters import camera_product, collect_verle
from roast_by import Fetcher, ParseError, suppress_partial_reconciliation
from test_new_roasters import Pages, fixture


def single(uid, weight="0,25 кг=44"):
    return {"uid": uid, "title": "Кофе", "url": f"https://singlestep.by/coffee/{uid}",
            "partuids": "[229942044012]", "editions": [{"uid": uid, "price": "44", "quantity": ""}],
            "properties": [{"title": "Количество", "values": weight},
                           {"title": "Помол", "values": "Не молоть\nФильтр"}]}


class ImportResilienceTests(unittest.TestCase):
    def test_single_step_renamed_packaging_keeps_native_identity(self):
        item = tilda_product(single(42), "singlestep.by")
        self.assertEqual(("42:weight:250", 250, "44.00"),
                         tuple(item["variants"][0][k] for k in ("externalVariantId", "weightGrams", "price")))
        with self.assertRaises(ParseError):
            tilda_product(single(42, "1 шт=44"), "singlestep.by")

    def test_marconi_uses_selected_visible_price_not_old_price_or_seo_metadata(self):
        html = ('<div class="prices_block"><div class="js_price_wrapper">'
                '<div class="price" data-value="39" data-currency="BYN"><span class="price_value">39</span>'
                '<meta itemprop="price" content="39"/></div>'
                '<div class="price discount" data-value="45" data-currency="BYN"><span class="price_value">45</span></div>'
                '</div><div><meta itemprop="price" content="23"/><meta itemprop="priceCurrency" content="BYN"/></div></div>')
        self.assertEqual("39.00", bitrix_selected_price(BeautifulSoup(html, "html.parser"), True, "sku"))
        self.assertEqual("39.00", bitrix_selected_price(BeautifulSoup(html.replace('<meta itemprop="price" content="39"/>', ''), "html.parser"), True, "sku"))
        with self.assertRaisesRegex(ParseError, "mismatch"):
            bitrix_selected_price(BeautifulSoup(html.replace('>39</span>', '>35</span>'), "html.parser"), True, "sku")

    def test_camera_fixed_weight_with_explicit_whole_bean_evidence(self):
        row = fixture("camera.json") | {"title": "Йемен Supernatural, 150 г", "editions": [
            {"uid": 11, "price": "3 000.00", "quantity": "", "Обжарка": "Фильтр"},
            {"uid": 12, "price": "3 000.00", "quantity": "0", "Обжарка": "Эспрессо"}]}
        f = Pages({row["url"]: "Этот кофе мы продаём только в зёрнах."})
        p = camera_product(row, "Эспрессо", f)
        self.assertEqual([150, 150], [v["weightGrams"] for v in p["variants"]])
        self.assertEqual([True, False], [v["availableForPurchase"] for v in p["variants"]])
        self.assertEqual(["Фильтр", "Эспрессо"], [v["sourceAttributes"]["roastPurpose"] for v in p["variants"]])
        f.responses[row["url"]] = "Кофе молотый"
        with self.assertRaisesRegex(ParseError, "whole-bean evidence"):
            camera_product(row, "Эспрессо", f)

    def test_partial_source_applies_good_rows_preserves_errors_and_reports_progress(self):
        class Feed:
            allow_partial = True
            sources = {}
            def fetch(self, url):
                if url.endswith("/coffeeshop"):
                    return "var options={recid:'1',storepart:'123',currencyTxt:'BYN'}"
                return json.dumps({"partuid": 123, "parts": [{"uid": 123, "root": True}],
                                   "total": 2, "products": [single(41, "unknown"), single(42)]})
        snapshot = collect_singlestep(Feed())
        self.assertEqual(["42"], [p["sourceProductId"] for p in snapshot["products"]])
        self.assertEqual("parse_error", snapshot["excluded"][0]["reason"])
        self.assertEqual("41", snapshot["excluded"][0]["sourceProductId"])
        suppress_partial_reconciliation(snapshot)
        self.assertIsNone(snapshot["coverage"][0]["expectedProducts"])
        self.assertEqual(2, snapshot["coverage"][0]["reportedExpectedProducts"])
        suppress_partial_reconciliation(snapshot)
        self.assertEqual(2, snapshot["coverage"][0]["reportedExpectedProducts"])
        with tempfile.TemporaryDirectory() as d:
            output = Path(d); publisher = MagicMock()
            publisher.publish.return_value = {"status": "Applied"}
            def next_source(_):
                progress = json.loads((output / "last-run.json").read_text())
                self.assertIsNone(progress["finishedAtUtc"])
                self.assertEqual("partial", progress["sources"][0]["status"])
                return snapshot
            sources = {"single": ("single", ("singlestep.by",), lambda _: snapshot),
                       "next": ("next", ("singlestep.by",), next_source)}
            with patch("import_coffees.SOURCES", sources):
                self.assertEqual(1, run(output, list(sources), publisher=publisher))
            self.assertEqual(2, publisher.publish.call_count)
            self.assertEqual(2, publisher.report_failure.call_count)
            self.assertEqual("partial", json.loads((output / "last-run.json").read_text())["sources"][0]["status"])

    def test_submarine_requires_same_advertised_pages_and_current_page(self):
        root = "https://sbmrne.ru/katalog/kofe/"
        def page(current):
            return '<article class="card"></article><nav id="catalog-pagination">' + ''.join(
                f'<a href="?sbm_catalog_page={i}" {"aria-current=page" if current == i else ""}>{i}</a>' for i in (1, 2)) + '</nav>'
        evidence = ["nav#catalog-pagination"]
        pages = Pages({root: page(1), root + "?sbm_catalog_page=2": page(2)})
        html_pages(pages, root, ".card", "sbm_catalog_page", verified_pagination=evidence)
        self.assertTrue(evidence[-1])
        pages.responses[root + "?sbm_catalog_page=2"] = page(1)
        evidence = ["nav#catalog-pagination"]
        html_pages(pages, root, ".card", "sbm_catalog_page", verified_pagination=evidence)
        self.assertFalse(evidence[-1])

    def test_short_content_length_response_is_retried(self):
        response = MagicMock(url="https://mcoffee.by/test", headers={"Content-Length": "10"})
        response.__enter__.return_value = response
        response.read.side_effect = [b"short", b"0123456789"]
        with tempfile.TemporaryDirectory() as d:
            fetcher = Fetcher(Path(d), hosts=("mcoffee.by",))
            fetcher.opener = MagicMock()
            fetcher.opener.open.return_value = response
            with patch("roast_by.time.sleep"):
                self.assertEqual("0123456789", fetcher.fetch(response.url))
            self.assertEqual(2, fetcher.opener.open.call_count)

    def test_truncated_gzip_response_is_retried(self):
        response = MagicMock(url="https://mcoffee.by/test", headers={})
        response.__enter__.return_value = response
        good = gzip.compress(b"valid data")
        response.read.side_effect = [good[:-4], good]
        with tempfile.TemporaryDirectory() as d:
            fetcher = Fetcher(Path(d), hosts=("mcoffee.by",))
            fetcher.opener = MagicMock()
            fetcher.opener.open.return_value = response
            with patch("roast_by.time.sleep"):
                self.assertEqual("valid data", fetcher.fetch(response.url))
            self.assertEqual(2, fetcher.opener.open.call_count)

    def test_verle_breadcrumb_and_backorder(self):
        root = "https://verleshop.com/filter/"
        raw = fixture("verle.html")
        changed = raw.replace("<title>", "<title>Купить ")
        soup = BeautifulSoup(changed, "html.parser")
        soup.title.string = "Купить кофе"
        crumb = soup.new_tag("div", attrs={"class": "product__breadcrumb"})
        crumb.string = "Кофе зерновой - Colombia"; soup.append(crumb)
        for node in soup.select(".card__offers [itemprop=availability]"):
            node["href"] = "https://schema.org/BackOrder"
        espresso = fixture("verle-weight.html")
        pages = Pages({root: raw, root + "colombia_aponte_honey_filter_200/": str(soup),
                       "https://verleshop.com/espresso/": espresso, "https://verleshop.com/espresso/sold-out/": espresso})
        p = collect_verle(pages)["products"][0]
        self.assertTrue(p["variants"][0]["availableForPurchase"])
