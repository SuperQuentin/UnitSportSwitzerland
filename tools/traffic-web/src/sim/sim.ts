// #2085: a simple, deterministic car simulation on RoadGen's lane graph (graph.ts). Fixed time step, one seeded random stream:
// the same region and seed give the same run. No DOM.
//
// Each step:
//  1. generators queue cars at their rates (Poisson) and start them where there is room, each with a destination by the shares;
//  2. every car decides its acceleration (IDM: following the car ahead along its planned lanes, its lanes' limits and curves) and
//     the points it must stop at: a red or amber light it can stop for, a junction it may not enter yet, the end of a lane it must
//     leave. A car enters a junction only when it holds every conflict zone of the junction lanes ahead (claimed at once, in car
//     order, so no two cars claim one zone from two sides and no claimer waits on another's zone), with room past it; where its lane
//     gives way it also waits for a gap in the other's traffic;
//  3. all cars move (none past the car ahead or a stop point), then those that want and can change lanes do, one by one.
// The lights are signals.ts's stateAt on the plan's own clock.

import { stateAt } from "../signals.ts";
import type { Aspect } from "../region.ts";
import { CAR_LENGTH, CAR_WIDTH, CHANGE_COST, changesOf, pointAt, project, vmaxAt } from "./graph.ts";
import type { Graph, Lane, Zone } from "./graph.ts";
import { Random } from "./random.ts";

// ---- the driver (IDM, Treiber 2000) ----
const ACCEL = 2.0;        // m/s^2 (a town car pulling away)
const BRAKE = 2.0;        // comfortable deceleration, m/s^2
const HEADWAY = 1.0;      // s
const MIN_GAP = 1.5;      // standstill gap, m
const AMBER_BRAKE = 3.0;  // on amber a car stops if it can at this, else it goes (as the game's AmberBrake)
const HARD_BRAKE = 6.0;   // m/s^2: the most a car brakes for a light it would not clear before the red
const LOOK = 120;         // m ahead a car plans and reads
const GAP_ACCEPT = 4.5;   // s: a car that gives way goes when the other's next car is further than this (the game's AcceptGap)
const START_LAG = [0.2, 0.6];   // s: a standing car starts this long after it may
const CHANGE_TIME = 2.5;  // s a lane change takes from one line to the other
const SPAWN_QUEUE = 40;   // cars waiting at a generator at most
const SIBLING = 15;       // m: a car on a path off the same lane is still ahead of the next one this far into it

export interface Car {
  id: number;
  lane: number;
  /** its front, m along its lane */
  s: number;
  v: number;
  dest: number;
  habit: number;
  /** total metres driven: zones are released by it */
  odo: number;
  /** lanes after this one it will take */
  plan: number[];
  /** the lanes it was on before, with the odometer at their start (its body spans them) */
  hist: { lane: number; start: number }[];
  /** sideways from its lane's line (m, left positive) while it changes lanes, and the lane it left */
  lat: number; from: number; fromArc: number;
  claims: { zone: number; lane: number; until: number }[];
  /** lanes ahead whose zones it holds (a prefix of its junction lanes) */
  claimed: number[];
  goAt: number;
  still: number;
  amberGo: number;
  changedAt: number;
  born: number;
  /** last step's wishes */
  wantSide: number;
  mustChange: boolean;
  /** what holds it this step (lead, red, amber, room, zone, gap, end, free), for the checks and the page */
  why: string;
  /** the car it follows this step (-1 none) */
  lead: number;
  /** why its last wish to change lanes was not done (busy, window, ends, ahead, behind) */
  changeWhy: string;
  /** its route needs the lane change it wants */
  required: boolean;
}

export interface Crossing { signal: number; group: number; at: number; cycleTime: number; aspect: Aspect }

export interface Stats {
  spawned: number; arrived: number; lost: number; noWay: number; dropped: number; rerouted: number;
  redRuns: { car: number; signal: number; group: number; t: number; aspect: Aspect }[];
  crossings: Crossing[];
  longestStill: number;
  changes: number;
}

interface Entry { car: Car; s: number }

export class Simulation {
  readonly graph: Graph;
  readonly dt: number;
  t = 0;
  cars: Car[] = [];
  readonly stats: Stats = { spawned: 0, arrived: 0, lost: 0, noWay: 0, dropped: 0, rerouted: 0, redRuns: [], crossings: [], longestStill: 0, changes: 0 };
  /** keep every crossing of a stop line (the checks read them); off in the page */
  record = true;
  private readonly rng: Random;
  private nextId = 1;
  private readonly queue: number[];
  private readonly nextAt: number[];
  private readonly holders: Int32Array;     // per zone: how many cars hold it
  private readonly holderLane: Int32Array;  // per zone: the lane its holders are on
  private readonly askLane: Int32Array;     // per zone: the lane of a car waiting its turn there (-1 none)
  private readonly askSince: Float64Array;
  private readonly askLast: Float64Array;
  private buckets: Entry[][];
  private readonly mergers = new Map<number, Entry[]>();

