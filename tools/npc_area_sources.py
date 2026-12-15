"""Downloads the official Swiss statistics behind the NPC areas (#2346) and normalises them to the
plain TSV folder that `TerrainPreprocessor --npc-areas --npc-data DIR` reads.

Usage:
    python tools/npc_area_sources.py --out test_output/npc-areas/data [--cache DIR] [--offline]

Output (UTF-8, LF, no BOM, '.' decimals, rows sorted: the same downloads give the same bytes):
    sources.tsv           id title year licence url
    hectares.tsv          e n pop age0_19 age20_29 age65 long_stay new_stay households single_households
                          jobs jobs_farming jobs_industry jobs_hospitality jobs_education
    municipalities.tsv    bfs name canton, then the hectare columns from pop on, for the whole municipality: hardly
                          touched by the small-number rule, so the hectare sums are calibrated on them
    figures.tsv           level code key value year source
    quarters.geojson      BFS quartier boundaries 2024, as published
    quarter_district.tsv  gmdeqnr district_code (Zurich)

Every downloaded file is untrusted data: it is only parsed (csv, xlsx, parquet, json, a zip member read
in memory), never executed or extracted. Downloads are https only, have a timeout and a size cap, send a
generic User-Agent and are cached in --cache (default: <out>/../cache), so a rerun asks nobody.
The small-number rules of BFS (STATPOP < 3 -> 3, STATENT < 4 -> 4) stay in the hectare values.
"""
import argparse
import csv
import io
import json
import os
import re
import ssl
import struct
import sys
import time
import urllib.error
import urllib.request
import zipfile

from swiss_data import SSL_CONTEXT  # same certifi fallback as the other download tools

USER_AGENT = "npc-area-sources/1.0"
TIMEOUT = 120
MB = 1 << 20

BFS_DAM = "https://dam-api.bfs.admin.ch/hub/api/dam/assets/"
GEO = "https://data.geo.admin.ch/"
PX = "https://www.pxweb.bfs.admin.ch/api/v1/en/px-x-1903020100_101/px-x-1903020100_101.px"
SDMX = ("https://disseminate.stats.swiss/rest/data/CH1.LWZ,DF_LWZ_1,1.1.0/8100.._T..A?startPeriod=2000")
PX_QUERY = {
    "query": [
        {"code": "Straftat", "selection": {"filter": "item", "values": ["311.00.T0"]}},
        {"code": "Kanton", "selection": {"filter": "all", "values": ["*"]}},
        {"code": "Jahr", "selection": {"filter": "top", "values": ["1"]}},
    ],
    "response": {"format": "json-stat2"},
}

