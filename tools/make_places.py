#!/usr/bin/env python3
"""Builds the offline place-name table from GeoNames (CC BY 4.0, https://www.geonames.org).

Input:  cities1000.txt and countryInfo.txt from https://download.geonames.org/export/dump/
Output: src/PhotoLocator.Core/Places/places.tsv.gz  (name, lat, lon, country code, population)
        src/PhotoLocator.Core/Places/countries.tsv  (country code, country name)
Usage:  python tools/make_places.py <folder with the two GeoNames files>
"""
import gzip
import os
import sys

src = sys.argv[1] if len(sys.argv) > 1 else "."
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "PhotoLocator.Core", "Places")
rows = 0
with open(os.path.join(src, "cities1000.txt"), encoding="utf-8") as f, \
        gzip.open(os.path.join(out, "places.tsv.gz"), "wt", encoding="utf-8", compresslevel=9) as g:
    for line in f:
        c = line.rstrip("\n").split("\t")
        name, lat, lon, cc, pop = c[1], float(c[4]), float(c[5]), c[8], int(c[14] or 0)
        # leave out parts of a city (PPLX), historical (PPLH, PPLQ) and destroyed (PPLW) places:
        # a photo in central Lisbon should say Lisbon, not the name of its district
        if c[7] in ("PPLX", "PPLH", "PPLQ", "PPLW"):
            continue
        g.write(f"{name}\t{lat:.4f}\t{lon:.4f}\t{cc}\t{pop}\n")
        rows += 1
with open(os.path.join(src, "countryInfo.txt"), encoding="utf-8") as f, \
        open(os.path.join(out, "countries.tsv"), "w", encoding="utf-8") as g:
    for line in f:
        if line.startswith("#"):
            continue
        c = line.split("\t")
        g.write(f"{c[0]}\t{c[4]}\n")
print(rows, "places written")
