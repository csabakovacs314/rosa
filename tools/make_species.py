"""Builds ROSA's offline species data (run once per data update, results are committed).

Inputs (downloaded by hand into a work folder given as the first argument):
  simple.txt.gz     GBIF Backbone Taxonomy, simple format (CC BY 4.0)
                    https://hosted-datasets.gbif.org/datasets/backbone/current/simple.txt.gz
  griis/            GRIIS DwCA, recoded (taxon.tab, occurrence_specific.tab, measurement_or_fact_specific.tab), CC BY 4.0
                    https://zenodo.org/records/15299408  (version of 28 Apr 2025)
  countryInfo.txt   GeoNames country list (CC BY 4.0), maps GeoNames ids to ISO country codes
                    https://download.geonames.org/export/dump/countryInfo.txt
  eu_union_list.tsv the 114 invasive alien species of Union concern (name, kingdom, year listed),
                    EU Implementing Regulation 2016/1141 as amended up to (EU) 2025/1422
  ireland_risk_2013.tsv  Invasive Species Ireland risk prioritisation (2013): high impact and watch list species
                    (the last two are in tools/data)

Outputs in src/Rosa.Core/Species:
  plantnames.gz  one line per plant name (species and below), accepted names and synonyms:
                 id, accepted id (empty when accepted), rank letter (S, U subspecies, V variety, F form),
                 canonical name, authorship, family (accepted names only)
  invasive.gz    one line per name, country and list: lowercase canonical name, GBIF accepted id (0 if not a plant
                 in the backbone), kingdom letter, ISO country code, EU, an island area (IC, PT-30, EC-W...) or
                 IE-ISLAND, status (I invasive, A alien/introduced, W watch list), list code (G GRIIS, E EU Union
                 list, N national list), year, category ("High impact", "Watch list" or empty)
"""
import collections
import csv
import gzip
import os
import re
import sys

work = sys.argv[1] if len(sys.argv) > 1 else "."
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Rosa.Core", "Species")
os.makedirs(out, exist_ok=True)
csv.field_size_limit(10_000_000)

RANKS = {"SPECIES": "S", "SUBSPECIES": "U", "VARIETY": "V", "FORM": "F"}
SYN = {"SYNONYM", "HETEROTYPIC_SYNONYM", "HOMOTYPIC_SYNONYM", "PROPARTE_SYNONYM"}
NULL = "\\N"


PARTICLES = {"de", "van", "von", "du", "da", "del", "della", "di", "le", "la", "ex", "in", "et", "&", "d'"}
RANK_WORDS = {"subsp.", "ssp.", "var.", "f.", "subvar.", "forma"}
HYBRID = {"×", "x"}


def canonical(name):
    """'Abies amabilis Douglas ex J.Forbes' -> 'Abies amabilis'; GBIF's 'Pueraria montana lobata' stays whole.
    Keeps rank markers and hybrid signs; stops at the first author word."""
    t = name.replace("×", " × ").split()
    if not t:
        return ""
    words = [t[0]]
    for w in t[1:]:
        if w in HYBRID or w in RANK_WORDS:
            words.append(w)
        elif re.match(r"^[a-z][a-z\-]+$", w) and w not in PARTICLES:
            words.append(w)
        else:
            break
    while words and (words[-1] in RANK_WORDS or words[-1] in HYBRID):
        words.pop()
    return " ".join(words)


def key(name):
    """Lookup key, the same as SpeciesIndex.Key in C#: lower case, no rank markers or hybrid signs
    ('Pueraria montana var. lobata' and GBIF's 'Pueraria montana lobata' meet)."""
    return " ".join(w for w in canonical(name).lower().split() if w not in RANK_WORDS and w not in HYBRID)


# ---- GBIF plant names ----
families = {}
rows = []
with gzip.open(os.path.join(work, "simple.txt.gz"), "rt", encoding="utf-8") as f:
    for line in f:
        c = line.rstrip("\n").split("\t")
        if c[10] != "6":  # kingdom Plantae
            continue
        status, rank = c[4], c[5]
        if rank == "FAMILY" and status == "ACCEPTED":
            families[c[0]] = c[19]
        if rank not in RANKS or (status != "ACCEPTED" and status not in SYN):
            continue
        name = c[19]
        if name in (NULL, ""):
            continue
        auth = c[24] if c[24] != NULL else ""
        br = c[26] if c[26] != NULL else ""
        author = (f"({br}) " if br else "") + auth
        rows.append((c[0], "" if status == "ACCEPTED" else c[1], RANKS[rank], name, author, c[14] if c[14] != NULL else ""))

