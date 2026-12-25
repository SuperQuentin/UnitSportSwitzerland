// #2061, #2086: a built network from above, as the viewer (main.ts) and the editor (editor/) draw it: RoadGen's export
// (region.ts) turned once into canvas paths (bands, caps, areas, kerbs, paint), and the lit lanes and junction paths coloured
// by their signal group's aspect (signals.ts). Plan metres; the canvas transform flips north up (paths are built with -y).

import type { Approach, Area, Pts, Region } from "./region.ts";
import { aspectColour, stateAt } from "./signals.ts";

export interface Layer { fill?: string; stroke?: string; width?: number; dash?: number[]; path: Path2D }
/** `box`: x0, y0, x1, y1 in plan metres, so what is out of view is left out. */
export interface Lit { signal: number; group: number; path: Path2D; width: number; dash?: number[]; box: [number, number, number, number] }
export interface Box { x0: number; y0: number; x1: number; y1: number }

export function poly(p: Path2D, pts: Pts) {
  for (let i = 0; i + 1 < pts.length; i += 2) i === 0 ? p.moveTo(pts[0], -pts[1]) : p.lineTo(pts[i], -pts[i + 1]);
}

/**
 * Triangles into a path that is only filled. No closePath: a fill closes every subpath itself, and Chromium's closePath before
 * each moveTo made the test region's 36k area triangles take 3.4 s instead of 24 ms (#2097).
 */
export function tris(p: Path2D, pts: Pts, idx: number[]) {
  for (let i = 0; i + 2 < idx.length; i += 3) {
    const a = idx[i] * 2, b = idx[i + 1] * 2, c = idx[i + 2] * 2;
    p.moveTo(pts[a], -pts[a + 1]); p.lineTo(pts[b], -pts[b + 1]); p.lineTo(pts[c], -pts[c + 1]);
  }
}

const bandColour: Record<string, string> = {
  carriageway: "#5d6168", carLane: "#5d6168", bikeLane: "#5d6168", hatch: "#5d6168", parking: "#4f5359", tram: "#5d6168",   // (#2113: an explicit section's strips)
  busLane: "#6b5c57",   // (#2181: a bus lane, the asphalt warmed so it reads beside the car lanes)
  island: "#cfccc4", sidewalk: "#cfccc4", path: "#9a7f6e", verge: "#a8c48e", buffer: "#a8c48e",
};
const areaColour: Record<string, string> = {
  island: "#cfccc4", splitterIsland: "#cfccc4", sidewalk: "#cfccc4", pavement: "#5d6168", bikePath: "#9a7f6e",
  grass: "#a8c48e", kerb: "#bdb9b0", parkingPad: "#5d6168", parkingIsland: "#a8c48e",
};

const ISLANDS = new Set(["island", "splitterIsland", "parkingIsland"]);

/** An island's top as the game's IslandBuilder has it: grass, but a mini-roundabout's flush white disc (1) and a paved traffic island (2). */
function islandColour(a: Area): string {
  if (a.type !== "island") return areaColour[a.type];
  return a.variant === 1 ? "#ebebe6" : a.variant === 2 ? areaColour.island : areaColour.grass;
}

/** An area's outline: the edges of only one of its triangles, [x0, y0, x1, y1] each (by place: the triangles do not all share corners). */
export function outline(a: Area): [number, number, number, number][] {
  const edges = new Map<string, [number, number, number, number] | null>();
  const at = (i: number) => `${a.points[i * 2]},${a.points[i * 2 + 1]}`;
  for (let i = 0; i + 2 < a.triangles.length; i += 3) for (let k = 0; k < 3; k++) {
    const p = a.triangles[i + k], q = a.triangles[i + (k + 1) % 3], u = at(p), v = at(q);
    if (u === v) continue;
    const key = u < v ? `${u} ${v}` : `${v} ${u}`;
    edges.set(key, edges.has(key) ? null : [a.points[p * 2], a.points[p * 2 + 1], a.points[q * 2], a.points[q * 2 + 1]]);
  }
  return [...edges.values()].filter(e => e !== null);
}

