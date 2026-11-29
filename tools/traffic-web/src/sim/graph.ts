// #2085: the lane graph the simulation drives on, from the export's carGraph (tools/RoadGen/Export/JsonWriter.CarGraph.cs): each
// lane's points and arcs, the speed its curves allow, where a car may change to the lane beside it, the conflict zones between
// junction lanes, the endpoints snapped onto lanes, and per destination the time to it from every lane (a car goes down that slope).
// No DOM: runs in node (check) and in the page.

import type { CarLane, Endpoint, Region, Signal } from "../region.ts";

/** A car's length and width (m), and the half width two lanes must keep apart for cars side by side. */
export const CAR_LENGTH = 4.5;
export const CAR_WIDTH = 1.8;
/** Two lanes this far apart (centre to centre, m) take cars side by side: closer, a car may not be beside another there. */
export const SIDE_BY_SIDE = 2.3;
/** The sideways acceleration a driver accepts in a curve (m/s^2). */
const LATERAL = 2.0;
/** What a lane change costs a route (s), so a car changes only for a reason. */
export const CHANGE_COST = 6;
/** A route key counts lane changes in this unit before seconds: fewer changes always win (a car changes early, not on the last metres). */
export const CHANGE_KEY = 10000;
export const changesOf = (key: number) => Math.floor(key / CHANGE_KEY);

export interface Zone {
  /** the pair's id (one per two junction lanes that meet) */
  id: number;
  other: number;
  at: number; out: number; otherAt: number; otherOut: number;
  /** this lane's cars give way to the other's */
  yields: boolean;
}

export interface Lane {
  id: number;
  src: CarLane;
  kind: "road" | "path" | "link";
  junction: boolean;
  /** x, y interleaved, in its travel direction */
  pts: Float64Array;
  cum: Float64Array;
  length: number;
  openFrom: number; openTo: number;
  /** the limit, m/s */
  limit: number;
  /** per point: the speed its curve allows (m/s), at most the limit */
  vmax: Float64Array;
  left: number; right: number;
  next: number[];
  prev: number[];
  stop: { at: number; signal: number } | null;
  signal: number; group: number; move: number; giveWay: boolean;
  zones: Zone[];
  /** per neighbour side: m along this lane where its car may change to that lane ([from, to] pairs) */
  changeLeft: number[]; changeRight: number[];
}

export interface Spot { lane: number; arc: number }

export interface Generator {
  endpoint: Endpoint;
  /** the lanes cars start on (rightmost first) and how far along each */
  spots: Spot[];
  perSecond: number;
  /** destinations (indices into Graph.destinations) and their weights */
  shares: { dest: number; weight: number }[];
}

export interface Destination {
  endpoint: Endpoint;
  spots: Spot[];
  /**
   * per lane: the way from its start to the destination as CHANGE_KEY x the lane changes it needs + its seconds (fewest changes first;
   * Infinity: no way); `changesOf` reads the changes.
   */
  cost: Float64Array;
}

export interface Graph {
  region: Region;
  lanes: Lane[];
  signals: Signal[];
  generators: Generator[];
  destinations: Destination[];
  zoneCount: number;
  /** endpoints that snapped onto no lane (ids) */
  unsnapped: number[];
}

// ---- geometry ----

export function pointAt(lane: Lane, s: number): { x: number; y: number; dx: number; dy: number } {
  const n = lane.cum.length, p = lane.pts, c = lane.cum;
  let i: number;
  if (s <= 0) i = 0;
  else if (s >= lane.length) i = n - 2;
  else {
    let lo = 0, hi = n - 1;
    while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (c[mid] <= s) lo = mid; else hi = mid; }
    i = lo;
  }
  const span = c[i + 1] - c[i];
  const t = span > 1e-9 ? Math.min(1, Math.max(0, (s - c[i]) / span)) : 0;
  const dx = p[i * 2 + 2] - p[i * 2], dy = p[i * 2 + 3] - p[i * 2 + 1];
  const len = Math.hypot(dx, dy) || 1;
  return { x: p[i * 2] + dx * t, y: p[i * 2 + 1] + dy * t, dx: dx / len, dy: dy / len };
}

/** The arc on `lane` nearest (x, y) and the distance to it. */
export function project(lane: Lane, x: number, y: number): { arc: number; dist: number } {
  const p = lane.pts;
  let best = Infinity, arc = 0;
  for (let i = 0; i + 1 < lane.cum.length; i++) {
    const ax = p[i * 2], ay = p[i * 2 + 1], dx = p[i * 2 + 2] - ax, dy = p[i * 2 + 3] - ay;
    const l2 = dx * dx + dy * dy;
    const t = l2 > 1e-12 ? Math.min(1, Math.max(0, ((x - ax) * dx + (y - ay) * dy) / l2)) : 0;
    const ex = ax + dx * t - x, ey = ay + dy * t - y, d = ex * ex + ey * ey;
    if (d < best) { best = d; arc = lane.cum[i] + Math.sqrt(l2) * t; }
  }
  return { arc, dist: Math.sqrt(best) };
}

