// #2086: what the editor does to a design, as plain functions on its objects (design.ts). Every edit ends in `settle`, which
// keeps the design the way RoadGen reads junctions:
//   - two roads meet where an end of one lies on a point of the other (RoadDesign.cs), and a signal node must be a road's end
//     (DesignValidator), so a road is cut wherever another road shares one of its inner points, as swissTLM3D cuts its lines;
//   - roads drawn across each other meet: the crossing becomes a point of both, then a cut;
//   - a point dropped on another road's line becomes a point of that road too;
//   - stretches and crossings follow their road's length; a signal whose node is no longer a road's end goes.
// No DOM: the Node check (editor-check.ts) runs these.

import { DEFAULT_ROAD, freshId, type Crossing, type Design, type Pt, type Road, type Stretch } from "./design.ts";
import { alongs, cm, cross, dist, key, length, project, round, same } from "./geom.ts";

/** Two consecutive points closer than this are one (DesignValidator refuses 5 cm). */
export const MIN_STEP = 0.05;
/** A point this close to another road's line is on it (points are kept to the centimetre). */
const ON_LINE = 0.02;
/** A crossing found this close to a point of either road takes that point instead of making a new one. */
const NEAR_POINT = 0.5;
/** The area grows to hold what is drawn, up to RoadGen's limit. */
const MAX_TILES = 64;

export const isRoad = (r: Road) => (r.kind ?? "road") === "road";
export const clone = <T>(v: T): T => structuredClone(v);

// ---- nodes

export interface NodeUse { road: Road; index: number }

/** Every road point at `p` (roads and tracks). */
export function usesAt(d: Design, p: Pt): NodeUse[] {
  const out: NodeUse[] = [];
  for (const road of d.roads) road.points.forEach((q, index) => { if (same(q, p)) out.push({ road, index }); });
  return out;
}

/** Whether `p` is the end of a road (not a track): where a signal may stand. */
export function isRoadEnd(d: Design, p: Pt): boolean {
  return d.roads.some(r => isRoad(r) && r.points.length >= 2 && (same(r.points[0], p) || same(r.points[r.points.length - 1], p)));
}

export function signalAt(d: Design, p: Pt) {
  return d.signals.find(s => same(s.at, p) || (s.nodes ?? []).some(n => same(n, p)));
}

// ---- edits (each returns what it touched, for settle)

/** A new road through `points` (already snapped), with `profile`'s class and tags; returns its id. */
export function addRoad(d: Design, points: Pt[], profile: Partial<Road> = DEFAULT_ROAD): string {
  const id = freshId("R", d.roads.map(r => r.id));
  const { id: _i, points: _p, stretches: _s, ...tags } = profile as Road;
  d.roads.push({ id, points: points.map(p => kept(d, p)), ...clone(tags) });
  settle(d, new Set([id]));
  return id;
}

/** Every point at `from` (all roads meeting there) and the signals on it moved to `to`. Returns the roads it moved. */
export function moveNode(d: Design, from: Pt, to: Pt, settleAfter = true): Set<string> {
  const target = kept(d, to), touched = new Set<string>();
  const before = lengths(d);
  for (const r of d.roads) r.points.forEach((q, i) => { if (same(q, from)) { r.points[i] = target; touched.add(r.id); } });
  for (const s of d.signals) {
    if (same(s.at, from)) s.at = target;
    if (s.nodes) s.nodes = s.nodes.map(n => same(n, from) ? target : n);
  }
  if (settleAfter) settle(d, touched, before);
  return touched;
}

/** A point put into a road after its point `seg`; returns the point as kept. */
export function insertPoint(d: Design, roadId: string, seg: number, p: Pt): Pt {
  const r = road(d, roadId);
  const before = lengths(d);
  const q = kept(d, p);
  r.points.splice(seg + 1, 0, q);
  settle(d, new Set([roadId]), before);
  return q;
}

/** The node at `p` taken out of every road through it: a road left with one point goes, and its crossings. */
export function deleteNode(d: Design, p: Pt) {
  const before = lengths(d);
  const touched = new Set<string>();
  for (const r of d.roads) if (r.points.some(q => same(q, p))) { r.points = r.points.filter(q => !same(q, p)); touched.add(r.id); }
  settle(d, touched, before);
}

export function deleteRoad(d: Design, id: string) {
  d.roads = d.roads.filter(r => r.id !== id);
  settle(d, new Set());
}

/** Lights on the node at `p` (a road's end) on or off; returns whether it has them now. */
export function toggleSignal(d: Design, p: Pt): boolean {
  const s = signalAt(d, p);
  if (s) { d.signals = d.signals.filter(x => x !== s); return false; }
  if (!isRoadEnd(d, p)) return false;
  d.signals.push({ id: freshId("S", d.signals.map(x => x.id)), at: p });
  return true;
}