function rgba(hex: string) {
  const v = parseInt(hex, 16);
  return `rgba(${(v >>> 24) & 255},${(v >>> 16) & 255},${(v >>> 8) & 255},${((v & 255) / 255).toFixed(3)})`;
}

/** The static picture: side bands first, the carriageway over them, caps, areas, tracks, kerbs, then paint by colour and dash. */
export function buildLayers(r: Region): Layer[] {
  const layers: Layer[] = [];
  const byColour = new Map<string, Path2D>();
  const fillOf = (c: string) => { let p = byColour.get(c); if (!p) byColour.set(c, p = new Path2D()); return p; };
  const order = ["verge", "buffer", "sidewalk", "path", "island", "carriageway", "carLane", "busLane", "bikeLane", "hatch", "parking", "tram"];
  for (const kind of order)
    for (const b of r.plan.bands) if (b.kind === kind) poly(fillOf(bandColour[kind] ?? "#5d6168"), b.polygon);   // filled: no closePath (tris)
  for (const c of r.caps) tris(fillOf("#5d6168"), c.points, c.triangles);
  const islands = r.plan.areas.filter(a => ISLANDS.has(a.type));
  for (const a of r.plan.areas) if (!ISLANDS.has(a.type)) tris(fillOf(areaColour[a.type] ?? "#cfccc4"), a.points, a.triangles);
  for (const [fill, path] of byColour) layers.push({ fill, path });
  // #2759: the islands stand on the asphalt: after it (they share the sidewalks' grey, which is filled before it), each behind its kerb
  const tops = new Map<string, Path2D>(), rims = new Path2D();
  for (const a of islands) {
    const top = islandColour(a);
    let p = tops.get(top); if (!p) tops.set(top, p = new Path2D());
    tris(p, a.points, a.triangles);
    if (a.variant !== 1 || a.type !== "island") for (const e of outline(a)) { rims.moveTo(e[0], -e[1]); rims.lineTo(e[2], -e[3]); }
  }
  for (const [fill, path] of tops) layers.push({ fill, path });
  layers.push({ stroke: areaColour.kerb, width: 0.3, path: rims });
  const rail = new Path2D();
  for (const s of r.segments) if (s.class === "railway") poly(rail, s.points);
  layers.push({ stroke: "#6b4f3a", width: 1.5, path: rail });
  const kerb = new Path2D();
  for (const k of r.plan.kerbs) poly(kerb, k.points);
  layers.push({ stroke: "#3c3f44", width: 0.15, path: kerb });
  const paint = new Map<string, Layer>();
  for (const p of r.plan.paint) {
    const colour = rgba(p.rgba);
    if (p.shape === "triangles") {
      const key = "t" + colour;
      let l = paint.get(key); if (!l) paint.set(key, l = { fill: colour, path: new Path2D() });
      tris(l.path, p.points, p.triangles ?? []);
    } else {
      const key = `l${colour}|${p.width}|${p.dash}|${p.gap}`;
      let l = paint.get(key);
      if (!l) paint.set(key, l = { stroke: colour, width: p.width, dash: p.dash > 0 ? [p.dash, p.gap] : undefined, path: new Path2D() });
      poly(l.path, p.points);
    }
  }
  layers.push(...paint.values());
  return layers;
}

/**
 * #2756: where each lane of an approach lies before its stop line: from the line 8 to 25 m back, in plan metres. The heading points
 * out of the junction, so an arriving driver's right is to the left of it; `stop` is the middle of the car lanes (the outermost two),
 * not of the bike lanes beside them. check.ts holds them against the lanes the cars drive.
 */
