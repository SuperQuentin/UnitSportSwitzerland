// #2085, #2101: the lane graph the simulation runs on, from the export's laneGraph (tools/RoadGen/Export/JsonWriter.CarGraph.cs and
// .Modes.cs; schema 2's carGraph read as cars only): each lane's modes, points and arcs, the speed its curves allow, where a car may
// change to the lane beside it, the conflict zones, the stretches lanes share (a rider in the car lane, a tram in the street), the
// endpoints snapped per mode, and per destination the way to it from every lane of its mode (a mover goes down that slope).
// No DOM: runs in node (check) and in the page.

import type { CarLane, Endpoint, Region, Signal } from "../region.ts";

/** The modes' bits (laneGraph.modes). */
export const CAR = 1, RIDER = 2, WALKER = 4, TRAM = 8, BUS = 16;
export type Mode = 1 | 2 | 4 | 8 | 16;
export const MODE_NAMES: Record<number, string> = { 1: "car", 2: "rider", 4: "walker", 8: "tram", 16: "bus" };
/** An endpoint's mode (the export's names) as a bit. */
export const MODE_OF: Record<string, Mode> = { car: 1, bike: 2, rider: 2, walker: 4, tram: 8, bus: 16 };

/** Whether a mode may move on a lane of these modes (#2181: a bus drives the car lanes too, a car never a bus lane). */
export function usable(laneModes: number, mode: Mode): boolean { return (laneModes & (mode === BUS ? CAR | BUS : mode)) !== 0; }
/** A mode driven as a car is (lane changes, the zipper, room past a junction): cars and buses. */
export function driven(mode: Mode): boolean { return mode === CAR || mode === BUS; }

/**
 * Each mode's body and driver: length and width (m), top speed (m/s, a car its lane's limit), acceleration and comfortable braking
 * (m/s^2), headway (s), standstill gap (m), the sideways acceleration it takes curves at (m/s^2), and its sections (a tram's cars).
 * Riders and walkers as the game's (#1056, #1033); a tram as #1057's three-section low-floor car (9/7/9 m with gaps), its service brake.
 */
export interface ModeParams { length: number; width: number; top: number; accel: number; brake: number; headway: number; gap: number; lateral: number; sections: number }
export const MODE_PARAMS: Record<number, ModeParams> = {
  1: { length: 4.5, width: 1.8, top: Infinity, accel: 2.0, brake: 2.0, headway: 1.0, gap: 1.5, lateral: 2.0, sections: 1 },
  2: { length: 1.8, width: 0.6, top: 5.5, accel: 1.0, brake: 1.5, headway: 0.8, gap: 1.0, lateral: 2.5, sections: 1 },
  4: { length: 0.5, width: 0.5, top: 1.3, accel: 0.8, brake: 1.5, headway: 0.5, gap: 0.4, lateral: 4.0, sections: 1 },
  8: { length: 26.4, width: 2.4, top: Infinity, accel: 1.0, brake: 1.2, headway: 1.5, gap: 3.0, lateral: 1.0, sections: 3 },
  // (#2181: a 12 m city bus, 2.55 m wide; gentler than a car, as its standing passengers need)
  16: { length: 12, width: 2.55, top: Infinity, accel: 1.2, brake: 1.5, headway: 1.5, gap: 2.5, lateral: 1.5, sections: 1 },
};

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
  /** the two lanes lead into one lane, or into two sharing it from their start (a bike path into the car lane): a merge, taken in turn */
  merge: boolean;
}

export interface Lane {
  id: number;
  src: CarLane;
  kind: string;
  /** who moves on it (bits) */
  modes: number;
  junction: boolean;
  /** a walkers' crossing: lit, zebra, tramYield, island; "" else */
  crossing: string;
  reverse: number;
  /** tram stops along it (m) */
  halts: number[];
  /** lanes it runs in: a mover on it is also in their way, at the mapped arc */
  shares: { lane: number; from: number; to: number; otherFrom: number; otherTo: number }[];
  /** x, y interleaved, in its travel direction */
  pts: Float64Array;
  cum: Float64Array;
  /** per piece between two points: its direction (unit), worked out once (pointAt reads it for every mover, every step) */
  ux: Float64Array; uy: Float64Array;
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
  /**
   * A stop line with no junction lane after it (lights mid-block: a lit crossing on a straight street): the light it reads, as a lane
   * of that signal and the approach lane's group (null where a junction lane follows: its light is that lane's)
   */
  stopLit: Lane | null;
  signal: number; group: number; move: number; giveWay: boolean;
  zones: Zone[];
  /** per neighbour side: m along this lane where its car may change to that lane ([from, to] pairs) */
  changeLeft: number[]; changeRight: number[];
}