  /** `start`: the clock (s) it starts at, empty roads (the lights are on their own clock: the page starts it where they are). */
  constructor(graph: Graph, seed: number, opts: { dt?: number; rate?: number; start?: number } = {}) {
    this.graph = graph;
    this.dt = opts.dt ?? 0.1;
    this.rng = new Random(seed);
    const rate = opts.rate ?? 1;
    this.queue = graph.generators.map(() => 0);
    this.t = opts.start ?? 0;
    this.nextAt = graph.generators.map(g => this.t + this.rng.exponential(g.perSecond * rate));
    this.rate = rate;
    this.holders = new Int32Array(graph.zoneCount);
    this.holderLane = new Int32Array(graph.zoneCount).fill(-1);
    this.askLane = new Int32Array(graph.zoneCount).fill(-1);
    this.askSince = new Float64Array(graph.zoneCount);
    this.askLast = new Float64Array(graph.zoneCount).fill(-1e9);
    this.buckets = graph.lanes.map(() => []);
  }

  private readonly rate: number;

  // ---- one step ----

  step(): void {
    const dt = this.dt;
    this.generate();
    this.bucket();
    const accel = new Float64Array(this.cars.length);
    const limit = new Float64Array(this.cars.length);
    // the cars that must change lanes and wait for it, by the lane they go to (the zipper: that lane lets them in)
    this.mergers.clear();
    for (const c of this.cars) {
      if (!c.mustChange || c.v > 3 || c.wantSide === 0) continue;
      const lane = this.graph.lanes[c.lane], to = c.wantSide < 0 ? lane.right : lane.left;
      if (to < 0) continue;
      (this.mergers.get(to) ?? this.mergers.set(to, []).get(to)!).push({ car: c, arc: this.mapped(c, this.graph.lanes[to]) });
    }
    for (let i = 0; i < this.cars.length; i++) {
      const c = this.cars[i];
      this.extendPlan(c);
      const r = this.decide(c);
      accel[i] = r.acc;
      limit[i] = r.room;
    }
    const gone: Car[] = [];
    for (let i = 0; i < this.cars.length; i++) {
      const c = this.cars[i];
      let v = Math.max(0, c.v + accel[i] * dt);
      let ds = (c.v + v) * 0.5 * dt;
      if (ds > limit[i]) { ds = Math.max(0, limit[i]); v = Math.min(v, ds / dt); }
      c.v = v;
      c.still = v < 0.1 ? c.still + dt : 0;
      if (c.still > this.stats.longestStill) this.stats.longestStill = c.still;
      if (Math.abs(c.lat) > 0) {
        const step = (dt / CHANGE_TIME) * 3.2;
        c.lat = Math.abs(c.lat) <= step ? 0 : c.lat - Math.sign(c.lat) * step;
        if (Math.abs(c.lat) < 0.6) c.from = -1;
      }
      if (!this.move(c, ds)) gone.push(c);
      this.release(c);
    }
    for (const c of gone) this.remove(c);
    this.bucket();
    for (const c of this.cars) this.tryChange(c);
    this.t += dt;
  }

  run(seconds: number): void {
    const n = Math.round(seconds / this.dt);
    for (let i = 0; i < n; i++) this.step();
  }

  // ---- generators ----

  private generate(): void {
    const g = this.graph;
    for (let k = 0; k < g.generators.length; k++) {
      const gen = g.generators[k];
      while (this.nextAt[k] <= this.t) {
        if (this.queue[k] < SPAWN_QUEUE) this.queue[k]++;
        else this.stats.dropped++;
        this.nextAt[k] += this.rng.exponential(gen.perSecond * this.rate);
      }
      if (this.queue[k] === 0) continue;
      // a destination by the shares, among those its lanes reach
      const weights = gen.shares.map(s => gen.spots.some(p => isFinite(g.destinations[s.dest].cost[p.lane])) ? s.weight : 0);
      const pick = this.rng.weighted(weights);
      if (pick < 0) { this.queue[k]--; this.stats.noWay++; continue; }
      const dest = gen.shares[pick].dest;
      const cost = g.destinations[dest].cost;
      // the lane with room, the one that reaches it cheapest first
      const spots = gen.spots.filter(p => isFinite(cost[p.lane])).sort((a, b) => (cost[a.lane] - a.arc / g.lanes[a.lane].limit) - (cost[b.lane] - b.arc / g.lanes[b.lane].limit));
      for (const spot of spots) {
        const ahead = this.nearest(spot.lane, spot.arc, 1), behind = this.nearest(spot.lane, spot.arc, -1);
        const gapAhead = ahead ? ahead.s - CAR_LENGTH - spot.arc : Infinity;
        if (gapAhead < 8 || (behind && spot.arc - behind.s < CAR_LENGTH + 20)) continue;
        const lane = g.lanes[spot.lane];
        // no faster than it can stop for the car ahead and for the next stop line (an endpoint between two close lights)
        const v = Math.min(lane.limit * 0.7, Math.sqrt(2 * BRAKE * Math.max(0, gapAhead - MIN_GAP)), ahead ? ahead.car.v + 3 : Infinity,
          Math.sqrt(2 * BRAKE * Math.max(0, this.stopAhead(lane, spot.arc) - 1)));
        const car: Car = {
          id: this.nextId++, lane: spot.lane, s: spot.arc, v, dest, habit: Math.floor(this.rng.next() * 1e9), odo: 0, plan: [],
          hist: [{ lane: spot.lane, start: -spot.arc }], lat: 0, from: -1, fromArc: 0, claims: [], claimed: [], goAt: -1, still: 0,
          amberGo: -1, changedAt: -1e9, born: this.t, wantSide: 0, mustChange: false, why: "free", lead: -1, changeWhy: "", required: false,
        };
        this.cars.push(car);
        this.buckets[spot.lane].push({ car, s: spot.arc });
        this.buckets[spot.lane].sort((a, b) => a.s - b.s);
        this.queue[k]--;
        this.stats.spawned++;
        break;
      }
    }
  }

