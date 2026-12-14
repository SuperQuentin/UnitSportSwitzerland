// #2090: the OSM import's fixtures, fetched from Overpass with the web app's own query (tools/traffic-web/src/import/overpass.ts)
// and trimmed to what the importer reads: the tags it looks at, the nodes the kept ways use, one element per line, the box as
// "bounds". © OpenStreetMap contributors, ODbL 1.0 (README.md here).
//   node tools/RoadGen/Design/Osm/fixtures/fetch.mjs [name ...]     (Node 23.6+: it imports the TypeScript directly)
//   OVERPASS=https://.../api/interpreter to pick an endpoint (overpass-api.de refuses Node's default user agent with a 406)
//   FROM=DIR trims DIR/<name>.json (an earlier download) instead of fetching; NO_BUILDINGS=name,name leaves their buildings out
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { bboxAround, fetchOverpass } from "../../../../traffic-web/src/import/overpass.ts";

const here = dirname(fileURLToPath(import.meta.url));
export const FIXTURES = {
  "geneva-rive": [46.2010, 6.1535],         // Cours de Rive: signalised junctions, trams 12 and 17
  "zurich-langstrasse": [47.3770, 8.5240],  // Kreis 4: a residential grid, trams on Stauffacherstrasse and Badenerstrasse
  "sion-etoile": [46.2282, 7.3573],         // Carrefour de l'Etoile and its neighbours: roundabouts
  "conthey-a9": [46.2128, 7.2966],          // A9 exit 25 Conthey: motorway, links, the roundabouts at their ends
};
const HALF_M = 500;   // 1 km²

const KEEP = /^(highway|junction|oneway|lanes(:.*)?|turn:lanes(:.*)?|bicycle:lanes(:.*)?|destination(:.*)?|sidewalk(:.*)?|cycleway(:.*)?|width|motorroad|area|footway|service|tunnel|bridge|layer|embedded|embedded_rails|railway|gauge|building|height|building:levels|crossing|crossing:markings|crossing:signals|crossing_ref|traffic_signals:direction|direction|public_transport|tram|name)$/;

function trim(text, b, buildings) {
  const j = JSON.parse(text);
  const tags = t => {
    if (!t) return undefined;
    const o = {};
    for (const [k, v] of Object.entries(t)) if (KEEP.test(k) && (k !== "name" || t.railway || t.public_transport)) o[k] = v;
    return Object.keys(o).length ? o : undefined;
  };
  const all = new Map(j.elements.filter(e => e.type === "node").map(e => [e.id, e]));
  const inBox = id => { const n = all.get(id); return n && n.lat >= b.south && n.lat <= b.north && n.lon >= b.west && n.lon <= b.east; };
  const ways = [];
  for (const e of j.elements.filter(e => e.type === "way")) {
    const t = tags(e.tags);
    if (!t || !(t.highway || t.railway || t.building)) continue;
    if (t.building && !t.highway && !t.railway) {
      // a building whose centre is in the box, whole
      if (!buildings) continue;
      const pts = e.nodes.map(id => all.get(id)).filter(Boolean);
      const lat = pts.reduce((a, n) => a + n.lat, 0) / pts.length, lon = pts.reduce((a, n) => a + n.lon, 0) / pts.length;
      if (lat >= b.south && lat <= b.north && lon >= b.west && lon <= b.east) ways.push({ type: "way", id: e.id, nodes: e.nodes, tags: t });
      continue;
    }
    // a line: its nodes in the box and one either side (the importer cuts at the edge); the nodes between two stays in the
    // box are dropped, which breaks the way there as the cut would
    const keep = e.nodes.map((id, i) => inBox(id) || inBox(e.nodes[i - 1]) || inBox(e.nodes[i + 1]));
    const first = keep.indexOf(true), last = keep.lastIndexOf(true);
    if (first < 0) continue;
    ways.push({ type: "way", id: e.id, nodes: e.nodes.slice(first, last + 1), tags: t, keep: keep.slice(first, last + 1) });
  }
  const used = new Set(ways.flatMap(w => w.nodes.filter((_, i) => !w.keep || w.keep[i])));
  for (const w of ways) delete w.keep;
  const nodes = j.elements.filter(e => e.type === "node").map(e => ({ type: "node", id: e.id, lat: e.lat, lon: e.lon, tags: tags(e.tags) }))
    .filter(n => used.has(n.id) || (n.tags && (n.tags.highway || n.tags.railway || n.tags.public_transport) && inBox(n.id)));
  const head = {
    version: j.version, generator: j.generator, osm3s: j.osm3s,
    bounds: { minlat: b.south, minlon: b.west, maxlat: b.north, maxlon: b.east },
  };
  const lines = [...nodes, ...ways].map(e => JSON.stringify(e));
  const h = JSON.stringify(head);
  return h.slice(0, -1) + `,"elements":[\n` + lines.join(",\n") + "\n]}\n";
}

const names = process.argv.slice(2).length ? process.argv.slice(2) : Object.keys(FIXTURES);
for (const name of names) {
  const [lat, lon] = FIXTURES[name];
  const b = bboxAround(lat, lon, HALF_M);
  const text = process.env.FROM ? readFileSync(join(process.env.FROM, name + ".json"), "utf8") : await fetchOverpass(b, { endpoint: process.env.OVERPASS });
  const out = trim(text, b, !(process.env.NO_BUILDINGS ?? "").split(",").includes(name));
  writeFileSync(join(here, name + ".json"), out);
  console.log(`${name}: ${(text.length / 1024).toFixed(0)} KB from Overpass, ${(out.length / 1024).toFixed(0)} KB kept`);
}