export interface Spot { lane: number; arc: number }

export interface Generator {
  endpoint: Endpoint;
  mode: Mode;
  /** the lanes cars start on (rightmost first) and how far along each */
  spots: Spot[];
  perSecond: number;
  /** destinations (indices into Graph.destinations) and their weights */
  shares: { dest: number; weight: number }[];
}

export interface Destination {
  endpoint: Endpoint;
  mode: Mode;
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
  return { x: p[i * 2] + dx * t, y: p[i * 2 + 1] + dy * t, dx: lane.ux[i], dy: lane.uy[i] };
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
  const modes = src.modes ?? CAR;
  const n = src.points.length / 2;
  const pts = Float64Array.from(src.points);
  const cum = new Float64Array(n);
  for (let i = 1; i < n; i++) cum[i] = cum[i - 1] + Math.hypot(pts[i * 2] - pts[i * 2 - 2], pts[i * 2 + 1] - pts[i * 2 - 1]);
  const ux = new Float64Array(Math.max(0, n - 1)), uy = new Float64Array(Math.max(0, n - 1));
  for (let i = 0; i + 1 < n; i++) {
    const dx = pts[i * 2 + 2] - pts[i * 2], dy = pts[i * 2 + 3] - pts[i * 2 + 1];
    const len = Math.hypot(dx, dy) || 1;
    ux[i] = dx / len; uy[i] = dy / len;
  }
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
    id, src, kind: src.kind, modes, junction: src.junction ?? src.kind !== "road", crossing: src.crossing ?? "", reverse: src.reverse ?? -1,
    halts: src.halts ?? [], shares: (src.shares ?? []).map(s => ({ lane: s.lane, from: s.along[0], to: s.along[1], otherFrom: s.other[0], otherTo: s.other[1] })),
    pts, cum, ux, uy, length,
    openFrom: Math.max(0, src.open[0]), openTo: Math.min(length, src.open[1]),
    limit, vmax: smooth, left: src.left, right: src.right, next: src.next.slice(), prev: [],
    stop: src.stop && src.stop.signal >= 0 ? { at: src.stop.at, signal: src.stop.signal } : null,
    stopLit: null,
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

/**
 * Snaps an endpoint onto the road lanes it stands on: those within 30 m going its way (`into`: along its heading, else against). One
 * placed inside a junction core, with only junction lanes going its way near it, snaps through the nearest of them: a generator onto
 * the lane before it, a destination onto the lane after it (an imported design's arm between two close junctions put endpoints there).
 */
function snap(lanes: Lane[], e: Endpoint, into: boolean, mode: Mode): Spot[] {
  // (its way within 45 degrees, else within 60: an arm's endpoint on a curving imported road read its heading 46 degrees off its lanes)
  return snapWithin(lanes, e, into, mode, 0.7) ?? snapWithin(lanes, e, into, mode, 0.5) ?? [];
}

function snapWithin(lanes: Lane[], e: Endpoint, into: boolean, mode: Mode, cos: number): Spot[] | null {
  const hx = Math.cos(e.heading), hy = Math.sin(e.heading);
  let best: { lane: Lane; arc: number; dist: number } | null = null, core: { lane: Lane; dist: number } | null = null;
  for (const l of lanes) {
    if (!(l.modes & mode) || l.kind === "tie" || l.kind === "island") continue;
    const q = project(l, e.at[0], e.at[1]);
    if (q.dist > 30) continue;
    const p = pointAt(l, q.arc);
    const dot = p.dx * hx + p.dy * hy;
    if (into ? dot < cos : dot > -cos) continue;
    if (l.junction) { if (!core || q.dist < core.dist) core = { lane: l, dist: q.dist }; continue; }
    if (!best || q.dist < best.dist) best = { lane: l, arc: q.arc, dist: q.dist };
  }
  if (!best && core) {
    const via = (into ? core.lane.prev : core.lane.next).map(i => lanes[i]).find(l => !l.junction && (l.modes & mode));
    if (via) best = { lane: via, arc: into ? Math.max(0, via.length - 15) : Math.min(via.length, 5), dist: core.dist };
  }
  if (!best) return null;
  // (on the lane's open stretch, to a tolerance: an endpoint just past a lane's end projects onto it a hair beyond, and missed it)
  const onto = (l: Lane, arc: number): number | null => arc >= l.openFrom - 1 && arc <= l.openTo + 1 ? Math.min(l.openTo, Math.max(l.openFrom, arc)) : null;
  if (mode !== CAR) return [{ lane: best.lane.id, arc: best.arc }];
  // every lane beside it the same way, rightmost first
  let first = best.lane;
  while (first.right >= 0) first = lanes[first.right];
  const spots: Spot[] = [];
  for (let l: Lane | undefined = first; l; l = l.left >= 0 ? lanes[l.left] : undefined) {
    const arc = l === best.lane ? best.arc : project(l, e.at[0], e.at[1]).arc;
    const at = onto(l, arc);
    if (at !== null) spots.push({ lane: l.id, arc: at });
  }
  return spots.length > 0 ? spots : null;
}

/** A lane's speed for a mode's route (m/s): its limit, a rider's or walker's own pace at most. */
export function paceOf(lane: Lane, mode: Mode): number { return Math.min(lane.limit, MODE_PARAMS[mode].top); }

/**
 * Seconds from each lane's start to the destination: a Dijkstra backward over the joins and the lane changes. `closed`: lanes no route
 * may take (#2265: the junction lanes of a timed turn ban in force).
 */
export function costTo(lanes: Lane[], spots: Spot[], mode: Mode, closed?: Set<number>): Float64Array {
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
    const c = s.arc / paceOf(lanes[s.lane], mode);
    if (c < cost[s.lane]) { cost[s.lane] = c; push(c, s.lane); }
  }
  while (heap.length > 0) {
    const [c, l] = pop();
    if (c > cost[l]) continue;
    const lane = lanes[l];
    for (const p of lane.prev) {
      if (!usable(lanes[p].modes, mode) || closed?.has(p)) continue;
      const v = c + lanes[p].length / paceOf(lanes[p], mode);
      if (v < cost[p]) { cost[p] = v; push(v, p); }
    }
    // a lane beside it whose cars may change over to it: one change more (cars and buses)
    if (driven(mode)) for (const [side, ranges] of [[lane.right, "changeLeft"], [lane.left, "changeRight"]] as [number, "changeLeft" | "changeRight"][]) {
      if (side < 0 || lanes[side][ranges].length === 0 || !usable(lanes[side].modes, mode)) continue;
      const v = c + CHANGE_KEY + CHANGE_COST;
      if (v < cost[side]) { cost[side] = v; push(v, side); }
    }
  }
  return cost;
}