  /** Seconds of amber left for a lit junction lane's group (0 when it is not amber). */
  private amberLeft(to: Lane): number {
    const sg = this.graph.signals[to.signal];
    let dt = 0;
    while (dt < 10 && stateAt(sg, to.group, this.t + dt) === "amber") dt += 0.1;
    return dt;
  }

  /** Metres from an arc on a lane to the next stop line along its first joins (Infinity within 200 m none). */
  private stopAhead(lane: Lane, arc: number): number {
    const lanes = this.graph.lanes;
    let d = -arc;
    for (let l: Lane | undefined = lane, n = 0; l && d < 200 && n < 8; n++) {
      if (l.stop && d + l.stop.at >= 0) return d + l.stop.at;
      d += l.length;
      l = l.next.length > 0 ? lanes[l.next[0]] : undefined;
    }
    return Infinity;
  }

  /** The nearest car on a lane ahead of (dir 1) or behind (dir -1) an arc. */
  private nearest(lane: number, arc: number, dir: number): Entry | null {
    let best: Entry | null = null;
    for (const e of this.buckets[lane]) {
      if (dir > 0 ? e.s > arc - CAR_LENGTH * 0 && e.s >= arc : e.s < arc) {
        if (!best || (dir > 0 ? e.s < best.s : e.s > best.s)) best = e;
      }
    }
    if (dir > 0) {
      // a car whose body still reaches back over the arc
      for (const e of this.buckets[lane]) if (e.s >= arc && e.s - CAR_LENGTH < arc && (!best || e.s < best.s)) best = e;
    }
    return best;
  }

  private bucket(): void {
    for (const b of this.buckets) b.length = 0;
    for (const c of this.cars) {
      this.buckets[c.lane].push({ car: c, s: c.s });
      // a car changing lanes still takes room on the lane it left (its ghost)
      if (c.from >= 0) this.buckets[c.from].push({ car: c, s: c.fromArc });
      // and its body on the lanes behind its front
      for (const h of c.hist) if (h.lane !== c.lane && c.odo - CAR_LENGTH < h.start + this.graph.lanes[h.lane].length)
        this.buckets[h.lane].push({ car: c, s: c.odo - h.start });
    }
    for (const b of this.buckets) if (b.length > 1) b.sort((a, b2) => a.s - b2.s || a.car.id - b2.car.id);
  }

  // ---- routing ----

  /** The next lane after `lane` toward the destination: the cheapest, a car's habit picking among near-equal ones. */
  private choose(c: Car, lane: Lane): number {
    const cost = this.graph.destinations[c.dest].cost;
    let best = Infinity;
    for (const n of lane.next) best = Math.min(best, cost[n]);
    if (!isFinite(best)) return -1;
    const near = lane.next.filter(n => cost[n] <= best + 1.5).sort((a, b) => a - b);
    return near[c.habit % near.length];
  }

  private extendPlan(c: Car): void {
    const lanes = this.graph.lanes;
    let ahead = lanes[c.lane].length - c.s;
    for (const p of c.plan) ahead += lanes[p].length;
    while (ahead < LOOK) {
      const last = c.plan.length > 0 ? c.plan[c.plan.length - 1] : c.lane;
      if (this.isDestination(c, last)) break;
      const n = this.choose(c, lanes[last]);
      if (n < 0) break;
      c.plan.push(n);
      ahead += lanes[n].length;
    }
  }

  private isDestination(c: Car, lane: number): boolean {
    return this.graph.destinations[c.dest].spots.some(p => p.lane === lane);
  }

  private destArc(c: Car, lane: number): number {
    const spot = this.graph.destinations[c.dest].spots.find(p => p.lane === lane);
    return spot ? spot.arc : Infinity;
  }

  /**
   * The route's time from arc s on `lane` as it may go from there: straight on, or by a lane change whose window is still ahead (the
   * cost-to-go from a lane's start may count a change its car has already passed).
   */
  private via(c: Car, lane: Lane, s: number): number {
    const own = this.straight(c, lane, s);
    if (isFinite(own)) return own;
    const cost = this.graph.destinations[c.dest].cost;
    for (const ranges of [lane.changeLeft, lane.changeRight])
      for (let i = 0; i + 1 < ranges.length; i += 2) if (ranges[i + 1] > s + CAR_LENGTH + 5) return cost[lane.id] - s / lane.limit;
    return Infinity;
  }

