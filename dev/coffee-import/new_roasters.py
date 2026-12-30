"""Public catalogues added in December 2026; source IDs and retail currencies stay intact."""

import json
import re
from decimal import Decimal
from functools import partial
from html import unescape
from urllib.parse import urljoin

from bs4 import BeautifulSoup

from catalogues import NON_BEANS, html_pages, labels, product, retain, variant, woo_rows
from roast_by import ParseError, clean, money, weight_grams, product_observation
from sources import collect_tilda, positive_price, quantity, snapshot, text


WHOLE_BEANS = re.compile(r"зерно|зерновой|в з[её]рнах|без помола|не молоть", re.I)


def required(scope, selector):
    node = scope.select_one(selector)
    if node is None:
        raise ParseError(f"Missing catalogue field: {selector}")
    return node


def exclude(excluded, uid, url, name):
    excluded.append({"sourceProductId": str(uid), "sourceUrl": url, "name": name, "reason": "not_whole_beans"})


def price_number(value):
    # These storefronts use spaces as grouping separators in otherwise numeric prices.
    return positive_price(re.sub(r"[\s\u00a0\u202f]", "", str(value)))


def woo_values(parent, reference):
    values = {}
    for selected in reference["attributes"]:
        attribute = next((a for a in parent["attributes"] if a["name"] == selected["name"]), None)
        terms = {t["slug"]: t["name"] for t in attribute.get("terms", [])} if attribute else {}
        if selected["value"] is None and selected["name"].startswith("Помол"):
            beans = [v for v in terms.values() if WHOLE_BEANS.fullmatch(v)]
            if len(beans) != 1:
                raise ParseError("WooCommerce wildcard has no unambiguous whole-bean choice")
            values[selected["name"]] = beans[0]
            values["wildcardGrind"] = True
            continue
        if selected["value"] not in terms:
            raise ParseError(f"Unknown WooCommerce attribute term: {selected}")
        values[selected["name"]] = terms[selected["value"]]
    return values


def woo_variant(row, weight, attributes):
    price = row["prices"]
    if not str(price["price"]).isdigit() or type(price["currency_minor_unit"]) is not int or not 0 <= price["currency_minor_unit"] <= 4:
        raise ParseError("Invalid WooCommerce minor-unit price")
    if type(row["is_in_stock"]) is not bool or type(row["is_purchasable"]) is not bool:
        raise ParseError("Missing WooCommerce purchase availability")
    if price["price"] == "0" and not row["is_in_stock"] and not row["is_purchasable"]:
        return None  # Retired seasonal offers have no usable price; never invent one.
    return variant(row["id"], weight, str(Decimal(price["price"]) / (10 ** price["currency_minor_unit"])),
                   price["currency_code"], row["is_in_stock"] and row["is_purchasable"], attributes)


