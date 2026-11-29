// #2061: the part of RoadGen's JSON export (tools/RoadGen/Export/JsonWriter.cs, schema in docs/notes/tools/roadgen-json-export.md)
// the page reads. Plan metres east (x) and north (y) of `origin`; flat [x, y, x, y, ...] point arrays; headings radians, east 0,
// north pi/2. Plain types only (erasable TypeScript: build.sh strips them with Node's own stripper, no compiler).

export type Pts = number[];
export type Aspect = "off" | "red" | "redAmber" | "green" | "amber" | "flashingAmber";

export interface Junction { name: string; at: [number, number]; signal: number }

export interface Group {
  kind: string; arm: number; moves: number; half: string; qualifies: number; tramSide: number;
  /** [aspect, from, to] over one cycle, in order and without gaps (floats as written: Math.fround gives the plan's own value) */
  intervals: [Aspect, number, number][];
  /** [approach, lane] pairs, junction path and conflict line indices this group controls */
  lanes: [number, number][]; junctionPaths: number[]; conflictLines: number[];
}

export interface Arm { heading: number; in: boolean; out: boolean; stop: [number, number] | null; pedestrians: boolean }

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
export interface Endpoint { id: number; mode: string; at: [number, number]; heading: number; generates: boolean; destination: boolean; perMinute: number; junction: string; arm: string }

export interface Region {
  schema: string; version: number; origin: { e: number; n: number }; tiles: [number, number][];
  junctions: Junction[]; segments: Segment[]; caps: Cap[]; junctionPaths: JunctionPath[]; approaches: Approach[]; signals: Signal[];
  plan: { bands: Band[]; kerbs: { points: Pts }[]; paint: Paint[]; areas: Area[] };
  endpoints: Endpoint[];
}