export function approachBars(a: Approach): { from: [number, number]; to: [number, number] }[] {
  const bx = Math.cos(a.heading), by = Math.sin(a.heading);   // back from the line, out along the arm
  const rx = -by, ry = bx;                                    // the arriving driver's right
  const cars = a.lanes.filter(l => l.kind === "car"), centre = (cars.length ? cars : a.lanes).map(l => l.offset);
  const mid = (Math.min(...centre) + Math.max(...centre)) / 2;
  return a.lanes.map(l => {
    const o = l.offset - mid, len = Math.max(8, Math.min(25, l.fullFrom || 25));
    const x = a.stop[0] + rx * o, y = a.stop[1] + ry * o;
    return { from: [x, y], to: [x + bx * len, y + by * len] };
  });
}

/** The lit pieces: junction paths, approach lanes 25 m back from their stop lines, the walkers' crossings, each on its group. */
export function buildLit(r: Region): Lit[] {
  const lit: Lit[] = [];
  const add = (signal: number, group: number, width: number, points: Pts, dash?: number[]) => {
    const l: Lit = { signal, group, path: new Path2D(), width, dash, box: [Infinity, Infinity, -Infinity, -Infinity] };
    for (let i = 0; i + 1 < points.length; i += 2) {
      l.box[0] = Math.min(l.box[0], points[i]); l.box[2] = Math.max(l.box[2], points[i]);
      l.box[1] = Math.min(l.box[1], points[i + 1]); l.box[3] = Math.max(l.box[3], points[i + 1]);
    }
    poly(l.path, points);
    lit.push(l);
  };
  for (const jp of r.junctionPaths) {
    if (jp.signal < 0 || jp.group < 0) continue;
    const w = jp.kind === "car" ? 0.7 : jp.kind === "tram" ? 0.9 : 0.4;
    add(jp.signal, jp.group, w, jp.points, jp.kind === "bike" || jp.kind === "path" ? [1.2, 0.8] : undefined);
  }
  for (const a of r.approaches) {
    if (a.signal < 0 || a.lanes.length === 0) continue;
    const bars = approachBars(a);
    a.lanes.forEach((lane, i) => {
      const g = lane.groups.through ?? lane.groups.left ?? lane.groups.right ?? -1;
      if (g < 0) return;
      add(a.signal, g, lane.kind === "car" ? 1.6 : 0.8, [...bars[i].from, ...bars[i].to]);
    });
  }
  r.signals.forEach((s, k) => s.conflictLines.forEach(l => {
    if (l.mover === "walker" && l.group >= 0) add(k, l.group, 0.5, l.points, [0.6, 0.6]);
  }));
  return lit;
}

/** The static layers, under a transform already set to `s` pixels per metre (lines stay at least a pixel or so wide). */
export function drawLayers(ctx: CanvasRenderingContext2D, layers: Layer[], s: number) {
  ctx.lineJoin = "round";
  for (const l of layers) {
    if (l.fill) { ctx.fillStyle = l.fill; ctx.fill(l.path); }
    if (l.stroke) {
      ctx.strokeStyle = l.stroke;
      ctx.lineWidth = Math.max(l.width ?? 0.15, 0.8 / s);
      ctx.setLineDash(l.dash ?? []);
      ctx.stroke(l.path);
    }
  }
  ctx.setLineDash([]);
}

/** The lit pieces in `view` at time t; `selected` (a signal index, -1 for none) full strength, the others dimmed. */
export function drawLit(ctx: CanvasRenderingContext2D, region: Region, lit: Lit[], t: number, selected: number, s: number, view: Box) {
  ctx.lineCap = "round";
  for (const l of lit) {
    if (l.box[0] > view.x1 + 2 || l.box[2] < view.x0 - 2 || l.box[1] > view.y1 + 2 || l.box[3] < view.y0 - 2) continue;
    ctx.strokeStyle = aspectColour(stateAt(region.signals[l.signal], l.group, t));
    ctx.globalAlpha = (l.signal === selected || selected < 0 ? 0.95 : 0.55);
    ctx.lineWidth = Math.max(l.width, 1.2 / s);
    ctx.setLineDash(l.dash ?? []);
    ctx.stroke(l.path);
  }
  ctx.globalAlpha = 1;
  ctx.setLineDash([]);
  ctx.lineCap = "butt";
}