  /** The route's time from arc s on `lane` without changing lanes (Infinity: it does not get there). */
  private straight(c: Car, lane: Lane, s: number): number {
    const cost = this.graph.destinations[c.dest].cost;
    const arc = this.destArc(c, lane.id);
    if (arc >= s && isFinite(arc)) return (arc - s) / lane.limit;
    let best = Infinity;
    for (const n of lane.next) best = Math.min(best, cost[n]);
    return (lane.length - s) / lane.limit + best;
  }

  // ---- deciding ----

  private decide(c: Car): { acc: number; room: number } {
    const g = this.graph, lanes = g.lanes;
    const lane = lanes[c.lane];
    // its wish to change lanes (done after the move)
    c.wantSide = 0;
    c.mustChange = false;
    if (!lane.junction && c.claimed.length === 0) {
      // (route keys: lane changes still needed first, then seconds; graph.ts)
      const own = this.straight(c, lane, c.s);
      const ownChanges = isFinite(own) ? changesOf(own) : Infinity;
      let best = own - 0.5, required = false, windowEnd = Infinity;
      for (const side of [-1, 1]) {
        const to = side < 0 ? lane.right : lane.left;
        if (to < 0) continue;
        const q = this.mapped(c, lanes[to]);
        const there = this.via(c, lanes[to], q);
        if (!isFinite(there)) continue;
        // a change its route needs anyway: as soon as it can (one the route can make later counts as needed now)
        if (changesOf(there) < ownChanges) {
          if (!required || there < best) { best = there; c.wantSide = side; required = true; }
        } else if (!required && there + CHANGE_COST < best) { best = there + CHANGE_COST; c.wantSide = side; }
      }
      if (required) {
        const ranges = c.wantSide < 0 ? lane.changeRight : lane.changeLeft;
        for (let i = 0; i + 1 < ranges.length; i += 2) if (ranges[i + 1] > c.s) { windowEnd = ranges[i + 1]; break; }
      }
      // it must (and takes smaller gaps) where its lane leads nowhere for it, or its last chance is near
      c.mustChange = c.wantSide !== 0 && (!isFinite(own) || (required && windowEnd - c.s < 50));
      c.required = required;
      // no lane here leads to its destination any more (it missed its chance): it goes where it still can, as a driver would
      if (!isFinite(own) && c.wantSide === 0) this.reroute(c);
    }

    // the speed it wants: the limit and the curves ahead
    let v0 = vmaxAt(lane, c.s);
    let d = -c.s;
    const scan = (l: Lane, from: number) => {
      for (let i = 0; i < l.cum.length; i++) {
        if (l.cum[i] < from) continue;
        const dist = d + l.cum[i];
        if (dist > 60) return false;
        const cap = Math.sqrt(l.vmax[i] * l.vmax[i] + 2 * BRAKE * Math.max(0, dist));
        if (cap < v0) v0 = cap;
      }
      return true;
    };
    scan(lane, c.s);
    d += lane.length;
    for (const p of c.plan) { if (!scan(lanes[p], 0)) break; d += lanes[p].length; }
    v0 = Math.max(v0, 1);

    // the car ahead along its lanes
    let gap = Infinity, vLead = 0;
    c.lead = -1;
    {
      let dist = -c.s, l = c.lane;
      for (let k = -1; k < c.plan.length && dist < LOOK; k++) {
        if (k >= 0) l = c.plan[k];
        const from = k < 0 ? c.s : -Infinity;
        for (const e of this.buckets[l]) {
          if (e.car === c || e.s <= from + 1e-6) continue;
          const gp = dist + e.s - CAR_LENGTH;
          if (gp < gap) { gap = gp; vLead = e.car.v; c.lead = e.car.id; }
          break;
        }
        // a junction lane ahead: the cars that left the same lane onto its sibling paths are still ahead until they part
        if (k >= 0 && lanes[l].junction)
          for (const p of lanes[l].prev)
            for (const sib of lanes[p].next) {
              if (sib === l || !lanes[sib].junction) continue;
              for (const e of this.buckets[sib]) {
                if (e.car === c || e.s > SIBLING) continue;
                const gp = dist + e.s - CAR_LENGTH;
                if (gp < gap) { gap = gp; vLead = e.car.v; c.lead = e.car.id; }
              }
            }
        if (gap < Infinity) break;
        dist += lanes[l].length;
      }
    }

    // changing lanes: still behind the car ahead on the lane it is leaving until it is across
    if (c.from >= 0)
      for (const e of this.buckets[c.from]) {
        if (e.car === c || e.s <= c.fromArc + 1e-6) continue;
        const gp = e.s - CAR_LENGTH - c.fromArc;
        if (gp < gap) { gap = gp; vLead = e.car.v; c.lead = e.car.id; }
        break;
      }
    // a car that needs a lane change the car beside it ahead keeps it from: it drops back behind that car
    if (c.wantSide !== 0 && c.changeWhy === "ahead" && (c.mustChange || this.needs(c))) {
      const to = c.wantSide < 0 ? lane.right : lane.left;
      if (to >= 0) {
        const q = this.mapped(c, lanes[to]);
        let lead: Entry | null = null;
        for (const e of this.buckets[to]) if (e.car !== c && e.s >= q - CAR_LENGTH && (!lead || e.s < lead.s)) lead = e;
        if (lead) { const gp = lead.s - CAR_LENGTH - q - 1; if (gp < gap) { gap = gp; vLead = lead.car.v; c.lead = lead.car.id; } }
      }
    }
    // a car that must change onto this lane and stands beside it just ahead: let it in (the zipper)
    for (const m of this.mergers.get(c.lane) ?? []) {
      if (m.car === c || m.arc <= c.s + 0.5 || m.arc - c.s > 40) continue;
      const gp = m.arc - CAR_LENGTH - c.s;
      if (gp < gap) { gap = gp; vLead = 0; c.lead = m.car.id; }
    }

    // where it must stop: lights, junctions it may not enter, the end of a lane it must leave
    let stopAt = Infinity;
    let dist = lanes[c.lane].length - c.s;
    const seq = [c.lane, ...c.plan];
    let along = -c.s;
    for (let k = 0; k < seq.length && along < LOOK; k++) {
      const l = lanes[seq[k]];
      const nextLane = k + 1 < seq.length ? lanes[seq[k + 1]] : null;
      // a stop line on this lane: the light of the junction lane after it
      if (l.stop && along + l.stop.at >= -0.01) {
        const to = this.litAfter(seq, k, l);
        if (to && to.group >= 0) {
          const a = stateAt(g.signals[to.signal], to.group, this.t);
          const toLine = along + l.stop.at;
          if (a === "red" || a === "redAmber") {
            if (c.amberGo !== l.id || c.v * c.v / (2 * Math.max(0.1, toLine)) < HARD_BRAKE) { stopAt = Math.min(stopAt, toLine - 0.3); c.why = "red"; }
          } else if (a === "amber") {
            // it stops if it can at AMBER_BRAKE; else it goes, if it is over the line before the red at the speed it will drive
            // there (no faster than the junction's limit and its first curve); else it stops harder. A car that went checks again
            // as it nears the line (the dilemma zone: one 66 m out at 20 m/s went, slowed for the turn and crossed on red)
            const decel = c.v * c.v / (2 * Math.max(0.1, toLine));
            let vLine = Math.min(c.v, to.limit);
            for (let i = 0; i < to.cum.length && to.cum[i] < 10; i++) vLine = Math.min(vLine, Math.sqrt(to.vmax[i] * to.vmax[i] + 2 * BRAKE * Math.max(0, toLine)));
            const late = toLine / Math.max(1, Math.min(c.v, vLine)) > this.amberLeft(to);
            if (c.amberGo !== l.id) {
              if (decel <= AMBER_BRAKE || (late && decel <= HARD_BRAKE)) { stopAt = Math.min(stopAt, toLine - 0.3); c.why = "amber"; }
              else c.amberGo = l.id;
            } else if (late && decel <= HARD_BRAKE) { stopAt = Math.min(stopAt, toLine - 0.3); c.why = "amber"; c.amberGo = -1; }
          }
        }
      }
      if (stopAt < Infinity) {
        // stopping for the light before the junction it claimed: its zones are free again for the others (not for a light past them:
        // the next junction's red behind J5a's zones took them away every other step, and it drove in without them)
        if (!lane.junction && c.claimed.length > 0 && seq.indexOf(c.claimed[0]) > k) this.unclaim(c);
        break;
      }
      // the junction lanes after this road lane: enter only holding their zones, with room past them
      if (!l.junction && nextLane && nextLane.junction && !c.claimed.includes(nextLane.id)) {
        const toStart = along + l.length;
        const brake = c.v * c.v / (2 * BRAKE);
        // (only first in line: a car ahead still short of the junction goes first, and a claim held while queueing blocks the others)
        const line = toStart - (l.stop ? l.length - l.stop.at : 0) - 0.3;
        if (toStart <= brake + 6 && gap >= toStart - 0.5) {
          if (!this.claim(c, k + 1, seq)) stopAt = Math.min(stopAt, line);
        }
        // never into a junction without its zones: behind a car still short of it this binds nothing, and once that car is in, this
        // one claims in the same step (a follower went in on the heels of the car ahead and met a car crossing)
        else if (toStart <= brake + 6) stopAt = Math.min(stopAt, Math.max(line, toStart - 0.3));
        break;
      }
      // the end of its way (a lane it must leave, a dead end)
      if (!nextLane && !this.isDestination(c, l.id) && this.choose(c, l) < 0) {
        // (a closing lane: before it is too near the lane beside it)
        stopAt = Math.min(stopAt, along + Math.min(l.length - 1, l.openTo - 0.3));
        c.why = "end";
        break;
      }
      if (this.isDestination(c, l.id)) break;
      along += l.length;
    }
    void dist;

    // IDM
    const v = c.v;
    let acc = ACCEL * (1 - Math.pow(v / v0, 4));
    const idm = (g2: number, vl: number) => {
      const sStar = MIN_GAP + Math.max(0, v * HEADWAY + v * (v - vl) / (2 * Math.sqrt(ACCEL * BRAKE)));
      return ACCEL * (1 - Math.pow(v / v0, 4) - Math.pow(sStar / Math.max(0.1, g2), 2));
    };
    const stopAcc = stopAt < Infinity ? idm(stopAt + MIN_GAP, 0) : Infinity;
    if (gap < Infinity && idm(gap, vLead) < Math.min(acc, stopAcc)) c.why = "lead";
    else if (stopAt === Infinity) c.why = "free";
    if (gap < Infinity) acc = Math.min(acc, idm(gap, vLead));
    acc = Math.min(acc, stopAcc);
    acc = Math.max(-8, acc);
    // a standing car starts a little after it may: queues start car by car
    if (v < 0.1 && acc > 0) {
      if (c.goAt < 0) c.goAt = this.t + START_LAG[0] + (c.habit % 1000) / 1000 * (START_LAG[1] - START_LAG[0]);
      if (this.t < c.goAt) acc = 0;
    } else if (v >= 0.1) c.goAt = -1;
    // held up by a car ahead before it has entered (one that changed in): its claims are free again for the others
    if (c.claimed.length > 0 && !lane.junction && c.why === "lead" && v < 1) this.unclaim(c);
    // never past the car ahead or a stop point
    const room = Math.min(gap - 0.5, stopAt);
    return { acc, room: Math.max(0, room) };
  }