/** The speed the lane's curve allows at arc s (m/s). */
export function vmaxAt(lane: Lane, s: number): number {
  const c = lane.cum;
  let lo = 0, hi = c.length - 1;
  while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (c[mid] <= s) lo = mid; else hi = mid; }
  return Math.min(lane.vmax[lo], lane.vmax[hi]);
}

// ---- building ----

function makeLane(id: number, src: CarLane): Lane {
  const n = src.points.length / 2;
  const pts = Float64Array.from(src.points);
  const cum = new Float64Array(n);
  for (let i = 1; i < n; i++) cum[i] = cum[i - 1] + Math.hypot(pts[i * 2] - pts[i * 2 - 2], pts[i * 2 + 1] - pts[i * 2 - 1]);
  const limit = Math.max(5, src.speedKmh) / 3.6;
  const vmax = new Float64Array(n).fill(limit);
  // a curve's speed: from the turn between a point's two legs over their mean length (sqrt(a / curvature))
  for (let i = 1; i + 1 < n; i++) {
    const ax = pts[i * 2] - pts[i * 2 - 2], ay = pts[i * 2 + 1] - pts[i * 2 - 1];
    const bx = pts[i * 2 + 2] - pts[i * 2], by = pts[i * 2 + 3] - pts[i * 2 + 1];
    const la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
    if (la < 1e-6 || lb < 1e-6) continue;
    const turn = Math.abs(Math.atan2(ax * by - ay * bx, ax * bx + ay * by));
    const k = turn / Math.max(0.5, (la + lb) * 0.5);
    if (k > 1e-4) vmax[i] = Math.min(limit, Math.max(3, Math.sqrt(LATERAL / k)));
  }
  // smooth over neighbours: a curve's sampled points read the same radius
  const smooth = Float64Array.from(vmax);
  for (let i = 1; i + 1 < n; i++) smooth[i] = Math.min(vmax[i], (vmax[i - 1] + vmax[i] + vmax[i + 1]) / 3);
  const length = n > 0 ? cum[n - 1] : 0;
  return {
    id, src, kind: src.kind, junction: src.kind !== "road", pts, cum, length,
    openFrom: Math.max(0, src.open[0]), openTo: Math.min(length, src.open[1]),
    limit, vmax: smooth, left: src.left, right: src.right, next: src.next.slice(), prev: [],
    stop: src.stop && src.stop.signal >= 0 ? { at: src.stop.at, signal: src.stop.signal } : null,
    signal: src.signal, group: src.group, move: src.move, giveWay: src.giveWay, zones: [], changeLeft: [], changeRight: [],
  };
}

/** Where a car on `lane` may change to `to`: both open, and the two lines a car's width and more apart (a pocket's taper is not yet a lane). */
function changeRanges(lane: Lane, to: Lane | undefined): number[] {
  if (!to) return [];
  const out: number[] = [];
  let from = -1;
  const step = 1;
  for (let s = 0; s <= lane.length + 1e-6; s += step) {
    const p = pointAt(lane, s);
    const q = project(to, p.x, p.y);
    const ok = s >= lane.openFrom && s <= lane.openTo && q.arc >= to.openFrom && q.arc <= to.openTo
      && q.dist >= SIDE_BY_SIDE && q.dist < 5.5 && q.arc > 0.5 && q.arc < to.length - 0.5;
    if (ok && from < 0) from = s;
    if (!ok && from >= 0) { out.push(from, s - step); from = -1; }
  }
  if (from >= 0) out.push(from, lane.length);
  // only windows a whole car fits in with room to choose its moment (its rear and its front inside)
  const kept: number[] = [];
  for (let i = 0; i + 1 < out.length; i += 2) if (out[i + 1] - out[i] >= CAR_LENGTH + 3) kept.push(out[i], out[i + 1]);
  return kept;
}

/** Snaps an endpoint onto the road lanes it stands on: those within 30 m going its way (`into`: along its heading, else against). */
function snap(lanes: Lane[], e: Endpoint, into: boolean): Spot[] {
  const hx = Math.cos(e.heading), hy = Math.sin(e.heading);
  let best: { lane: Lane; arc: number; dist: number } | null = null;
  for (const l of lanes) {
    if (l.junction) continue;
    const q = project(l, e.at[0], e.at[1]);
    if (q.dist > 30) continue;
    const p = pointAt(l, q.arc);
    const dot = p.dx * hx + p.dy * hy;
    if (into ? dot < 0.7 : dot > -0.7) continue;
    if (!best || q.dist < best.dist) best = { lane: l, arc: q.arc, dist: q.dist };
  }
  if (!best) return [];
  // every lane beside it the same way, rightmost first
  let first = best.lane;
  while (first.right >= 0) first = lanes[first.right];
  const spots: Spot[] = [];
  for (let l: Lane | undefined = first; l; l = l.left >= 0 ? lanes[l.left] : undefined) {
    const q = project(l, e.at[0], e.at[1]);
    if (q.arc >= l.openFrom && q.arc <= l.openTo) spots.push({ lane: l.id, arc: q.arc });
  }
  return spots;
}