def collect_woo_roaster(fetcher, host, roaster):
    params = {"category": 182 if host == "blancoti.by" else 392}
    rows, pages = woo_rows(fetcher, host, params)
    if not rows:
        raise ParseError("Empty roaster catalogue")
    products, excluded, beans, references = [], [], [], {}
    for p in rows:
        is_bean = (not any(c["id"] == 188 for c in p["categories"]) if host == "blancoti.by"
                   else any(b["slug"] == "lav" for b in p.get("brands", [])))
        if not is_bean or NON_BEANS.search(p["name"]):
            exclude(excluded, p["id"], p["permalink"], clean(unescape(p["name"])))
            continue
        beans.append(p)
        for ref in p["variations"]:
            values = woo_values(p, ref)
            grinds = [v for k, v in values.items() if k.startswith("Помол")]
            if grinds and not all(WHOLE_BEANS.fullmatch(v) for v in grinds):
                continue
            if ref["id"] in references:
                raise ParseError("Duplicate WooCommerce bean variant")
            references[ref["id"]] = (p["id"], values)
    variations = {}
    ids = list(references)
    for offset in range(0, len(ids), 100):
        batch, _ = woo_rows(fetcher, host, {"type": "variation", "include": ",".join(map(str, ids[offset:offset + 100]))})
        variations.update({v["id"]: v for v in batch})
    if set(variations) != set(references):
        raise ParseError("Missing or unexpected WooCommerce bean variations")
    for p in beans:
        with product_observation(fetcher, excluded, p["id"], p["permalink"], p["name"]):
            props = {a["name"]: ", ".join(t["name"] for t in a.get("terms", [])) for a in p["attributes"]}
            description = p["description"] + "\n" + p["short_description"]
            props = labels(description) | props
            variants = []
            if p["type"] == "simple":
                weights = [t["name"] for a in p["attributes"] if a["name"].startswith("Вес") for t in a["terms"]]
                if len(weights) != 1:
                    raise ParseError(f"Missing simple WooCommerce bean weight: {p['name']}")
                variants.append(woo_variant(p, weights[0], props))
            elif p["type"] == "variable":
                for ref in p["variations"]:
                    if ref["id"] not in references:
                        continue
                    row = variations[ref["id"]]
                    parent, values = references[ref["id"]]
                    if row["parent"] != parent:
                        raise ParseError("WooCommerce variant parent mismatch")
                    weights = [v for k, v in values.items() if k.startswith("Вес")]
                    if len(weights) != 1:
                        raise ParseError("Missing WooCommerce selected weight")
                    variants.append(woo_variant(row, weights[0], values))
            else:
                raise ParseError(f"Unsupported WooCommerce bean type: {p['type']}")
            if not variants:
                raise ParseError(f"No whole-bean variants: {p['name']}")
            variants = [v for v in variants if v is not None]
            if not variants:
                excluded.append({"sourceProductId": str(p["id"]), "sourceUrl": p["permalink"],
                                 "name": clean(unescape(p["name"])), "reason": "not_purchasable"})
                continue
            item = product(host, p["id"], p["permalink"], clean(unescape(p["name"])), roaster, variants, properties=props,
                           description=text(description), images=[i["src"] for i in p["images"]])
            item["grindOptions"] = [t["name"] for a in p["attributes"] if a["name"].startswith("Помол") for t in a["terms"]]
            retain(products, excluded, item)
    result = snapshot(fetcher, f"https://{host}", products, excluded, len(rows), pages)
    result["coverage"][0]["countUnit"] = "source_cards_including_non_beans"
    return result


collect_blancoti = partial(collect_woo_roaster, host="blancoti.by", roaster="BlancoTi")
collect_lovecoffee = partial(collect_woo_roaster, host="lovecoffee.by", roaster="LoveCoffee")


def tilda_details(row):
    description = row.get("text", "") + "\n" + row.get("descr", "")
    props = labels(description) | {clean(c["title"]): clean(c["value"]) for c in row.get("characteristics", [])}
    props["partuids"] = json.loads(row["partuids"])
    images = [g["img"] for g in json.loads(row.get("gallery") or "[]") if g.get("img")]
    return description, props, images


def fornax_product(row):
    parts = set(json.loads(row["partuids"]))
    if not parts & {585878972043, 306666123333, 431042377492} or NON_BEANS.search(row["title"]):
        return None
    options = {p["title"]: p["values"] for p in row.get("properties", [])}
    if "Зерно" not in options.get("Помол", "").splitlines() or len(row["editions"]) != 1:
        raise ParseError("FORNAX whole-bean options changed")
    edition = row["editions"][0]
    stock = quantity(edition["quantity"], unlimited=True)
    available = stock is None or stock > 0
    variants, warnings = [], []
    if options.get("Упаковка"):
        for option in options["Упаковка"].splitlines():
            weight, separator, price = option.partition("=")
            if not separator:
                raise ParseError("Missing FORNAX absolute packaging price")
            variants.append(variant(str(row["uid"]) + ":weight:" + str(weight_grams(weight)), weight, price,
                                    "BYN", available, {"identityKind": "option_combination", "packagingOption": option,
                                                       "editionUid": str(edition["uid"])}))
    else:
        match = re.search(r"(\d+(?:[.,]\d+)?\s*(?:кг|гр\.?|г))$", clean(row["title"]), re.I)
        if match:
            variants.append(variant(edition["uid"], match[1], edition["price"], "BYN", available))
        else:
            variants.append({"externalVariantId": str(edition["uid"]), "weightGrams": None,
                             "price": positive_price(edition["price"]), "currency": "BYN",
                             "availableForPurchase": available, "sourceAttributes": {"quantity": edition["quantity"]}})
            warnings.append("variant_weight_not_specified")
    description, props, images = tilda_details(row)
    if props.get("Состав") == "Моносорт":
        props["Тип состава"] = "Моносорт"
    if 585878972043 in parts:
        props["Приготовление"] = "Эспрессо"
    if props.get("Рекомендуем для альтернативы") == "да":
        props["Приготовление"] = ", ".join(filter(None, (props.get("Приготовление"), "Фильтр")))
    if props.get("Обработка") == "Смесь":
        props.pop("Обработка")
    item = product("fornax.by", row["uid"], row["url"], row["title"], "FORNAX coffee roasters", variants,
                   properties=props, description=text(description), images=images, warnings=warnings)
    item["grindOptions"] = [v.partition("=")[0] for v in options["Помол"].splitlines()]
    return item


