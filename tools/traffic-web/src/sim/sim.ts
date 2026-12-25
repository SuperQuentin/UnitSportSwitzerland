// #2085, #2101: a simple, deterministic traffic simulation on RoadGen's lane graph (graph.ts): cars, riders, walkers and trams.
// Fixed time step, one seeded random stream: the same region and seed give the same run. No DOM.
//
// Each step:
//  1. generators queue movers at their rates (Poisson) and start them where there is room, each with a destination by the shares;
//  2. every mover decides its acceleration (IDM: following the one ahead along its planned lanes and on the lanes they share, its
//     lanes' limits and curves, its own pace) and the points it must stop at: a red or amber light it can stop for, a junction it may
//     not enter yet, a zebra a walker is on or coming to, a tram stop, the end of a lane it must leave. A mover enters a junction lane
//     (or a zebra) only when it holds every conflict zone of the junction lanes ahead (claimed at once, in mover order, so no two
//     claim one zone from two sides and no claimer waits on another's zone), with room past it; where its lane gives way it also
//     waits for a gap in the other's traffic. Walkers step onto a lit crossing only on a green with time left;
//  3. all move (none past the one ahead or a stop point), then the cars that want and can change lanes do, one by one.
// The lights are signals.ts's stateAt on the plan's own clock.

import { stateAt as planState } from "../signals.ts";
import { rulesOf } from "../region.ts";
import type { Aspect, Group, Rules, Signal } from "../region.ts";
import { BUS, CAR, CAR_LENGTH, CHANGE_COST, MODE_NAMES, MODE_PARAMS, RIDER, TRAM, WALKER, changesOf, costTo, driven, paceOf, pointAt, usable } from "./graph.ts";
import type { Graph, Lane, Mode, ModeParams, Spot, Zone } from "./graph.ts";
import { Random } from "./random.ts";
import { JunctionTurns, moveOf } from "./turns.ts";

// ---- the driver (IDM, Treiber 2000); each mode's body and figures in graph.ts's MODE_PARAMS ----
const AMBER_BRAKE = 3.0;  // on amber a car stops if it can at this, else it goes (as the game's AmberBrake); a tram at its service brake
const HARD_BRAKE = 6.0;   // m/s^2: the most a car brakes for a light it would not clear before the red (a tram: 2.8)
const LOOK = 120;         // m ahead a mover plans and reads
const WALK_BAND = 1.0;     // m: of a walker's zone on another lane, the band either side of the crossing (a walker's 1.5 m less its body)
const ASK_HOLD = 1.5;      // s: an ask for a turn stands this long without being renewed
const ZIPPER = 2.0;        // s: at a merge, one giving way that has stood this long takes its turn (a zipper)
const GAP_ACCEPT = 4.5;   // s: one that gives way goes when the other's next is further than this (the game's AcceptGap)
const START_LAG = [0.2, 0.6];   // s: a standing car starts this long after it may
const CHANGE_TIME = 2.5;  // s a lane change takes from one line to the other
const SPAWN_QUEUE = 40;   // movers waiting at a generator at most
const SIBLING = 15;       // m: one on a path off the same lane is still ahead of the next this far into it
const LAST_GREEN = 2.5;   // s: a walker steps onto a lit crossing only with this much green left (the game's LastGreen)
const RIGHT_ON_RED = 3.0; // m/s: a rider turning right on red where the arm allows it (5.18, #711)
const RED_TURN_STOP = 1.0; // s: a car stands this long at its red line before it turns on red (HTA s. 144(19): after stopping; #2228)
const STOP_DWELL = 1.0;   // s: a car stands this long at a stop sign's line before it goes on (HTA s. 136(1)(a): stop, then yield; #2228)
const STOP_AT_LINE = 2.5; // m: within this of its stop line a standing car has stopped there
const TURN_ARRIVE = 12;   // m: at a turn-taking junction a car arrives (takes its place in the order) this far from its line
const END_BAND = 4.0;
/** Per mode: how much faster than a car it takes a curve (its lane's `vmax` is a car's), and twice the root of its accel x brake (IDM). */
const BEND: Record<number, number> = {}, IDM_ROOT: Record<number, number> = {};
for (const [m, p] of Object.entries(MODE_PARAMS)) { BEND[+m] = Math.sqrt(p.lateral / 2.0); IDM_ROOT[+m] = 2 * Math.sqrt(p.accel * p.brake); }

/** What can hold a mover (`Car.why`), by the number the steps keep it as; those the steps ask for by name. */
const WHYS = ["free", "lead", "red", "amber", "redTurn", "halt", "pxo", "room", "zone", "turn", "gap", "end", "stopSign", "turnOrder"];
const FREE = 0, LEAD = 1, RED = 2, HALT = 5, ZONE = 8, TURN = 9;

/**
 * A group's aspect as the drivers read it. Ontario's flashing green (an advance green, HTA s. 144(12); #2228) is a green. A turn
 * arrow that goes dark (a protected-permissive turn, OTM Book 12 s. 3.6: #2231's left arrow, #2246's shared right arrow; never a BRT
 * left's own head) is the 4th section of its approach's ball head, lit only for its green and amber (#2265): "off" while a ball of its
 * approach is green (the turn goes on that green, giving way to all that crosses it: `Car.dark`), and the ball's amber where the plan
 * has the arrow red behind an amber ball (the driver sees the amber ball: an arrow from dark straight to red stopped turners at once).
 */
function stateAt(sg: Signal, group: number, t: number): Aspect {
  const s = planState(sg, group, t);
  if (s === "flashingGreen") return "green";
  if (s !== "red" || !sharedArrow(sg, group)) return s;
  for (let h = 0; h < sg.groups.length; h++)
    if (sg.groups[h].kind === "car" && sg.groups[h].arm === sg.groups[group].arm && planState(sg, h, t) === "amber") return "amber";
  return s;
}

/** Whether a group is an arrow on a shared head: a left or right arrow, not on a head of its own, that goes dark in its cycle. */
const shared = new WeakMap<Group, boolean>();
function sharedArrow(sg: Signal, group: number): boolean {
  const g = sg.groups[group];
  let s = shared.get(g);
  if (s === undefined) {
    s = (g.kind === "leftArrow" || g.kind === "rightArrow") && !g.ownHead && g.intervals.some(iv => iv[0] === "off");
    shared.set(g, s);
  }
  return s;
}

export interface Car {
  id: number;
  mode: Mode;
  /** its body: length and width (m); its own top speed (a rider's or walker's pace) */
  len: number; wid: number; top: number;
  lane: number;
  /** its front, m along its lane */
  s: number;
  v: number;
  dest: number;
  /** the generator it came from */
  gen: number;
  habit: number;
  /** total metres driven: zones are released by it */
  odo: number;
  /** lanes after this one it will take */
  plan: number[];
  /** the lanes it was on before, with the odometer at their start (its body spans them) */
  hist: { lane: number; start: number }[];
  /** sideways from its lane's line (m, left positive) while it changes lanes, and the lane it left */
  lat: number; from: number; fromArc: number;
  /** the zones it holds: released when its odometer passes `until`; a crosswalk's (a gate) with where its front reaches it */
  claims: { zone: number; lane: number; until: number; reach?: number }[];
  /** lanes ahead whose zones it holds (a prefix of its junction lanes), and the zebra zones on road lanes it holds */
  claimed: number[];
  gates: number[];
  goAt: number;
  still: number;
  amberGo: number;
  /** the lane whose line it stood at on green, first in line, waiting for a gap to turn left (-1 none): it clears on the amber or the
   * red (#2246: a permissive left's "sneaker", in the junction already, as Ontario drivers do), and its crossing is no red run */
  sneak: number;
  /** the junction lane it turns onto on its red (#2228, right turn on red; -1 none): stopped at the line, it gives way to all there */
  redTurn: number;
  /** #2265: the junction lane it turns onto on its dark arrow (-1 none): permissive on its approach's green, it gives way to all there */
  dark: number;
  /** #2228: the junction lane it has stopped for at its stop sign (-1 none); the turn-taking site it is known to and its lane there */
  stoppedFor: number; turnSite: number; turnPath: number;
  changedAt: number;
  born: number;
  /** the cycles (s) of the lit junctions it has crossed (a tram's timetable allows a wait at each) */
  litCycles: number;
  /** a tram's seconds standing behind other traffic on lanes it shares (street track: as late as the cars it queues with) */
  queuedShared: number;
  /** a tram's stops served (lane:arc) and when its doors close at the one it stands at (-1 none) */
  served: string[];
  dwellUntil: number;
  /** last step's wishes */
  wantSide: number;
  mustChange: boolean;
  /** what holds it this step (lead, red, amber, room, zone, gap, turn, halt, end, free), for the checks and the page */
  why: string;
  /** the mover it follows this step (-1 none), and the lane of the zone it waits at (-1 none) */
  lead: number;
  waitFor: number;
  /** why its last wish to change lanes was not done (busy, window, ends, ahead, behind) */
  changeWhy: string;
  /** its route needs the lane change it wants */
  required: boolean;
}

export interface Crossing { mode: Mode; signal: number; group: number; at: number; cycleTime: number; aspect: Aspect }

export interface Stats {
  spawned: number; arrived: number; lost: number; noWay: number; dropped: number; rerouted: number;
  /** per mode bit: made and arrived */
  made: Record<number, number>; done: Record<number, number>;
  redRuns: { car: number; mode: Mode; signal: number; group: number; t: number; aspect: Aspect }[];
  /** cars that turned on their red after stopping (#2228: right on red, left one-way into one-way) */
  redTurns: number;
  /** #2265: cars that turned on their dark arrow (a protected-permissive turn on its approach's green), giving way */
  darkTurns: number;
  /** #2228 turn-taking junctions: cars that stopped at a stop sign, arrived at a site, steps two crossing ways were inside together (0) */
  signStops: number; turnArrivals: number; turnClashes: number;
  /** #2228: steps a car held at a PXO's yield line for a walker on it; car passes over a PXO with a walker on its crosswalk */
  pxoHolds: number; pxoPasses: number;
  /** #2265: cars whose way a timed ban in force lengthened when they set off: they plan round the banned turn */
  timedBanTurns: number;
  /** #2265: cars set off while a timed ban closed the only way to one of their generator's destinations (another one taken) */
  timedBanClosed: number;
  /** #2265: cars that took a junction lane a timed ban closed although they had a lawful way on (always 0) */
  timedBanRuns: number;
  /** #2228: turns on red from an arm signed NO TURN ON RED (always 0) */
  signedRedTurns: number;
  crossings: Crossing[];
  longestStill: number;
  /** Who stood longest, where and why (for the checks). */
  longestWho: string;
  changes: number;
  /** seconds cars stood giving way to walkers, riders and trams (a zone whose other side is one of them) */
  yieldSeconds: Record<number, number>;
  /** trams: each trip's generator, start, end and length (m) */
  tramTrips: { gen: number; born: number; at: number; dist: number; litCycles: number; queuedShared: number }[];
  /** tram stops served */
  halts: number;
}

// ---- the figures every step reads ----
//
// A step looks at every mover and at the lanes around it: some thousand movers' figures spread over as many objects are mostly out of
// the processor's caches, and waiting for them was two thirds of a step's time. So the figures the steps read over and over are in
// typed arrays, one per figure, by the mover's slot (`Movers`) or the lane's number (`Lanes`); a `Car` reads its own from there.

function grown<T extends Float64Array | Int32Array | Uint8Array>(a: T, size: number): T {
  const b = new (a.constructor as new (n: number) => T)(size);
  b.set(a);
  return b;
}

const SLOTS = 512;
const doubles = () => new Float64Array(SLOTS), ints = () => new Int32Array(SLOTS), bytes = () => new Uint8Array(SLOTS);

/** The movers' figures by slot (a slot is free again once its mover has left). Those `Car` has too are explained there. */
class Movers {
  slots = SLOTS;
  s = doubles(); v = doubles(); odo = doubles(); len = doubles(); top = doubles(); still = doubles(); lat = doubles(); fromArc = doubles();
  goAt = doubles();
  id = ints(); lane = ints(); dest = ints(); from = ints(); lead = ints(); waitFor = ints(); turnSite = ints();
  amberGo = ints(); sneak = ints(); redTurn = ints(); dark = ints();
  mode = bytes(); why = bytes(); mustChange = bytes(); required = bytes();
  /** its wish to change lanes plus one: 0 right, 1 none, 2 left */
  side = bytes();
  /** how many junction lanes and gates it holds, and the odometer at which the first of its claims ends (`noteClaims`) */
  claimed = ints(); gates = ints(); claimEnd = doubles();
  /** its plan: `planned` lanes from slot x `planRoom` on */
  planRoom = 32;
  plan = new Int32Array(SLOTS * 32);
  planned = ints();
  /** of its plan (`notePlan`; `fresh`: these are for its plan as it is now): its length, the place of its destination's lane among those
   * it is to drive (0 its own, k plan's k - 1, -1 none), whether it can go no further (there, or no way on), whether its last lane leads
   * nowhere (2: not looked at yet) */
  fresh = bytes(); planLength = doubles(); destAt = ints(); planEnds = bytes(); deadEnd = bytes();
  /** its way on from its lane, for the lane, destination and bans it was read for (`route`): where its destination is on the lane
   * (Infinity: not on it), its cost after the lane; the same for the lanes right and left of it (NaN: none it may use) with the cost from
   * their starts */
  routeLane = ints(); routeDest = ints(); routeBans = ints();
  ownArc = doubles(); ownNext = doubles();
  rightArc = doubles(); rightNext = doubles(); rightCost = doubles(); leftArc = doubles(); leftNext = doubles(); leftCost = doubles();
  /** worked out at an arc of its lane, kept while it stands there (a queue's cars stand at the very same arc), each with the arc it is
   * for (NaN: none): its wish to change lanes, the speed the curves allow it, its arcs on the lanes beside it */
  wishS = doubles(); wishSide = bytes(); wishMust = bytes(); wishRequired = bytes();
  curveS = doubles(); curveV = doubles();
  mapS = doubles(); mapLane = ints(); mapRight = doubles(); mapLeft = doubles();

  /** Twice the slots. */
  grow(): void {
    const all = this as unknown as Record<string, unknown>;
    for (const k of Object.keys(all)) {
      const a = all[k];
      if (a instanceof Float64Array || a instanceof Int32Array || a instanceof Uint8Array) all[k] = grown(a, a.length * 2);
    }
    this.slots *= 2;
  }

  /** Room for longer plans (many lanes of a few metres). */
  widenPlans(): void {
    const was = this.plan, room = this.planRoom;
    this.planRoom = room * 2;
    this.plan = new Int32Array(this.slots * this.planRoom);
    for (let i = 0; i < this.slots; i++) for (let k = 0; k < room; k++) this.plan[i * room * 2 + k] = was[i * room + k];
  }

  /** Its plan is empty. */
  clearPlan(i: number): void { this.planned[i] = 0; this.fresh[i] = 0; this.curveS[i] = NaN; }
}