# id -> (cache file, title, licence, url, size cap in MB). Year: read from the data, see main().
SOURCES = {
    "statpop": ("statpop_ha.parquet", "BFS STATPOP population and households, hectare grid",
                "OPEN-BY: free use, source required",
                GEO + "ch.bfs.statistik-bevoelkerung_haushalte/statistik-bevoelkerung_haushalte_2025/"
                "statistik-bevoelkerung_haushalte_2025_ha_2056.parquet", 40),
    "statpop_gmde": ("statpop_gmde.csv", "BFS STATPOP population, municipalities",
                     "OPEN-BY: free use, source required",
                     GEO + "ch.bfs.statistik-bevoelkerung_haushalte/statistik-bevoelkerung_haushalte_2025/"
                     "statistik-bevoelkerung_haushalte_2025_gmde_2056.csv", 5),
    "statent": ("statent_ha.parquet", "BFS STATENT jobs, hectare grid",
                "OPEN-BY: free use, source required",
                GEO + "ch.bfs.betriebszaehlungen/betriebszaehlungen_2024/"
                "betriebszaehlungen_2024_ha_2056.parquet", 60),
    "statent_gmde": ("statent_gmde.csv", "BFS STATENT jobs, municipalities",
                     "OPEN-BY: free use, source required",
                     GEO + "ch.bfs.betriebszaehlungen/betriebszaehlungen_2024/"
                     "betriebszaehlungen_2024_gmde_2056.csv", 20),
    "bildung": ("bildung_gmde.csv", "BFS highest education 25-64 (modelled), municipalities",
                "OPEN-BY: free use, source required",
                GEO + "ch.bfs.bildungsstand/bildungsstand_2023/bildungsstand_2023_gmde_2056.csv", 5),
    "estv": ("estv_np2023_500.xlsx", "ESTV direct federal tax, natural persons per municipality",
             "UNVERIFIED: no ESTV reuse terms found; the admin.ch legal notice asks written consent to reproduce",
             "https://www.estv.admin.ch/dam/de/sd-web/krlJTZvG3JLA/statistik-dbst-np-gemeinden-2023-500.xlsx", 20),
    "vacancy": ("lwz_gemeinden_ueber5000.xlsx", "BFS vacant dwellings, municipalities over 5000 inhabitants",
                "OPEN-BY: free use, source required", BFS_DAM + "36841153/master", 20),
    "vacancy_ch": ("vacancy_ch.csv", "BFS vacancy rate Switzerland (SDMX DF_LWZ_1)",
                   "OPEN-BY: free use, source required", SDMX, 5),
    "quarters": ("quartier2024.zip", "BFS quartier boundaries of Swiss cities 2024",
                 "OPEN-BY: free use, source required", BFS_DAM + "30487002/master", 30),
    "names": ("themakart2026.zip", "BFS ThemaKart 2026 municipality names",
              "OPEN-BY: free use, source required", BFS_DAM + "36390072/master", 40),
    "pks_ch": ("pks_ch.json", "BFS police-recorded Criminal Code offences by canton",
               "OPEN-BY: free use, source required", PX, 5),
    "pks_zh": ("pks_zh.csv", "Kanton Zuerich police crime statistics by municipality and Stadtkreis",
               "terms_by/terms_open (opendata.swiss): source required",
               "https://daten.statistik.zh.ch/ogd/daten/ressourcen/KTZH_00001202_00003600.csv", 20),
    "pks_bs": ("pks_bs.csv", "Kanton Basel-Stadt police crime statistics",
               "CC BY 4.0: source required",
               "https://data.bs.ch/api/v2/catalog/datasets/100508/exports/csv?use_labels=true", 20),
    "tax_bs": ("tax_bs.csv", "Kanton Basel-Stadt tax statistics by Wohnviertel",
               "terms_by (opendata.swiss): source required",
               "https://data.bs.ch/api/v2/catalog/datasets/100165/exports/csv?use_labels=true", 20),
    "zh_income": ("zh_income.csv", "Stadt Zuerich median taxable income by quartier",
                  "terms_open (opendata.swiss): free use",
                  "https://data.stadt-zuerich.ch/dataset/fd_median_einkommen_quartier_od1003/download/"
                  "WIR100OD1003.csv", 20),
    "zh_rent": ("zh_rent.csv", "Stadt Zuerich rents by quartier",
                "terms_open (opendata.swiss): free use",
                "https://data.stadt-zuerich.ch/dataset/bau_whg_mpe_mietpreis_raum_zizahl_gn_jahr_od5161/"
                "download/BAU516OD5161.csv", 20),
}

CANTONS = "ZH BE LU UR SZ OW NW GL ZG FR SO BS BL SH AR AI SG GR AG TG TI VD VS NE GE JU".split()
LEVELS = ("quarter", "district", "municipality", "canton", "country")
ZURICH, BASEL = 261, 2701
NON_QUARTERS = {"Riehen", "Bettingen", "Kanton Basel-Stadt"}  # rows of the Basel tax table that are no Wohnviertel

JOB_GROUPS = {"farming": range(1, 4), "industry": range(5, 44), "hospitality": range(55, 57), "education": (85,)}
HECTARE_COLS = ("e n pop age0_19 age20_29 age65 long_stay new_stay households single_households jobs "
                "jobs_farming jobs_industry jobs_hospitality jobs_education").split()


class DataError(Exception):
    pass


def need(cond, msg):
    if not cond:
        raise DataError(msg)


# ---------------------------------------------------------------- download