accepted = {r[0]: r for r in rows if r[1] == ""}
lines = []
by_key = {}
for id_, par, rank, name, author, famkey in rows:
    if par and (par not in accepted or rank == "F"):
        continue
    fam = families.get(famkey, "") if not par else ""
    lines.append(f"{id_}\t{par}\t{rank}\t{name}\t{author}\t{fam}")
    k = key(name)
    acc = par or id_
    # an accepted name wins over a synonym with the same spelling
    if k not in by_key or not par:
        by_key[k] = acc
lines.sort(key=lambda s: s.split("\t")[3])
with gzip.open(os.path.join(out, "plantnames.gz"), "wt", encoding="utf-8", compresslevel=9) as f:
    f.write("\n".join(lines))
print("plant names", len(lines))

# ---- GeoNames country ids ----
geo = {}
iso = set()
names = {}
with open(os.path.join(work, "countryInfo.txt"), encoding="utf-8") as f:
    for line in f:
        if line.startswith("#"):
            continue
        c = line.rstrip("\n").split("\t")
        if len(c) > 16 and c[16]:
            geo[c[16]] = c[0]
            iso.add(c[0])
            names[c[4].lower()] = c[0]
# GRIIS writes some countries as text or Wikidata ids instead of GeoNames ids
names.update({
    "lao people's democratic republic": "LA", "laos": "LA", "st. kitts and nevis": "KN", "saint kitts and nevis": "KN",
    "bosnia and herzegovina": "BA", "united kingdom": "GB", "moldova": "MD", "republic of moldova": "MD",
    "czech republic": "CZ", "czechia": "CZ", "russian federation": "RU", "russia": "RU", "viet nam": "VN",
    "united states of america": "US", "united states": "US", "korea, republic of": "KR", "republic of korea": "KR",
    "iran (islamic republic of)": "IR", "iran": "IR", "syrian arab republic": "SY", "tanzania": "TZ",
    "united republic of tanzania": "TZ", "bolivia": "BO", "venezuela": "VE", "côte d'ivoire": "CI",
    "cote d'ivoire": "CI", "democratic republic of the congo": "CD", "congo": "CG", "cabo verde": "CV",
    "cape verde": "CV", "eswatini": "SZ", "swaziland": "SZ", "micronesia (federated states of)": "FM",
    "north macedonia": "MK", "türkiye": "TR", "turkey": "TR", "brunei darussalam": "BN", "timor-leste": "TL",
    "saint vincent and the grenadines": "VC", "st. vincent and the grenadines": "VC", "saint lucia": "LC",
    "st. lucia": "LC", "palestine": "PS", "state of palestine": "PS", "holy see": "VA", "myanmar": "MM",
})
WIKIDATA = {"Q974": "CD", "Q836": "MM", "Q1011": "CV"}

# 0.11.0: GRIIS lists for islands and other areas below country level get their own area code (ROSA finds them by
# a box around the islands), and GeoNames ids that GRIIS mis-coded go to the right country.
AREAS = {
    "3658931": "EC-W",   # Galápagos Islands (Ecuador)
    "2520308": "IC",     # Canary Islands (Spain)
    "2266877": "PT-30",  # Madeira (Portugal)
    "3411865": "PT-20",  # Azores (Portugal)
    "5887479": "SH-AC",  # Ascension (GeoNames id points to a Canadian place; the locality says Ascension Islands)
    "3370684": "SH-TA",  # Tristan da Cunha, Gough, Inaccessible, Nightingale
    "YE-SU": "YE-SU",    # Socotra (Yemen)
    "4597040": "SC",     # Seychelles islands (id points to South Carolina; every locality is in the Seychelles)
    "6254925": "KY",     # Cayman Islands (id points to Kentucky; localities Grand Cayman, Cayman Brac, Little Cayman)
    "3573512": "AI",     # Anguilla
    "3513314": "BQ", "7609816": "BQ", "3513232": "BQ",  # Saba, Bonaire, Sint Eustatius
    "6255152": "AQ",     # Antarctica
    "2081551": "FM", "2082282": "FM",  # Pohnpei and Chuuk (Micronesia)
}
LOCALITY_AREAS = {"dongonab bay-marsa waiai": "SD"}