/** A `Car` over its slot's figures (once it has left the roads they are the next mover's). */
class Mover implements Car {
  private readonly m: Movers;
  readonly slot: number;
  readonly id: number;
  readonly mode: Mode;
  readonly len: number;
  readonly wid: number;
  gen: number;
  habit: number;
  born: number;
  hist: Car["hist"];
  claims: Car["claims"] = [];
  claimed: number[] = [];
  gates: number[] = [];
  stoppedFor = -1;
  turnPath = -1;
  changedAt = -1e9;
  litCycles = 0;
  queuedShared = 0;
  served: string[] = [];
  dwellUntil = -1;
  changeWhy = "";

  constructor(m: Movers, slot: number, id: number, mode: Mode, top: number, habit: number, lane: number, s: number, v: number, dest: number, gen: number, born: number) {
    const P = MODE_PARAMS[mode];
    this.m = m; this.slot = slot; this.id = id; this.mode = mode; this.len = P.length; this.wid = P.width;
    this.gen = gen; this.habit = habit; this.born = born;
    this.hist = [{ lane, start: -s }];
    m.s[slot] = s; m.v[slot] = v; m.odo[slot] = 0; m.len[slot] = P.length; m.top[slot] = top; m.still[slot] = 0; m.lat[slot] = 0;
    m.fromArc[slot] = 0; m.goAt[slot] = -1; m.id[slot] = id; m.lane[slot] = lane; m.dest[slot] = dest; m.from[slot] = -1; m.lead[slot] = -1;
    m.waitFor[slot] = -1; m.turnSite[slot] = -1; m.amberGo[slot] = -1; m.sneak[slot] = -1; m.redTurn[slot] = -1; m.dark[slot] = -1;
    m.mode[slot] = mode; m.why[slot] = FREE; m.mustChange[slot] = 0; m.required[slot] = 0; m.side[slot] = 1;
    m.claimed[slot] = 0; m.gates[slot] = 0; m.claimEnd[slot] = Infinity;
    m.clearPlan(slot);
    m.routeLane[slot] = -1; m.wishS[slot] = NaN; m.mapS[slot] = NaN;
  }

  get s() { return this.m.s[this.slot]; } set s(x) { this.m.s[this.slot] = x; }
  get v() { return this.m.v[this.slot]; } set v(x) { this.m.v[this.slot] = x; }
  get odo() { return this.m.odo[this.slot]; } set odo(x) { this.m.odo[this.slot] = x; }
  get top() { return this.m.top[this.slot]; } set top(x) { this.m.top[this.slot] = x; }
  get still() { return this.m.still[this.slot]; } set still(x) { this.m.still[this.slot] = x; }
  get lat() { return this.m.lat[this.slot]; } set lat(x) { this.m.lat[this.slot] = x; }
  get fromArc() { return this.m.fromArc[this.slot]; } set fromArc(x) { this.m.fromArc[this.slot] = x; }
  get goAt() { return this.m.goAt[this.slot]; } set goAt(x) { this.m.goAt[this.slot] = x; }
  get lane() { return this.m.lane[this.slot]; } set lane(x) { this.m.lane[this.slot] = x; }
  get dest() { return this.m.dest[this.slot]; } set dest(x) { this.m.dest[this.slot] = x; }
  get from() { return this.m.from[this.slot]; } set from(x) { this.m.from[this.slot] = x; }
  get lead() { return this.m.lead[this.slot]; } set lead(x) { this.m.lead[this.slot] = x; }
  get waitFor() { return this.m.waitFor[this.slot]; } set waitFor(x) { this.m.waitFor[this.slot] = x; }
  get turnSite() { return this.m.turnSite[this.slot]; } set turnSite(x) { this.m.turnSite[this.slot] = x; }
  get amberGo() { return this.m.amberGo[this.slot]; } set amberGo(x) { this.m.amberGo[this.slot] = x; }
  get sneak() { return this.m.sneak[this.slot]; } set sneak(x) { this.m.sneak[this.slot] = x; }
  get redTurn() { return this.m.redTurn[this.slot]; } set redTurn(x) { this.m.redTurn[this.slot] = x; }
  get dark() { return this.m.dark[this.slot]; } set dark(x) { this.m.dark[this.slot] = x; }
  get why() { return WHYS[this.m.why[this.slot]]; } set why(x) { this.m.why[this.slot] = WHYS.indexOf(x); }
  get wantSide() { return this.m.side[this.slot] - 1; } set wantSide(x) { this.m.side[this.slot] = x + 1; }
  get mustChange() { return this.m.mustChange[this.slot] !== 0; } set mustChange(x) { this.m.mustChange[this.slot] = x ? 1 : 0; }
  get required() { return this.m.required[this.slot] !== 0; } set required(x) { this.m.required[this.slot] = x ? 1 : 0; }
  /** (a copy: only `Simulation` changes a plan) */
  get plan(): number[] { const at = this.slot * this.m.planRoom; return Array.from(this.m.plan.subarray(at, at + this.m.planned[this.slot])); }
}

// what a lane has (`Lanes.has`)
const JUNCTION = 1, STOPS = 2, HALTS = 4, ZONES = 8;

/** The lanes' figures by number, worked out once from the graph. */
class Lanes {
  readonly length: Float64Array;
  /** bits: JUNCTION (it is one), STOPS (a stop line, at `stopAt`), HALTS, ZONES */
  readonly has: Uint8Array;
  readonly stopAt: Float64Array;
  /** where each lane's points begin in the three arrays after it: their arcs, the speeds their curves allow a car, and the next point of
   * the lane slower than this one (-1 none), as only those can hold a mover back more than it does */
  readonly points: Int32Array;
  readonly cum: Float64Array;
  readonly vmax: Float64Array;
  readonly slower: Int32Array;
  /** where each lane's `shares` begin in the arrays after it */
  readonly shares: Int32Array;
  readonly shareLane: Int32Array;
  readonly shareFrom: Float64Array;
  readonly shareTo: Float64Array;
  readonly shareOtherFrom: Float64Array;
  readonly shareOtherTo: Float64Array;
  /** the lanes merging into it, those into a lane sharing it from its start too (null: only one leads into it) */
  readonly into: (number[] | null)[] = [];
  /** a junction lane's siblings: the junction lanes leaving the lanes before it beside it (null: none) */
  readonly siblings: (number[] | null)[] = [];
  /** its next lanes by number */
  readonly next: number[][] = [];
  /** the lit junction lane its stop line is for where a plan ends before it (`litAfter`) */
  readonly lit: (Lane | undefined)[] = [];
  /** per piece of the lane (between two points), the pieces of the lane left or right of it the nearest place may lie on: first, last */
  readonly nearLeft: (Int32Array | null)[] = [];
  readonly nearRight: (Int32Array | null)[] = [];

  constructor(lanes: Lane[]) {
    const n = lanes.length;
    this.length = new Float64Array(n); this.has = new Uint8Array(n); this.stopAt = new Float64Array(n);
    this.points = new Int32Array(n + 1); this.shares = new Int32Array(n + 1);
    for (const l of lanes) { this.points[l.id + 1] = this.points[l.id] + l.cum.length; this.shares[l.id + 1] = this.shares[l.id] + l.shares.length; }
    this.cum = new Float64Array(this.points[n]); this.vmax = new Float64Array(this.points[n]); this.slower = new Int32Array(this.points[n]).fill(-1);
    const shares = this.shares[n];
    this.shareLane = new Int32Array(shares); this.shareFrom = new Float64Array(shares); this.shareTo = new Float64Array(shares);
    this.shareOtherFrom = new Float64Array(shares); this.shareOtherTo = new Float64Array(shares);
    for (const l of lanes) {
      const id = l.id, at = this.points[id];
      this.length[id] = l.length;
      this.has[id] = (l.junction ? JUNCTION : 0) | (l.stop ? STOPS : 0) | (l.halts.length > 0 ? HALTS : 0) | (l.zones.length > 0 ? ZONES : 0);
      this.stopAt[id] = l.stop ? l.stop.at : NaN;
      this.cum.set(l.cum, at); this.vmax.set(l.vmax, at);
      for (let i = l.cum.length - 2; i >= 0; i--) {
        let j = at + i + 1;
        while (j >= 0 && this.vmax[j] >= l.vmax[i]) j = this.slower[j];
        this.slower[at + i] = j;
      }
      l.shares.forEach((sh, i) => {
        const k = this.shares[id] + i;
        this.shareLane[k] = sh.lane; this.shareFrom[k] = sh.from; this.shareTo[k] = sh.to; this.shareOtherFrom[k] = sh.otherFrom; this.shareOtherTo[k] = sh.otherTo;
      });
      // (a rider's lane and the car lane into one car path; and the lanes into a lane sharing this one from its start: a car and a rider
      // entering a street from two paths, each on its own lane of it)
      let into: number[] | null = null;
      if (l.prev.length > 1 || l.shares.some(sh => sh.from < 1 && sh.otherFrom < 1)) {
        into = l.prev.slice();
        for (const sh of l.shares) if (sh.from < 1 && sh.otherFrom < 1) for (const q of lanes[sh.lane].prev) if (!into.includes(q)) into.push(q);
      }
      this.into.push(into);
      const siblings: number[] = [];
      if (l.junction) for (const p of l.prev) for (const sib of lanes[p].next) if (sib !== id && lanes[sib].junction) siblings.push(sib);
      this.siblings.push(siblings.length > 0 ? siblings : null);
      this.next.push(l.next.slice().sort((a, b) => a - b));
      // the nearest lit junction lane on, along the first joins
      let lit: Lane | undefined, on: Lane | undefined = l;
      for (let depth = 0; on && depth < 4; depth++) {
        lit = on.next.map(k => lanes[k]).find(k => k.junction && k.signal >= 0);
        if (lit) break;
        on = on.next.length > 0 ? lanes[on.next[0]] : undefined;
        if (on && on.junction) break;
      }
      this.lit.push(lit);
      this.nearLeft.push(null); this.nearRight.push(null);
    }
  }
}

/** The index of the last point of a lane at or before arc s (its last but one at most). */
function pieceAt(cum: Float64Array, s: number): number {
  let lo = 0, hi = cum.length - 1;
  while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
  return lo;
}

/** The square of the distance from (x, y) to piece i of a lane. */
function pieceDist2(l: Lane, i: number, x: number, y: number): number {
  const p = l.pts, ax = p[i * 2], ay = p[i * 2 + 1], dx = p[i * 2 + 2] - ax, dy = p[i * 2 + 3] - ay;
  const l2 = dx * dx + dy * dy;
  const t = l2 > 1e-12 ? Math.min(1, Math.max(0, ((x - ax) * dx + (y - ay) * dy) / l2)) : 0;
  const ex = ax + dx * t - x, ey = ay + dy * t - y;
  return ex * ex + ey * ey;
}

/**
 * The pieces of `to` the place nearest a point of piece `i` of `l` can lie on, into near[2i], near[2i + 1]: by the piece's middle, all
 * not further than the nearest by more than the piece's length (and a millimetre or two, far over the rounding).
 */
function nearPieces(l: Lane, i: number, to: Lane, near: Int32Array): void {
  const p = l.pts, x = (p[i * 2] + p[i * 2 + 2]) / 2, y = (p[i * 2 + 1] + p[i * 2 + 3]) / 2;
  const slack = Math.hypot(p[i * 2 + 2] - p[i * 2], p[i * 2 + 3] - p[i * 2 + 1]) + 0.003;
  let least = Infinity;
  for (let j = 0; j + 1 < to.cum.length; j++) least = Math.min(least, pieceDist2(to, j, x, y));
  const reach = Math.sqrt(least) + slack;
  let first = -1, last = -1;
  for (let j = 0; j + 1 < to.cum.length; j++) if (Math.sqrt(pieceDist2(to, j, x, y)) <= reach) { if (first < 0) first = j; last = j; }
  near[i * 2] = Math.max(0, first); near[i * 2 + 1] = last;
}

/** What a generator's movers choose among, under the timed bans in force (`banEpoch`): its shares' weights, whether a ban shut one, and per destination its lanes, the best first. */
interface GeneratorPlan { bans: number; weights: number[]; shut: boolean; spots: Map<number, Spot[]> }

export class Simulation {
  readonly graph: Graph;
  /** whose rules the drivers follow (#2216, the region's `rules`, Switzerland's when absent); P5 of #2183 reads its columns */
  readonly rules: Rules;
  readonly dt: number;
  t = 0;
  /** the movers on the roads by number (each new one is the last); only the steps and `adopt` change it */
  readonly cars: Car[] = [];
  /** their figures by slot, the slots in the order of `cars`, the mover in each slot, and the slots free again */
  private readonly m = new Movers();
  private slots = new Int32Array(SLOTS);
  private readonly inSlot: Mover[] = [];
  private readonly freeSlots: number[] = [];
  readonly stats: Stats = {
    spawned: 0, arrived: 0, lost: 0, noWay: 0, dropped: 0, rerouted: 0, made: { 1: 0, 2: 0, 4: 0, 8: 0, 16: 0 }, done: { 1: 0, 2: 0, 4: 0, 8: 0, 16: 0 },
    redRuns: [], redTurns: 0, darkTurns: 0, signStops: 0, turnArrivals: 0, turnClashes: 0, pxoHolds: 0, pxoPasses: 0, timedBanTurns: 0, timedBanClosed: 0, timedBanRuns: 0, signedRedTurns: 0, crossings: [], longestStill: 0, longestWho: "", changes: 0, yieldSeconds: { 2: 0, 4: 0, 8: 0 }, tramTrips: [], halts: 0,
  };
  /** keep every crossing of a stop line (the checks read them); off in the page */
  record = true;
  /** which modes it makes (bits): the page's toggles */
  modes = CAR | RIDER | WALKER | TRAM | BUS;
  private readonly rng: Random;
  private nextId = 1;
  private readonly queue: number[];
  private readonly nextAt: number[];
  private readonly holders: Int32Array;     // per zone: how many hold it
  private readonly holderLane: Int32Array;  // per zone: the lane its holders are on
  private readonly askLane: Int32Array;     // per zone: the lane of one waiting its turn there (-1 none)
  private readonly askSince: Float64Array;
  private readonly askLast: Float64Array;
  private readonly lanes: Lanes;
  /**
   * per lane, the movers on it (or in its way) by their arc: `filled` entries from `start` on (their arcs and slots), of the `space` it
   * has there. They are made once a step, after the moves; the next step's start only takes off what the lane changes left (`stale`).
   */
  private entryS = new Float64Array(4096);
  private entryOf = new Int32Array(4096);
  private entryCount = 0;
  private readonly start: Int32Array;
  private readonly space: Int32Array;
  private readonly filled: Int32Array;
  /** per lane, the longest body among them, m */
  private readonly longest: Float64Array;
  /** the lanes with any */
  private readonly used: number[] = [];
  private readonly stale: { lane: number; slot: number; s: number }[] = [];
  /** per signal, the index of its first group in the arrays below; per group, its aspect at `aspectAt`, and what was read ahead of it */
  private readonly groupBase: number[] = [];
  private readonly aspects: Aspect[] = [];
  private readonly aspectAt: Float64Array;
  private readonly amberFor: Float64Array;
  private readonly amberForAt: Float64Array;
  private readonly greenIn: Float64Array;
  private readonly greenInAt: Float64Array;
  /** what `decide` found: the acceleration, and the room to the one ahead or a stop point */
  private acc = 0;
  private room = 0;
  private accels = new Float64Array(0);
  private rooms = new Float64Array(0);
  private readonly mergers = new Map<number, { slot: number; s: number }[]>();
  private readonly rate: number;
  /** #2228: the unlit junctions whose cars take turns (all-way stops, first to arrive), and each car junction lane's (-1 none) */
  private readonly turnSites: JunctionTurns[] = [];
  private readonly siteOf: Int32Array;