collect_fornax = partial(collect_tilda, url="https://fornax.by/shop", product_parser=fornax_product)


def camera_product(row, brew, fetcher=None):
    if NON_BEANS.search(row["title"]) or re.search(r"^Фильтры\b", row["title"], re.I):
        return None
    editions = [e for e in row["editions"] if e.get("Помол") == "Без помола"]
    named_weight = None
    roast_only = False
    if not editions:
        named_weight = re.search(r"(\d+(?:[.,]\d+)?\s*(?:кг|гр\.?|г))$", clean(row["title"]), re.I)
        roast_only = bool(named_weight and row["editions"] and all(
            "Помол" not in e and "Фасовка" not in e and e.get("Обжарка") in ("Фильтр", "Эспрессо")
            for e in row["editions"]))
        if not roast_only or fetcher is None:
            raise ParseError("Camera Obscura whole-bean editions missing")
        # Limited releases have a fixed package and a roast selector only.
        detail = text(fetcher.fetch(row["url"]))
        if not re.search(r"(?:только в з[её]рнах|только зерном|без помола)", detail, re.I):
            raise ParseError("Camera Obscura fixed package lacks whole-bean evidence")
        editions = row["editions"]
    variants = []
    for e in editions:
        if not roast_only and not re.fullmatch(r"\d+", e.get("Фасовка", "")):
            raise ParseError("Camera Obscura gram packaging changed")
        stock = quantity(e["quantity"], unlimited=True)
        weight = named_weight[1] if roast_only else e["Фасовка"] + " г"
        attrs = {"externalid": e.get("externalid"), "packagingGrams": str(weight_grams(weight))}
        if roast_only:
            attrs["roastPurpose"] = e["Обжарка"]
        variants.append(variant(e["uid"], weight, price_number(e["price"]), "RUB",
                                stock is None or stock > 0, attrs))
    description, props, images = tilda_details(row)
    props["Приготовление"] = ", ".join(dict.fromkeys(e["Обжарка"] for e in editions)) if roast_only else brew
    item = product("camcoffee.ru", row["uid"], row["url"], row["title"], "Camera Obscura", variants,
                   properties=props, description=text(description), images=images)
    item["grindOptions"] = ["Без помола"] if roast_only else list(dict.fromkeys(e["Помол"] for e in row["editions"] if e.get("Помол")))
    return item


def collect_camera(fetcher):
    collections = [collect_tilda(fetcher, "https://camcoffee.ru/" + path,
                                 partial(camera_product, brew=brew, fetcher=fetcher), require_root=False, currency="RUB")
                   for path, brew in (("espresso", "Эспрессо"), ("filter", "Фильтр"))]
    products, excluded, seen = [], [], {}
    for collection in collections:
        for item in collection["products"] + collection["excluded"]:
            uid = item["sourceProductId"]
            previous = seen.get(uid)
            if previous is not None:
                # A fixed-package lot with offers for both roast profiles can be
                # listed in both categories; merge only identical native SKUs.
                offers = item.get("variants", [])
                if (item.get("reason") == "parse_error" or previous.get("reason") == "parse_error"):
                    if previous.get("reason") == "parse_error" and item.get("reason") != "parse_error":
                        excluded.remove(previous)
                    elif item.get("reason") == "parse_error":
                        continue
                    else:
                        continue
                elif (item.get("sourceUrl") == previous.get("sourceUrl") and offers
                      and all(v.get("sourceAttributes", {}).get("roastPurpose") for v in offers)
                      and sorted(offers, key=lambda v: v["externalVariantId"]) ==
                          sorted(previous.get("variants", []), key=lambda v: v["externalVariantId"])
                      and item.get("reason") == previous.get("reason")):
                    continue
                else:
                    raise ParseError("Camera Obscura product occurs in both roast categories")
            seen[uid] = item
            (excluded if "reason" in item else products).append(item)
    result = snapshot(fetcher, "https://camcoffee.ru", products, excluded, len(seen), sum(c["coverage"][0]["pages"] for c in collections))
    result["coverage"] = [c["coverage"][0] for c in collections]
    return result