/** Seconds from each lane's start to the destination: a Dijkstra backward over the joins and the lane changes. */
function costTo(lanes: Lane[], spots: Spot[]): Float64Array {
  const cost = new Float64Array(lanes.length).fill(Infinity);
  // a binary heap of [cost, lane]
  const heap: [number, number][] = [];
  const push = (c: number, l: number) => {
    heap.push([c, l]);
    let i = heap.length - 1;
    while (i > 0) { const p = (i - 1) >> 1; if (heap[p][0] <= heap[i][0]) break; [heap[p], heap[i]] = [heap[i], heap[p]]; i = p; }
  };
  const pop = (): [number, number] => {
    const top = heap[0], last = heap.pop()!;
    if (heap.length > 0) {
      heap[0] = last;
      let i = 0;
      for (;;) {
        const a = i * 2 + 1, b = a + 1;
        let m = i;
        if (a < heap.length && heap[a][0] < heap[m][0]) m = a;
        if (b < heap.length && heap[b][0] < heap[m][0]) m = b;
        if (m === i) break;
        [heap[m], heap[i]] = [heap[i], heap[m]];
        i = m;
      }
    }
    return top;
  };
  for (const s of spots) {
    const c = s.arc / lanes[s.lane].limit;
    if (c < cost[s.lane]) { cost[s.lane] = c; push(c, s.lane); }
  }
  while (heap.length > 0) {
    const [c, l] = pop();
    if (c > cost[l]) continue;
    const lane = lanes[l];
    for (const p of lane.prev) {
      const v = c + lanes[p].length / lanes[p].limit;
      if (v < cost[p]) { cost[p] = v; push(v, p); }
    }
    // a lane beside it whose cars may change over to it: one change more
    for (const [side, ranges] of [[lane.right, "changeLeft"], [lane.left, "changeRight"]] as [number, "changeLeft" | "changeRight"][]) {
      if (side < 0 || lanes[side][ranges].length === 0) continue;
      const v = c + CHANGE_KEY + CHANGE_COST;
      if (v < cost[side]) { cost[side] = v; push(v, side); }
    }
  }
  return cost;
}

export function buildGraph(region: Region): Graph {
  if (!region.carGraph) throw new Error(`region.json version ${region.version} has no carGraph: export it with RoadGen schema 2 or later (#2085)`);
  const lanes = region.carGraph.lanes.map((l, i) => makeLane(i, l));
  for (const l of lanes) for (const n of l.next) lanes[n].prev.push(l.id);
  // a lane that opens or closes beside another (a pocket, a merging lane) is a car's only where it is a car's width and more from
  // it: the export's open range is by its width (1.5 m), where its line is still between the two
  for (const l of lanes) {
    if (l.junction) continue;
    const side = [l.left, l.right].filter(n => n >= 0).map(n => lanes[n]);
    if (side.length === 0) continue;
    const clear = (s: number) => { const p = pointAt(l, s); return side.every(n => project(n, p.x, p.y).dist >= SIDE_BY_SIDE); };
    if (l.prev.length === 0) { let s = l.openFrom; while (s < l.openTo && !clear(s)) s += 0.5; l.openFrom = s; }
    if (l.next.length === 0) { let s = l.openTo; while (s > l.openFrom && !clear(s)) s -= 0.5; l.openTo = s; }
  }
  for (const l of lanes) {
    l.changeLeft = changeRanges(l, l.left >= 0 ? lanes[l.left] : undefined);
    l.changeRight = changeRanges(l, l.right >= 0 ? lanes[l.right] : undefined);
  }
  // conflict zones: one id per pair of junction lanes
  let zoneCount = 0;
  const pairId = new Map<string, number>();
  for (const l of lanes)
    for (const c of l.src.conflicts) {
      const key = l.id < c.lane ? `${l.id},${c.lane}` : `${c.lane},${l.id}`;
      let id = pairId.get(key);
      if (id === undefined) pairId.set(key, id = zoneCount++);
      l.zones.push({ id, other: c.lane, at: c.at, out: c.out, otherAt: c.otherAt, otherOut: c.otherOut, yields: c.yields });
    }
  // endpoints: car generators and destinations
  const unsnapped: number[] = [];
  const destinations: Destination[] = [];
  const destOf = new Map<number, number>();
  for (const e of region.endpoints) {
    if (e.mode !== "car" || !e.destination) continue;
    const spots = snap(lanes, e, false);
    if (spots.length === 0) { unsnapped.push(e.id); continue; }
    destOf.set(e.id, destinations.length);
    destinations.push({ endpoint: e, spots, cost: costTo(lanes, spots) });
  }
  const generators: Generator[] = [];
  for (const e of region.endpoints) {
    if (e.mode !== "car" || !e.generates || e.perMinute <= 0) continue;
    const spots = snap(lanes, e, true);
    if (spots.length === 0) { unsnapped.push(e.id); continue; }
    const shares = (e.shares ?? []).map(([to, w]) => ({ dest: destOf.get(to) ?? -1, weight: w })).filter(s => s.dest >= 0 && s.weight > 0);
    generators.push({ endpoint: e, spots, perSecond: e.perMinute / 60, shares });
  }
  return { region, lanes, signals: region.signals, generators, destinations, zoneCount, unsnapped };
}