  /** `start`: the clock (s) it starts at, empty roads (the lights are on their own clock: the page starts it where they are). */
  /** #2265: the local civil time at t = 0 (Monday 0, minutes after midnight) the timed turn bans are read by */
  clock: { day: number; minute: number };

  constructor(graph: Graph, seed: number, opts: { dt?: number; rate?: number; start?: number; clock?: { day: number; minute: number } } = {}) {
    this.graph = graph;
    this.clock = opts.clock ?? { day: 0, minute: 8 * 60 };
    this.rules = rulesOf(graph.region);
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
    this.lanes = new Lanes(graph.lanes);
    this.start = new Int32Array(graph.lanes.length);
    this.space = new Int32Array(graph.lanes.length);
    this.filled = new Int32Array(graph.lanes.length);
    this.longest = new Float64Array(graph.lanes.length);
    let groups = 0;
    for (const sg of graph.signals) { this.groupBase.push(groups); groups += sg.groups.length; }
    for (let i = 0; i < groups; i++) this.aspects.push("off");
    this.aspectAt = new Float64Array(groups).fill(NaN);
    this.amberFor = new Float64Array(groups);
    this.amberForAt = new Float64Array(groups).fill(NaN);
    this.greenIn = new Float64Array(groups);
    this.greenInAt = new Float64Array(groups).fill(NaN);
    this.destDriven = Uint8Array.from(graph.destinations, d => driven(d.mode) ? 1 : 0);
    this.plans = graph.generators.map(() => ({ bans: -1, weights: [], shut: false, spots: new Map() }));
    this.siteOf = new Int32Array(graph.lanes.length).fill(-1);
    this.findTurnSites();
    this.findPxos();
  }

  /**
   * The junctions where cars take turns (#2228): car junction lanes of an all-way stop or a first-to-arrive junction, joined into one
   * site where their zones meet (a junction's lanes meet one another: opposite throughs through the turns). Ways cross where a zone
   * joins them (they meet or merge into one exit).
   */
  /** The walkers' crossings of each PXO (#2228): crossing lane -> its yield line's distance before the crosswalk. */
  private readonly pxoWalks = new Map<number, number>();
  get pxoCount(): number { return this.graph.region.pxos?.length ?? 0; }

  /** Finds each PXO's crossing lanes: a crossing whose middle lies within half the walk line of the PXO's (and runs along it). */
  private findPxos(): void {
    for (const x of this.graph.region.pxos ?? []) {
      const hx = Math.cos(x.heading), hy = Math.sin(x.heading);
      for (const l of this.graph.lanes) {
        if (l.kind !== "crossing" || l.length < 1) continue;
        const m = pointAt(l, l.length / 2);
        if (Math.hypot(m.x - x.at[0], m.y - x.at[1]) > x.length / 2 + 2 || Math.abs(m.dx * hx + m.dy * hy) < 0.7) continue;
        this.pxoWalks.set(l.id, x.yieldLine);
      }
    }
  }

  /** A walker on crossing lane `walk` (or its other direction): at a PXO, the cars wait until it has left the whole roadway. */
  private walkerOn(walk: number): boolean {
    const l = this.graph.lanes[walk];
    for (const id of [walk, l.reverse]) {
      if (id < 0) continue;
      for (let e = this.start[id], end = e + this.filled[id]; e < end; e++) if (this.m.mode[this.entryOf[e]] === WALKER) return true;
    }
    return false;
  }

  private findTurnSites(): void {
    const lanes = this.graph.lanes;
    const parent = new Int32Array(lanes.length).map((_, i) => i);
    const root = (i: number): number => { while (parent[i] !== i) i = parent[i] = parent[parent[i]]; return i; };
    const taking = (l: Lane) => l.junction && (l.modes & CAR) !== 0 && (l.src.control?.junction === "allWayStop" || l.src.control?.junction === "firstToArrive");
    for (const l of lanes) if (taking(l)) for (const z of l.zones) if (taking(lanes[z.other])) parent[root(l.id)] = root(z.other);
    const index = new Map<number, number>();
    const crosses = (a: number, b: number) => a !== b && lanes[a].zones.some(z => z.other === b);
    for (const l of lanes) {
      if (!taking(l)) continue;
      const r = root(l.id);
      let s = index.get(r);
      if (s === undefined) { s = this.turnSites.length; index.set(r, s); this.turnSites.push(new JunctionTurns(crosses)); }
      this.siteOf[l.id] = s;
    }
  }

  /**
   * The turn-taking sites before the cars decide (#2228): a car on its junction lane is inside, one past it has left; cars not seen
   * for a while (rerouted, gone) are forgotten; two crossing ways inside together are counted (never, where the rule holds).
   */
  private turnsStep(): void {
    if (this.turnSites.length === 0) return;
    for (let k = 0; k < this.cars.length; k++) {
      if (this.m.turnSite[this.slots[k]] < 0) continue;
      const c = this.cars[k];
      const site = this.turnSites[c.turnSite];
      if (c.lane === c.turnPath) { site.enter(c.id); site.seen(c.id, this.t); }
      else if (!site.knows(c.id) || c.hist.some(h => h.lane === c.turnPath)) { site.leave(c.id); c.turnSite = -1; c.turnPath = -1; }
    }
    for (const site of this.turnSites) {
      site.forget(this.t);
      if (site.insideClashes() > 0) this.stats.turnClashes++;
    }
  }

  /**
   * Whether car `c`, `toStart` m before junction lane `to` (`gap` to the one ahead), must wait at its line (#2228): at a stop sign's
   * arm until it has stood there (HTA s. 136(1)(a)); at an all-way stop or a first-to-arrive junction until its turn (HTA s. 135(2)-(3)),
   * the first at its line in its lane taking its place in the order. Sets why.
   */
  private waitsItsTurn(c: Car, to: Lane, toStart: number, gap: number): boolean {
    const ctl = to.src.control!;
    const toLine = toStart - (ctl.stopBack ?? 0);
    const first = gap >= toStart - 0.5;   // none ahead short of the junction
    if (ctl.arm === "stop" && c.stoppedFor !== to.id) {
      if (first && toLine < STOP_AT_LINE && c.v < 0.1 && c.still >= STOP_DWELL) { c.stoppedFor = to.id; this.stats.signStops++; }
      else { c.why = "stopSign"; return true; }
    }
    const s = this.siteOf[to.id];
    if (s < 0 || !first || toLine > TURN_ARRIVE) return false;
    const site = this.turnSites[s];
    if (!site.knows(c.id)) {
      const p = to.pts;
      site.arrive(c.id, to.id, p[Math.min(p.length - 2, 6)] - p[0], p[Math.min(p.length - 1, 7)] - p[1], moveOf(to.move), this.t);
      this.stats.turnArrivals++;
      c.turnSite = s; c.turnPath = to.id;
    } else site.seen(c.id, this.t);
    if (site.mayGo(c.id)) return false;
    c.why = "turnOrder";
    return true;
  }

  /** Turn-taking sites and their cars (the page and the checks). */
  get turnSiteCount(): number { return this.turnSites.length; }

  // ---- one step ----

  step(): void {
    const dt = this.dt;
    this.generate();
    this.freshen();
    const cars = this.cars as Mover[], m = this.m, slots = this.slots, lanes = this.lanes, count = cars.length;
    if (this.accels.length < count) { this.accels = new Float64Array(count * 2); this.rooms = new Float64Array(count * 2); }
    const accel = this.accels, limit = this.rooms;
    // the cars that must change lanes and wait for it, by the lane they go to (the zipper: that lane lets them in)
    this.mergers.clear();
    for (let k = 0; k < count; k++) {
      const i = slots[k];
      if (m.mustChange[i] === 0 || m.v[i] > 3 || m.side[i] === 1) continue;
      const lane = this.graph.lanes[m.lane[i]], to = m.side[i] < 1 ? lane.right : lane.left;
      if (to < 0) continue;
      (this.mergers.get(to) ?? this.mergers.set(to, []).get(to)!).push({ slot: i, s: this.mapped(i, m.side[i] - 1) });
    }
    this.turnsStep();
    for (let k = 0; k < count; k++) {
      const i = slots[k];
      if (this.destDriven[m.dest[i]] !== 0) this.closedNow();
      if (m.routeLane[i] !== m.lane[i] || m.routeDest[i] !== m.dest[i] || m.routeBans[i] !== this.banEpoch) this.route(i);
      this.extendPlan(i);
      this.decide(i, cars[k]);
      accel[k] = this.acc;
      limit[k] = this.room;
    }
    const gone: Mover[] = [];
    for (let k = 0; k < count; k++) {
      const i = slots[k], was = m.v[i];
      let v = Math.max(0, was + accel[k] * dt);
      let ds = (was + v) * 0.5 * dt;
      if (ds > limit[k]) { ds = Math.max(0, limit[k]); v = Math.min(v, ds / dt); }
      m.v[i] = v;
      const still = v < 0.1 ? m.still[i] + dt : 0;
      m.still[i] = still;
      const mode = m.mode[i], why = m.why[i], waitFor = m.waitFor[i];
      if (mode === TRAM && v < 0.5 && why === LEAD && this.graph.lanes[m.lane[i]].shares.length > 0) {
        const lead = m.lead[i] >= 0 ? cars[this.indexOf(m.lead[i])] : undefined;
        if (lead && lead.mode !== TRAM) cars[k].queuedShared += dt;
      }
      if (still > this.stats.longestStill && why !== HALT) {
        const c = cars[k];
        this.stats.longestStill = still;
        this.stats.longestWho = `${MODE_NAMES[c.mode]} ${c.id} on lane ${c.lane} s ${c.s.toFixed(1)}, why ${c.why}${c.waitFor >= 0 ? ` for lane ${c.waitFor}` : ""}`;
      }
      // a car standing for a walker, rider or tram it gives way to
      if (mode === CAR && v < 0.1 && waitFor >= 0) {
        const p = this.primary(this.graph.lanes[waitFor]);
        if (p !== CAR) this.stats.yieldSeconds[p] = (this.stats.yieldSeconds[p] ?? 0) + dt;
      }
      const lat = m.lat[i];
      if (Math.abs(lat) > 0) {
        const step = (dt / CHANGE_TIME) * 3.2;
        const left = Math.abs(lat) <= step ? 0 : lat - Math.sign(lat) * step;
        m.lat[i] = left;
        if (Math.abs(left) < 0.6) m.from[i] = -1;
      }
      // (most only go on along their lane: not over its stop line, its end or their destination)
      const s = m.s[i], on = s + ds, lane = m.lane[i], stop = lanes.stopAt[lane];
      if (on <= lanes.length[lane] && !(s < stop && on >= stop) && on < this.ownArc(i)) {
        m.s[i] = on;
        m.odo[i] += ds;
        if (m.from[i] >= 0) m.fromArc[i] += ds;
      } else if (!this.move(cars[k], ds)) gone.push(cars[k]);
      if (m.odo[i] > m.claimEnd[i]) this.release(cars[k]);
    }
    for (const c of gone) { if (c.turnSite >= 0) this.turnSites[c.turnSite].leave(c.id); this.remove(c); }
    this.bucket();
    for (let k = 0; k < cars.length; k++) if (m.side[slots[k]] !== 1 && driven(cars[k].mode)) this.tryChange(cars[k]);
    this.t += dt;
  }

  run(seconds: number): void {
    const n = Math.round(seconds / this.dt);
    for (let i = 0; i < n; i++) this.step();
  }

  /** A lane's first mode (car, then tram, rider, walker): whose rules its zones carry. */
  primary(l: Lane): Mode {
    return (l.modes & (CAR | BUS) ? CAR : l.modes & TRAM ? TRAM : l.modes & RIDER ? RIDER : WALKER) as Mode;
  }

  // ---- generators ----

  private generate(): void {
    const g = this.graph;
    for (let k = 0; k < g.generators.length; k++) {
      const gen = g.generators[k];
      const mode = gen.mode;
      while (this.nextAt[k] <= this.t) {
        if (this.modes & mode) {
          if (this.queue[k] < SPAWN_QUEUE) this.queue[k]++;
          else this.stats.dropped++;
        }
        this.nextAt[k] += this.rng.exponential(gen.perSecond * this.rate);
      }
      if (this.queue[k] === 0) continue;
      if (!(this.modes & mode)) { this.queue[k] = 0; continue; }
      // a destination by the shares, among those its lanes reach
      const closed = this.closedNow(), plan = this.plans[k];
      if (plan.bans !== this.banEpoch) {
        plan.bans = this.banEpoch;
        plan.weights = gen.shares.map(s => gen.spots.some(p => isFinite(this.costOf(s.dest)[p.lane])) ? s.weight : 0);
        plan.shut = closed.key !== "" && gen.shares.some((s, i) => plan.weights[i] === 0 && s.weight > 0 && gen.spots.some(p => isFinite(g.destinations[s.dest].cost[p.lane])));
        plan.spots.clear();
      }
      const pick = this.rng.weighted(plan.weights);
      if (pick < 0) { this.queue[k]--; this.stats.noWay++; continue; }
      if (plan.shut) this.stats.timedBanClosed++;
      const dest = gen.shares[pick].dest;
      const cost = this.costOf(dest);
      const P = MODE_PARAMS[mode];
      const free = g.destinations[dest].cost;
      // the lane with room, the one that reaches it cheapest first
      let spots = plan.spots.get(dest);
      if (!spots) {
        spots = gen.spots.filter(p => isFinite(cost[p.lane])).sort((a, b) => (cost[a.lane] - a.arc / g.lanes[a.lane].limit) - (cost[b.lane] - b.arc / g.lanes[b.lane].limit));
        plan.spots.set(dest, spots);
      }
      for (const spot of spots) {
        const lane = g.lanes[spot.lane];
        // (a tram stands with its sections back along the track: it starts as far in as its length)
        const arc = mode === TRAM ? Math.min(lane.length, Math.max(spot.arc, P.length)) : spot.arc;
        const ahead = mode === WALKER ? -1 : this.nearest(spot.lane, arc, 1);
        const behind = mode === WALKER ? -1 : this.nearest(spot.lane, arc, -1);
        const gapAhead = ahead >= 0 ? this.entryS[ahead] - this.m.len[this.entryOf[ahead]] - arc : Infinity;
        if (gapAhead < Math.max(8, P.gap + 2) || (behind >= 0 && arc - this.entryS[behind] < P.length + 20)) continue;
        const habit = Math.floor(this.rng.next() * 1e9);
        // its own pace: a rider 4.5-6.5 m/s, a walker 1.1-1.5 (the habit's spread), a car or tram its lanes'
        const top = isFinite(P.top) ? P.top * (0.82 + 0.36 * ((habit % 997) / 997)) : Infinity;
        // no faster than it can stop for the one ahead and for the next stop line (an endpoint between two close lights)
        const v = Math.min(paceOf(lane, mode) * 0.7, top, Math.sqrt(2 * P.brake * Math.max(0, gapAhead - P.gap)), ahead >= 0 ? this.m.v[this.entryOf[ahead]] + 3 : Infinity,
          Math.sqrt(2 * P.brake * Math.max(0, this.stopAhead(lane, arc) - 1)));
        const car = this.make(mode, top, habit, spot.lane, arc, v, dest, k);
        if (cost !== free && cost[spot.lane] > free[spot.lane] + 1.5) this.stats.timedBanTurns++;
        this.put(spot.lane, car.slot, arc);
        this.queue[k]--;
        this.stats.spawned++;
        this.stats.made[mode]++;
        break;
      }
    }
  }