def collect_embassy(fetcher):
    root = "https://coffee-embassy.by/magazin/kofe/"
    cards, pages = html_pages(fetcher, root, ".product-item", page_parameter="page")
    products, excluded, seen = [], [], set()
    for _, card in cards:
        uid = required(card, 'input[name="id"]')["value"]
        url = urljoin("https://coffee-embassy.by/", required(card, "a.product-item__title[href]")["href"])
        name = text(str(required(card, "a.product-item__title")))
        if not uid.isdigit() or uid in seen:
            raise ParseError("Duplicate or invalid Embassy product ID")
        seen.add(uid)
        if NON_BEANS.search(name):
            exclude(excluded, uid, url, name)
            continue
        with product_observation(fetcher, excluded, uid, url, name):
            soup = BeautifulSoup(fetcher.fetch(url), "html.parser")
            form = required(soup, "form.msoptionsprice-product")
            if required(form, 'input[name="id"]')["value"] != uid:
                raise ParseError("Embassy product identity mismatch")
            grinds = [text(str(n)) for n in form.select('select[name="options[grinding]"] option')]
            if not any(WHOLE_BEANS.fullmatch(v) for v in grinds):
                raise ParseError("Embassy whole-bean option missing")
            weight = re.sub(r"\s+", "", text(str(required(form, ".weight .msoptionsprice-mass"))))
            price = price_number(text(str(required(form, ".curent-price span"))))
            if not re.fullmatch(r"[\d\s.,]+ BYN", text(str(required(card, ".curent-price")))):
                raise ParseError("Embassy catalogue currency changed")
            button = form.select_one('button[value="cart/add"]')
            available = button is not None and not button.has_attr("disabled")
            if not available and not re.search(r"нет в наличии|нет на складе", text(str(form)), re.I):
                raise ParseError("Unknown Embassy purchase availability")
            description = str(required(form, ".short-description"))
            props = labels(description)
            images = [a["href"] for a in soup.select(".msoptionsprice-gallery a[href]")]
            item = product("coffee-embassy.by", uid, url, text(str(required(form, "h1"))), "Embassy Roasters",
                           [variant(uid, weight, price, "BYN", available)], properties=props,
                           description=text(description), images=images)
            item["grindOptions"] = grinds
            retain(products, excluded, item)
    return snapshot(fetcher, root, products, excluded, None, pages, discovered=len(seen))


def submarine_stock(option):
    label = option.get("data-stock-label")
    if label in ("Много", "Достаточно", "Мало", "В наличии"):
        return not option.has_attr("disabled")
    if label in ("Нет в наличии", "Нет", "Закончилось"):
        return False
    raise ParseError(f"Unknown Submarine stock: {label}")


def collect_submarine(fetcher):
    root = "https://sbmrne.ru/katalog/kofe/"
    pagination = ["nav#catalog-pagination"]
    cards, pages = html_pages(fetcher, root, "article.card--product-tile:not(.card--pir-promo)",
                              page_parameter="sbm_catalog_page", verified_pagination=pagination)
    products, excluded, seen = [], [], set()
    for _, card in cards:
        identity = re.fullmatch(r"coffee-(\d+)", card.get("id", ""))
        if identity is None or identity[1] in seen:
            raise ParseError("Duplicate or invalid Submarine product ID")
        uid = identity[1]
        seen.add(uid)
        with product_observation(fetcher, excluded, uid, root, card.get_text(" ", strip=True)[:120]):
            title = required(card, "a.card-title-link[href]")
            name, url = text(str(title)), title["href"]
            category = text(str(required(card, ".cat")))
            if NON_BEANS.search(name) or category not in ("Фильтр", "Эспрессо"):
                exclude(excluded, uid, url, name)
                continue
            grinds = [text(str(n)) for n in card.select("select.grind-select option")]
            if not any(WHOLE_BEANS.fullmatch(v) for v in grinds):
                raise ParseError("Submarine whole-bean option missing")
            options = card.select("select.variant-select option")
            if not options:
                raise ParseError("Submarine packaging options missing")
            variants = []
            for option in options:
                weight, separator, display_price = text(str(option)).partition(" – ")
                if not separator or not display_price.endswith("₽"):
                    raise ParseError("Submarine packaging/currency changed")
                price = price_number(option.get("data-price"))
                if money(display_price) != price:
                    raise ParseError("Submarine displayed variant price mismatch")
                variants.append(variant(option["value"], weight, price, "RUB", submarine_stock(option),
                                        {"stockLabel": option["data-stock-label"]}))
            details = required(card, "template[id^=details-]")
            props = {}
            for dt in details.select("dl.facts dt"):
                dd = dt.find_next_sibling("dd")
                if dd is None:
                    raise ParseError("Submarine characteristic value missing")
                props[text(str(dt))] = text(str(dd))
            props["Приготовление"] = category
            description = "\n".join(text(str(n)) for n in details.select(".lead, .story"))
            taste = re.search(r"во вкусе\s+(.+)", text(str(card.select_one(".desc"))), re.I)
            if taste:
                props["Во вкусе"] = taste[1]
            item = product("sbmrne.ru", uid, url, name, "Submarine", variants, properties=props,
                           description=description, images=[n["src"] for n in card.select(".pic img[src]")])
            item["grindOptions"] = grinds
            retain(products, excluded, item)
    result = snapshot(fetcher, root, products, excluded, None, pages, discovered=len(seen))
    result["coverage"][0]["countUnit"] = "source_cards_including_non_beans"
    if pagination[-1] is True:
        result["coverage"][0]["paginationVerified"] = True
    return result


