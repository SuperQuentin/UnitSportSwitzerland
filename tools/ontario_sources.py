#!/usr/bin/env python3
"""The Ontario build's small sources over a box (#2580): what tools/build-london.sh reads beside HRDEM (MapSetup --hrdem),
the OSM extract and the traffic counts, cut to the box plus a margin, so the box can grow.

    python tools/ontario_sources.py S,W,N,E OUT --odb-zip ODB_v3_ON_3.zip [--margin 1500]

Writes OUT/odb.gpkg (StatCan Open Database of Buildings v3, from the zip), OUT/olc.tif (Ontario Land Cover v1.0, 15 m),
OUT/aci.tif (AAFC Annual Crop Inventory 2025, 30 m), OUT/ohn-waterbody.geojson and OUT/ohn-watercourse.geojson (Ontario Hydro
Network). A file already there is kept. A few MB are downloaded. Needs GDAL's Python bindings. Licences: Open Government
Licence - Canada (ODB, ACI) and - Ontario (OLC, OHN).
"""
import argparse, json, math, os, shutil, sys, time, urllib.parse, urllib.request, zipfile

LIO = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/LIO_OPEN_DATA/LIO_Open01/MapServer"
OLC = "https://ws.geoservices.lrc.gov.on.ca/arcgis5/rest/services/Thematic/Ontario_Land_Cover_Baseline_V1/ImageServer"
ACI = "https://agriculture.canada.ca/imagery-images/rest/services/annual_crop_inventory/2025/ImageServer"

GRID = (473670, 4765215)   # a pixel corner of both rasters, NAD83 / UTM 17N


def get(url, params):
    full = url + "?" + urllib.parse.urlencode(params)
    for attempt in range(5):
        try:
            with urllib.request.urlopen(urllib.request.Request(full, headers={"User-Agent": "Mozilla/5.0"}), timeout=120) as r:
                return r.read()
        except OSError as e:
            if attempt == 4:
                raise
            print(f"  {e}: again in {2 ** attempt} s")
            time.sleep(2 ** attempt)


def features(layer, box, out):
    """Every feature of a layer meeting the box, whole. By ids: the server cuts a page short without saying so."""
    s, w, n, e = box
    url = f"{LIO}/{layer}/query"
    ids = json.loads(get(url, {
        "where": "1=1", "geometry": f"{w},{s},{e},{n}", "geometryType": "esriGeometryEnvelope", "inSR": 4326,
        "spatialRel": "esriSpatialRelIntersects", "returnIdsOnly": "true", "f": "json"})).get("objectIds")
    if not ids:
        sys.exit(f"layer {layer}: no ids")
    ids.sort()
    got, todo = {}, [ids[i:i + 100] for i in range(0, len(ids), 100)]
    while todo:
        part = todo.pop(0)
        page = json.loads(get(url, {"objectIds": ",".join(map(str, part)), "outFields": "*", "outSR": 4326, "f": "geojson"}))
        for f in page.get("features", []):
            got[f["properties"]["OGF_ID"]] = f
        if len(page.get("features", [])) < len(part):   # cut short: its halves
            if len(part) == 1:
                sys.exit(f"layer {layer}: feature {part[0]} does not come: {str(page)[:300]}")
            todo += [part[:len(part) // 2], part[len(part) // 2:]]
    if len(got) != len(ids):
        sys.exit(f"layer {layer}: {len(got)} of {len(ids)} features")
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"type": "FeatureCollection", "features": [got[k] for k in sorted(got)]}, f)
    print(f"  {out}: {len(got)} features")


def raster(url, box, step, out):
    """A class raster on the grid of NAD83 / UTM 17N, nearest neighbour."""
    from osgeo import gdal, osr
    gdal.UseExceptions()
    utm, geo = osr.SpatialReference(), osr.SpatialReference()
    utm.ImportFromEPSG(26917)
    geo.ImportFromEPSG(4326)
    geo.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    to = osr.CoordinateTransformation(geo, utm)
    s, w, n, e = box
    pts = [to.TransformPoint(x, y)[:2] for x in (w, e) for y in (s, n)]
    # the pixels stay where London's first clip had them, whatever the box
    x0, y0 = (g + math.floor((min(p[k] for p in pts) - g) / step) * step for k, g in enumerate(GRID))
    x1, y1 = (g + math.ceil((max(p[k] for p in pts) - g) / step) * step for k, g in enumerate(GRID))
    data = get(url + "/exportImage", {
        "bbox": f"{x0},{y0},{x1},{y1}", "bboxSR": 26917, "imageSR": 26917, "size": f"{int((x1 - x0) / step)},{int((y1 - y0) / step)}",
        "format": "tiff", "interpolation": "RSP_NearestNeighbor", "f": "image"})
    if data[:2] not in (b"II", b"MM"):
        sys.exit(f"{url}: {data[:300]}")
    tmp = out + ".part"
    with open(tmp, "wb") as f:
        f.write(data)
    # its grid written plainly, whatever the server called it
    src = gdal.Open(tmp)
    ds = gdal.Translate(out, src, outputSRS="EPSG:26917", outputBounds=[x0, y1, x1, y0], creationOptions=["COMPRESS=LZW"])
    classes = sorted(set(ds.GetRasterBand(1).ReadAsArray().ravel().tolist()))
    print(f"  {out}: {ds.RasterXSize} x {ds.RasterYSize}, classes {classes}")
    ds = src = None
    os.remove(tmp)


def buildings(zip_, box, out):
    from osgeo import gdal
    gdal.UseExceptions()
    s, w, n, e = box
    # out of the zip first (750 MB, removed after): its spatial index jumps about, and a deflated file cannot
    whole = out + ".whole.gpkg"
    with zipfile.ZipFile(zip_) as z, z.open("ODB_v3_ON_3.gpkg") as src, open(whole, "wb") as dst:
        shutil.copyfileobj(src, dst, 1 << 20)
    ds = gdal.VectorTranslate(out + ".part.gpkg", whole, format="GPKG", spatFilter=[w, s, e, n], spatSRS="EPSG:4326", dstSRS="EPSG:4326", layerName="odb")
    count = ds.GetLayer(0).GetFeatureCount()
    ds = None
    os.remove(whole)
    os.replace(out + ".part.gpkg", out)
    print(f"  {out}: {count} footprints")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("box")
    p.add_argument("out")
    p.add_argument("--odb-zip", required=True)
    p.add_argument("--margin", type=float, default=1500)
    a = p.parse_args()
    s, w, n, e = map(float, a.box.split(","))
    la, lo = a.margin / 111320, a.margin / 111320 / math.cos(math.radians(s))
    box = (s - la, w - lo, n + la, e + lo)
    os.makedirs(a.out, exist_ok=True)
    for name, make in {
        "ohn-waterbody.geojson": lambda f: features(25, box, f),
        "ohn-watercourse.geojson": lambda f: features(26, box, f),
        "olc.tif": lambda f: raster(OLC, box, 15, f),
        "aci.tif": lambda f: raster(ACI, box, 30, f),
        "odb.gpkg": lambda f: buildings(a.odb_zip, box, f),
    }.items():
        f = os.path.join(a.out, name)
        if os.path.exists(f):
            print(f"  {f}: kept")
        else:
            make(f)


if __name__ == "__main__":
    main()