/** Where a crossing for node `p` on `roadId` goes: at the point itself inside a road, 8 m in from an end (a crossing at a junction's mouth). */
export function crossingAlongFor(r: Road, p: Pt): number {
  const at = alongs(r.points), len = at[at.length - 1];
  const i = r.points.findIndex(q => same(q, p));
  const back = Math.min(8, len / 2);
  if (i === 0) return cm(back);
  if (i === r.points.length - 1) return cm(len - back);
  return cm(at[Math.max(0, i)]);
}

/** The crossing `crossingAlongFor` would put, if there is one on that road within 1 m of it. */
export function crossingFor(d: Design, roadId: string, p: Pt): Crossing | undefined {
  const r = d.roads.find(x => x.id === roadId);
  if (!r) return undefined;
  const along = crossingAlongFor(r, p);
  return d.crossings.find(c => c.road === roadId && Math.abs(c.along - along) < 1);
}

/** A crossing for node `p` on `roadId` on or off; returns it when there is one now. */
export function toggleCrossing(d: Design, roadId: string, p: Pt, kind = "zebra"): Crossing | undefined {
  const there = crossingFor(d, roadId, p);
  if (there) { d.crossings = d.crossings.filter(c => c !== there); return undefined; }
  const c: Crossing = { id: freshId("X", d.crossings.map(x => x.id)), road: roadId, along: crossingAlongFor(road(d, roadId), p), kind };
  d.crossings.push(c);
  return c;
}

/** A stretch added to the road: over its first unmapped stretch of road, else the stretch `split` cut in two at its middle. */
export function addStretch(r: Road, split?: number): number {
  const len = cm(length(r.points));
  const list = r.stretches ??= [];
  if (split !== undefined && list[split]) {
    const s = list[split], mid = cm((s.from + s.to) / 2);
    const second: Stretch = { ...clone(s), from: mid };
    s.to = mid;
    list.splice(split + 1, 0, second);
    return split + 1;
  }
  let from = 0;
  for (let i = 0; i <= list.length; i++) {
    const to = i < list.length ? list[i].from : len;
    if (to - from >= 1) { list.splice(i, 0, { from: cm(from), to: cm(to) }); return i; }
    if (i < list.length) from = list[i].to;
  }
  // no gap: cut the longest in two
  let longest = 0;
  list.forEach((s, i) => { if (s.to - s.from > list[longest].to - list[longest].from) longest = i; });
  return addStretch(r, longest);
}

// ---- settle: the design kept the way RoadGen reads junctions (see the top)

/** Every road's length by id, before an edit (stretches that ran to the old end follow it to the new one). */
export function lengths(d: Design): Map<string, number> {
  return new Map(d.roads.map(r => [r.id, length(r.points)]));
}

/**
 * A point as the design keeps it: an existing road point exactly as it is (a junction is where points are equal, and a loaded
 * design's points need not be on the centimetre), any other to the centimetre.
 */
export function kept(d: Design, p: Pt): Pt {
  for (const r of d.roads) for (const q of r.points) if (same(q, p)) return q;
  return round(p);
}

/**
 * The design kept the way RoadGen reads junctions after an edit of the `touched` roads (see the top). Only those roads, and the
 * roads they meet, are tidied: a loaded design's other roads stay byte for byte as they were, so a rebuild's diff (#2077) sees
 * the edit alone.
 */
export function settle(d: Design, touched: Set<string>, before?: Map<string, number>) {
  for (const r of d.roads) if (touched.has(r.id)) r.points = r.points.filter((p, i, a) => i === 0 || dist(a[i - 1], p) >= MIN_STEP);
  dropShort(d);
  pointsOnLines(d, touched);
  crossings(d, touched);
  cutAtShared(d, touched, before);
  fitAlong(d, touched, before);
  dropOrphans(d);
  growArea(d);
}

function dropShort(d: Design) {
  const gone = new Set(d.roads.filter(r => r.points.length < 2).map(r => r.id));
  if (gone.size === 0) return;
  d.roads = d.roads.filter(r => !gone.has(r.id));
  d.crossings = d.crossings.filter(c => !gone.has(c.road));
}

/** A point of an edited road on another road's line becomes a point of that road (and the other way round). */
function pointsOnLines(d: Design, touched: Set<string>) {
  const roads = d.roads.filter(isRoad);
  for (const a of roads) for (const b of roads) {
    if (a === b || !touched.has(a.id) && !touched.has(b.id)) continue;
    for (const p of a.points) {
      if (b.points.some(q => same(q, p))) continue;
      const hit = project(b.points, p);
      if (hit.d <= ON_LINE && hit.t > 0 && hit.t < 1) { b.points.splice(hit.seg + 1, 0, p); touched.add(b.id); }
    }
  }
}

