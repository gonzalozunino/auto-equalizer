#!/usr/bin/env python3
"""Turns the OPRA database into the compact list that ships in the app.

    curl -LO https://raw.githubusercontent.com/opra-project/OPRA/main/dist/database_v1.jsonl
    python3 tools/make_headphones.py database_v1.jsonl

OPRA (https://github.com/opra-project/OPRA) is licensed CC BY-SA 4.0, and so is the list this writes. What changes: only
one correction per model is kept, copies of a model under slightly different names are merged, and the logos, texts and
links are left out. The filters are the same.
"""
import gzip
import json
import pathlib
import re
import sys

OUT = pathlib.Path(__file__).parent.parent / "src/AutoEqualizer.Core/Headphones/headphones.tsv.gz"
TYPES = {"peak_dip": "P", "low_shelf": "L", "high_shelf": "H"}

# Which measurement to use when a model has several: the labs that measured many models the same way come first.
LABS = ["oratory1990", "Rtings", "crinacle", "Innerfidelity", "Headphone.com Legacy", "Super Review", "Kuulokenurkka"]


def key(name):
    return re.sub(r"[^a-z0-9+]", "", name.lower())


def filters(bands):
    """The filters as text, or None if the app can't play one of them exactly."""
    parts = []
    for b in bands:
        gain, q = b.get("gain_db"), b.get("q")
        if b["type"] not in TYPES or gain is None or q is None:
            return None
        if not (abs(gain) <= 20 and 0.1 <= q <= 10 and 10 <= b["frequency"] <= 20000):
            return None
        parts.append(f"{TYPES[b['type']]}{b['frequency']:g},{gain:g},{q:g}")
    return ";".join(parts) if 0 < len(parts) <= 20 else None


def rank(eq):
    """Smaller is better."""
    author, details = eq["author"], eq.get("details") or ""
    lab = re.sub(r"^Measured by |\s*\(.*", "", details)
    how = "".join(re.findall(r"\((.*)\)", details)).lower()
    state = 0 if not how else 1 if "anc on" in how or "wireless" in how else 3 if "passive" in how or "eq" in how or "bass" in how else 2
    order = LABS.index(lab) if lab in LABS else len(LABS)
    source = 0 if author == "AutoEQ" else 1 if details.startswith("Harman Target") else 2 if author == "oratory1990" else 3
    return source, state, order, len(details), details


def main(path):
    vendors, products, eqs = {}, {}, {}
    with open(path, encoding="utf-8") as lines:
        for line in lines:
            r = json.loads(line)
            if r["type"] == "vendor":
                vendors[r["id"]] = r["data"]["name"]
            elif r["type"] == "product":
                products[r["id"]] = r["data"]
            else:
                eqs.setdefault(r["data"]["product_id"], []).append(r["data"])

    models = {}
    for product, found in eqs.items():
        data = products[product]
        vendor, name = vendors[data["vendor_id"]].strip(), data["name"].strip()
        if key(name).startswith(key(vendor)) and len(key(name)) > len(key(vendor)):
            name = re.sub("^" + re.escape(vendor) + r"\s*", "", name, flags=re.I) or name
        for eq in found:
            text = filters(eq["parameters"]["bands"])
            if text:
                models.setdefault(key(vendor + name), []).append((rank(eq), len(name), name, vendor, eq, text))

    rows = []
    for found in models.values():
        name = max(found, key=lambda m: m[1])[2]  # The copy with the spaces in it.
        best = min(found, key=lambda m: (m[0], m[5]))
        row = [best[3], name, best[4]["author"], best[4].get("details") or "", best[5]]
        assert not any("\t" in c or "\n" in c for c in row), row
        rows.append("\t".join(row))
    rows.sort(key=str.lower)
    OUT.write_bytes(gzip.compress("\n".join(rows).encode("utf-8"), 9, mtime=0))
    print(f"{len(rows)} models, {OUT.stat().st_size / 1024:.0f} KB")


if __name__ == "__main__":
    main(sys.argv[1])