def country_of(value, locality):
    v = value.strip().rstrip("/")
    tail = v.rsplit("/", 1)[-1]
    if tail in AREAS:
        return AREAS[tail]
    if locality.strip().lower() in LOCALITY_AREAS:
        return LOCALITY_AREAS[locality.strip().lower()]
    if tail in iso:
        return tail
    if tail in WIKIDATA:
        return WIKIDATA[tail]
    if tail in geo:
        g = geo[tail]
        # GRIIS sometimes has a wrong GeoNames id but the right country name; the name wins when it is a country
        n = names.get(locality.strip().replace("\u00a0", "").lower())
        return n or g
    return names.get(locality.strip().replace("\u00a0", "").lower())

# ---- GRIIS ----
gdir = os.path.join(work, "griis")
taxa = {}
with open(os.path.join(gdir, "taxon.tab"), encoding="utf-8") as f:
    r = csv.reader(f, delimiter="\t", quoting=csv.QUOTE_NONE)
    next(r)
    for row in r:
        taxa[row[0]] = (row[1], row[2])
occ = {}
locality = {}
with open(os.path.join(gdir, "occurrence_specific.tab"), encoding="utf-8") as f:
    r = csv.reader(f, delimiter="\t", quoting=csv.QUOTE_NONE)
    next(r)
    for row in r:
        occ[row[0]] = row[1]
        locality[row[0]] = row[3] if len(row) > 3 else ""
places = collections.defaultdict(lambda: {"A": set(), "I": set()})
unknown = collections.Counter()
with open(os.path.join(gdir, "measurement_or_fact_specific.tab"), encoding="utf-8") as f:
    r = csv.reader(f, delimiter="\t", quoting=csv.QUOTE_NONE)
    next(r)
    for row in r:
        kind = row[3].rsplit("/", 1)[-1]
        if kind not in ("IntroducedRange", "InvasiveRange", "Present"):
            continue
        cc = country_of(row[4], locality.get(row[1], ""))
        if not cc:
            unknown[locality.get(row[1], "") or row[4]] += 1
            continue
        places[row[1]]["I" if kind == "InvasiveRange" else "A"].add(cc)
print("GRIIS ranges not at country level (left out):", sum(unknown.values()), unknown.most_common(12))

KINGDOM = {"Plantae": "P", "Animalia": "A", "Fungi": "F", "Chromista": "C"}
status = {}
for oid, p in places.items():
    tid = occ.get(oid)
    if tid not in taxa:
        continue
    name, kingdom = taxa[tid]
    k = key(name)
    if not k or " " not in k:
        continue
    kl = KINGDOM.get(kingdom, "O")
    for cc in p["A"] | p["I"]:
        st = "I" if cc in p["I"] else "A"
        prev = status.get((k, cc, "G"))
        if prev is None or (prev[1] == "A" and st == "I"):
            status[(k, cc, "G")] = (kl, st, "2025", "")

# ---- EU Union list ----
eu_missing = []
with open(os.path.join(work, "eu_union_list.tsv"), encoding="utf-8") as f:
    for line in f:
        if not line.strip() or line.startswith("#"):
            continue
        name, kingdom, year = line.rstrip("\n").split("\t")
        k = key(name)
        status[(k, "EU", "E")] = ("P" if kingdom == "plant" else "A", "I", year, "")
        if kingdom == "plant" and k not in by_key:
            eu_missing.append(name)
print("EU plants not found in GBIF:", eu_missing)

# ---- Ireland: Invasive Species Ireland risk prioritisation (2013), island of Ireland ----
ie_missing = []
with open(os.path.join(work, "ireland_risk_2013.tsv"), encoding="utf-8") as f:
    for line in f:
        if not line.strip() or line.startswith("#"):
            continue
        name, category, _score = line.rstrip("\n").split("\t")
        k = key(name)
        status[(k, "IE-ISLAND", "N")] = ("P" if k in by_key else "O", "W" if category == "Watch list" else "I", "2013", category)
        if k not in by_key:
            ie_missing.append(name)
print("Irish list names that are not plants in GBIF (animals, fungi, algae):", len(ie_missing))

out_lines = []
for (k, cc, lst), (kl, st, year, category) in sorted(status.items()):
    acc = by_key.get(k, "0") if kl == "P" else "0"
    out_lines.append(f"{k}\t{acc}\t{kl}\t{cc}\t{st}\t{lst}\t{year}\t{category}")
with gzip.open(os.path.join(out, "invasive.gz"), "wt", encoding="utf-8", compresslevel=9) as f:
    f.write("\n".join(out_lines))
print("status lines", len(out_lines), collections.Counter((l.split("\t")[5], l.split("\t")[4]) for l in out_lines))
