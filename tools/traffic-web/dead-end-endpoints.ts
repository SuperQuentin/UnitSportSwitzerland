// #2228: car traffic endpoints at every dead end of a road design, into a region built from it (`traffic_endpoints.tsv`): a design's
// own endpoints come only with its lit junctions (SignalTestRegion.Endpoints), so a course of unlit junctions had no traffic.
//   node tools/traffic-web/dead-end-endpoints.ts <design.json> <region dir> [--per-minute N]
// Each dead end 20 m in from the road's end: a generator and a destination (a one-way's start only generates, its end only takes),
// every destination shared alike. The game and the JSON export read the file as the test region's.

import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";

interface Road { id: string; points: [number, number][]; oneWay?: string }

const [designPath, outDir] = process.argv.slice(2);
if (!designPath || !outDir) { console.error("usage: node dead-end-endpoints.ts <design.json> <region dir> [--per-minute N]"); process.exit(1); }
const pm = process.argv.indexOf("--per-minute");
const perMinute = pm >= 0 ? Number(process.argv[pm + 1]) : 3;
const design = JSON.parse(readFileSync(designPath, "utf8")) as { area: { origin: [number, number] }; roads: Road[] };
const [ox, oy] = design.area.origin;

const degree = new Map<string, number>();
const key = (p: [number, number]) => `${p[0]},${p[1]}`;
for (const r of design.roads) for (const p of [r.points[0], r.points[r.points.length - 1]]) degree.set(key(p), (degree.get(key(p)) ?? 0) + 1);

const ends: { x: number; y: number; heading: number; generates: boolean; takes: boolean }[] = [];
for (const r of design.roads) {
  const pts = r.points, oneWay = r.oneWay === "yes" || r.oneWay === "1";
  for (const start of [true, false]) {
    const end = start ? pts[0] : pts[pts.length - 1], next = start ? pts[1] : pts[pts.length - 2];
    if (degree.get(key(end)) !== 1) continue;
    const dx = next[0] - end[0], dy = next[1] - end[1], len = Math.hypot(dx, dy);
    ends.push({ x: end[0] + dx / len * 20, y: end[1] + dy / len * 20, heading: Math.atan2(dy, dx), generates: !oneWay || start, takes: !oneWay || !start });
  }
}

const rows = ["id\tmode\te\tn\theading\tgenerates\tdestination\tper_minute\tshares\tjunction\tarm"];
ends.forEach((e, i) => {
  const shares = ends.map((o, j) => (j !== i && o.takes ? `${j + 1}:1` : "")).filter(s => s).join(",");
  rows.push([i + 1, "car", (ox + e.x).toFixed(2), (oy + e.y).toFixed(2), e.heading.toFixed(4), e.generates ? 1 : 0, e.takes ? 1 : 0,
    e.generates ? perMinute : 0, shares, "", ""].join("\t"));
});
writeFileSync(join(outDir, "traffic_endpoints.tsv"), rows.join("\n") + "\n");
console.log(`[dead-end-endpoints] ${ends.length} endpoints -> ${join(outDir, "traffic_endpoints.tsv")}`);
