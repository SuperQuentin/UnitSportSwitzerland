// #2228: car traffic endpoints at every dead end of a road design, into a region built from it (`traffic_endpoints.tsv`): a design's
// own endpoints come only with its lit junctions (SignalTestRegion.Endpoints), so a course of unlit junctions had no traffic.
//   node tools/traffic-web/dead-end-endpoints.ts <design.json> <region dir> [--per-minute N] [--bus-per-minute N]
// Each dead end 20 m in from the road's end: a generator and a destination (a one-way's start only generates, its end only takes),
// every destination shared alike. The game and the JSON export read the file as the test region's.
// (#2292) A road with a bus lane also gets a bus endpoint at each dead end (--bus-per-minute, default 0.5), to the other bus ends.
// Each PXO crossing (a crossing tagged crossing_ref=pxo*) gets a walker endpoint on either kerb, each sending walkers to the other.

import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";

interface Road { id: string; points: [number, number][]; oneWay?: string; stretches?: { busLeft?: string; busRight?: string }[] }

const [designPath, outDir] = process.argv.slice(2);
if (!designPath || !outDir) { console.error("usage: node dead-end-endpoints.ts <design.json> <region dir> [--per-minute N]"); process.exit(1); }
const pm = process.argv.indexOf("--per-minute");
const perMinute = pm >= 0 ? Number(process.argv[pm + 1]) : 3;
const bm = process.argv.indexOf("--bus-per-minute");
const busPerMinute = bm >= 0 ? Number(process.argv[bm + 1]) : 0.5;
interface Crossing { road: string; along: number; tags?: Record<string, string> }
const design = JSON.parse(readFileSync(designPath, "utf8")) as { area: { origin: [number, number] }; roads: Road[]; crossings?: Crossing[] };
const [ox, oy] = design.area.origin;

const degree = new Map<string, number>();
const key = (p: [number, number]) => `${p[0]},${p[1]}`;
for (const r of design.roads) for (const p of [r.points[0], r.points[r.points.length - 1]]) degree.set(key(p), (degree.get(key(p)) ?? 0) + 1);

const ends: { x: number; y: number; heading: number; generates: boolean; takes: boolean; bus: boolean }[] = [];
for (const r of design.roads) {
  const pts = r.points, oneWay = r.oneWay === "yes" || r.oneWay === "1";
  for (const start of [true, false]) {
    const end = start ? pts[0] : pts[pts.length - 1], next = start ? pts[1] : pts[pts.length - 2];
    if (degree.get(key(end)) !== 1) continue;
    const dx = next[0] - end[0], dy = next[1] - end[1], len = Math.hypot(dx, dy);
    const bus = (r.stretches ?? []).some(st => st.busLeft || st.busRight);
    ends.push({ x: end[0] + dx / len * 20, y: end[1] + dy / len * 20, heading: Math.atan2(dy, dx), generates: !oneWay || start, takes: !oneWay || !start, bus });
  }
}

const rows = ["id\tmode\te\tn\theading\tgenerates\tdestination\tper_minute\tshares\tjunction\tarm"];
ends.forEach((e, i) => {
  const shares = ends.map((o, j) => (j !== i && o.takes ? `${j + 1}:1` : "")).filter(s => s).join(",");
  rows.push([i + 1, "car", (ox + e.x).toFixed(2), (oy + e.y).toFixed(2), e.heading.toFixed(4), e.generates ? 1 : 0, e.takes ? 1 : 0,
    e.generates ? perMinute : 0, shares, "", ""].join("\t"));
});
// (#2292) buses at the dead ends of roads with a bus lane, each sending to the others' (a few an hour, as a line's headway)
const busIds = new Map<number, number>();
let next = ends.length;
ends.forEach((e, i) => { if (e.bus) busIds.set(i, ++next); });
ends.forEach((e, i) => {
  if (!e.bus) return;
  const shares = ends.map((o, j) => (j !== i && o.bus && o.takes ? `${busIds.get(j)}:1` : "")).filter(s => s).join(",");
  rows.push([busIds.get(i), "bus", (ox + e.x).toFixed(2), (oy + e.y).toFixed(2), e.heading.toFixed(4), e.generates ? 1 : 0, e.takes ? 1 : 0,
    e.generates ? busPerMinute : 0, shares, "", ""].join("\t"));
});
// the PXOs' walkers: 25 m past it on the sidewalk either side of the road (8 m out), facing the crossing: each walks to it and crosses
let id = next;
for (const c of design.crossings ?? []) {
  if (!(c.tags?.crossing_ref ?? "").startsWith("pxo")) continue;
  const road = design.roads.find(r => r.id === c.road);
  if (!road) continue;
  let left = c.along;
  for (let i = 0; i + 1 < road.points.length; i++) {
    const [a, b] = [road.points[i], road.points[i + 1]];
    const len = Math.hypot(b[0] - a[0], b[1] - a[1]);
    if (left > len && i + 2 < road.points.length) { left -= len; continue; }
    const ux = (b[0] - a[0]) / len, uy = (b[1] - a[1]) / len, x = a[0] + ux * left, y = a[1] + uy * left;
    const sides = [1, -1].map(k => ({ x: x + ux * 25 - uy * 8 * k, y: y + uy * 25 + ux * 8 * k, heading: Math.atan2(-uy, -ux) }));
    sides.forEach((e, k) => rows.push([id + k + 1, "walker", (ox + e.x).toFixed(2), (oy + e.y).toFixed(2), e.heading.toFixed(4), 1, 1,
      perMinute * 2, `${id + 2 - k}:1`, "", ""].join("\t")));
    id += 2;
    break;
  }
}
writeFileSync(join(outDir, "traffic_endpoints.tsv"), rows.join("\n") + "\n");
console.log(`[dead-end-endpoints] ${ends.length} endpoints -> ${join(outDir, "traffic_endpoints.tsv")}`);