  /**
   * #2109: takes in a mover from another simulation (the editor's live rebuild keeps those on unchanged lanes): a fresh one of its
   * mode at `lane`, `s`, `v` toward `dest`, keeping its habit, pace and clock fields; put on its lane at once, so the next step's
   * generators see it.
   */
  adopt(from: Car, lane: number, dest: number, gen = -1): Car {
    const car = this.make(from.mode, from.top, from.habit, lane, from.s, from.v, dest, gen);
    car.goAt = from.goAt; car.still = from.still; car.redTurn = from.redTurn; car.dark = from.dark; car.stoppedFor = from.stoppedFor;
    car.changedAt = from.changedAt; car.born = from.born; car.served = from.served.slice();
    car.litCycles = from.litCycles; car.queuedShared = from.queuedShared;
    this.put(lane, car.slot, car.s);
    return car;
  }

  /** A mover of a mode setting off at arc s of a lane, the last of `cars`. */
  private make(mode: Mode, top: number, habit: number, lane: number, s: number, v: number, dest: number, gen: number): Mover {
    const count = this.cars.length, slot = this.freeSlots.length > 0 ? this.freeSlots.pop()! : count;
    if (slot >= this.m.slots) this.m.grow();
    if (count >= this.slots.length) this.slots = grown(this.slots, count * 2);
    const car = new Mover(this.m, slot, this.nextId++, mode, top, habit, lane, s, v, dest, gen, this.t);
    this.inSlot[slot] = car;
    this.slots[count] = slot;
    this.cars.push(car);
    return car;
  }

  /** The aspect of a signal's group now: read from the plan once for all who look at it in the step. */
  private stateNow(signal: number, group: number): Aspect {
    const i = this.groupBase[signal] + group;
    if (this.aspectAt[i] !== this.t) { this.aspectAt[i] = this.t; this.aspects[i] = stateAt(this.graph.signals[signal], group, this.t); }
    return this.aspects[i];
  }

  /** Seconds of amber left for a lit junction lane's group (0 when it is not amber). */
  private amberLeft(to: Lane): number {
    const sg = this.graph.signals[to.signal], i = this.groupBase[to.signal] + to.group;
    if (this.amberForAt[i] === this.t) return this.amberFor[i];
    let dt = 0;
    while (dt < 10 && stateAt(sg, to.group, this.t + dt) === "amber") dt += 0.1;
    this.amberForAt[i] = this.t;
    return this.amberFor[i] = dt;
  }