  /** The lit junction lane a stop line on seq[k] (lane l) is for: the first junction lane after it on the plan, else after it in the graph. */
  private litAfter(seq: number[], k: number, l: Lane): Lane | undefined {
    const lanes = this.graph.lanes;
    for (let i = k + 1; i < seq.length; i++) {
      const n = lanes[seq[i]];
      if (n.junction) return n.signal >= 0 ? n : undefined;
    }
    // the plan ends before it: the nearest lit junction lane on, along the first joins
    let at: Lane | undefined = l;
    for (let depth = 0; at && depth < 4; depth++) {
      const lit = at.next.map(n => lanes[n]).find(n => n.junction && n.signal >= 0);
      if (lit) return lit;
      at = at.next.length > 0 ? lanes[at.next[0]] : undefined;
      if (at && at.junction) return undefined;
    }
    return undefined;
  }

  private needs(c: Car): boolean { return c.required; }

  /** A car whose lanes lead nowhere for its destination any more: the nearest destination it reaches from here instead. */
  private reroute(c: Car): void {
    const lane = this.graph.lanes[c.lane];
    let best = -1, bestKey = Infinity;
    this.graph.destinations.forEach((d, i) => {
      const was = c.dest;
      c.dest = i;
      const k = this.straight(c, lane, c.s);
      c.dest = was;
      if (k < bestKey) { bestKey = k; best = i; }
    });
    if (best < 0) return;
    c.dest = best;
    c.plan = [];
    this.stats.rerouted++;
  }