/** m past a stop line within which a lit junction lane makes it that junction's line, not a mid-block light's (#2228) */
const LIT_AHEAD = 30;

export function buildGraph(region: Region): Graph {
  const source = region.laneGraph ?? region.carGraph;
  if (!source) throw new Error(`region.json version ${region.version} has no lane graph: export it with RoadGen schema 3 or later (#2101)`);
  const lanes = source.lanes.map((l, i) => makeLane(i, l));
  for (const l of lanes) for (const n of l.next) lanes[n].prev.push(l.id);
  // shares carry on one lane further: a rider in the car lane and a tram in the street share that lane, so each other too (a rider rode
  // into a standing tram, and the cars behind it followed the rider)
  const direct = lanes.map(l => l.shares.slice());
  for (const l of lanes)
    for (const a of direct[l.id])
      for (const b of direct[a.lane]) {
        if (b.lane === l.id || l.shares.some(s => s.lane === b.lane)) continue;
        // a's stretch on the middle lane [otherFrom, otherTo] and b's [from, to]: their overlap, mapped back onto l and on to b's lane
        const lo = Math.max(Math.min(a.otherFrom, a.otherTo), b.from), hi = Math.min(Math.max(a.otherFrom, a.otherTo), b.to);
        if (hi - lo < 1) continue;
        const back = (m: number) => a.from + (m - a.otherFrom) / ((a.otherTo - a.otherFrom) || 1) * (a.to - a.from);
        const on = (m: number) => b.otherFrom + (m - b.from) / ((b.to - b.from) || 1) * (b.otherTo - b.otherFrom);
        l.shares.push({ lane: b.lane, from: back(lo), to: back(hi), otherFrom: on(lo), otherTo: on(hi) });
      }
  // a lane that opens or closes beside another (a pocket, a merging lane) is a car's only where it is a car's width and more from
  // it: the export's open range is by its width (1.5 m), where its line is still between the two
  for (const l of lanes) {
    if (l.junction || l.modes !== CAR) continue;
    const side = [l.left, l.right].filter(n => n >= 0).map(n => lanes[n]);
    if (side.length === 0) continue;
    // (beside a lane that goes on past where this one starts or ends: two lanes 2.25 m apart both starting at an imported area's
    // edge clipped each other away, and the endpoint there had no lane)
    const clear = (s: number, by: Lane[]) => { const p = pointAt(l, s); return by.every(n => project(n, p.x, p.y).dist >= SIDE_BY_SIDE); };
    const before = side.filter(n => n.prev.length > 0), after = side.filter(n => n.next.length > 0);
    if (l.prev.length === 0 && before.length > 0) { let s = l.openFrom; while (s < l.openTo && !clear(s, before)) s += 0.5; l.openFrom = s; }
    if (l.next.length === 0 && after.length > 0) { let s = l.openTo; while (s > l.openFrom && !clear(s, after)) s -= 0.5; l.openTo = s; }
  }
  for (const l of lanes) {
    if (l.modes !== CAR && l.modes !== BUS) continue;
    l.changeLeft = changeRanges(l, l.left >= 0 ? lanes[l.left] : undefined);
    l.changeRight = changeRanges(l, l.right >= 0 ? lanes[l.right] : undefined);
  }
  // mid-block lights: a stop line whose lane leads into no junction lane reads its approach lane's group itself (cars drove through
  // Geneva's lit crossings on straight streets: the light was read only from the junction lane after a stop line)
  // (#2228: a lit junction lane a short way on, past a lane piece between the stop line and the core (#818's transitions), is the
  // light's lane: read as mid-block, every car there took the through group whatever its turn, and none turned on red)
  const litAhead = (l: Lane, from: number): boolean => {
    const todo: [Lane, number][] = [[l, l.length - from]];
    for (let i = 0; i < todo.length && i < 32; i++) {
      const [at, run] = todo[i];
      for (const n of at.next) {
        const nl = lanes[n];
        if (nl.junction) { if (nl.signal >= 0) return true; continue; }
        if (run < LIT_AHEAD) todo.push([nl, run + nl.length]);
      }
    }
    return false;
  };
  for (const l of lanes) {
    const st = l.src.stop;
    if (!l.stop || !st || litAhead(l, l.stop.at)) continue;
    const ap = region.approaches?.[st.approach];
    const al = ap && st.lane >= 0 ? ap.lanes[st.lane] : undefined;
    const gs = al ? [al.groups.through, al.groups.left, al.groups.right].filter(x => x !== undefined && x >= 0) : [];
    if (gs.length === 0) continue;
    l.stopLit = { ...l, junction: false, signal: st.signal, group: gs[0], move: 2, stopLit: null };
  }
  // conflict zones: one id per pair of junction lanes
  let zoneCount = 0;
  const pairId = new Map<string, number>();
  for (const l of lanes)
    for (const c of l.src.conflicts) {
      const key = l.id < c.lane ? `${l.id},${c.lane}` : `${c.lane},${l.id}`;
      let id = pairId.get(key);
      if (id === undefined) pairId.set(key, id = zoneCount++);
      const o = lanes[c.lane];
      const merge = l.next.some(x => o.next.some(y => x === y || lanes[x].shares.some(sh => sh.lane === y && sh.from < 1 && sh.otherFrom < 1)));
      l.zones.push({ id, other: c.lane, at: c.at, out: c.out, otherAt: c.otherAt, otherOut: c.otherOut, yields: c.yields, merge });
    }
  // endpoints: car generators and destinations
  const unsnapped: number[] = [];
  const destinations: Destination[] = [];
  const destOf = new Map<number, number>();
  for (const e of region.endpoints) {
    const mode = MODE_OF[e.mode];
    if (!mode || !e.destination) continue;
    const spots = snap(lanes, e, false, mode);
    if (spots.length === 0) { unsnapped.push(e.id); continue; }
    destOf.set(e.id, destinations.length);
    destinations.push({ endpoint: e, mode, spots, cost: costTo(lanes, spots, mode) });
  }
  const generators: Generator[] = [];
  for (const e of region.endpoints) {
    const mode = MODE_OF[e.mode];
    if (!mode || !e.generates || e.perMinute <= 0) continue;
    const spots = snap(lanes, e, true, mode);
    if (spots.length === 0) { unsnapped.push(e.id); continue; }
    let shares = (e.shares ?? []).map(([to, w]) => ({ dest: destOf.get(to) ?? -1, weight: w })).filter(s => s.dest >= 0 && s.weight > 0);
    // a tram with no shares runs to the destination its track reaches (the far end of its line)
    if (shares.length === 0) shares = destinations.map((d, i) => ({ dest: i, weight: d.mode === mode && i !== destOf.get(e.id) && isFinite(d.cost[spots[0].lane]) ? 1 : 0 })).filter(s => s.weight > 0);
    generators.push({ endpoint: e, mode, spots, perSecond: e.perMinute / 60, shares });
  }
  return { region, lanes, signals: region.signals, generators, destinations, zoneCount, unsnapped };
}
