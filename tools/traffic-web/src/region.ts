// #2061: the part of RoadGen's JSON export (tools/RoadGen/Export/JsonWriter.cs, schema in docs/notes/tools/roadgen-json-export.md)
// the page reads. Plan metres east (x) and north (y) of `origin`; flat [x, y, x, y, ...] point arrays; headings radians, east 0,
// north pi/2. Plain types only (erasable TypeScript: build.sh strips them with Node's own stripper, no compiler).

export type Pts = number[];
/** #2231 adds Ontario's `flashingGreen` (an advance green) and `flashingDontWalk` (the walkers' clearance) */
export type Aspect = "off" | "red" | "redAmber" | "green" | "amber" | "flashingAmber" | "flashingGreen" | "flashingDontWalk";

export interface Junction { name: string; at: [number, number]; signal: number }

export interface Group {
  kind: string; arm: number; moves: number; half: string; qualifies: number; tramSide: number;
  /** #2246: a BRT left's protected-only arrow on a 3-section head of its own (never dark); absent otherwise */
  ownHead?: boolean;
  /** [aspect, from, to] over one cycle, in order and without gaps (floats as written: Math.fround gives the plan's own value) */
  intervals: [Aspect, number, number][];
  /** [approach, lane] pairs, junction path and conflict line indices this group controls */
  lanes: [number, number][]; junctionPaths: number[]; conflictLines: number[];
}

export interface Arm { heading: number; in: boolean; out: boolean; stop: [number, number] | null; pedestrians: boolean; bikeRightOnRed?: boolean; speedKmh?: number }

export interface Signal {
  name: string; at: [number, number]; cycle: number; offset: number; arms: Arm[]; groups: Group[];
  phases: { from: number; to: number; green: number[] }[];
  conflictLines: { group: number; mover: string; points: Pts }[];
  poles: { at: [number, number]; arm: number; flags: number }[];
}

export interface ApproachLane { kind: string; offset: number; fullFrom: number; taperFrom: number; stopBehind: number; moves: number; groups: Record<string, number> }
export interface Approach { stop: [number, number]; heading: number; signal: number; arm: number; lanes: ApproachLane[] }

export interface JunctionPath { kind: string; cap: number; move: number; signal: number; group: number; width: number; points: Pts }

export interface Band { kind: string; segment: number; polygon: Pts }
export interface Paint { type: string; shape: "polyline" | "triangles"; rgba: string; width: number; dash: number; gap: number; points: Pts; triangles?: number[] }
export interface Area { type: string; variant: number; height: number; points: Pts; triangles: number[] }
export interface Cap { class: string; points: Pts; triangles: number[] }
export interface Segment { class: string; width: number; oneWay: number; points: Pts }
export interface Endpoint { id: number; mode: string; at: [number, number]; heading: number; generates: boolean; destination: boolean; perMinute: number; shares: [number, number][]; junction: string; arm: string }

/**
 * The rules profile's columns (#2216, tools/TerrainFormat/RulesProfile.cs): written only where the region is not Swiss,
 * so a missing `rules` is SWISS_RULES. P5 of #2183 drives right on red and the minor four-way's control from them.
 */
export interface Rules {
  profile: string;
  signalHeads: 'nearSide' | 'farSide';
  rightTurnOnRed: boolean;
  minorFourWay: 'priorityToRight' | 'firstToArrive';
  centreLine: 'white' | 'yellow';
  signs: string;
  speeds: { urban: number; rural: number; trunk: number; motorway: number };
  zone: string;
}

/** Switzerland's row, what a region with no `rules` follows (the C# table's RulesProfile.Switzerland). */
export const SWISS_RULES: Rules = {
  profile: 'switzerland', signalHeads: 'nearSide', rightTurnOnRed: false, minorFourWay: 'priorityToRight', centreLine: 'white',
  signs: 'swissSsv', speeds: { urban: 50, rural: 80, trunk: 100, motorway: 120 }, zone: 'Europe/Zurich',
};

/** Ontario's row (the C# table's RulesProfile.Ontario): `--rules ontario` in sim-check drives a Swiss region under it (#2228). */
export const ONTARIO_RULES: Rules = {
  profile: 'ontario', signalHeads: 'farSide', rightTurnOnRed: true, minorFourWay: 'firstToArrive', centreLine: 'yellow',
  signs: 'ontarioOtm', speeds: { urban: 50, rural: 80, trunk: 80, motorway: 100 }, zone: 'America/Toronto',
};

/** The rows by name (`--rules`). */
export const RULES_BY_NAME: Record<string, Rules> = { switzerland: SWISS_RULES, ontario: ONTARIO_RULES };