def collect_verle(fetcher):
    products, excluded, seen, pages, coverage = [], [], set(), 0, []
    for path, brew in (("filter", "Фильтр"), ("espresso", "Эспрессо")):
        root = f"https://verleshop.com/{path}/"
        cards, count = html_pages(fetcher, root, "main li.category__item[data-product-id]")
        pages += count
        coverage.append({"productKind": "roasted_beans", "catalogueUrl": root, "pages": count,
                         "expectedProducts": None, "discoveredProducts": len(cards)})
        for _, card in cards:
            uid = card["data-product-id"]
            url = urljoin(root, required(card, "a.card__block[href]")["href"])
            if not uid.isdigit() or uid in seen:
                raise ParseError("Duplicate or invalid verlé product ID")
            seen.add(uid)
            with product_observation(fetcher, excluded, uid, url, text(str(card))[:120]):
                soup = BeautifulSoup(fetcher.fetch(url), "html.parser")
                scope = required(soup, ".card--product")
                name = text(str(required(scope, "h1")))
                if NON_BEANS.search(name):
                    exclude(excluded, uid, url, name)
                    continue
                # SEO titles have changed; the product breadcrumb still declares
                # the form explicitly. A generic coffee category alone is not proof.
                breadcrumb = soup.select_one(".product__breadcrumb, .breadcrumb")
                form_evidence = text(str(soup.title)) + " " + (text(str(breadcrumb)) if breadcrumb else "")
                if not re.search(r"кофе зерновой", form_evidence, re.I):
                    raise ParseError("verlé whole-bean product declaration missing")
                offers = required(scope, ".card__offers")
                if required(offers, "[itemprop=priceCurrency]")["content"] != "RUB":
                    raise ParseError("verlé currency changed")
                state = required(offers, "[itemprop=availability]")["href"].rsplit("/", 1)[-1]
                if state not in ("InStock", "PreOrder", "BackOrder", "OutOfStock", "SoldOut", "Discontinued"):
                    raise ParseError("Unknown verlé purchase availability")
                button = offers.select_one(f'button.btn-buy[data-id="{uid}"]')
                available = state in ("InStock", "PreOrder", "BackOrder")
                if available and (button is None or button.has_attr("disabled")):
                    raise ParseError("verlé purchase button/identity mismatch")
                weight = re.search(r"(\d+(?:[.,]\d+)?\s*(?:кг|г))$", name, re.I)
                if weight is None:
                    weight = re.search(r"вес:\s*(\d+(?:[.,]\d+)?\s*(?:кг|г))$",
                                       text(str(scope.select_one(".card__weight"))), re.I)
                if weight is None:
                    raise ParseError(f"verlé package weight missing: {name}")
                props = {"Приготовление": brew, "Страна": card.get("data-fcountries", "")}
                for label in soup.select(".country__taste--title, .country__region--title"):
                    value = label.find_next_sibling("div")
                    if value is not None:
                        key = text(str(label)).rstrip(":")
                        props["Букет" if key == "в букете" else key] = text(str(value))
                description = "\n".join(text(str(n)) for n in scope.select(".card__description, .questions_answers--text"))
                item = product("verleshop.com", uid, url, name, "verlé",
                               [variant(uid, weight[1], required(offers, "[itemprop=price]")["content"], "RUB", available)],
                               properties=props, description=description,
                               images=[n["src"] for n in scope.select("img[itemprop=image][src]")])
                item["grindOptions"] = [text(str(n)) for n in scope.select("select[name=grinding] option")]
                retain(products, excluded, item)
    result = snapshot(fetcher, "https://verleshop.com", products, excluded, None, pages, discovered=len(seen))
    result["coverage"] = coverage
    return result
