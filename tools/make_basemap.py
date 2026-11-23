"""Packs Natural Earth 1:10m layers (public domain) into src/PhotoLocator.Core/Figures/naturalearth10m.gz.

Download the GeoJSON files from https://github.com/nvkelso/natural-earth-vector/tree/master/geojson
(ne_10m_land, ne_10m_minor_islands, ne_10m_lakes, ne_10m_rivers_lake_centerlines,
ne_10m_admin_0_boundary_lines_land) into one folder, then: python make_basemap.py <folder> <out.bin.gz>

Format (little endian): "PLBM" u8 version, u8 layer count; per layer: u8 kind (0 polygons, 1 lines),
varint feature count; per feature: u8 scalerank, varint ring count; per ring: varint point count, then
zigzag varint deltas of lon and lat in 1e-5 degrees.
"""
import gzip, json, struct, sys

def varint(n):
    out = bytearray()
    while True:
        b = n & 0x7F
        n >>= 7
        if n:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)

def zz(n):
    return (n << 1) ^ (n >> 63)

def rings_of(geom):
    if not geom:
        return []
    t, c = geom["type"], geom["coordinates"]
    if t == "Polygon":
        return [c]  # one feature, several rings
    if t == "MultiPolygon":
        return c
    if t == "LineString":
        return [[c]]
    if t == "MultiLineString":
        return [[l] for l in c]
    return []

LAYERS = [("ne_10m_land", 0), ("ne_10m_minor_islands", 0), ("ne_10m_lakes", 0),
          ("ne_10m_rivers_lake_centerlines", 1), ("ne_10m_admin_0_boundary_lines_land", 1)]

def main(folder, out):
    buf = bytearray(b"PLBM") + bytes([1, len(LAYERS)])
    for name, kind in LAYERS:
        data = json.load(open(f"{folder}/{name}.geojson", encoding="utf-8"))
        feats = []
        for f in data["features"]:
            rank = int(f["properties"].get("scalerank") or 0)
            for part in rings_of(f["geometry"]):
                part = [r for r in part if len(r) >= 2]
                if part:
                    feats.append((min(rank, 255), part))
        buf.append(kind)
        buf += varint(len(feats))
        for rank, rings in feats:
            buf.append(rank)
            buf += varint(len(rings))
            for ring in rings:
                buf += varint(len(ring))
                px = py = 0
                for pt in ring:
                    x, y = round(pt[0] * 1e5), round(pt[1] * 1e5)
                    buf += varint(zz(x - px)) + varint(zz(y - py))
                    px, py = x, y
        print(name, len(feats))
    with gzip.open(out, "wb", compresslevel=9) as g:
        g.write(buf)
    print(out, len(buf))

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