class _HttpsOnly(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        need(newurl.startswith("https://"), f"refusing a redirect to {newurl}")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def fetch(url, cap_mb, post=None):
    need(url.startswith("https://"), f"only https is allowed: {url}")
    headers = {"User-Agent": USER_AGENT, "Accept-Encoding": "identity"}
    if "/rest/data/" in url:
        headers["Accept"] = "application/vnd.sdmx.data+csv"
    data = None
    if post is not None:
        data = json.dumps(post).encode()
        headers["Content-Type"] = "application/json"
    opener = urllib.request.build_opener(_HttpsOnly, urllib.request.HTTPSHandler(context=SSL_CONTEXT))
    last = None
    for attempt in range(4):
        try:
            with opener.open(urllib.request.Request(url, data=data, headers=headers), timeout=TIMEOUT) as r:
                size = int(r.headers.get("Content-Length") or 0)
                need(size <= cap_mb * MB, f"{url}: {size} bytes is over the {cap_mb} MB cap")
                buf = bytearray()
                while True:
                    chunk = r.read(1 << 20)
                    if not chunk:
                        return bytes(buf)
                    buf += chunk
                    need(len(buf) <= cap_mb * MB, f"{url}: over the {cap_mb} MB cap")
        except urllib.error.HTTPError as e:
            last = e
            if e.code not in (429, 500, 502, 503, 504):
                break
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            last = e
        time.sleep(3 * (attempt + 1))
    raise DataError(f"download failed: {url}: {last}")


def get_source(sid, cache, offline):
    name, _, _, url, cap = SOURCES[sid]
    path = os.path.join(cache, name)
    if os.path.isfile(path) and os.path.getsize(path) > 0:
        return path
    need(not offline, f"--offline and {path} is not cached")
    print(f"download {sid}: {url}", flush=True)
    blob = fetch(url, cap, PX_QUERY if sid == "pks_ch" else None)
    need(len(blob) > 0, f"{url}: empty answer")
    os.makedirs(cache, exist_ok=True)
    with open(path + ".part", "wb") as f:
        f.write(blob)
    os.replace(path + ".part", path)
    return path


# ---------------------------------------------------------------- reading

def read_csv(path, delimiter, expected, encoding="utf-8-sig"):
    with open(path, encoding=encoding, newline="") as f:
        rd = csv.DictReader(f, delimiter=delimiter)
        missing = [c for c in expected if c not in (rd.fieldnames or [])]
        need(not missing, f"{os.path.basename(path)}: columns missing {missing}, has {rd.fieldnames}")
        return list(rd)


def number(v):
    """int or float for a published number, None for '', '-' and other suppressed cells."""
    if isinstance(v, bool):
        return None
    if isinstance(v, (int, float)):
        return v
    s = str(v).strip().replace(" ", "")
    try:
        return int(s)
    except ValueError:
        try:
            return float(s)
        except ValueError:
            return None


def fmt(v):
    if isinstance(v, int):
        return str(v)
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return s if s not in ("", "-0") else "0"


def clean(s):
    return re.sub(r"\s+", " ", str(s)).strip()


def zip_member(path, suffix, cap_mb=20):
    with zipfile.ZipFile(path) as z:
        hits = [i for i in z.infolist() if i.filename.endswith(suffix) and not i.is_dir()]
        need(len(hits) == 1, f"{path}: expected one member ending {suffix}, found {len(hits)}")
        need(hits[0].file_size <= cap_mb * MB, f"{path}: {hits[0].filename} is too big")
        return z.read(hits[0])


def read_dbf(blob):
    n, header_len, rec_len = struct.unpack("<xxxxIHH", blob[:12])
    fields, o = [], 32
    while blob[o] != 0x0D:
        fields.append((blob[o:o + 11].split(b"\0")[0].decode(), blob[o + 16]))
        o += 32
    rows = []
    for i in range(n):
        rec = blob[header_len + i * rec_len:header_len + (i + 1) * rec_len]
        p, row = 1, {}
        for name, width in fields:
            row[name] = rec[p:p + width].decode("utf-8").strip()
            p += width
        rows.append(row)
    return rows


# ---------------------------------------------------------------- the pieces

def pop_values(get):
    """The eight STATPOP columns of hectares.tsv from one source row."""
    def band(*numbers):
        return sum(get(f"BB{s}{b:02d}") for s in "MW" for b in numbers)
    return [get("BBTOT"), band(1, 2, 3, 4), band(5, 6), band(*range(14, 20)), get("BB44") + get("BB45"), get("BB41"),
            get("HPTOT"), get("HP01")]


def read_municipalities(paths):
    """bfs -> [name, canton, the hectare columns from pop on], names from ThemaKart 2026 else ESTV, canton from ESTV."""
    pop = {}
    for r in read_csv(paths["statpop_gmde"], ";", ["GDENR", "BBTOT", "BBM19", "BBW19", "BB41", "BB45", "HPTOT", "HP01"]):
        need(int(r["GDENR"]) not in pop, f"duplicate municipality {r['GDENR']}")
        pop[int(r["GDENR"])] = pop_values(lambda c: int(r[c] or 0))
    need(2000 <= len(pop) <= 2300, f"{len(pop)} municipalities in STATPOP")
    jobs = {}
    for r in read_csv(paths["statent_gmde"], ";", ["GDENR", "B08EMPT", "B0801EMP", "B0885EMP"]):
        jobs[int(r["GDENR"])] = [int(r["B08EMPT"] or 0)] + [
            sum(int(r.get(f"B08{d:02d}EMP") or 0) for d in g) for g in JOB_GROUPS.values()]

    estv = read_estv(paths["estv"])
    tk = {int(r["id"]): r["name"] for r in read_dbf(zip_member(paths["names"], "K4polg20260101gf_ch2007Poly.dbf"))}
    need(len(tk) > 2000, "ThemaKart names")

    known = sorted(estv["canton"])
    cantons, inferred = {}, []
    for b in sorted(pop):
        if b in estv["canton"]:
            cantons[b] = estv["canton"][b]
            continue
        # a municipality new since the tax year: numbers run in one block per canton and new ones
        # extend the end of a block, so the next lower known number gives the canton
        lo = [k for k in known if k < b]
        hi = [k for k in known if k > b]
        need(lo and (not hi or estv["canton"][hi[0]] >= estv["canton"][lo[-1]]),
             f"cannot place the canton of municipality {b}")
        inferred.append(b)
        cantons[b] = estv["canton"][lo[-1]]
    out = {}
    for b in sorted(pop):
        name = tk.get(b) or estv["name"].get(b)
        need(name, f"no name for municipality {b}")
        out[b] = [clean(name), CANTONS[cantons[b] - 1], *pop[b], *jobs.get(b, [0] * 5)]
    print(f"canton inferred from the neighbouring BFS number for {inferred}")
    return out


def read_estv(path):
    import openpyxl
    wb = openpyxl.load_workbook(path, read_only=True, data_only=True)
    sheets = {}
    for sheet, title in (("521", "Anzahl steuerpflichtige"), ("522", "Reines Einkommen")):
        rows = list(wb[sheet].iter_rows(values_only=True))
        need(title in str(rows[0][4]), f"ESTV sheet {sheet}: title is {rows[0][4]!r}, expected {title}")
        head = rows[2]
        need(head[2] == "Gemeinde ID" and head[3].startswith("Gemeinde") and str(head[-1]).startswith("Total"),
             f"ESTV sheet {sheet}: unexpected header {head}")
        sheets[sheet] = rows[3:]
    year = int(re.search(r"Steuerperiode: (\d{4})", rows[0][0]).group(1))
    canton, name, total = {}, {}, {}
    cur = None
    for r521, r522 in zip(sheets["521"], sheets["522"]):
        need(r521[2] == r522[2], "ESTV sheets 521 and 522 are not in the same order")
        if isinstance(r521[0], int):
            cur = r521[0]
        if not isinstance(r521[2], int) or r521[2] >= 9000:
            continue  # blank and total rows
        canton[r521[2]] = cur
        name[r521[2]] = r521[3]
        n, s = number(r521[-1]), number(r522[-1])
        if n and s:
            total[r521[2]] = (s, n)
    need(2000 <= len(canton) <= 2300 and 1 <= max(canton.values()) <= 26, "ESTV municipality list")
    return {"canton": canton, "name": name, "total": total, "year": year}


def read_hectares(paths):
    import pyarrow.parquet as pq
    pop_cols = (["E_KOORD", "N_KOORD", "NOLOC", "BBTOT", "BB41", "BB44", "BB45", "HPTOT", "HP01", "ERHJAHR"]
                + [f"BB{s}{b:02d}" for s in "MW" for b in range(1, 20)])
    t = pq.read_table(paths["statpop"], columns=pop_cols).to_pydict()
    n = len(t["E_KOORD"])
    need(300_000 < n < 400_000, f"STATPOP hectares: {n} rows")
    year_pop = max(t["ERHJAHR"])
    cells = {}

    for i in range(n):
        if not t["NOLOC"][i]:
            cells[(t["E_KOORD"][i], t["N_KOORD"][i])] = pop_values(lambda c: t[c][i] or 0) + [0] * 5
    total_pop = sum(v[0] for v in cells.values())
    need(8_500_000 < total_pop < 9_800_000, f"STATPOP hectare population {total_pop}")

    names = pq.ParquetFile(paths["statent"]).schema.names
    div = {int(m.group(1)): m.group(0) for c in names if (m := re.fullmatch(r"B08(\d\d)EMP", c))}
    for d in (1, 2, 3, 55, 56, 85):
        need(d in div, f"STATENT: no column for NOGA {d:02d} ({sorted(div)[:5]}...)")
    jcols = ["E_KOORD", "N_KOORD", "NOLOC", "B08EMPT", "ERHJAHR"] + sorted({div[d] for g in JOB_GROUPS.values()
                                                                           for d in g if d in div})
    j = pq.read_table(paths["statent"], columns=jcols).to_pydict()
    m = len(j["E_KOORD"])
    need(150_000 < m < 300_000, f"STATENT hectares: {m} rows")
    year_jobs = max(j["ERHJAHR"])
    total_jobs = 0
    for i in range(m):
        if j["NOLOC"][i]:
            continue
        key = (j["E_KOORD"][i], j["N_KOORD"][i])
        row = cells.setdefault(key, [0] * 13)
        row[8] = j["B08EMPT"][i] or 0
        total_jobs += row[8]
        for g, (name, rng) in enumerate(JOB_GROUPS.items()):
            row[9 + g] = sum((j[div[d]][i] or 0) for d in rng if d in div)
    need(4_500_000 < total_jobs < 7_000_000, f"STATENT hectare jobs {total_jobs}")
    return cells, year_pop, year_jobs, total_pop, total_jobs


def read_quarters(path):
    blob = zip_member(path, "/json/quart24.geojson")
    gj = json.loads(blob)
    need(len(gj["features"]) == 251, f"{len(gj['features'])} quartier polygons, expected 251")
    by_city = {}
    for f in gj["features"]:
        p = f["properties"]
        by_city.setdefault(int(p["GMDE"]), {})[p["NAME"]] = (int(p["GMDEQNR"]), int(p["NR"]))
    need(len(by_city[ZURICH]) == 34 and len(by_city[BASEL]) == 19, "Zurich/Basel quartier lists")
    return blob, by_city


class Figures:
    def __init__(self):
        self.rows = {}

    def add(self, level, code, key, value, year, source):
        k = (level, str(code), key)
        need(k not in self.rows, f"duplicate figure {k}")
        self.rows[k] = (fmt(value), year, source)

    def count(self, key=None):
        return sum(1 for k in self.rows if key is None or k[2] == key)

    def lines(self):
        for (level, code, key), (v, year, src) in sorted(
                self.rows.items(), key=lambda kv: (LEVELS.index(kv[0][0]), kv[0][1], kv[0][2])):
            yield "\t".join((level, code, key, v, str(year), src))


def match_quarter(quarters, city, name, nr=None):
    need(name in quarters[city], f"quartier {name!r} is not in the BFS list of city {city}")
    gmdeqnr, bfs_nr = quarters[city][name]
    need(nr is None or nr == bfs_nr, f"quartier {name!r}: number {nr} but BFS has {bfs_nr}")
    return gmdeqnr


def build_figures(paths, munis, quarters, estv, notes):
    fig = Figures()
    known = set(munis)

    # tertiary education
    rows = read_csv(paths["bildung"], ";", ["ERHJAHR", "GDENR", "BBTOT25_64", "TERTIARY"], encoding="cp1252")
    for r in rows:
        b, v = int(r["GDENR"]), number(r["TERTIARY"])
        if b in known and v is not None:
            fig.add("municipality", b, "tertiary_share", v, int(r["ERHJAHR"]), "bildung")

    # net income per taxpayer
    tot_s = tot_n = 0
    for b, (s, n) in estv["total"].items():
        if b in known:
            fig.add("municipality", b, "net_income_mean", round(s / n), estv["year"], "estv")
            tot_s += s
            tot_n += n
    fig.add("country", "CH", "net_income_mean", round(tot_s / tot_n), estv["year"], "estv")
    notes["estv_without_income"] = len([b for b in known if b not in estv["total"]])
    rows = read_csv(paths["tax_bs"], ";", ["Steuerjahr", "Wohnviertel Name", "Reineinkommen Mittelwert",
                                           "Wohnviertel"])
    year = max(int(r["Steuerjahr"]) for r in rows)
    for r in rows:
        if int(r["Steuerjahr"]) == year and r["Wohnviertel Name"] not in NON_QUARTERS:
            q = match_quarter(quarters, BASEL, r["Wohnviertel Name"], int(r["Wohnviertel"]))
            v = number(r["Reineinkommen Mittelwert"])
            if v is not None:
                fig.add("quarter", q, "net_income_mean", v, year, "tax_bs")

    # Zurich median taxable income, basic tariff, in 1000 CHF in the file
    rows = read_csv(paths["zh_income"], ",", ["StichtagDatJahr", "QuarSort", "QuarLang", "SteuerTarifLang",
                                              "SteuerEinkommen_p50"])
    year = max(int(r["StichtagDatJahr"]) for r in rows)
    for r in rows:
        if int(r["StichtagDatJahr"]) == year and r["SteuerTarifLang"] == "Grundtarif":
            q = match_quarter(quarters, ZURICH, r["QuarLang"], int(r["QuarSort"]))
            v = number(r["SteuerEinkommen_p50"])
            if v is not None:
                fig.add("quarter", q, "taxable_income_median_basic", round(v * 1000), year, "zh_income")

    # offences per 1000 inhabitants
    px = json.load(open(paths["pks_ch"], encoding="utf-8"))
    ids, sizes = px["id"], px["size"]
    need(ids[1] == "Kanton" and all(s == 1 for i, s in enumerate(sizes) if i != 1), f"PX layout {ids} {sizes}")
    pyear = int(next(iter(px["dimension"]["Jahr"]["category"]["index"])))
    px_total = {}
    for code, pos in px["dimension"]["Kanton"]["category"]["index"].items():
        if px["value"][pos] is not None:
            px_total[code] = px["value"][pos]
    canton_pop = {}
    for _, c, p, *_ in munis.values():
        canton_pop[c] = canton_pop.get(c, 0) + p
    for code, n in px_total.items():
        if code == "8100":
            fig.add("country", "CH", "offences_per_1000", n * 1000 / sum(canton_pop.values()), pyear, "pks_ch")
        else:
            c = CANTONS[int(code) - 1]
            fig.add("canton", c, "offences_per_1000", n * 1000 / canton_pop[c], pyear, "pks_ch")
    notes["px_zh_total"], notes["px_year"] = px_total["1"], pyear

    zh = read_csv(paths["pks_zh"], ",", ["Ausgangsjahr", "Gemeinde_BFS_Nr", "Stadtkreis_BFS_Nr", "Stadtkreis_Name",
                                         "Gesetz_Abk", "Haupttitel", "Straftaten_total", "Einwohner",
                                         "Häufigkeitszahl"])
    zyear = max(int(r["Ausgangsjahr"]) for r in zh)
    groups = {}
    for r in zh:
        if int(r["Ausgangsjahr"]) == zyear and r["Gesetz_Abk"] == "StGB":
            groups.setdefault((int(r["Gemeinde_BFS_Nr"]), r["Stadtkreis_BFS_Nr"], r["Stadtkreis_Name"]),
                              []).append(r)
    city_n = city_pop = 0
    zh_n = zh_pop = 0
    for (b, kreis_nr, kreis_name), rs in sorted(groups.items()):
        # the five Haupttitel partition the Criminal Code: five rows, one Einwohner, no extra total row
        need(len(rs) == 5 and len({x["Haupttitel"] for x in rs}) == 5, f"ZH PKS {b} {kreis_name}: {len(rs)} StGB rows")
        need(len({x["Einwohner"] for x in rs}) == 1, f"ZH PKS {b} {kreis_name}: Einwohner differ")
        n, pop = sum(int(x["Straftaten_total"]) for x in rs), int(rs[0]["Einwohner"])
        for x in rs:
            hz = number(x["Häufigkeitszahl"])
            need(hz is None or abs(hz - int(x["Straftaten_total"]) * 1000 / pop) <= 0.06,
                 f"ZH PKS {b} {kreis_name}: Haeufigkeitszahl does not fit the counts")
        need(b in known, f"ZH PKS municipality {b} is not a known municipality")
        zh_n += n
        zh_pop += pop
        if b == ZURICH:
            city_n += n
            city_pop += pop
            if kreis_nr:
                kreis = int(kreis_name.split()[-1])
                fig.add("district", f"{b}:{kreis}", "offences_per_1000", n * 1000 / pop, zyear, "pks_zh")
        else:
            fig.add("municipality", b, "offences_per_1000", n * 1000 / pop, zyear, "pks_zh")
    need(city_pop > 0, "no Zurich rows in the ZH PKS file")
    fig.add("municipality", ZURICH, "offences_per_1000", city_n * 1000 / city_pop, zyear, "pks_zh")
    notes["zh_pks"] = (zyear, city_n, city_pop, zh_n, zh_pop)

    # Basel-Stadt: the three municipalities + the unknown remainder add up to the canton total
    by_name = {v[0]: b for b, v in munis.items() if v[1] == "BS"}
    rows = read_csv(paths["pks_bs"], ";", ["Jahr", "Gemeinde", "Gesetztitel kurz", "Sortierung Straftat",
                                           "Total Straftaten"])
    byear = max(int(r["Jahr"]) for r in rows)
    tot = {r["Gemeinde"]: int(r["Total Straftaten"]) for r in rows
           if int(r["Jahr"]) == byear and r["Gesetztitel kurz"] == "StGB" and r["Sortierung Straftat"] == "900"}
    parts = sum(v for k, v in tot.items() if k != "Kanton Basel-Stadt")
    need(parts == tot["Kanton Basel-Stadt"], f"Basel parts {parts} != canton {tot['Kanton Basel-Stadt']}")
    for name, n in tot.items():
        if name in ("Kanton Basel-Stadt", "Gemeinde unbekannt"):
            continue
        need(name in by_name, f"Basel municipality {name!r} is not in municipalities.tsv")
        fig.add("municipality", by_name[name], "offences_per_1000", n * 1000 / munis[by_name[name]][2],
                byear, "pks_bs")
    notes["basel_total"] = tot["Kanton Basel-Stadt"]

    # vacancy
    import openpyxl
    wb = openpyxl.load_workbook(paths["vacancy"], read_only=True, data_only=True)
    sheets = {int(m.group(1)): n for n in wb.sheetnames if (m := re.match(r"(\d{4}) \(", n))}
    latest = max(sheets)
    skipped = 0
    for year, key in ((latest, "vacancy_rate"), (latest - 5, "vacancy_rate_before")):
        need(year in sheets, f"vacancy workbook has no sheet for {year}")
        rows = list(wb[sheets[year]].iter_rows(values_only=True))
        need(f"1. Juni {year}" in str(rows[0][0]), f"vacancy sheet {year}: title {rows[0][0]!r}")
        seen = 0
        for r in rows:
            c = [x for x in r if x is not None]
            if len(c) == 15 and isinstance(c[0], int) and isinstance(c[1], str):
                seen += 1
                stock, total, rate = number(c[2]), number(c[9]), number(c[14])
                need(stock and total is not None and abs(rate - total * 100 / stock) <= 0.011,
                     f"vacancy {year} municipality {c[0]}: rate {rate} does not fit {total}/{stock}")
                if c[0] in known:
                    fig.add("municipality", c[0], key, rate, year, "vacancy")
                elif key == "vacancy_rate":
                    skipped += 1
        need(300 < seen < 600, f"vacancy sheet {year}: {seen} municipalities")
    notes["vacancy_unknown_bfs"] = skipped
    rows = read_csv(paths["vacancy_ch"], ",", ["GR_KT_GDE", "WOHN_ANZAHL", "LEERWOHN_TYP", "MEASURE_DIMENSION", "TIME_PERIOD", "OBS_VALUE"])
    rate = {int(r["TIME_PERIOD"]): float(r["OBS_VALUE"]) for r in rows
            if r["GR_KT_GDE"] == "8100" and r["MEASURE_DIMENSION"] == "RATE"
            and r["WOHN_ANZAHL"] == "_T" and r["LEERWOHN_TYP"] == "_T"}
    need(latest in rate and latest - 5 in rate, f"SDMX vacancy: years {sorted(rate)}")
    fig.add("country", "CH", "vacancy_rate", rate[latest], latest, "vacancy_ch")
    fig.add("country", "CH", "vacancy_rate_before", rate[latest - 5], latest - 5, "vacancy_ch")

    # Zurich rents: 3 rooms, net, flats, for-profit landlords (the file has no all-landlords row)
    rows = read_csv(paths["zh_rent"], ",", ["StichtagDatJahr", "RaumeinheitLang", "GliederungSort", "GliederungLang",
                                            "ZimmerLang", "GemeinnuetzigLang", "EinheitLang", "PreisartLang",
                                            "qu50"])
    years = sorted({int(r["StichtagDatJahr"]) for r in rows})
    ryear, rbefore = years[-1], years[-1] - 4
    need(rbefore in years, f"rent years {years}")
    quarter_names = set()
    for r in rows:
        if (r["RaumeinheitLang"] in ("Stadtquartiere", "Statistische Quartiere") and r["ZimmerLang"] == "3 Zimmer"
                and r["GemeinnuetzigLang"] == "Nicht gemeinnützig" and r["EinheitLang"] == "Wohnung"
                and r["PreisartLang"] == "netto" and r["GliederungLang"] != "Ganze Stadt"
                and not re.search(r"\(Kreis \d+\)$", r["GliederungLang"])  # several quartiers in one unit
                and int(r["StichtagDatJahr"]) in (ryear, rbefore)):
            q = match_quarter(quarters, ZURICH, r["GliederungLang"], int(r["GliederungSort"]))
            v = number(r["qu50"])
            if v is not None:
                y = int(r["StichtagDatJahr"])
                fig.add("quarter", q, "rent_median" if y == ryear else "rent_median_before", v, y, "zh_rent")
                quarter_names.add(r["GliederungLang"])
    notes["rent_quarters"] = len(quarter_names)
    return fig


# ---------------------------------------------------------------- output

def write_tsv(path, header, rows):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        f.write("\t".join(header) + "\n")
        for r in rows:
            f.write(r + "\n" if isinstance(r, str) else "\t".join(map(str, r)) + "\n")
    os.replace(tmp, path)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", required=True, help="the data folder to write")
    ap.add_argument("--cache", help="download cache (default: <out>/../cache)")
    ap.add_argument("--offline", action="store_true", help="never download; fail when a file is not cached")
    a = ap.parse_args()
    out = os.path.abspath(a.out)
    cache = os.path.abspath(a.cache or os.path.join(out, "..", "cache"))
    os.makedirs(out, exist_ok=True)
    started = time.time()
    paths = {sid: get_source(sid, cache, a.offline) for sid in SOURCES}

    munis = read_municipalities(paths)
    cells, year_pop, year_jobs, total_pop, total_jobs = read_hectares(paths)
    quarters_blob, quarters = read_quarters(paths["quarters"])
    estv = read_estv(paths["estv"])
    notes = {}
    fig = build_figures(paths, munis, quarters, estv, notes)

    write_tsv(os.path.join(out, "hectares.tsv"), HECTARE_COLS,
              (f"{e}\t{n}\t" + "\t".join(map(str, v)) for (e, n), v in sorted(cells.items())))
    write_tsv(os.path.join(out, "municipalities.tsv"), ["bfs", "name", "canton"] + HECTARE_COLS[2:],
              ((b, *v) for b, v in sorted(munis.items())))
    write_tsv(os.path.join(out, "figures.tsv"), "level code key value year source".split(), fig.lines())
    with open(os.path.join(out, "quarters.geojson"), "wb") as f:
        f.write(quarters_blob)
    write_tsv(os.path.join(out, "quarter_district.tsv"), ["gmdeqnr", "district_code"],
              sorted((q, f"{ZURICH}:{nr // 10}") for q, nr in quarters[ZURICH].values()))
    years = {"statpop": year_pop, "statpop_gmde": year_pop, "statent": year_jobs, "statent_gmde": year_jobs,
             "estv": estv["year"], "quarters": 2024, "names": 2026}
    latest = {}
    for (level, code, key), (v, y, src) in fig.rows.items():
        latest[src] = max(latest.get(src, 0), y)
    write_tsv(os.path.join(out, "sources.tsv"), "id title year licence url".split(),
              ((sid, s[1], years.get(sid) or latest.get(sid, ""), s[2], s[3]) for sid, s in sorted(SOURCES.items())))

    print(f"municipalities {len(munis)}, hectares {len(cells)} (pop {total_pop}, jobs {total_jobs}), "
          f"figures {fig.count()}, quartier polygons {sum(len(v) for v in quarters.values())}")
    for level in LEVELS:
        print(f"  figures at {level}: {sum(1 for k in fig.rows if k[0] == level)}")
    print("  notes:", json.dumps(notes, sort_keys=True))
    print(f"{time.time() - started:.1f} s")


if __name__ == "__main__":
    try:
        main()
    except DataError as e:
        sys.exit(f"error: {e}")
