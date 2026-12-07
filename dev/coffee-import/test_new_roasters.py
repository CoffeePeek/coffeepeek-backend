"""Regression cases from public storefront responses captured on 2026-12-07."""

import copy
import json
import unittest
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from import_coffees import SOURCES
from new_roasters import (camera_product, collect_blancoti, collect_embassy, collect_lovecoffee,
                          collect_submarine, collect_verle, fornax_product)
from publish_coffees import IMAGE_HOSTS
from roast_by import ParseError
from sources import collect_tilda
from validate_deployment import EXPECTED


FIXTURES = Path(__file__).parent / "fixtures" / "new-roasters"


def fixture(name):
    raw = (FIXTURES / name).read_text(encoding="utf-8")
    return json.loads(raw) if name.endswith(".json") else raw


class Pages:
    def __init__(self, responses):
        self.responses = responses
        self.sources = {}

    def fetch(self, url):
        if url not in self.responses:
            raise AssertionError(f"Unexpected source request: {url}")
        self.sources[url] = {"url": url}
        return self.responses[url]


class WooPages:
    def __init__(self, products, variations=()):
        self.products, self.variations = products, variations
        self.sources, self.queries = {}, []

    def fetch(self, url):
        query = parse_qs(urlsplit(url).query)
        self.queries.append(query)
        if query.get("type") == ["variation"]:
            ids = set(map(int, query["include"][0].split(",")))
            rows = [v for v in self.variations if v["id"] in ids]
        else:
            rows = self.products
        self.sources[url] = {"url": url, "paginationHeaders": {"X-WP-Total": str(len(rows)), "X-WP-TotalPages": "1"}}
        return json.dumps(rows)