  /** Its arc on `to` beside where it is. */
  private mapped(c: Car, to: Lane): number {
    const p = pointAt(this.graph.lanes[c.lane], c.s);
    return project(to, p.x, p.y).arc;
  }

  /**
   * Claims every conflict zone of the junction lanes from seq[k] on (two cores back to back are one chain), all or none: free of
   * cars from another side, past them a gap where its lane gives way, and room on the road lane after the chain.
   */
  private claim(c: Car, k: number, seq: number[]): boolean {
    const lanes = this.graph.lanes;
    const chain: Lane[] = [];
    for (let i = k; i < seq.length && lanes[seq[i]].junction; i++) chain.push(lanes[seq[i]]);
    if (chain.length === 0) return true;
    const exit = k + chain.length < seq.length ? seq[k + chain.length] : -1;
    // room past it: the last car on the exit lane clear of its start
    // (a standing queue there: a car moving off the exit leaves room behind it)
    if (exit >= 0) for (const e of this.buckets[exit]) if (e.s - CAR_LENGTH < CAR_LENGTH + 1.5 && e.car.v < 3) { c.why = "room"; return false; }
    // already in the chain: cars on its lanes ahead of it that have not left (they follow; room is theirs)
    for (const l of chain)
      for (const z of l.zones) {
        if (this.holders[z.id] > 0 && this.holderLane[z.id] !== l.id) {
          // held from the other side: unless it gives way here, it asks for its turn
          if (!z.yields && (this.askLane[z.id] < 0 || this.t - this.askLast[z.id] > 0.5)) { this.askLane[z.id] = l.id; this.askSince[z.id] = this.t; }
          if (!z.yields && this.askLane[z.id] === l.id) this.askLast[z.id] = this.t;
          c.why = "zone";
          return false;
        }
        // a car on the other side has asked for its turn for long enough: no more from this side until it has gone (a zone that a
        // stream of cars from one side kept held starved the other: two cars of a meeting with no rule take turns)
        if (this.askLane[z.id] >= 0 && this.askLane[z.id] !== l.id && this.t - this.askLast[z.id] <= 0.5 && this.t - this.askSince[z.id] > 2) {
          c.why = "turn";
          return false;
        }
        if (z.yields && this.coming(z)) { c.why = "gap"; return false; }
      }
    // take them: released when its rear has passed each zone
    let start = c.odo + (lanes[c.lane].length - c.s);
    for (let i = 0; i < k - 1; i++) start += lanes[seq[i + 1]].length;
    for (const l of chain) {
      for (const z of l.zones) {
        this.holders[z.id]++;
        this.holderLane[z.id] = l.id;
        if (this.askLane[z.id] === l.id) this.askLane[z.id] = -1;
        c.claims.push({ zone: z.id, lane: l.id, until: start + z.out + CAR_LENGTH });
      }
      c.claimed.push(l.id);
      start += l.length;
    }
    return true;
  }