/** Edited roads drawn across others meet there: the crossing point (or a point of either within 0.5 m) put into both. */
function crossings(d: Design, touched: Set<string>) {
  const roads = d.roads.filter(isRoad);
  for (let guard = 0; guard < 1000; guard++) {
    let found: { a: Road; ai: number; b: Road; bi: number; at: Pt } | null = null;
    search: for (const a of roads) {
      if (!touched.has(a.id)) continue;
      for (const b of roads) {
        if (b === a) continue;
        for (let i = 1; i < a.points.length; i++) for (let j = 1; j < b.points.length; j++) {
          const x = cross(a.points[i - 1], a.points[i], b.points[j - 1], b.points[j]);
          if (!x) continue;
          let at = round(x.at);
          // a crossing at a point they share already, or next to one of their points, is that point
          const near = [a.points[i - 1], a.points[i], b.points[j - 1], b.points[j]].find(q => dist(q, x.at) <= NEAR_POINT);
          if (near) at = near;
          const inA = a.points.some(q => same(q, at)), inB = b.points.some(q => same(q, at));
          if (inA && inB) continue;
          found = { a, ai: i, b, bi: j, at };
          break search;
        }
      }
    }
    if (!found) return;
    const { a, ai, b, bi, at } = found;
    if (!a.points.some(q => same(q, at))) a.points.splice(ai, 0, at);
    if (!b.points.some(q => same(q, at))) b.points.splice(bi, 0, at);
    touched.add(b.id);
  }
}

/** A road cut at every inner point it shares with another road, where an edited road takes part (untouched topology stays). */
function cutAtShared(d: Design, touched: Set<string>, before?: Map<string, number>) {
  for (let guard = 0; guard < 1000; guard++) {
    const at = new Map<string, Road[]>();
    for (const r of d.roads) if (isRoad(r)) for (const p of r.points) {
      const list = at.get(key(p)) ?? [];
      if (!list.includes(r)) list.push(r);
      at.set(key(p), list);
    }
    let cut: { r: Road; i: number } | null = null;
    for (const r of d.roads) {
      if (!isRoad(r)) continue;
      for (let i = 1; i < r.points.length - 1 && !cut; i++) {
        const there = at.get(key(r.points[i]))!;
        if (there.length > 1 && there.some(x => touched.has(x.id))) cut = { r, i };
      }
      if (cut) break;
    }
    if (!cut) return;
    const second = split(d, cut.r, cut.i);
    touched.add(second.id);
    if (before?.has(cut.r.id)) {
      // the old length now spans both pieces: the second's stretches were measured from the first's start
      before.set(second.id, before.get(cut.r.id)! - length(cut.r.points));
      before.set(cut.r.id, length(cut.r.points));
    }
  }
}

/** The road cut in two at its point `i`: the first piece keeps the id, the second gets `<id>.<n>`; stretches and crossings follow. */
export function split(d: Design, r: Road, i: number): Road {
  const base = r.id.replace(/\.\d+$/, "");
  const id = freshId(base + ".", d.roads.map(x => x.id));
  const cutAt = length(r.points.slice(0, i + 1));
  const second: Road = { ...clone(r), id, points: r.points.slice(i) };
  r.points = r.points.slice(0, i + 1);
  if (r.stretches) {
    const all = r.stretches;
    r.stretches = all.filter(s => s.from < cutAt - 0.5).map(s => ({ ...s, to: cm(Math.min(s.to, cutAt)) }));
    second.stretches = all.filter(s => s.to > cutAt + 0.5).map(s => ({ ...clone(s), from: cm(Math.max(0, s.from - cutAt)), to: cm(s.to - cutAt) }));
    if (r.stretches.length === 0) delete r.stretches;
    if (second.stretches.length === 0) delete second.stretches;
  }
  for (const c of d.crossings) if (c.road === r.id && c.along > cutAt) { c.road = id; c.along = cm(c.along - cutAt); }
  d.roads.splice(d.roads.indexOf(r) + 1, 0, second);
  return second;
}