class NewRoasterTests(unittest.TestCase):
    def test_blancoti_resolves_slug_and_wildcard_grind_without_importing_gifts_or_zero_prices(self):
        data = fixture("blancoti.json")
        fetcher = WooPages(data["products"], data["variations"])
        result = collect_blancoti(fetcher)
        self.assertTrue(result["complete"])
        self.assertEqual(["182"], fetcher.queries[0]["category"])
        products = {p["sourceProductId"]: p for p in result["products"]}
        self.assertEqual({"42405"}, set(products))
        variant = products["42405"]["variants"][0]
        self.assertEqual(("42410", 250, "39.00", "BYN"), tuple(variant[k] for k in ("externalVariantId", "weightGrams", "price", "currency")))
        wildcard = next(p for p in result["excluded"] if p["sourceProductId"] == "36542")
        self.assertTrue(wildcard["variants"][0]["sourceAttributes"]["wildcardGrind"])
        self.assertFalse(wildcard["variants"][0]["availableForPurchase"])
        self.assertEqual({"42440": "not_whole_beans", "38819": "not_purchasable", "36542": "not_purchasable"},
                         {p["sourceProductId"]: p["reason"] for p in result["excluded"]})
        # A zero-priced purchasable offer must fail the entire snapshot.
        data = copy.deepcopy(data)
        row = next(v for v in data["variations"] if v["id"] == 38820)
        row["is_in_stock"] = row["is_purchasable"] = True
        with self.assertRaisesRegex(ParseError, "positive price"):
            collect_blancoti(WooPages(data["products"], data["variations"]))

    def test_blancoti_rejects_missing_variants_and_unknown_attribute_slugs(self):
        data = fixture("blancoti.json")
        with self.assertRaisesRegex(ParseError, "Missing or unexpected"):
            collect_blancoti(WooPages(data["products"], []))
        data["products"][1]["variations"][0]["attributes"][0]["value"] = "unknown-weight"
        with self.assertRaisesRegex(ParseError, "attribute term"):
            collect_blancoti(WooPages(data["products"], data["variations"]))

    def test_lovecoffee_queries_bean_category_and_preserves_simple_sku(self):
        coffee = next(p for p in fixture("lovecoffee.json") if p["id"] == 2804)
        fetcher = WooPages([coffee])
        result = collect_lovecoffee(fetcher)
        self.assertEqual(["392"], fetcher.queries[0]["category"])
        item = result["products"][0]
        self.assertEqual("2804", item["sourceProductId"])
        self.assertEqual((250, "25.00", "BYN"), tuple(item["variants"][0][k] for k in ("weightGrams", "price", "currency")))
        self.assertEqual(["BR"], [o["countryCode"] for o in item["origins"]])
        self.assertIn("ореховая паста", item["tasteDescriptors"])

    def test_fornax_absolute_option_prices_and_unknown_weight_are_not_guessed(self):
        rows = fixture("fornax.json")
        item = fornax_product(rows[0])
        self.assertEqual([250, 1000], [v["weightGrams"] for v in item["variants"]])
        self.assertEqual(["31.20", "109.91"], [v["price"] for v in item["variants"]])
        self.assertTrue(all(v["sourceAttributes"]["identityKind"] == "option_combination" for v in item["variants"]))
        missing = fornax_product(rows[1])
        self.assertIsNone(missing["variants"][0]["weightGrams"])
        self.assertIn("variant_weight_not_specified", missing["reviewWarnings"])
        rows[0]["properties"][0]["values"] = "250 г=+10"
        with self.assertRaisesRegex(ParseError, "positive price"):
            fornax_product(rows[0])

    def test_camera_uses_native_whole_bean_editions_and_ruble_grouping(self):
        row = fixture("camera.json")
        item = camera_product(row, "Эспрессо")
        self.assertEqual(["783691254271", "888273652571"], [v["externalVariantId"] for v in item["variants"]])
        self.assertEqual(["942.00", "3471.00"], [v["price"] for v in item["variants"]])
        self.assertEqual([250, 1000], [v["weightGrams"] for v in item["variants"]])
        self.assertTrue(all(v["currency"] == "RUB" for v in item["variants"]))
        self.assertEqual("натуральный", item["processing"])
        row["editions"] = [v for v in row["editions"] if v["Помол"] != "Без помола"]
        with self.assertRaisesRegex(ParseError, "whole-bean"):
            camera_product(row, "Эспрессо")

    def test_tilda_ruble_currency_and_total_are_verified_before_snapshot_completion(self):
        row = fixture("camera.json")
        root = "https://camcoffee.ru/espresso"
        api = "https://store.tildaapi.com/api/getproductslist/?storepartuid=639152980511&recid=383434897&getparts=true&getoptions=true&size=36&flag_root=withroot"
        html = "var options={recid:'383434897',storepart:'639152980511'};<div data-project-currency-code=\"RUB\"></div>"
        data = {"partuid": 639152980511, "total": 1, "products": [row]}
        pages = Pages({root: html, api: json.dumps(data)})
        parser = lambda p: camera_product(p, "Эспрессо")
        result = collect_tilda(pages, root, parser, require_root=False, currency="RUB")
        self.assertEqual(1, result["coverage"][0]["expectedProducts"])
        pages.responses[api] = json.dumps(data | {"total": 2})
        with self.assertRaisesRegex(ParseError, "Incomplete"):
            collect_tilda(pages, root, parser, require_root=False, currency="RUB")
        pages.responses[root] = html.replace('"RUB"', '"BYN"')
        with self.assertRaisesRegex(ParseError, "RUB currency"):
            collect_tilda(pages, root, parser, require_root=False, currency="RUB")

    def test_embassy_uses_product_form_not_recommendations_and_checks_identity(self):
        raw = fixture("embassy.html")
        pages = Pages({"https://coffee-embassy.by/magazin/kofe/": raw,
                       "https://coffee-embassy.by/magazin/kofe/christmas-blend": raw})
        item = collect_embassy(pages)["products"][0]
        self.assertEqual("279", item["sourceProductId"])
        self.assertEqual((1000, "103.00", "BYN"), tuple(item["variants"][0][k] for k in ("weightGrams", "price", "currency")))
        self.assertEqual("blend", item["compositionKind"])
        self.assertIn("/large/", item["imageUrls"][0])
        pages.responses["https://coffee-embassy.by/magazin/kofe/christmas-blend"] = raw.replace('value="279"', 'value="999"')
        with self.assertRaisesRegex(ParseError, "identity mismatch"):
            collect_embassy(pages)

    def test_submarine_follows_native_pagination_and_rejects_duplicate_products(self):
        raw = fixture("submarine.html")
        root = "https://sbmrne.ru/katalog/kofe/"
        next_page = raw.replace('coffee-3096', 'coffee-999').replace('value="3096"', 'value="999"')
        pages = Pages({root: raw + '<nav><a href="?sbm_catalog_page=2">2</a></nav>', root + "?sbm_catalog_page=2": next_page})
        result = collect_submarine(pages)
        self.assertEqual(2, result["coverage"][0]["pages"])
        item = result["products"][0]
        self.assertEqual((100, "490.00", "RUB"), tuple(item["variants"][0][k] for k in ("weightGrams", "price", "currency")))
        self.assertEqual("86", item["qGraderScoreRaw"])
        self.assertEqual("мытая, натуральная анаэробная", item["processing"])
        plain_image = collect_submarine(Pages({root: raw.replace('class="photo"', 'class=""')}))["products"][0]
        self.assertTrue(plain_image["imageUrls"])
        pages.responses[root + "?sbm_catalog_page=2"] = raw
        with self.assertRaisesRegex(ParseError, "Duplicate"):
            collect_submarine(pages)
        with self.assertRaisesRegex(ParseError, "stock"):
            collect_submarine(Pages({root: raw.replace('data-stock-label="Много"', 'data-stock-label="неизвестно"')}))

    def test_verle_uses_ruble_offer_and_native_product_id(self):
        raw = fixture("verle.html")
        # Same captured product in a second category is a crawl failure, not a second SKU.
        pages = Pages({"https://verleshop.com/filter/": raw, "https://verleshop.com/espresso/": raw,
                       "https://verleshop.com/filter/colombia_aponte_honey_filter_200/": raw})
        with self.assertRaisesRegex(ParseError, "Duplicate"):
            collect_verle(pages)
        espresso = fixture("verle-weight.html")
        pages.responses["https://verleshop.com/espresso/"] = espresso
        pages.responses["https://verleshop.com/espresso/sold-out/"] = espresso
        result = collect_verle(pages)
        item = result["products"][0]
        self.assertEqual(("9758", 200, "960.00", "RUB"), tuple(item["variants"][0][k] for k in ("externalVariantId", "weightGrams", "price", "currency")))
        self.assertIn("цветочный мед", item["tasteDescriptors"])
        self.assertEqual("хани", item["processing"])
        sold_out = result["products"][1]
        self.assertEqual("СОЛД АУТ", sold_out["name"])
        self.assertEqual(1000, sold_out["variants"][0]["weightGrams"])
        self.assertTrue(sold_out["variants"][0]["availableForPurchase"])

    def test_sources_have_matching_deployment_brands_and_image_allowlists(self):
        names = {"coffee-embassy.by", "lovecoffee.by", "blancoti.by", "sbmrne.ru", "camcoffee.ru", "fornax.by", "verleshop.com"}
        self.assertTrue(names <= SOURCES.keys())
        self.assertTrue(names <= IMAGE_HOSTS)
        self.assertTrue(names <= EXPECTED.keys())
        for name in names:
            self.assertEqual(name, SOURCES[name][1][0])


if __name__ == "__main__":
    unittest.main()