  /** A car on the other lane of a zone this lane gives way at, or on the lanes into it, would reach the zone within the accepted gap. */
  private coming(z: Zone): boolean {
    const lanes = this.graph.lanes;
    const check = (lane: number, before: number, depth: number): boolean => {
      for (const e of this.buckets[lane]) {
        const d = before + z.otherAt - e.s;
        if (e.s - CAR_LENGTH > z.otherOut && before === 0) continue;   // past it
        if (d < -CAR_LENGTH) continue;
        if (d < 2 || d / Math.max(e.car.v, 0.1) < GAP_ACCEPT) return true;
      }
      if (depth >= 2 || before > 80) return false;
      for (const p of lanes[lane].prev) if (check(p, before + lanes[p].length, depth + 1)) return true;
      return false;
    };
    return check(z.other, 0, 0);
  }

  /** Gives back every zone it holds (it stops before the junction after all). */
  private unclaim(c: Car): void {
    for (const cl of c.claims) { this.holders[cl.zone]--; if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1; }
    c.claims = [];
    c.claimed = [];
  }

  private release(c: Car): void {
    if (c.claims.length === 0) return;
    const keep: Car["claims"] = [];
    for (const cl of c.claims) {
      if (c.odo > cl.until) { this.holders[cl.zone]--; if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1; }
      else keep.push(cl);
    }
    c.claims = keep;
  }

  // ---- moving ----

  /** Moves a car on along its lanes; false when it has left the world (arrived, or lost at a dead end). */
  private move(c: Car, ds: number): boolean {
    const lanes = this.graph.lanes;
    const before = c.s;
    c.s += ds;
    c.odo += ds;
    if (c.from >= 0) c.fromArc += ds;
    // its stop line crossed: what the light showed (the checks)
    const lane = lanes[c.lane];
    if (lane.stop && before < lane.stop.at && c.s >= lane.stop.at) this.crossed(c, lane);
    const arc = this.destArc(c, c.lane);
    if (arc <= c.s && before <= arc + 1e-6) { this.stats.arrived++; return false; }
    while (c.s > lanes[c.lane].length) {
      const over = c.s - lanes[c.lane].length;
      const next = c.plan.length > 0 ? c.plan.shift()! : this.choose(c, lanes[c.lane]);
      if (next < 0) { this.stats.lost++; return false; }
      const i = c.claimed.indexOf(next);
      if (i >= 0) c.claimed.splice(i, 1);
      c.lane = next;
      c.s = over;
      c.from = -1;
      c.hist.push({ lane: next, start: c.odo - over });
      if (c.hist.length > 4) c.hist.shift();
      const nl = lanes[next];
      if (nl.stop && nl.stop.at <= c.s) this.crossed(c, nl);
      const a2 = this.destArc(c, next);
      if (a2 <= c.s) { this.stats.arrived++; return false; }
    }
    return true;
  }

  private crossed(c: Car, lane: Lane): void {
    const lanes = this.graph.lanes;
    const nextId = c.plan.length > 0 ? c.plan[0] : -1;
    const to = this.litAfter([c.lane, ...c.plan], 0, lane);
    if (!to || to.group < 0) return;
    const sg = this.graph.signals[to.signal];
    const a = stateAt(sg, to.group, this.t);
    if (a === "red" || a === "redAmber") this.stats.redRuns.push({ car: c.id, signal: to.signal, group: to.group, t: this.t, aspect: a });
    if (this.record) {
      const cycle = Math.fround(sg.cycle);
      let ct = (this.t + Math.fround(sg.offset)) % cycle;
      if (ct < 0) ct += cycle;
      this.stats.crossings.push({ signal: to.signal, group: to.group, at: this.t, cycleTime: ct, aspect: a });
    }
  }

  private remove(c: Car): void {
    for (const cl of c.claims) { this.holders[cl.zone]--; if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1; }
    c.claims = [];
    const i = this.cars.indexOf(c);
    if (i >= 0) this.cars.splice(i, 1);
  }

  // ---- changing lanes ----