/** The rules a region's traffic follows (#2216). */
export function rulesOf(region: Region): Rules { return region.rules ?? SWISS_RULES; }

export interface Region {
  schema: string; version: number; origin: { e: number; n: number }; tiles: [number, number][];
  /** #2216: the rules profile, absent for Switzerland */
  rules?: Rules;
  junctions: Junction[]; segments: Segment[]; caps: Cap[]; junctionPaths: JunctionPath[]; approaches: Approach[]; signals: Signal[];
  plan: { bands: Band[]; kerbs: { points: Pts }[]; paint: Paint[]; areas: Area[] };
  endpoints: Endpoint[];
  /** schema 2 (#2085) */
  carGraph?: CarGraph;
  /** schema 3 (#2101): every mode's lanes */
  laneGraph?: CarGraph;
  /** #2231: Ontario's pedestrian crossovers (absent where there are none) */
  pxos?: Pxo[];
}

/**
 * A pedestrian crossover (#2231, OTM Book 15): the middle of its walk line, the walk line's heading (plan radians) and length kerb to
 * kerb, the type A-D, actuated beacons, the yield line's distance before the crosswalk (m).
 */
export interface Pxo { at: [number, number]; heading: number; length: number; type: string; beacons: boolean; yieldLine: number }

// ---- #2085 (schema 2): the car lane graph, what the traffic simulation (src/sim/) drives on ----

/** Another junction lane this one meets: m along this one where a car's body enters and leaves the other's band, the same on the other, and whether this one gives way. */
export interface LaneConflict { lane: number; at: number; out: number; otherAt: number; otherOut: number; yields: boolean }

export interface LaneControl {
  junction: "priority" | "twoWayStop" | "allWayStop" | "firstToArrive" | "signal";
  source: "tagged" | "inferred" | "default";
  arm: "free" | "yield" | "stop" | "signal";
  /** absent: 0 (the export writes it only where a stop bar stands back) */
  stopBack?: number;
  rightOnRed?: boolean; leftOnRed?: boolean; noTurnOnRedSign?: boolean;
  bans?: { moves: number; windows: { days: number; from: number; to: number }[] }[];
}

export interface CarLane {
  /**
   * cars: road (a road piece's lane), path (a junction path, `path` its index), link (a straight join across a core without
   * paths); riders: bikeLane, sideTrack, roadside (in the car lane), way, ridePath; walkers: walkway, crossing, island, tie; trams:
   * rail, tramPath (schema 3, #2101)
   */
  kind: string;
  /** who moves on it: the bits of laneGraph.modes (car 1, rider 2, walker 4, tram 8); schema 2 has none (cars) */
  modes?: number;
  /** through a junction or across a road: its movers hold the zones it meets while on them (schema 2: every kind but road) */
  junction?: boolean;
  /** a walkers' crossing: lit, zebra, tramYield (an unlit stage over a tram reservation), island */
  crossing?: string;
  /** a walkers' lane's other direction */
  reverse?: number;
  /** #2228: a junction lane a car may not take on its red (OTM Rb-79 NO RIGHT TURN ON RED, OSM restriction=no_right_turn_on_red) */
  noRedTurn?: boolean;
  /**
   * #2228: a junction lane's arm control, from #2231's JCTL at the road end it leaves: the junction's kind, the arm's, where a
   * stopping car's front stops (m back from the road's end), the turns allowed on red, the turns banned by hour (moves bits; windows:
   * days bits Mon = 1, minutes from midnight). Absent: none stated (Swiss tiles, every export before it).
   */
  control?: LaneControl;
  /** tram stops along it (m) */
  halts?: number[];
  /** other lanes it runs in (a rider in the car lane, a tram in the street): along this one and along the other */
  shares?: { lane: number; along: [number, number]; other: [number, number] }[];
  segment: number; path: number; forward: boolean; index: number; length: number;
  /** m along it where it is a car's own lane (a pocket opens part-way, a merging lane closes) */
  open: [number, number];
  speedKmh: number;
  /** the lanes beside it the same way (-1 none): a car changes lanes to them */
  left: number; right: number;
  next: number[];
  /** the stop line on it (lit approaches): m along it */
  stop: { at: number; approach: number; lane: number; signal: number } | null;
  signal: number; group: number; move: number;
  /** a junction lane from a give-way line (unlit) */
  giveWay: boolean;
  conflicts: LaneConflict[];
  crossers: { mover: string; group: number; at: number; out: number }[];
  points: Pts;
}

export interface CarGraph { lanes: CarLane[]; modes?: Record<string, number> }