/** Stretches and crossings inside their road: a stretch that ran to the old end runs to the new one, one past the end shrinks or goes. */
function fitAlong(d: Design, touched: Set<string>, before?: Map<string, number>) {
  for (const r of d.roads) {
    if (!touched.has(r.id)) continue;
    const len = cm(length(r.points)), old = before?.get(r.id);
    if (r.stretches) {
      for (const s of r.stretches) {
        if (old !== undefined && Math.abs(s.to - old) <= 0.5) s.to = len;
        if (s.to > len) s.to = len;
      }
      r.stretches = r.stretches.filter(s => s.to - s.from >= 0.5);
      if (r.stretches.length === 0) delete r.stretches;
    }
  }
  const roads = new Map(d.roads.map(r => [r.id, r]));
  d.crossings = d.crossings.filter(c => roads.has(c.road));
  for (const c of d.crossings)
    if (touched.has(c.road)) c.along = Math.max(0, Math.min(cm(length(roads.get(c.road)!.points)), c.along));
}

/** A signal none of whose nodes is a road's end any more goes (its junction was taken apart). */
function dropOrphans(d: Design) {
  d.signals = d.signals.filter(s => (s.nodes ?? [s.at]).some(n => isRoadEnd(d, n)));
}

/** The area grown east and north to hold every point (a point is never west or south of the origin: the input clamps it). */
function growArea(d: Design) {
  let e = 0, n = 0;
  for (const r of d.roads) for (const p of r.points) { e = Math.max(e, p[0]); n = Math.max(n, p[1]); }
  d.area.tilesE = Math.min(MAX_TILES, Math.max(d.area.tilesE, Math.ceil(e / 1000)));
  d.area.tilesN = Math.min(MAX_TILES, Math.max(d.area.tilesN, Math.ceil(n / 1000)));
}

/** A point kept inside what an area may be: not west or south of the origin, not past 64 km. */
export function clampToArea(p: Pt): Pt {
  return [Math.max(0, Math.min(MAX_TILES * 1000, p[0])), Math.max(0, Math.min(MAX_TILES * 1000, p[1]))];
}

export function road(d: Design, id: string): Road {
  const r = d.roads.find(x => x.id === id);
  if (!r) throw new Error(`no road ${id}`);
  return r;
}

// ---- the stale area: what a running rebuild will replace (#2097)

/** How far past what an edit changed a rebuild may change tiles: two roads of the graph out and a margin (#2077's reach). */
export const STALE_MARGIN = 250;

/**
 * The km tiles (design indices "i,j") an edit from `before` to `after` may change, for the plan to grey while RoadGen rebuilds
 * them: every tile within STALE_MARGIN of a changed road (old and new), of a changed signal or tram stop, of a changed
 * crossing's road, within 200 m more of a changed building. "all" when the area, the names or the zones changed (a whole
 * build). A guess at #2077's reach, not its rule: the result's own tiles are drawn fresh when they land.
 */
export function staleTiles(before: Design, after: Design): Set<string> | "all" {
  const frame = (d: Design) => JSON.stringify([d.area, d.ids, d.name, d.label, d.zones]);
  if (frame(before) !== frame(after)) return "all";
  const out = new Set<string>();
  const W = after.area.tilesE, H = after.area.tilesN;
  const near = (x0: number, y0: number, x1: number, y1: number, m: number) => {
    for (let i = Math.max(0, Math.floor((x0 - m) / 1000)); i <= Math.min(W - 1, Math.floor((x1 + m) / 1000)); i++)
      for (let j = Math.max(0, Math.floor((y0 - m) / 1000)); j <= Math.min(H - 1, Math.floor((y1 + m) / 1000)); j++) out.add(i + "," + j);
  };
  const line = (pts: Pt[], m = STALE_MARGIN) => {
    for (let k = 0; k < pts.length; k++) {
      const a = pts[k], b = pts[Math.min(k + 1, pts.length - 1)];
      near(Math.min(a[0], b[0]), Math.min(a[1], b[1]), Math.max(a[0], b[0]), Math.max(a[1], b[1]), m);
    }
  };
  const diff = <T extends { id: string }>(was: T[], now: T[], mark: (x: T, d: Design) => void) => {
    const a = new Map(was.map(x => [x.id, JSON.stringify(x)])), b = new Map(now.map(x => [x.id, JSON.stringify(x)]));
    for (const x of was) if (a.get(x.id) !== b.get(x.id)) mark(x, before);
    for (const x of now) if (a.get(x.id) !== b.get(x.id)) mark(x, after);
  };
  diff(before.roads, after.roads, r => line(r.points));
  diff(before.signals, after.signals, s => line([s.at, ...(s.nodes ?? [])]));
  diff(before.tramStops, after.tramStops, t => line([t.at]));
  diff(before.crossings, after.crossings, (c, d) => { const r = d.roads.find(x => x.id === c.road); if (r) line(r.points); });
  diff(before.buildings, after.buildings, b => near(b.min[0], b.min[1], b.max[0], b.max[1], STALE_MARGIN + 200));
  return out;
}