  private tryChange(c: Car): void {
    if (c.wantSide === 0) return;
    if (c.from >= 0 || c.claimed.length > 0 || this.t - c.changedAt < 3) { c.changeWhy = "busy"; return; }
    const lanes = this.graph.lanes;
    const lane = lanes[c.lane];
    const toId = c.wantSide < 0 ? lane.right : lane.left;
    if (toId < 0) return;
    const ranges = c.wantSide < 0 ? lane.changeRight : lane.changeLeft;
    let inside = false;
    for (let i = 0; i + 1 < ranges.length; i += 2) if (c.s - CAR_LENGTH >= ranges[i] && c.s <= ranges[i + 1]) inside = true;
    if (!inside) { c.changeWhy = "window"; return; }
    const to = lanes[toId];
    const q = this.mapped(c, to);
    if (q < CAR_LENGTH || q > to.length - 1) { c.changeWhy = "ends"; return; }
    // the gaps it needs on the lane it goes to (smaller when it must)
    const must = c.mustChange;
    let lead: Entry | null = null, follow: Entry | null = null;
    for (const e of this.buckets[toId]) {
      if (e.car === c) continue;
      if (e.s >= q) { if (!lead || e.s < lead.s) lead = e; }
      else if (!follow || e.s > follow.s) follow = e;
    }
    const ahead = lead ? lead.s - CAR_LENGTH - q : Infinity;
    const behind = follow ? q - CAR_LENGTH - follow.s : Infinity;
    const needAhead = must ? 1.0 : Math.max(2, c.v * 0.5);
    const needBehind = must ? Math.max(1.0, (follow?.car.v ?? 0) * 0.5) : Math.max(3, (follow?.car.v ?? 0) * 0.9);
    if (ahead < needAhead || behind < needBehind) { c.changeWhy = ahead < needAhead ? "ahead" : "behind"; return; }
    // its line moves over; it eases across, leaving a ghost on the old lane until it is clear of it
    const p = pointAt(lane, c.s), pn = pointAt(to, q);
    const lat = (p.x - pn.x) * -pn.dy + (p.y - pn.y) * pn.dx;
    c.from = c.lane;
    c.fromArc = c.s;
    c.lane = toId;
    c.s = q;
    c.lat = lat;
    c.plan = [];
    c.changedAt = this.t;
    // its body is on the new lane now (the old one keeps only its ghost while it eases across)
    c.hist = [{ lane: toId, start: c.odo - q }];
    this.buckets[toId].push({ car: c, s: q });
    this.buckets[toId].sort((a, b) => a.s - b.s || a.car.id - b.car.id);
    this.stats.changes++;
  }

  // ---- reading it ----

  /** Where a car is drawn: its centre, heading (unit) and the four corners of its body. */
  body(c: Car): { x: number; y: number; dx: number; dy: number; corners: number[] } {
    const lanes = this.graph.lanes;
    const front = pointAt(lanes[c.lane], c.s);
    let rear: { x: number; y: number };
    if (c.s >= CAR_LENGTH) rear = pointAt(lanes[c.lane], c.s - CAR_LENGTH);
    else {
      // on the lane behind it, by the odometer
      let found: { x: number; y: number } | null = null;
      for (let i = c.hist.length - 1; i >= 0; i--) {
        const h = c.hist[i];
        if (h.lane === c.lane) continue;
        const at = c.odo - CAR_LENGTH - h.start;
        if (at >= 0 && at <= lanes[h.lane].length + 0.01) { found = pointAt(lanes[h.lane], at); break; }
      }
      rear = found ?? { x: front.x - front.dx * CAR_LENGTH, y: front.y - front.dy * CAR_LENGTH };
    }
    let dx = front.x - rear.x, dy = front.y - rear.y;
    const len = Math.hypot(dx, dy);
    if (len < 0.5) { dx = front.dx; dy = front.dy; } else { dx /= len; dy /= len; }
    // left normal of its lane, for the lane change's sideways part
    const ox = -front.dy * c.lat, oy = front.dx * c.lat;
    const fx = front.x + ox, fy = front.y + oy;
    const cx = fx - dx * CAR_LENGTH * 0.5, cy = fy - dy * CAR_LENGTH * 0.5;
    const hw = CAR_WIDTH * 0.5, hl = CAR_LENGTH * 0.5;
    const nx = -dy, ny = dx;
    const corners = [
      cx + dx * hl + nx * hw, cy + dy * hl + ny * hw,
      cx + dx * hl - nx * hw, cy + dy * hl - ny * hw,
      cx - dx * hl - nx * hw, cy - dy * hl - ny * hw,
      cx - dx * hl + nx * hw, cy - dy * hl + ny * hw,
    ];
    return { x: cx, y: cy, dx, dy, corners };
  }

  /** Cars standing longer than `seconds` (a gridlock shows as many of them). */
  stuck(seconds: number): Car[] {
    return this.cars.filter(c => c.still > seconds);
  }

  /** A short text of every car's place (the determinism check compares two runs' texts). */
  fingerprint(): string {
    return this.cars.map(c => `${c.id}:${c.lane}:${c.s.toFixed(3)}:${c.v.toFixed(3)}`).join("|");
  }

  waiting(): number {
    let n = 0;
    for (const q of this.queue) n += q;
    return n;
  }
}