  /** Seconds of green left for a lit lane's group (0 when it is not green), as far as a walker asks: LAST_GREEN at most. */
  private greenLeft(to: Lane): number {
    const sg = this.graph.signals[to.signal];
    let dt = 0;
    while (dt < LAST_GREEN && stateAt(sg, to.group, this.t + dt) === "green") dt += 0.25;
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

  /** The nearest mover one that is not a walker keeps behind on a lane, ahead of (dir 1, its body reaching back over the arc too) or behind (dir -1) an arc: its entry, -1 none. */
  private nearest(lane: number, arc: number, dir: number): number {
    let best = -1;
    const S = this.entryS;
    for (let e = this.start[lane], end = e + this.filled[lane]; e < end; e++) {
      const o = this.entryOf[e];
      if (this.m.mode[o] === WALKER) continue;
      const hit = dir > 0 ? S[e] >= arc || S[e] - this.m.len[o] < arc && S[e] >= arc - 0.01 : S[e] < arc;
      if (hit && (best < 0 || (dir > 0 ? S[e] < S[best] : S[e] > S[best]))) best = e;
    }
    return best;
  }

  /** The first of a lane's entries past an arc (the one after its last when none is). */
  private firstPast(lane: number, arc: number): number {
    const S = this.entryS;
    let lo = this.start[lane], hi = lo + this.filled[lane];
    while (lo < hi) { const mid = (lo + hi) >> 1; if (S[mid] > arc) hi = mid; else lo = mid + 1; }
    return lo;
  }

  /** The place of the mover numbered `id` in `cars`, -1 when it is gone. */
  private indexOf(id: number): number {
    let lo = 0, hi = this.cars.length - 1;
    while (lo <= hi) {
      const mid = (lo + hi) >> 1, at = this.m.id[this.slots[mid]];
      if (at === id) return mid;
      if (at < id) lo = mid + 1; else hi = mid - 1;
    }
    return -1;
  }

  /**
   * A mover at arc s of a lane into the buckets (`on`), or out of them again: that lane's, and the lanes it runs in (a rider in the car
   * lane, a tram in the street) at the mapped arc.
   */
  private put(lane: number, i: number, s: number, on = true): void {
    const L = this.lanes;
    if (on) this.add(lane, i, s); else this.drop(lane, i, s);
    for (let k = L.shares[lane], end = L.shares[lane + 1]; k < end; k++) {
      const from = L.shareFrom[k], to = L.shareTo[k];
      if (!(s >= from - 0.01 && s <= to + this.m.len[i])) continue;
      const t = to > from ? Math.min(1, (s - from) / (to - from)) : 0;
      const at = L.shareOtherFrom[k] + t * (L.shareOtherTo[k] - L.shareOtherFrom[k]) + Math.max(0, s - to);
      if (on) this.add(L.shareLane[k], i, at); else this.drop(L.shareLane[k], i, at);
    }
  }

  /** Into one lane's bucket, at its place by arc and number. */
  private add(lane: number, i: number, s: number): void {
    const n = this.filled[lane], m = this.m;
    if (n === 0) { this.used.push(lane); this.longest[lane] = 0; }
    if (n === this.space[lane]) this.widen(lane);
    const S = this.entryS, O = this.entryOf, first = this.start[lane], id = m.id[i];
    let e = first + n;
    while (e > first && (S[e - 1] > s || S[e - 1] === s && m.id[O[e - 1]] > id)) { S[e] = S[e - 1]; O[e] = O[e - 1]; e--; }
    S[e] = s; O[e] = i;
    this.filled[lane] = n + 1;
    if (m.len[i] > this.longest[lane]) this.longest[lane] = m.len[i];
  }

  /** Twice the space for a lane's entries, after all the others'. */
  private widen(lane: number): void {
    const n = this.space[lane], to = this.entryCount, from = this.start[lane], space = Math.max(4, n * 2);
    if (to + space > this.entryS.length) { this.entryS = grown(this.entryS, this.entryS.length * 2 + space); this.entryOf = grown(this.entryOf, this.entryS.length); }
    this.entryS.copyWithin(to, from, from + n);
    this.entryOf.copyWithin(to, from, from + n);
    this.start[lane] = to;
    this.space[lane] = space;
    this.entryCount = to + space;
  }

  private drop(lane: number, i: number, s: number): void {
    const S = this.entryS, O = this.entryOf, end = this.start[lane] + this.filled[lane];
    for (let e = this.start[lane]; e < end; e++) {
      if (O[e] !== i || S[e] !== s) continue;
      S.copyWithin(e, e + 1, end);
      O.copyWithin(e, e + 1, end);
      this.filled[lane]--;
      return;
    }
  }

  private bucket(): void {
    const m = this.m, length = this.lanes.length;
    for (const l of this.used) this.filled[l] = 0;
    this.used.length = 0;
    this.stale.length = 0;
    // (the newest first: they are the furthest back on most lanes, so most go in at the end)
    for (let k = this.cars.length - 1; k >= 0; k--) {
      const i = this.slots[k], lane = m.lane[i];
      this.put(lane, i, m.s[i]);
      // a car changing lanes still takes room on the lane it left (its ghost), and on the lanes running in it (a rider beside it
      // rode into a car leaving the kerbside lane)
      if (m.from[i] >= 0) this.put(m.from[i], i, m.fromArc[i]);
      // and its body on the lanes behind its front (none once all its length is on its lane, the odometer's rounding aside)
      if (m.s[i] > m.len[i] + 0.01) continue;
      for (const h of this.inSlot[i].hist) if (h.lane !== lane && m.odo[i] - m.len[i] < h.start + length[h.lane]) this.put(h.lane, i, m.odo[i] - h.start);
    }
  }

  /**
   * The buckets as the step begins: nothing has moved since they were made after the last step's moves, and those that set off or
   * changed lanes since went in as they came, so only the bodies behind the cars that changed lanes (they are on the new lane now) are
   * to come off.
   */
  private freshen(): void {
    for (const x of this.stale) this.put(x.lane, x.slot, x.s, false);
    this.stale.length = 0;
  }

  // ---- routing ----

  /** The next lane after `lane` toward the destination: the cheapest of its mode, a mover's habit picking among near-equal ones. */
  private choose(i: number, lane: number): number {
    const mode = this.m.mode[i] as Mode, cost = this.costFor(this.m.dest[i], lane), lanes = this.graph.lanes, next = this.lanes.next[lane];
    const best = this.cheapest(next, mode, cost);
    if (!isFinite(best)) return -1;
    let near = 0;
    for (const n of next) if (usable(lanes[n].modes, mode) && cost[n] <= best + 1.5) near++;
    let pick = this.inSlot[i].habit % near;
    for (const n of next) if (usable(lanes[n].modes, mode) && cost[n] <= best + 1.5 && pick-- === 0) return n;
    return -1;
  }

  /** The least cost among those of `next` a mode may use (Infinity: none goes on). */
  private cheapest(next: number[], mode: Mode, cost: Float64Array): number {
    let best = Infinity;
    for (const n of next) if (usable(this.graph.lanes[n].modes, mode)) best = Math.min(best, cost[n]);
    return best;
  }

  /**
   * #2265: the route costs to destination `dest` now: the graph's, or while a timed turn ban holds, the same with its junction lanes
   * closed (OSM restriction:conditional by local time), so a car plans round a banned turn from the junctions before, not at its lane.
   */
  costOf(dest: number): Float64Array {
    const d = this.graph.destinations[dest];
    if (!driven(d.mode)) return d.cost;
    const closed = this.closedNow();
    if (closed.key === "") return d.cost;
    let cached = this.banCosts[dest];
    if (!cached || cached.key !== closed.key) {
      cached = { key: closed.key, cost: costTo(this.graph.lanes, d.spots, d.mode, closed.lanes) };
      this.banCosts[dest] = cached;
    }
    return cached.cost;
  }

  /** A car's costs toward `dest`: those of `costOf`, unless the ban leaves it no way on from `lane` (caught in a banned lane when it began): the graph's. */
  private costFor(dest: number, lane: number): Float64Array {
    const cost = this.costOf(dest);
    return isFinite(cost[lane]) ? cost : this.graph.destinations[dest].cost;
  }

  private readonly banCosts: ({ key: string; cost: Float64Array } | undefined)[] = [];
  /** counts the changes of `closed` */
  private banEpoch = 0;
  private readonly plans: GeneratorPlan[];
  /** per destination, whether its costs know the bans (1) */
  private readonly destDriven: Uint8Array;
  private closedAt = -1;
  private closed: { key: string; lanes: Set<number> } = { key: "", lanes: new Set() };
  private banLanes: number[] | null = null;

  /** The junction lanes a timed ban closes now, recomputed once a simulated minute. */
  private closedNow(): { key: string; lanes: Set<number> } {
    const minute = Math.floor(this.t / 60);
    if (minute === this.closedAt) return this.closed;
    this.closedAt = minute;
    this.banLanes ??= this.graph.lanes.filter(l => l.src.control?.bans).map(l => l.id);
    const lanes = new Set<number>();
    for (const id of this.banLanes) { const l = this.graph.lanes[id]; if (l.move & this.bannedNow(l)) lanes.add(id); }
    const key = [...lanes].join(",");
    if (key !== this.closed.key) { this.closed = { key, lanes }; this.banEpoch++; }
    return this.closed;
  }

  /** The local civil time now: weekday (Monday 0) and minute, from `clock` at t = 0. */
  localNow(): { day: number; minute: number } {
    const m = this.clock.day * 1440 + this.clock.minute + Math.floor(this.t / 60);
    const week = ((m % 10080) + 10080) % 10080;
    return { day: Math.floor(week / 1440), minute: week % 1440 };
  }

  /** The moves (SignalMoves bits) a timed ban forbids now from the approach of junction lane `l` (#2265, `TimeWindow.Contains`). */
  bannedNow(l: Lane): number {
    const bans = l.src.control?.bans;
    if (!bans) return 0;
    const { day, minute } = this.localNow();
    let moves = 0;
    for (const b of bans)
      for (const w of b.windows) {
        const on = (d: number) => (w.days & (1 << d)) !== 0;
        const holds = w.from === w.to ? on(day)
          : w.from < w.to ? on(day) && minute >= w.from && minute < w.to
          : minute >= w.from ? on(day) : minute < w.to && on((day + 6) % 7);
        if (holds) { moves |= b.moves; break; }
      }
    return moves;
  }

  private extendPlan(i: number): void {
    const m = this.m, length = this.lanes.length, own = m.lane[i];
    // (it reaches as far as it need, by more than the sums' rounding, or can go no further)
    if (m.fresh[i] !== 0 && (m.planEnds[i] !== 0 || length[own] - m.s[i] + m.planLength[i] > LOOK + 1e-3)) return;
    let ahead = length[own] - m.s[i], at = i * m.planRoom, n = m.planned[i], ends = false;
    for (let k = 0; k < n && ahead < LOOK; k++) ahead += length[m.plan[at + k]];
    while (ahead < LOOK) {
      const last = n > 0 ? m.plan[at + n - 1] : own;
      const next = this.destArc(m.dest[i], last) >= 0 ? -1 : this.choose(i, last);
      if (next < 0) { ends = true; break; }
      if (n === m.planRoom) { m.widenPlans(); at = i * m.planRoom; }
      m.plan[at + n++] = next;
      ahead += length[next];
    }
    if (m.fresh[i] === 0 || n !== m.planned[i]) { m.planned[i] = n; this.notePlan(i); }
    if (ends) m.planEnds[i] = 1;
  }

  /** What `Movers` keeps of a mover's plan (`Movers.fresh`), read from its plan now. */
  private notePlan(i: number): void {
    const m = this.m, at = i * m.planRoom, dest = m.dest[i];
    let length = 0, destAt = this.destArc(dest, m.lane[i]) >= 0 ? 0 : -1;
    for (let k = 0; k < m.planned[i]; k++) {
      length += this.lanes.length[m.plan[at + k]];
      if (destAt < 0 && this.destArc(dest, m.plan[at + k]) >= 0) destAt = k + 1;
    }
    m.planLength[i] = length;
    m.destAt[i] = destAt;
    m.planEnds[i] = 0;
    m.deadEnd[i] = 2;
    m.curveS[i] = NaN;
    m.fresh[i] = 1;
  }

  /** Where a destination is on a lane, m (-1: not on it). */
  private destArc(dest: number, lane: number): number {
    const spots = this.graph.destinations[dest].spots;
    for (let k = 0; k < spots.length; k++) if (spots[k].lane === lane) return spots[k].arc;
    return -1;
  }

  /** Where a mover's destination is on its lane (Infinity: not on it). */
  private ownArc(i: number): number {
    const m = this.m;
    if (m.routeLane[i] === m.lane[i] && m.routeDest[i] === m.dest[i]) return m.ownArc[i];
    const arc = this.destArc(m.dest[i], m.lane[i]);
    return arc >= 0 ? arc : Infinity;
  }

  /** Reads a mover's way on from its lane and from those beside it (`Movers.routeLane` and on): it is the same from all along the lane. */
  private route(i: number): void {
    const m = this.m, id = m.lane[i], dest = m.dest[i], mode = m.mode[i] as Mode, lane = this.graph.lanes[id];
    // (to another destination, or with a lane opened or closed by a ban: what is kept of its plan may not hold)
    if (m.routeDest[i] !== dest || m.routeBans[i] !== this.banEpoch) m.fresh[i] = 0;
    m.routeLane[i] = id; m.routeDest[i] = dest; m.routeBans[i] = this.banEpoch;
    m.wishS[i] = NaN;
    const arc = this.destArc(dest, id);
    m.ownArc[i] = arc >= 0 ? arc : Infinity;
    if (!driven(mode) || lane.junction) return;
    m.ownNext[i] = this.cheapest(lane.next, mode, this.costFor(dest, id));
    for (const right of [true, false]) {
      const to = right ? lane.right : lane.left;
      let there = NaN, next = NaN, cost = NaN;
      if (to >= 0 && usable(this.graph.lanes[to].modes, mode)) {
        const costs = this.costFor(dest, to), at = this.destArc(dest, to);
        there = at >= 0 ? at : Infinity; next = this.cheapest(this.graph.lanes[to].next, mode, costs); cost = costs[to];
      }
      if (right) { m.rightArc[i] = there; m.rightNext[i] = next; m.rightCost[i] = cost; }
      else { m.leftArc[i] = there; m.leftNext[i] = next; m.leftCost[i] = cost; }
    }
  }

  /**
   * The route's time from arc s on `lane` as it may go from there: straight on, or by a lane change whose window is still ahead (the
   * cost-to-go from a lane's start, `cost`, may count a change its car has already passed). `arc` and `next`: as for `straight`.
   */
  private via(mode: Mode, lane: Lane, s: number, arc: number, next: number, cost: number): number {
    const own = this.straight(mode, lane, s, arc, next);
    if (isFinite(own)) return own;
    // (a lane's windows are in order along it: the last one ends last)
    const L = lane.changeLeft, R = lane.changeRight, need = s + CAR_LENGTH + 5;
    if (L.length > 0 && L[L.length - 1] > need || R.length > 0 && R[R.length - 1] > need) return cost - s / lane.limit;
    return Infinity;
  }

  /** The route's time from arc s on `lane` without changing lanes (Infinity: it does not get there): to its destination at `arc` on it, else to its end and on, `next` the cost from there. */
  private straight(mode: Mode, lane: Lane, s: number, arc: number, next: number): number {
    const pace = paceOf(lane, mode);
    if (arc >= s && isFinite(arc)) return (arc - s) / pace;
    return (lane.length - s) / pace + next;
  }

  // ---- deciding ----

  /** The lane change a car wants: `side`, `mustChange` and `required`. */
  private wish(i: number, lane: Lane): void {
    const m = this.m, s = m.s[i], mode = m.mode[i] as Mode;
    if (m.wishS[i] === s) { m.side[i] = m.wishSide[i]; m.mustChange[i] = m.wishMust[i]; m.required[i] = m.wishRequired[i]; return; }
    // (route keys: lane changes still needed first, then seconds; graph.ts)
    const own = this.straight(mode, lane, s, m.ownArc[i], m.ownNext[i]);
    const ownChanges = isFinite(own) ? changesOf(own) : Infinity;
    let best = own - 0.5, required = false, windowEnd = Infinity, want = 0;
    for (let side = -1; side <= 1; side += 2) {
      const next = side < 0 ? m.rightNext[i] : m.leftNext[i], arc = side < 0 ? m.rightArc[i] : m.leftArc[i];
      if (isNaN(next)) continue;
      // (even from that lane's very end it would need no fewer changes and save too little: no matter where on it it would be)
      const least = next - 1e-6;
      if (arc === Infinity && isFinite(next) && changesOf(least) >= ownChanges && (required || least + CHANGE_COST >= best)) continue;
      const there = this.via(mode, this.graph.lanes[side < 0 ? lane.right : lane.left], this.mapped(i, side), arc, next, side < 0 ? m.rightCost[i] : m.leftCost[i]);
      if (!isFinite(there)) continue;
      // a change its route needs anyway: as soon as it can (one the route can make later counts as needed now)
      if (changesOf(there) < ownChanges) {
        if (!required || there < best) { best = there; want = side; required = true; }
      } else if (!required && there + CHANGE_COST < best) { best = there + CHANGE_COST; want = side; }
    }
    if (required) {
      const ranges = want < 0 ? lane.changeRight : lane.changeLeft;
      for (let k = 0; k + 1 < ranges.length; k += 2) if (ranges[k + 1] > s) { windowEnd = ranges[k + 1]; break; }
    }
    // it must (and takes smaller gaps) where its lane leads nowhere for it, or its last chance is near
    const must = want !== 0 && (!isFinite(own) || (required && windowEnd - s < 50));
    m.side[i] = want + 1; m.mustChange[i] = must ? 1 : 0; m.required[i] = required ? 1 : 0;
    // no lane here leads to its destination any more (it missed its chance): it goes where it still can, as a driver would
    if (!isFinite(own) && want === 0) { this.reroute(this.inSlot[i]); return; }
    m.wishS[i] = s; m.wishSide[i] = want + 1; m.wishMust[i] = must ? 1 : 0; m.wishRequired[i] = required ? 1 : 0;
  }

  /** What mover `c`, in slot `i`, does this step: its acceleration and its room, into `acc` and `room`. */
  private decide(i: number, c: Mover): void {
    const g = this.graph, lanes = g.lanes, m = this.m, L = this.lanes;
    const id = m.lane[i], mode = m.mode[i] as Mode, s = m.s[i], v = m.v[i];
    const P = MODE_PARAMS[mode];
    m.waitFor[i] = -1;
    // its wish to change lanes (cars; done after the move)
    m.side[i] = 1;
    m.mustChange[i] = 0;
    if (driven(mode) && (L.has[id] & JUNCTION) === 0 && m.claimed[i] === 0) this.wish(i, lanes[id]);

    // standing short of a crosswalk it claimed (its queue stopped): the walkers may cross meanwhile; it claims again as it moves on
    if (v < 0.1 && m.gates[i] > 0) this.ungate(c);

    // the speed it wants: the limit, its own pace and the curves ahead (taken at its mode's sideways acceleration)
    const bend = BEND[mode];
    if (m.curveS[i] !== s) { m.curveV[i] = this.curveSpeed(i, bend, P.brake); m.curveS[i] = s; }
    let v0 = m.curveV[i];

    // the one ahead along its lanes
    const plan = m.plan, planAt = i * m.planRoom, planned = m.planned[i];
    const S = this.entryS, O = this.entryOf, number = m.id[i];
    let gap = Infinity, leader = -1;
    if (mode !== WALKER) {
      let dist = -s, l = id;
      for (let k = -1; k < planned && dist < LOOK; k++) {
        if (k >= 0) l = plan[planAt + k];
        // (the nearest back, not the nearest front: a car behind a tram's front on its stretch of street went on to the car beyond
        // it and drove through the tram)
        const filled = this.filled[l];
        if (filled > 0) {
          const longest = this.longest[l];
          for (let e = k < 0 ? this.firstPast(l, s + 1e-6) : this.start[l], end = this.start[l] + filled; e < end; e++) {
            if (dist + S[e] - longest >= gap) break;
            const o = O[e];
            if (o === i || m.mode[o] === WALKER) continue;
            const gp = dist + S[e] - m.len[o];
            if (gp < gap) { gap = gp; leader = o; }
          }
        }
        // lanes merging into this one (a rider's lane and the car lane into one car path): one nearer the merge on another of them
        // is ahead, a tie to the earlier one (they entered side by side)
        const into = k >= 0 && dist < 30 ? L.into[l] : null;
        if (into !== null) {
          const mine = k === 0 ? id : plan[planAt + k - 1];
          for (let j = 0; j < into.length; j++) {
            const p = into[j];
            if (p === mine) continue;
            const length = L.length[p], first = this.start[p], end = first + this.filled[p];
            // (from the first one nearer the merge than it)
            let e = end;
            while (e > first && !(length - S[e - 1] > dist + 1e-6)) e--;
            for (; e < end; e++) {
              const o = O[e];
              // (not one standing for its light before the merge: a car past its own line followed riders queued at their red into
              // the same path, for 8 minutes)
              // (nor one standing for a gap, a zone or its turn: a rider giving way to walkers at the end of its bike track kept the
              // cars of J15's south arm waiting through their green)
              if (o === i || m.mode[o] === WALKER || m.lane[o] !== p || m.v[o] < 0.5 && m.why[o] !== LEAD && m.why[o] !== FREE) continue;
              const theirs = length - S[e];
              if (theirs === dist && m.id[o] > number) continue;
              const gp = dist - theirs - m.len[o];
              if (gp < gap) { gap = gp; leader = o; }
            }
          }
        }
        // a junction lane ahead: those that left the same lane onto its sibling paths are still ahead until they part
        const siblings = k >= 0 ? L.siblings[l] : null;
        if (siblings !== null)
          for (let j = 0; j < siblings.length; j++) {
            const sib = siblings[j];
            for (let e = this.start[sib], end = e + this.filled[sib]; e < end; e++) {
              if (S[e] > SIBLING) break;
              const o = O[e];
              if (o === i || m.mode[o] === WALKER) continue;
              const gp = dist + S[e] - m.len[o];
              if (gp < gap) { gap = gp; leader = o; }
            }
          }
        if (gap < Infinity) break;
        dist += L.length[l];
      }
    }

    // changing lanes: still behind the car ahead on the lane it is leaving until it is across
    if (m.from[i] >= 0) {
      const from = m.from[i], arc = m.fromArc[i], longest = this.longest[from];
      for (let e = this.firstPast(from, arc + 1e-6), end = this.start[from] + this.filled[from]; e < end; e++) {
        if (S[e] - longest - arc >= gap) break;
        const o = O[e];
        if (o === i || m.mode[o] === WALKER) continue;
        const gp = S[e] - m.len[o] - arc;
        if (gp < gap) { gap = gp; leader = o; }
      }
    }
    // a car that needs a lane change the car beside it ahead keeps it from: it drops back behind that car
    if (m.side[i] !== 1 && (m.mustChange[i] !== 0 || m.required[i] !== 0) && c.changeWhy === "ahead") {
      const to = m.side[i] < 1 ? lanes[id].right : lanes[id].left;
      if (to >= 0) {
        const q = this.mapped(i, m.side[i] - 1);
        for (let e = this.start[to], end = e + this.filled[to]; e < end; e++) {
          const o = O[e];
          if (o === i || m.mode[o] === WALKER || S[e] < q - m.len[o]) continue;
          const gp = S[e] - m.len[o] - q - 1;
          if (gp < gap) { gap = gp; leader = o; }
          break;
        }
      }
    }
    let vLead = leader >= 0 ? m.v[leader] : 0;
    // a car that must change onto this lane and stands beside it just ahead: let it in (the zipper)
    if (this.mergers.size > 0 && driven(mode)) {
      const waiting = this.mergers.get(id);
      if (waiting)
        for (const w of waiting) {
          if (w.slot === i || w.s <= s + 0.5 || w.s - s > 40) continue;
          const gp = w.s - m.len[w.slot] - s;
          if (gp < gap) { gap = gp; vLead = 0; leader = w.slot; }
        }
    }
    m.lead[i] = leader >= 0 ? m.id[leader] : -1;

    // where it must stop: lights, junctions and zebras it may not enter, tram stops, the end of a lane it must leave
    let stopAt = Infinity;
    let along = -s;
    const brake = v * v / (2 * P.brake);
    const amberBrake = mode === TRAM ? P.brake : AMBER_BRAKE, hardBrake = mode === TRAM ? 2.8 : HARD_BRAKE;
    // (the lanes it is to drive: k = 0 its own, k > 0 its plan's k - 1)
    for (let k = 0; k <= planned && along < LOOK; k++) {
      const at = k === 0 ? id : plan[planAt + k - 1], has = L.has[at];
      const nextAt = k < planned ? plan[planAt + k] : -1;
      // (nothing to stop for on it, and no junction to enter after it: on to the next)
      if ((has & (STOPS | HALTS)) === 0 && nextAt >= 0 && mode !== WALKER && m.destAt[i] !== k
        && ((has & JUNCTION) !== 0 || (has & ZONES) === 0 && (L.has[nextAt] & JUNCTION) === 0)) { along += L.length[at]; continue; }
      const l = lanes[at], nextLane = nextAt >= 0 ? lanes[nextAt] : null;
      // a stop line on this lane: the light of the junction lane after it
      if (l.stop && along + l.stop.at >= -0.01 && mode !== WALKER) {
        const to = this.litAfter(i, k, l);
        if (to && to.group >= 0 && c.sneak !== l.id) {
          const a = this.stateNow(to.signal, to.group);
          const toLine = along + l.stop.at;
          // its turn arrow dark (#2265): it goes on its approach's green, giving way to all that crosses it, as the game's cars do
          if (a === "off" && sharedArrow(g.signals[to.signal], to.group)) c.dark = to.id;
          else if (c.dark === to.id) c.dark = -1;
          if (a === "red" || a === "redAmber") {
            // a rider turning right on red where the arm allows it goes on, slowly (5.18)
            const sg = g.signals[to.signal];
            if (mode === RIDER && to.move === 4 && sg.arms[sg.groups[to.group]?.arm]?.bikeRightOnRed) v0 = Math.min(v0, Math.max(RIGHT_ON_RED, Math.sqrt(RIGHT_ON_RED * RIGHT_ON_RED + 2 * P.brake * Math.max(0, toLine))));
            // a car turning right on red where the rules allow it (#2228): stopped at the line, it goes on into the junction, whose
            // zones it gives way at, all of them (free)
            else if (a === "red" && this.redTurnAllowed(c, k, to) && (c.redTurn === to.id || toLine < 2 && v < 0.1 && c.still >= RED_TURN_STOP)) {
              c.redTurn = to.id; c.why = "redTurn";
            }
            else if (c.amberGo !== l.id || v * v / (2 * Math.max(0.1, toLine)) < hardBrake) {
              stopAt = Math.min(stopAt, toLine - 0.3); c.why = "red";
              // the first at the line asks for its turn on red and amber, before its green (riders on their longer green held a
              // right-turn zone through a car's 4 s green)
              if (a === "redAmber" && toLine < 2) this.askAhead(i, k);
            }
          } else if (a === "amber") {
            // it stops if it can at its amber brake; else it goes, if it is over the line before the red at the speed it will drive
            // there (no faster than the junction's limit and its first curve); else it stops harder. One that went checks again as
            // it nears the line (the dilemma zone: a car 66 m out at 20 m/s went, slowed for the turn and crossed on red)
            const decel = v * v / (2 * Math.max(0.1, toLine));
            let vLine = Math.min(v, paceOf(to, mode));
            for (let i = 0; i < to.cum.length && to.cum[i] < 10; i++) vLine = Math.min(vLine, Math.sqrt((to.vmax[i] * bend) ** 2 + 2 * P.brake * Math.max(0, toLine)));
            const late = toLine / Math.max(1, Math.min(v, vLine)) > this.amberLeft(to);
            if (c.amberGo !== l.id) {
              if (decel <= amberBrake || (late && decel <= hardBrake)) { stopAt = Math.min(stopAt, toLine - 0.3); c.why = "amber"; }
              else c.amberGo = l.id;
            } else if (late && decel <= hardBrake) { stopAt = Math.min(stopAt, toLine - 0.3); c.why = "amber"; c.amberGo = -1; }
          }
        }
      }
      // a tram stop on this lane: it stands with its front at the sign, doors 14-26 s, then on
      if (mode === TRAM && l.halts.length > 0)
        for (const h of l.halts) {
          const key = `${l.id}:${h}`;
          if (along + h < -0.05 || c.served.includes(key)) continue;
          if (along + h < 0.6 && v < 0.2) {
            if (c.dwellUntil < 0) c.dwellUntil = this.t + 14 + (c.habit % 1200) / 100;
            if (this.t >= c.dwellUntil) { c.served.push(key); c.dwellUntil = -1; this.stats.halts++; continue; }
          }
          stopAt = Math.min(stopAt, along + h);
          c.why = "halt";
          break;
        }
      if (stopAt < Infinity) {
        // stopping for the light before the junction it claimed: its zones are free again for the others (not for a light past them:
        // the next junction's red behind J5a's zones took them away every other step, and it drove in without them)
        if ((L.has[id] & JUNCTION) === 0 && m.claimed[i] > 0 && this.placeOf(i, c.claimed[0]) > k) this.unclaim(c);
        // and the crosswalks ahead it has not reached (one claimed on green and held through the red kept the walkers off it)
        if (m.gates[i] > 0) this.ungate(c);
        break;
      }
      // a zebra over this road lane (its zones on a road lane): held before the mover's front reaches it
      if (!l.junction && l.zones.length > 0) {
        let held = false;
        for (const z of l.zones) {
          const toZone = along + z.at;
          if (toZone < -c.len || c.gates.includes(z.id)) continue;
          // a PXO (#2228, HTA s. 140(1)(c)): no car passes its yield line while a walker is anywhere on the crosswalk, the far half too
          const yieldLine = driven(mode) ? this.pxoWalks.get(z.other) : undefined;
          if (yieldLine !== undefined && this.walkerOn(z.other)) {
            if (toZone > yieldLine - 0.5) {
              if (toZone <= brake + yieldLine + 6) { stopAt = Math.min(stopAt, Math.max(0, toZone - yieldLine)); held = true; c.why = "pxo"; this.stats.pxoHolds++; break; }
            } else if (toZone < 0 && toZone > -z.out - c.len) this.stats.pxoPasses++;
          }
          if (toZone > brake + 6) continue;
          // (a crosswalk just before a junction: only if the junction's zones could be taken too, else it waits at the line: a turning
          // car waiting for a gap stood on the crosswalk through the walkers' green)
          const beforeJunction = nextLane !== null && nextLane.junction && !c.claimed.includes(nextLane.id) && l.length - z.at < 8;
          if (beforeJunction && !this.claim(c, k, true)) { stopAt = Math.min(stopAt, Math.max(0, toZone - 0.5)); held = true; break; }
          if (!this.gate(c, l, z, along, gap, vLead)) { stopAt = Math.min(stopAt, Math.max(0, toZone - 0.5)); held = true; break; }
        }
        if (held) break;
      }
      // a walker at a lit crossing: on its green, with time left to be on it (else it stands back from the kerb, and what it claimed
      // on the way is free again: it claimed 6 m out and walked on at red)
      // (also from a crossing straight onto the next, each by its own light: a walker took two back-to-back crossings on the first
      // one's green and walked onto the second on red)
      if (mode === WALKER && nextLane && nextLane.junction && nextLane.signal >= 0 && nextLane.group >= 0) {
        const toStart = along + l.length;
        if (toStart <= brake + 6) {
          const a = this.stateNow(nextLane.signal, nextLane.group);
          // (one already waiting at the kerb goes on any green left: a turning car clearing the crosswalk took 2 s of J14's 4 s
          // green each cycle, and the walkers by the kerb never had the last 2.5 s of it free)
          const waited = v < 0.3 && c.still >= 1;
          if (a !== "green" || this.greenLeft(nextLane) < (waited ? 0.5 : LAST_GREEN)) {
            if (c.claimed.includes(nextLane.id) && !l.junction) this.unclaim(c);
            stopAt = Math.min(stopAt, Math.max(0, toStart - 0.3));
            c.why = "red";
            // at the kerb with its green 2 s away it asks for its turn (walkers have no red-amber: a car that took J14's crosswalk
            // just before the walkers' 4 s green held it through all of it, cycle after cycle)
            if (a !== "green" && toStart < 1 && this.greenWithin(nextLane, 2)) this.askAhead(i, k);
            break;
          }
        }
      }
      // the junction lanes after this lane: enter only holding their zones, with room past them
      if ((!l.junction || mode === WALKER) && nextLane && nextLane.junction && !c.claimed.includes(nextLane.id)) {
        const toStart = along + l.length;
        // (only first in line: one ahead still short of the junction goes first, and a claim held while queueing blocks the others)
        const line = toStart - (l.stop ? l.length - l.stop.at : 0) - 0.3;
        // a stop sign or a turn-taking junction (#2228): stop at the line, then take its turn
        if (driven(mode) && nextLane.src.control && this.waitsItsTurn(c, nextLane, toStart, gap)) {
          stopAt = Math.min(stopAt, Math.max(0, toStart - (nextLane.src.control.stopBack ?? 0) - 0.3));
          break;
        }
        if (nextLane.src.control?.junction === "firstToArrive" && driven(mode) && toStart < 40)
          v0 = Math.min(v0, 4 + Math.max(0, toStart - TURN_ARRIVE) * 0.4);
        if (toStart <= brake + 6 && gap >= toStart - 0.5) {
          if (!this.claim(c, k)) {
            stopAt = Math.min(stopAt, mode === WALKER ? Math.max(0, toStart - 0.3) : line);
            // first at its line on green, turning left and giving way: it is in the junction already, so it clears on the amber or
            // the red (#2246: Ontario's permissive lefts starved behind steady oncoming traffic, 42 cars past their limit)
            if (mode === CAR && l.stop && c.sneak < 0 && line < 0.6 && v < 0.5 && (c.why === "gap" || c.why === "zone" || c.why === "turn")) {
              const lit = this.litAfter(i, k, l);
              if (lit && lit.group >= 0 && lit.move === 1) {
                // (#2265: on its dark arrow too, the circular green's permissive left)
                const la = this.stateNow(lit.signal, lit.group);
                if (la === "green" || la === "off" && sharedArrow(g.signals[lit.signal], lit.group)) c.sneak = l.id;
              }
            }
          }
        }
        // never into a junction without its zones: behind one still short of it this binds nothing, and once that one is in, this
        // one claims in the same step (a follower went in on the heels of the car ahead and met a car crossing)
        else if (toStart <= brake + 6) stopAt = Math.min(stopAt, Math.max(line, toStart - 0.3));
        break;
      }
      // the end of its way (a lane it must leave, a dead end)
      if (!nextLane && m.destAt[i] !== k && this.leadsNowhere(i, at)) {
        // (a closing lane: before it is too near the lane beside it)
        stopAt = Math.min(stopAt, along + Math.min(l.length - 1, l.openTo - 0.3));
        c.why = "end";
        break;
      }
      if (m.destAt[i] === k) break;
      along += l.length;
    }

    // IDM
    // (the free road's part is the same in each of them)
    const ease = 1 - (v === 0 ? 0 : Math.pow(v / v0, 4));
    let acc = P.accel * ease;
    const stopAcc = stopAt < Infinity ? P.accel * (ease - this.closing(P, mode, v, stopAt + P.gap, 0)) : Infinity;
    const leadAcc = gap < Infinity ? P.accel * (ease - this.closing(P, mode, v, gap, vLead)) : Infinity;
    if (gap < Infinity && leadAcc < Math.min(acc, stopAcc)) m.why[i] = LEAD;
    else if (stopAt === Infinity) m.why[i] = FREE;
    if (gap < Infinity) acc = Math.min(acc, leadAcc);
    acc = Math.min(acc, stopAcc);
    acc = Math.max(-8, acc);
    // a standing car starts a little after it may: queues start car by car
    if (v < 0.1 && acc > 0 && mode !== WALKER) {
      if (m.goAt[i] < 0) m.goAt[i] = this.t + START_LAG[0] + (c.habit % 1000) / 1000 * (START_LAG[1] - START_LAG[0]);
      if (this.t < m.goAt[i]) acc = 0;
    } else if (v >= 0.1) m.goAt[i] = -1;
    // held up before it has entered by one still short of the junction (one that changed in): its claims are free again for the others
    // (not by one already in the junction it follows: it gave them back every other step and drove in without them)
    if (m.claimed[i] > 0 && (L.has[id] & JUNCTION) === 0 && m.why[i] === LEAD && v < 1) {
      let toStart = L.length[id] - s;
      for (let k = 0; k < planned && plan[planAt + k] !== c.claimed[0]; k++) toStart += L.length[plan[planAt + k]];
      if (gap < toStart - 0.5) this.unclaim(c);
    }
    // never past the one ahead or a stop point
    this.acc = acc;
    this.room = Math.max(0, Math.min(gap - 0.5, stopAt));
  }

  /** Whether the last lane of a mover's plan (its own where the plan is empty) leads nowhere for it. */
  private leadsNowhere(i: number, last: number): boolean {
    const m = this.m;
    if (m.deadEnd[i] === 2) m.deadEnd[i] = this.choose(i, last) < 0 ? 1 : 0;
    return m.deadEnd[i] === 1;
  }

  /** IDM's pull back at speed v from something `gap` ahead driving at `vl`: the square of the gap it wants over the gap it has. */
  private closing(P: ModeParams, mode: Mode, v: number, gap: number, vl: number): number {
    const sStar = P.gap + Math.max(0, v * P.headway + v * (v - vl) / IDM_ROOT[mode]);
    const r = sStar / Math.max(0.1, gap);
    return r * r;
  }

  /**
   * The speed the limits and the curves up to 60 m ahead allow a mover (taken at its mode's sideways acceleration `bend`, braking at
   * `brake` for the slower ones), its own pace at most. Of each lane only the points slower than all before them count: a later one as
   * fast is further off, so it allows more. The least root is the root of the least.
   */
  private curveSpeed(i: number, bend: number, brake: number): number {
    const m = this.m, L = this.lanes, s = m.s[i], cum = L.cum, vmax = L.vmax, slower = L.slower, b2 = 2 * brake;
    let l = m.lane[i];
    const first = L.points[l];
    let lo = first, hi = L.points[l + 1] - 1;
    while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
    let v0 = Math.min(Math.min(vmax[lo], vmax[hi]) * bend, m.top[i]);
    // (its own lane from the first point at or past its front)
    let p = cum[lo] >= s ? lo : cum[hi] >= s ? hi : -1;
    if (p === lo) while (p > first && cum[p - 1] >= s) p--;
    let least = Infinity, d = -s;
    for (let k = 0, at = i * m.planRoom, n = m.planned[i]; ; k++) {
      for (; p >= 0; p = slower[p]) {
        const dist = d + cum[p];
        if (dist > 60) break;
        const vm = vmax[p] * bend;
        const square = vm * vm + b2 * Math.max(0, dist);
        if (square < least) least = square;
      }
      if (d + cum[L.points[l + 1] - 1] > 60 || k >= n) break;
      d += L.length[l];
      l = m.plan[at + k];
      p = L.points[l];
    }
    const cap = Math.sqrt(least);
    if (cap < v0) v0 = cap;
    return Math.max(v0, m.mode[i] === WALKER ? 0.5 : 1);
  }

  /** The place of a lane among those a mover is to drive (0 its own, k its plan's k - 1), -1 none. */
  private placeOf(i: number, lane: number): number {
    const m = this.m, at = i * m.planRoom;
    if (m.lane[i] === lane) return 0;
    for (let k = 0; k < m.planned[i]; k++) if (m.plan[at + k] === lane) return k + 1;
    return -1;
  }

  /** The lit junction lane a stop line on lane l, the kth a mover is to drive, is for: the first junction lane after it on the plan, else after it in the graph. */
  private litAfter(i: number, k: number, l: Lane): Lane | undefined {
    if (l.stopLit) return l.stopLit;
    const m = this.m;
    for (let at = i * m.planRoom + k, end = i * m.planRoom + m.planned[i]; at < end; at++) {
      if ((this.lanes.has[m.plan[at]] & JUNCTION) === 0) continue;
      const n = this.graph.lanes[m.plan[at]];
      return n.signal >= 0 ? n : undefined;
    }
    // the plan ends before it: the nearest lit junction lane on, along the first joins
    return this.lanes.lit[l.id];
  }

  /** A car whose lanes lead nowhere for its destination any more: the nearest destination of its mode it reaches from here instead. */
  private reroute(c: Mover): void {
    const lane = this.graph.lanes[c.lane], mode = c.mode, s = c.s;
    let best = -1, bestKey = Infinity;
    this.graph.destinations.forEach((d, dest) => {
      if (d.mode !== mode) return;
      const arc = this.destArc(dest, lane.id);
      const key = this.straight(mode, lane, s, arc >= 0 ? arc : Infinity, this.cheapest(lane.next, mode, this.costFor(dest, lane.id)));
      if (key < bestKey) { bestKey = key; best = dest; }
    });
    if (best < 0) return;
    c.dest = best;
    this.m.clearPlan(c.slot);
    this.notePlan(c.slot);
    this.stats.rerouted++;
  }

  /**
   * Whether car `c`, at its red before junction lane `to` (after the kth lane it is to drive), may turn on red (#2228): the rules allow it (HTA s. 144(19)),
   * no sign forbids it (`noRedTurn`, OTM Rb-79), and it turns right, or left from a one-way road into a one-way road.
   */
  private redTurnAllowed(c: Car, k: number, to: Lane): boolean {
    // the rules the drivers follow first (a region driven under rules without turns on red has none, whatever its arms were built for)
    if (c.mode !== CAR || !this.rules.rightTurnOnRed) return false;
    // then the arm's own flags where the export states them (#2231: the one-ways and a NO RIGHT TURN ON RED sign weighed)
    const ctl = to.src.control;
    if (ctl && ctl.junction === "signal") return to.move === 4 ? !!ctl.rightOnRed : to.move === 1 && !!ctl.leftOnRed;
    if (to.src.noRedTurn) return false;
    if (to.move === 4) return true;
    if (to.move !== 1) return false;
    const lanes = this.graph.lanes, segs = this.graph.region.segments, seq = [c.lane, ...c.plan];
    const oneWay = (l: Lane | undefined) => !!l && l.kind === "road" && (segs[l.src.segment]?.oneWay ?? 0) !== 0;
    let exit: Lane | undefined;
    for (let i = seq.indexOf(to.id) + 1; i > 0 && i < seq.length; i++) if (!lanes[seq[i]].junction) { exit = lanes[seq[i]]; break; }
    exit ??= to.next.length > 0 ? lanes[to.next[0]] : undefined;
    return oneWay(lanes[seq[k]]) && oneWay(exit);
  }

  /** Its arc on the lane beside its own (`side` < 0: the right one, else the left) nearest where it is; kept while it stands there. */
  private mapped(i: number, side: number): number {
    const m = this.m, s = m.s[i], lane = m.lane[i];
    if (m.mapS[i] !== s || m.mapLane[i] !== lane) { m.mapS[i] = s; m.mapLane[i] = lane; m.mapLeft[i] = NaN; m.mapRight[i] = NaN; }
    const kept = side < 0 ? m.mapRight : m.mapLeft;
    if (isNaN(kept[i])) kept[i] = this.mapArc(this.graph.lanes[lane], s, side);
    return kept[i];
  }

  /** graph.ts's `project` of the point at arc s of a lane onto the lane beside it, looking only at the pieces it can lie on (`nearPieces`). */
  private mapArc(lane: Lane, s: number, side: number): number {
    const to = this.graph.lanes[side < 0 ? lane.right : lane.left], tables = side < 0 ? this.lanes.nearRight : this.lanes.nearLeft;
    const pieces = lane.cum.length - 1;
    const i = s <= 0 ? 0 : s >= lane.length ? pieces - 1 : pieceAt(lane.cum, s);
    const near = tables[lane.id] ??= new Int32Array(pieces * 2).fill(-2);
    if (near[i * 2] === -2) nearPieces(lane, i, to, near);
    const here = pointAt(lane, s), x = here.x, y = here.y, p = to.pts;
    let best = Infinity, at = -1, along = 0, square = 0;
    for (let j = near[i * 2], last = near[i * 2 + 1]; j <= last; j++) {
      const ax = p[j * 2], ay = p[j * 2 + 1], dx = p[j * 2 + 2] - ax, dy = p[j * 2 + 3] - ay;
      const l2 = dx * dx + dy * dy;
      const t = l2 > 1e-12 ? Math.min(1, Math.max(0, ((x - ax) * dx + (y - ay) * dy) / l2)) : 0;
      const ex = ax + dx * t - x, ey = ay + dy * t - y, d = ex * ex + ey * ey;
      if (d < best) { best = d; at = j; along = t; square = l2; }
    }
    return at < 0 ? 0 : to.cum[at] + Math.sqrt(square) * along;
  }

  /**
   * Whether `c` may take zone `z` of lane `l` (its own side): not held from the other side, its turn if one there has waited (zones
   * with no rule take turns), a gap where it gives way. Sets why and the ask for a turn.
   */
  private free(c: Mover, l: Lane, z: Zone): boolean {
    // a rider turning right on red gives way to everyone there (5.18: it goes only where it is clear); at a merge one that has stood
    // giving way for ZIPPER s takes its turn like the others (a zipper: a stream of cars on the same green kept a rider merging into
    // the car lane waiting 533 s)
    const zipper = z.merge && z.yields && (c.v < 0.5 && c.still >= ZIPPER || this.askLane[z.id] === l.id);
    const yields = (z.yields && !zipper) || c.redTurn === l.id || c.dark === l.id || c.mode === RIDER && l.signal >= 0 && l.group >= 0 && this.stateNow(l.signal, l.group) !== "green";
    if (this.holders[z.id] > 0 && this.holderLane[z.id] !== l.id) {
      // held from the other side: unless it gives way here, it asks for its turn
      if (!yields) this.ask(z, l);
      c.why = "zone";
      c.waitFor = z.other;
      return false;
    }
    // one on the other side has asked for its turn for long enough: no more from this side until it has gone (a zone that a stream
    // from one side kept held starved the other)
    // (at once between two lit lanes: the asker stands at its line on a green that may last 4 s, and a stream of riders on its own
    // longer green kept a right-turn zone held through every one of them)
    const patience = l.signal >= 0 && this.graph.lanes[z.other].signal >= 0 ? 0.3 : 2;
    if (this.askLane[z.id] >= 0 && this.askLane[z.id] !== l.id && this.t - this.askLast[z.id] <= ASK_HOLD && this.t - this.askSince[z.id] > patience) {
      c.why = "turn";
      c.waitFor = z.other;
      return false;
    }
    if (yields && this.coming(z, this.clearTime(c, l, z))) { c.why = "gap"; c.waitFor = z.other; return false; }
    // nobody on the other lane's stretch of it (one standing on a crosswalk can have given its claim back when it stopped for its
    // light: a walker taking the far side of a crossing as it neared it walked into a car standing there)
    // (the crossing itself, not the walkers' band either side of it; and only those on that lane, not those mapped onto it from a
    // lane it shares: cars queued at their line beside J15's street track, mapped a few metres on, kept its walkers off it)
    const band = c.mode === WALKER || this.graph.lanes[z.other].modes === WALKER ? WALK_BAND : 0;
    const m = this.m, S = this.entryS;
    for (let first = this.start[z.other], e = first + this.filled[z.other] - 1; e >= first && S[e] > z.otherAt + band; e--) {
      const o = this.entryOf[e];
      if (o !== c.slot && m.lane[o] === z.other && S[e] - m.len[o] < z.otherOut - band) { c.why = "zone"; c.waitFor = z.other; return false; }
    }
    return true;
  }

  /**
   * Lane `l` asks for its turn at zone `z`: a new ask when none stands (or the standing one lapsed), the same lane's ask kept with its
   * age while it renews it within ASK_HOLD (an asker that skipped a step or two lost its place, and the next car took the zone each
   * time its patience began again).
   */
  private ask(z: Zone, l: Lane): void {
    if (this.askLane[z.id] === l.id && this.t - this.askLast[z.id] <= ASK_HOLD) this.askLast[z.id] = this.t;
    else if (this.askLane[z.id] < 0 || this.t - this.askLast[z.id] > ASK_HOLD) { this.askLane[z.id] = l.id; this.askSince[z.id] = this.t; this.askLast[z.id] = this.t; }
  }

  /** Asks for its turn at the zones of the junction lanes after the kth lane it is to drive that it does not give way at. */
  private askAhead(i: number, k: number): void {
    const m = this.m, lanes = this.graph.lanes;
    for (let at = i * m.planRoom + k, end = i * m.planRoom + m.planned[i]; at < end && lanes[m.plan[at]].junction; at++) {
      const l = lanes[m.plan[at]];
      for (const z of l.zones) {
        if (z.yields) continue;
        this.ask(z, l);
      }
    }
  }

  private take(c: Mover, l: Lane, z: Zone, start: number): void {
    this.holders[z.id]++;
    this.holderLane[z.id] = l.id;
    if (this.askLane[z.id] === l.id) this.askLane[z.id] = -1;
    // (a zone at the lane's end runs on over the band past it: a little longer; not a walker's, past whose end is the kerb or an
    // island: one waiting on an island for the second stage held the first stage's crossing from a tram for 28 s)
    c.claims.push({ zone: z.id, lane: l.id, until: start + z.out + c.len + (z.out > l.length - 0.5 && c.mode !== WALKER ? END_BAND : 0) });
  }

  /**
   * Claims every conflict zone of the junction lanes after the kth lane it is to drive (two cores back to back are one chain), all or none: free of
   * others from another side, past them a gap where its lane gives way, and (cars and trams) room on the lane after the chain.
   */
  private claim(c: Mover, k: number, dry = false): boolean {
    const lanes = this.graph.lanes, m = this.m, plan = m.plan, base = c.slot * m.planRoom, planEnd = base + m.planned[c.slot], first = base + k;
    // (a walker one crossing at a time: each has its own light, and it may wait between them)
    let end = first;
    while (end < planEnd && lanes[plan[end]].junction) { end++; if (c.mode === WALKER) break; }
    if (end === first) return true;
    // room past it: a standing queue on the exit's first metres (one moving off the exit leaves room behind it)
    if (end < planEnd && (driven(c.mode) || c.mode === TRAM)) {
      const exit = plan[end], S = this.entryS, need = c.len + 1.5 + (driven(c.mode) ? END_BAND : 0);
      for (let e = this.start[exit], last = e + this.filled[exit]; e < last; e++) {
        if (S[e] - this.longest[exit] >= need) break;
        const o = this.entryOf[e];
        if (o !== c.slot && m.mode[o] !== WALKER && S[e] - m.len[o] < need && m.v[o] < 3) { c.why = "room"; return false; }
      }
    }
    for (let at = first; at < end; at++) {
      const l = lanes[plan[at]];
      for (let j = 0; j < l.zones.length; j++) if (!this.free(c, l, l.zones[j])) return false;
    }
    if (dry) return true;
    // take them: released when its rear has passed each zone
    let start = c.odo + (lanes[c.lane].length - c.s);
    for (let at = base; at < first; at++) start += lanes[plan[at]].length;
    for (let at = first; at < end; at++) {
      const l = lanes[plan[at]];
      for (const z of l.zones) this.take(c, l, z, start);
      c.claimed.push(l.id);
      start += l.length;
    }
    this.noteClaims(c);
    return true;
  }

  /** What `Movers` keeps of a mover's claims, after a change of them. */
  private noteClaims(c: Mover): void {
    const m = this.m;
    m.claimed[c.slot] = c.claimed.length;
    m.gates[c.slot] = c.gates.length;
    let end = Infinity;
    for (const cl of c.claims) if (cl.until < end) end = cl.until;
    m.claimEnd[c.slot] = end;
  }

  /** Claims a zebra's zone on road lane `l` (`along`: from its front to the lane's start), the gate a car or rider must hold to drive over it. */
  private gate(c: Mover, l: Lane, z: Zone, along: number, gap: number, vLead: number): boolean {
    // with room to get across it: the one ahead clear of it by its length, or moving (a car queued over an exit's crosswalk held it
    // through the walkers' green)
    const past = along + z.out + c.len + 0.5;
    if (gap < past && vLead < 3) { c.why = "room"; return false; }
    if (!this.free(c, l, z)) return false;
    this.take(c, l, z, c.odo + along);
    c.claims[c.claims.length - 1].reach = c.odo + along + z.at;
    c.gates.push(z.id);
    this.noteClaims(c);
    return true;
  }

  /**
   * One on the other lane of a zone this lane gives way at, or on the lanes into it planning that lane, would reach the zone within the
   * accepted gap (a walker by the kerb at a zebra, a tram coming).
   */
  /**
   * The gap `c` needs to give way at zone `z` of lane `l`: the game's accepted gap, or its own time to be clear of the zone if longer
   * (a rider entering a long bike path whose zone with the car path lies at its far end held it 7 s, longer than the 4.5 s gap: the
   * cars' 4.5 s green behind it was spent waiting).
   */
  private clearTime(c: Mover, l: Lane, z: Zone): number {
    const lanes = this.graph.lanes;
    let d = c.lane === l.id ? -c.s : lanes[c.lane].length - c.s;
    const m = this.m;
    for (let at = c.slot * m.planRoom, end = at + m.planned[c.slot]; at < end && m.plan[at] !== l.id; at++) d += lanes[m.plan[at]].length;
    d += z.out + c.len;
    if (d <= 0) return GAP_ACCEPT;
    const P = MODE_PARAMS[c.mode];
    const v = Math.max(c.v, 0.1);
    const t = Math.min(d / Math.max(v, Math.min(paceOf(l, c.mode), P.top)), Math.sqrt(2 * d / P.accel) + (c.v > 0.3 ? 0 : 0.5));
    return Math.max(GAP_ACCEPT, Math.min(12, t));
  }

  /** Whether a lit lane's group turns or is green within `seconds` (a 4.5 s green inside an 8.9 s horizon counts). */
  private greenWithin(l: Lane, seconds: number): boolean {
    const i = this.groupBase[l.signal] + l.group;
    // (when its next green starts, once a step: nobody looks further than the 12 s of `clearTime`)
    if (this.greenInAt[i] !== this.t) {
      const sg = this.graph.signals[l.signal];
      let dt = 0;
      while (dt <= 12 && stateAt(sg, l.group, this.t + dt) !== "green") dt += 0.5;
      this.greenInAt[i] = this.t;
      this.greenIn[i] = dt;
    }
    return this.greenIn[i] <= Math.min(12, seconds);
  }

  private coming(z: Zone, horizon: number): boolean { return this.comingOn(z.other, 0, 0, z, horizon); }

  /** `coming` for those on `lane`, whose start is `before` m before the zone's other lane's, and on the lanes into it. */
  private comingOn(lane: number, before: number, depth: number, z: Zone, horizon: number): boolean {
    const lanes = this.graph.lanes, other = lanes[z.other], m = this.m, S = this.entryS;
    for (let e = this.start[lane], end = e + this.filled[lane]; e < end; e++) {
      const o = this.entryOf[e], v = m.v[o], why = m.why[o], len = m.len[o];
      if (before > 0 && !this.plansSoon(o, z.other)) continue;   // passing by, not coming this way
      // standing for something else (its light, a zone): not coming (a walker at the kerb by its red kept a turning car waiting,
      // whose queue held the crosswalk that walker needed)
      // (but one standing for a zone is: a walker on its green waiting for a turning car to clear its crosswalk was starved by the
      // next one, and by riders turning right on red)
      // (nor one at its red whose green comes before this one is across: riders and turning cars took J14's crosswalk just before
      // the walkers' 4 s green and held it through it)
      if (v < 0.3 && why !== FREE && why !== LEAD && why !== ZONE && why !== TURN
        && !(why === RED && other.signal >= 0 && other.group >= 0 && this.greenWithin(other, horizon))) continue;
      const d = before + z.otherAt - S[e];
      if (S[e] - len > z.otherOut && before === 0) continue;   // past it
      if (d < -len) continue;
      // (its time there: at its speed, or from a standstill at its acceleration, whichever is sooner: a car at the line about to get
      // its green, 23 m from the zone, counted as never coming at 0 m/s)
      // (only one about to go: at its red turning green, or waiting for a zone; one queued behind another is not coming: a rider
      // waited 558 s for a tram standing in a queue)
      const starting = v < 0.3 && why !== FREE && why !== LEAD;
      const reach = Math.min(d / Math.max(v, m.mode[o] === WALKER ? 1 : 0.1), starting ? Math.sqrt(2 * Math.max(0, d) / MODE_PARAMS[m.mode[o]].accel) : Infinity);
      if (d < 2 || reach < horizon) return true;
    }
    if (depth >= 2 || before > 80) return false;
    const prev = lanes[lane].prev;
    for (let i = 0; i < prev.length; i++) if (this.comingOn(prev[i], before + lanes[prev[i]].length, depth + 1, z, horizon)) return true;
    return false;
  }

  /** Whether a mover's plan takes a lane among its next four. */
  private plansSoon(i: number, lane: number): boolean {
    const m = this.m;
    for (let at = i * m.planRoom, end = at + Math.min(4, m.planned[i]); at < end; at++) if (m.plan[at] === lane) return true;
    return false;
  }

  /** Gives back the crosswalks ahead it has not reached yet (it stops for a light before them). */
  private ungate(c: Mover): void {
    const keep: Car["claims"] = [];
    for (const cl of c.claims) {
      if (cl.reach === undefined || c.odo >= cl.reach - 0.1) { keep.push(cl); continue; }
      this.holders[cl.zone]--;
      if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1;
      const g = c.gates.indexOf(cl.zone);
      if (g >= 0) c.gates.splice(g, 1);
    }
    c.claims = keep;
    this.noteClaims(c);
  }

  /** Gives back every zone it holds before a junction (it stops before the junction after all). */
  private unclaim(c: Mover): void {
    const keep: Car["claims"] = [];
    for (const cl of c.claims) {
      if (c.gates.includes(cl.zone)) { keep.push(cl); continue; }
      this.holders[cl.zone]--;
      if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1;
    }
    c.claims = keep;
    c.claimed = [];
    this.noteClaims(c);
  }

  /** Gives back the zones its rear has passed (its odometer is past `claimEnd`). */
  private release(c: Mover): void {
    const keep: Car["claims"] = [];
    for (const cl of c.claims) {
      if (c.odo > cl.until) {
        this.holders[cl.zone]--;
        if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1;
        const g = c.gates.indexOf(cl.zone);
        if (g >= 0) c.gates.splice(g, 1);
      } else keep.push(cl);
    }
    c.claims = keep;
    this.noteClaims(c);
  }

  // ---- moving ----

  /** Moves a mover on along its lanes; false when it has left the world (arrived, or lost at a dead end). */
  private move(c: Mover, ds: number): boolean {
    const lanes = this.graph.lanes;
    const before = c.s;
    c.s += ds;
    c.odo += ds;
    if (c.from >= 0) c.fromArc += ds;
    // its stop line crossed: what the light showed (the checks)
    const lane = lanes[c.lane];
    if (lane.stop && before < lane.stop.at && c.s >= lane.stop.at) this.crossed(c, lane);
    const arc = this.ownArc(c.slot);
    if (arc <= c.s && before <= arc + 1e-6) { this.arrive(c); return false; }
    while (c.s > lanes[c.lane].length) {
      const over = c.s - lanes[c.lane].length;
      const next = this.nextOf(c.slot);
      if (next < 0) { this.stats.lost++; return false; }
      const i = c.claimed.indexOf(next);
      if (i >= 0) { c.claimed.splice(i, 1); this.noteClaims(c); }
      if (this.closed.lanes.has(next) && this.closedNow().lanes.has(next) && isFinite(this.costOf(c.dest)[c.lane])) this.stats.timedBanRuns++;
      c.lane = next;
      c.s = over;
      c.from = -1;
      c.hist.push({ lane: next, start: c.odo - over });
      if (c.hist.length > 6) c.hist.shift();
      const nl = lanes[next];
      if (nl.stop && nl.stop.at <= c.s) this.crossed(c, nl);
      // a walker stepping onto a lit crossing: what its head showed
      if (c.mode === WALKER && nl.junction && nl.signal >= 0 && nl.group >= 0) this.crossed(c, nl, nl);
      const a2 = this.destArc(c.dest, next);
      if (a2 >= 0 && a2 <= c.s) { this.arrive(c); return false; }
    }
    return true;
  }

  /** Takes the next lane off a mover's plan (chosen now where the plan is empty), -1 none. */
  private nextOf(i: number): number {
    const m = this.m, at = i * m.planRoom, n = m.planned[i];
    m.fresh[i] = 0;
    if (n === 0) return this.choose(i, m.lane[i]);
    const next = m.plan[at];
    m.plan.copyWithin(at, at + 1, at + n);
    m.planned[i] = n - 1;
    return next;
  }

  private arrive(c: Mover): void {
    this.stats.arrived++;
    this.stats.done[c.mode]++;
    if (c.mode === TRAM) this.stats.tramTrips.push({ gen: c.gen, born: c.born, at: this.t, dist: c.odo, litCycles: c.litCycles, queuedShared: c.queuedShared });
  }

  private crossed(c: Mover, lane: Lane, lit?: Lane): void {
    const to = lit ?? this.litAfter(c.slot, 0, lane);
    if (!to || to.group < 0) return;
    const sg = this.graph.signals[to.signal];
    const a = this.stateNow(to.signal, to.group);
    c.litCycles += sg.cycle;
    // (a rider turning right on red where its arm allows it is not running the red)
    const rightOnRed = c.mode === RIDER && to.move === 4 && !!sg.arms[sg.groups[to.group]?.arm]?.bikeRightOnRed;
    // (nor a left turner that waited at its line on green and clears now)
    const sneaker = c.sneak === lane.id;
    if (sneaker) c.sneak = -1;
    if (c.dark === to.id) { this.stats.darkTurns++; c.dark = -1; }
    if (c.redTurn === to.id && a === "red") { this.stats.redTurns++; if (to.src.control?.noTurnOnRedSign) this.stats.signedRedTurns++; }
    else if ((a === "red" || a === "redAmber") && !rightOnRed && !sneaker) this.stats.redRuns.push({ car: c.id, mode: c.mode, signal: to.signal, group: to.group, t: this.t, aspect: a });
    if (this.record) {
      const cycle = Math.fround(sg.cycle);
      let ct = (this.t + Math.fround(sg.offset)) % cycle;
      if (ct < 0) ct += cycle;
      this.stats.crossings.push({ mode: c.mode, signal: to.signal, group: to.group, at: this.t, cycleTime: ct, aspect: a });
    }
  }

  private remove(c: Mover): void {
    for (const cl of c.claims) { this.holders[cl.zone]--; if (this.holders[cl.zone] === 0) this.holderLane[cl.zone] = -1; }
    c.claims = [];
    const i = this.indexOf(c.id);
    if (i < 0) return;
    this.cars.splice(i, 1);
    this.slots.copyWithin(i, i + 1, this.cars.length + 1);
    this.freeSlots.push(c.slot);
  }

  // ---- changing lanes (cars) ----

  private tryChange(c: Mover): void {
    if (c.wantSide === 0) return;
    if (c.from >= 0 || c.claimed.length > 0 || c.gates.length > 0 || this.t - c.changedAt < 3) { c.changeWhy = "busy"; return; }
    const lanes = this.graph.lanes;
    const lane = lanes[c.lane];
    const toId = c.wantSide < 0 ? lane.right : lane.left;
    if (toId < 0) return;
    const ranges = c.wantSide < 0 ? lane.changeRight : lane.changeLeft;
    let inside = false;
    for (let i = 0; i + 1 < ranges.length; i += 2) if (c.s - c.len >= ranges[i] && c.s <= ranges[i + 1]) inside = true;
    if (!inside) { c.changeWhy = "window"; return; }
    const to = lanes[toId];
    const q = this.mapped(c.slot, c.wantSide);
    if (q < c.len || q > to.length - 1) { c.changeWhy = "ends"; return; }
    // the gaps it needs on the lane it goes to (smaller when it must)
    const must = c.mustChange;
    const m = this.m, S = this.entryS, O = this.entryOf, first = this.start[toId], end = first + this.filled[toId];
    let mid = first, lead = -1, follow = -1;
    for (let hi = end; mid < hi;) { const at = (mid + hi) >> 1; if (S[at] >= q) hi = at; else mid = at + 1; }
    for (let e = mid; e < end && lead < 0; e++) if (O[e] !== c.slot && m.mode[O[e]] !== WALKER) lead = e;
    // (of two at one arc, the first)
    for (let e = mid - 1; e >= first && (follow < 0 || S[e] === S[follow]); e--) if (O[e] !== c.slot && m.mode[O[e]] !== WALKER) follow = e;
    const ahead = lead >= 0 ? S[lead] - m.len[O[lead]] - q : Infinity;
    const behind = follow >= 0 ? q - c.len - S[follow] : Infinity;
    const vFollow = follow >= 0 ? m.v[O[follow]] : 0;
    const needAhead = must ? 1.0 : Math.max(2, c.v * 0.5);
    const needBehind = must ? Math.max(1.0, vFollow * 0.5) : Math.max(3, vFollow * 0.9);
    if (ahead < needAhead || behind < needBehind) { c.changeWhy = ahead < needAhead ? "ahead" : "behind"; return; }
    // its line moves over; it eases across, leaving a ghost on the old lane until it is clear of it
    const p = pointAt(lane, c.s), pn = pointAt(to, q);
    const lat = (p.x - pn.x) * -pn.dy + (p.y - pn.y) * pn.dx;
    // (its body behind it comes off the lanes it was on as the next step begins: the others still see it there in this one)
    for (const h of c.hist) if (h.lane !== c.lane && c.odo - c.len < h.start + lanes[h.lane].length) this.stale.push({ lane: h.lane, slot: c.slot, s: c.odo - h.start });
    c.from = c.lane;
    c.fromArc = c.s;
    c.lane = toId;
    c.s = q;
    c.lat = lat;
    m.clearPlan(c.slot);
    c.changedAt = this.t;
    // its body is on the new lane now (the old one keeps only its ghost while it eases across)
    c.hist = [{ lane: toId, start: c.odo - q }];
    this.put(toId, c.slot, q);
    this.stats.changes++;
  }

  // ---- reading it ----

  /** A point `back` m behind its front along the lanes it came by (by the odometer). */
  private behind(c: Car, back: number): { x: number; y: number; dx: number; dy: number } {
    const lanes = this.graph.lanes;
    if (c.s >= back) return pointAt(lanes[c.lane], c.s - back);
    for (let i = c.hist.length - 1; i >= 0; i--) {
      const h = c.hist[i];
      if (h.lane === c.lane) continue;
      const at = c.odo - back - h.start;
      if (at >= 0 && at <= lanes[h.lane].length + 0.01) return pointAt(lanes[h.lane], at);
    }
    const f = pointAt(lanes[c.lane], 0);
    return { x: f.x - f.dx * (back - c.s), y: f.y - f.dy * (back - c.s), dx: f.dx, dy: f.dy };
  }

  /**
   * Where a mover is drawn: its centre, heading (unit) and the four corners of its body; a tram one box per section along its track
   * (`parts`), 0.6 m apart.
   */
  body(c: Car): { x: number; y: number; dx: number; dy: number; corners: number[]; parts: number[][] } {
    const lanes = this.graph.lanes;
    const sections = MODE_PARAMS[c.mode].sections;
    const gapBetween = sections > 1 ? 0.6 : 0;
    const each = (c.len - gapBetween * (sections - 1)) / sections;
    const front = pointAt(lanes[c.lane], c.s);
    // left normal of its lane, for the lane change's sideways part
    const ox = -front.dy * c.lat, oy = front.dx * c.lat;
    const hw = c.wid * 0.5, hl = each * 0.5;
    const parts: number[][] = [];
    let first: { x: number; y: number; dx: number; dy: number } | null = null;
    for (let k = 0; k < sections; k++) {
      const f0 = k * (each + gapBetween);
      const a = k === 0 ? front : this.behind(c, f0), b = this.behind(c, f0 + each);
      let dx = a.x - b.x, dy = a.y - b.y;
      const len = Math.hypot(dx, dy);
      if (len < 0.2) { dx = a.dx; dy = a.dy; } else { dx /= len; dy /= len; }
      const cx = a.x + ox - dx * hl, cy = a.y + oy - dy * hl;
      const nx = -dy, ny = dx;
      parts.push([
        cx + dx * hl + nx * hw, cy + dy * hl + ny * hw,
        cx + dx * hl - nx * hw, cy + dy * hl - ny * hw,
        cx - dx * hl - nx * hw, cy - dy * hl - ny * hw,
        cx - dx * hl + nx * hw, cy - dy * hl + ny * hw,
      ]);
      if (k === 0) first = { x: cx, y: cy, dx, dy };
    }
    return { x: first!.x, y: first!.y, dx: first!.dx, dy: first!.dy, corners: parts[0], parts };
  }

  /** Movers standing longer than `seconds` (a gridlock shows as many of them); a tram at a stop is not standing. */
  stuck(seconds: number): Car[] {
    return this.cars.filter(c => c.still > seconds && c.why !== "halt");
  }

  /** A short text of every mover's place (the determinism check compares two runs' texts). */
  fingerprint(): string {
    return this.cars.map(c => `${c.id}:${c.mode}:${c.lane}:${c.s.toFixed(3)}:${c.v.toFixed(3)}`).join("|");
  }

  waiting(mode?: Mode): number {
    let n = 0;
    this.queue.forEach((q, k) => { if (mode === undefined || this.graph.generators[k].mode === mode) n += q; });
    return n;
  }

  /** Movers of a mode on the roads now. */
  count(mode: Mode): number {
    let n = 0;
    for (const c of this.cars) if (c.mode === mode) n++;
    return n;
  }
}
