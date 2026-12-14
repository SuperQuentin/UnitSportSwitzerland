// #2090 (phase 5 of #2066): an area of OpenStreetMap fetched from the Overpass API in the user's browser, for RoadGen's importer
// (tools/RoadGen/Design/Osm/, `importOsm` in tools/RoadGenWasm) to turn into a design. No server of ours: the browser asks
// Overpass directly (it answers with CORS headers). The data is ODbL: whatever shows an imported design shows OSM_ATTRIBUTION
// with its link (docs/notes/tools/osm-odbl-licence.md); the design carries the same text in its `source`.
// Erasable TypeScript only (tools/traffic-web/strip.mjs).

/** A box in WGS84 degrees, as Overpass takes it (south, west, north, east). */
export interface Bbox {
  south: number;
  west: number;
  north: number;
  east: number;
}

export interface OverpassOptions {
  /** `building=*` outlines too (the importer makes box buildings of them). Default true. */
  buildings?: boolean;
  /** Footways, paths, cycleways and tracks too (imported only when the importer is asked for paths). Default false. */
  paths?: boolean;
  /** Seconds Overpass may spend on the query. Default 60. */
  timeoutS?: number;
  /** One endpoint instead of OVERPASS_ENDPOINTS. */
  endpoint?: string;
  signal?: AbortSignal;
}

/** The attribution an imported design must show (ODbL 1.0), and where it links. */
export const OSM_ATTRIBUTION = "© OpenStreetMap contributors";
export const OSM_COPYRIGHT_URL = "https://www.openstreetmap.org/copyright";

/** Public Overpass instances, tried in order when one is busy (429/504) or down. */
export const OVERPASS_ENDPOINTS = [
  "https://overpass-api.de/api/interpreter",
  "https://overpass.private.coffee/api/interpreter",
  "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
];

/** The largest box fetched, km²: Overpass's fair use, and RoadGen in the browser builds a few km² in minutes, not more. */
export const MAX_AREA_KM2 = 4;

/** The box's area in km² (a sphere is close enough to refuse a box too large). */
export function bboxAreaKm2(b: Bbox): number {
  const kmPerDegLat = 111.2;
  const midLat = ((b.south + b.north) / 2) * Math.PI / 180;
  return Math.abs(b.north - b.south) * kmPerDegLat * Math.abs(b.east - b.west) * kmPerDegLat * Math.cos(midLat);
}

/** A box `halfM` metres either way of a point (lat, lon in degrees). */
export function bboxAround(lat: number, lon: number, halfM: number): Bbox {
  const dLat = halfM / 111_200;
  const dLon = halfM / (111_200 * Math.cos(lat * Math.PI / 180));
  return { south: lat - dLat, west: lon - dLon, north: lat + dLat, east: lon + dLon };
}

/** Why a box cannot be fetched, or null when it can. */
export function bboxProblem(b: Bbox): string | null {
  const ok = [b.south, b.west, b.north, b.east].every(Number.isFinite);
  if (!ok) return "the box needs four numbers";
  if (b.south >= b.north || b.west >= b.east) return "south below north, west of east";
  if (b.south < -85 || b.north > 85 || b.west < -180 || b.east > 180) return "the box is off the map";
  const area = bboxAreaKm2(b);
  if (area > MAX_AREA_KM2) return `${area.toFixed(1)} km²: at most ${MAX_AREA_KM2} km² at once`;
  return null;
}

/** The box as Overpass writes it: `south,west,north,east`, 7 decimals (1 cm). */
export function bboxText(b: Bbox): string {
  return [b.south, b.west, b.north, b.east].map(v => v.toFixed(7)).join(",");
}

/**
 * The Overpass QL query for a box: the roads, tram and rail tracks, the signal, crossing and tram-stop nodes, and (optionally)
 * buildings, with every node the ways use, in one set (`out body`: tags on the nodes that have them, no duplicates). The
 * importer reads this shape, or `out geom`, or a .osm file.
 */
export function overpassQuery(b: Bbox, o: OverpassOptions = {}): string {
  const paths = o.paths ?? false;
  const roads = paths
    ? `way[highway]`
    : `way[highway][highway!~"^(footway|path|cycleway|bridleway|steps|track|corridor|elevator|platform|proposed|construction|abandoned|razed)$"]`;
  const lines = [
    `[out:json][timeout:${o.timeoutS ?? 60}][bbox:${bboxText(b)}];`,
    `(`,
    `  ${roads};`,
    `  way[railway~"^(tram|rail|light_rail|narrow_gauge)$"];`,
    ...(o.buildings ?? true ? [`  way[building];`] : []),
    `  node[highway~"^(traffic_signals|crossing|mini_roundabout|stop|give_way)$"];`,
    `  node[railway~"^(tram_stop|tram_crossing|level_crossing|crossing)$"];`,
    `  node[public_transport=stop_position][tram=yes];`,
    `);`,
    `(._;>;);`,
    `out body qt;`,
  ];
  return lines.join("\n");
}

/**
 * The box fetched from Overpass, as the JSON text the importer takes (`importOsm`). Tries each endpoint in turn on a busy or
 * failing one; throws with every endpoint's answer when none gives data.
 */
export async function fetchOverpass(b: Bbox, o: OverpassOptions = {}): Promise<string> {
  const problem = bboxProblem(b);
  if (problem) throw new Error(problem);
  const body = "data=" + encodeURIComponent(overpassQuery(b, o));
  const failures: string[] = [];
  for (const url of o.endpoint ? [o.endpoint] : OVERPASS_ENDPOINTS) {
    try {
      const r = await fetch(url, {
        method: "POST",
        headers: { "Content-Type": "application/x-www-form-urlencoded" },
        body,
        signal: o.signal,
      });
      const text = await r.text();
      if (r.ok && text.trimStart().startsWith("{")) {
        // Overpass reports a query it gave up on (timeout, memory) inside a 200 answer
        const remark = /"remark"\s*:\s*"([^"]*)"/.exec(text.slice(-2000));
        if (remark && /error|timed out|out of memory/i.test(remark[1])) { failures.push(`${url}: ${remark[1]}`); continue; }
        return text;
      }
      failures.push(`${url}: HTTP ${r.status} ${text.slice(0, 120).replace(/\s+/g, " ")}`);
    } catch (e) {
      if (o.signal?.aborted) throw e;
      failures.push(`${url}: ${(e as Error).message}`);
    }
  }
  throw new Error("Overpass gave no data:\n" + failures.join("\n"));
}
