// #2086: RoadGen's design document (tools/RoadGen/Design/RoadDesign.cs, schema 1; docs/notes/tools/roadgen-design-model.md) as
// the editor holds it: the JSON's own shape, camelCase, points [e, n] in metres east and north of the area's origin, unset values
// left out. The editor changes these objects and nothing else, so what it saves is what RoadGen reads. writeDesign lays the text
// out as DesignJson.Write does (members in the C# order, short arrays on one line), so a file saved here diffs cleanly against one
// RoadGen wrote. No DOM here: the Node check (editor-check.ts) runs it.

export type Pt = [number, number];

export interface Stretch {
  from: number; to: number;
  lanes?: number; lanesForward?: number; lanesBackward?: number;
  turnForward?: string[][]; turnBackward?: string[][];
  bikeForward?: string[]; bikeBackward?: string[];
  tram?: boolean;
  sidewalk?: string; cycleway?: string;
  destinationForward?: string[]; destinationBackward?: string[];
  destinationLanesForward?: string[][]; destinationLanesBackward?: string[][];
  busLeft?: string; busRight?: string;
  [more: string]: unknown;
}

export interface Road {
  id: string;
  kind?: "road" | "tram" | "rail";
  points: Pt[];
  class?: string; importance?: string; owner?: string; highway?: string;
  oneWay?: string; sidewalk?: string; cycleway?: string;
  divided?: boolean; ring?: boolean;
  stretches?: Stretch[];
  tracks?: number; narrowGauge?: boolean; onStreet?: boolean;
  [more: string]: unknown;
}

export interface Signal { id: string; at: Pt; nodes?: Pt[]; note?: string; expect?: Record<string, string | null>; [more: string]: unknown }
export interface Crossing { id: string; road: string; along: number; kind: string; tags?: Record<string, string>; [more: string]: unknown }
export interface TramStop { id: string; name?: string; at: Pt; [more: string]: unknown }
export interface Building { id: string; min: Pt; max: Pt; height: number; [more: string]: unknown }
export interface Zone { tileE: number; tileN: number; canton: string }

export interface Design {
  schema: number; name: string; label: string;
  ids: { uuidPrefix: string; osmIdBase: number };
  area: { origin: Pt; tilesE: number; tilesN: number; ground: number; spawn?: Pt };
  roads: Road[]; signals: Signal[]; crossings: Crossing[]; tramStops: TramStop[]; buildings: Building[]; zones: Zone[];
  [more: string]: unknown;
}

/** One of RoadGen's DesignErrors (DesignValidator), as the bridge hands them over. */
export interface DesignError { severity: "error" | "warning"; id: string; path: string; message: string }

// ---- the values RoadGen reads (DesignValidator, RoadFormat.ParseClass), in the order the panel offers them

export const CLASSES = ["10m Strasse", "8m Strasse", "6m Strasse", "4m Strasse", "3m Strasse", "2m Weg", "1m Weg",
  "Autobahn", "Autostrasse", "Einfahrt", "Ausfahrt", "Verbindung", "Platz"];
export const IMPORTANCES = ["Hochleistungsstrasse", "Durchgangsstrasse", "Verbindungsstrasse", "k_W"];
export const OWNERS = ["Bund", "Kanton", "Gemeinde", "Privat"];
export const HIGHWAYS = ["motorway", "motorway_link", "trunk", "primary", "secondary", "tertiary", "unclassified", "residential",
  "living_street", "service", "track", "path", "cycleway", "footway"];
export const SIDEWALKS = ["both", "left", "right", "no", "separate", "yes", "none"];
export const CYCLEWAYS = ["lane", "track", "shared_lane", "share_busway", "no", "separate", "opposite", "opposite_lane", "opposite_track", "shoulder"];
export const CROSSING_KINDS = ["zebra", "marked", "unmarked", "traffic_signals", "uncontrolled", "no", "informal"];
/** The arrows a lane may carry (OSM turn:lanes), the ones the lane chips toggle first. */
export const TURNS = ["left", "through", "right", "slight_left", "slight_right", "sharp_left", "sharp_right", "reverse", "merge_to_left", "merge_to_right", "none"];

/** A new road's profile: a two-way town road RoadGen sizes from its class. */
export const DEFAULT_ROAD: Partial<Road> = { class: "8m Strasse", importance: "Verbindungsstrasse", owner: "Kanton", highway: "secondary" };

/** An empty design: a 2 x 2 km area at the test region's place (outside Switzerland, flat at 500 m). */
export function newDesign(name = "my-design"): Design {
  return {
    schema: 1, name, label: "#2086",
    ids: { uuidPrefix: name.replace(/[^A-Za-z0-9_.-]/g, "-") || "design", osmIdBase: 900000 },
    area: { origin: [2910000, 1320000], tilesE: 2, tilesN: 2, ground: 500 },
    roads: [], signals: [], crossings: [], tramStops: [], buildings: [], zones: [],
  };
}

/**
 * A design from its text: a JSON object with schema 1 (RoadGen checks the rest and says where; this only makes sure the editor
 * can hold it). Missing lists become empty ones, as RoadGen reads them.
 */
export function readDesign(text: string): Design {
  const d = JSON.parse(text);
  if (typeof d !== "object" || d === null || Array.isArray(d)) throw new Error("not a design: no JSON object");
  if (d.schema !== 1) throw new Error(d.schema === undefined ? "no \"schema\": not a RoadGen design" : `schema ${d.schema}: this editor reads schema 1`);
  const fresh = newDesign(typeof d.name === "string" ? d.name : "design");
  for (const k of ["roads", "signals", "crossings", "tramStops", "buildings", "zones"]) if (!Array.isArray(d[k])) d[k] = [];
  d.ids ??= fresh.ids;
  d.area ??= fresh.area;
  d.name ??= fresh.name;
  d.label ??= fresh.label;
  return d as Design;
}

// ---- the text, laid out as DesignJson.Write

/** Members in RoadDesign.cs's order (the C# serializer's); a member the editor does not know goes after them, as it came. */
const ORDER: Record<string, string[]> = {
  design: ["schema", "name", "label", "ids", "area", "roads", "signals", "crossings", "tramStops", "buildings", "zones", "source"],
  ids: ["uuidPrefix", "osmIdBase"],
  area: ["origin", "tilesE", "tilesN", "ground", "spawn"],
  road: ["id", "kind", "points", "class", "importance", "owner", "highway", "oneWay", "sidewalk", "cycleway", "divided", "ring",
    "stretches", "tracks", "narrowGauge", "onStreet"],
  stretch: ["from", "to", "lanes", "lanesForward", "lanesBackward", "turnForward", "turnBackward", "bikeForward", "bikeBackward", "tram",
    "sidewalk", "sidewalkLeft", "sidewalkRight", "cycleway", "cyclewayLeft", "cyclewayRight", "width", "destinationForward", "destinationBackward", "destinationLanesForward", "destinationLanesBackward",
    "busLeft", "busRight"],
  signal: ["id", "at", "nodes", "note", "expect"],
  crossing: ["id", "road", "along", "kind", "tags"],
  tramStop: ["id", "name", "at"],
  building: ["id", "min", "max", "height"],
  zone: ["tileE", "tileN", "canton"],
};
/** Left out when false or the default, as the C# `WhenWritingDefault` members are. */
const DEFAULTS: Record<string, unknown> = { kind: "road", divided: false, ring: false, narrowGauge: false, onStreet: false, tram: false };

function ordered(o: Record<string, unknown>, kind: string): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  const keys = ORDER[kind];
  const put = (k: string) => {
    const v = o[k];
    if (v === undefined || v === null) return;
    if (k in DEFAULTS && kind !== "design" && v === DEFAULTS[k]) return;
    out[k] = v;
  };
  for (const k of keys) put(k);
  for (const k of Object.keys(o)) if (!keys.includes(k)) put(k);
  return out;
}

/** The design in RoadGen's order and without unset members (what writeDesign prints, and what the bridge is sent). */
export function canonical(d: Design): Record<string, unknown> {
  const top = ordered(d, "design");
  top.ids = ordered(d.ids, "ids");
  top.area = ordered(d.area, "area");
  top.roads = d.roads.map(r => {
    const o = ordered(r, "road");
    if (r.stretches) o.stretches = r.stretches.map(s => ordered(s, "stretch"));
    return o;
  });
  top.signals = d.signals.map(s => ordered(s, "signal"));
  top.crossings = d.crossings.map(c => ordered(c, "crossing"));
  top.tramStops = d.tramStops.map(t => ordered(t, "tramStop"));
  top.buildings = d.buildings.map(b => ordered(b, "building"));
  top.zones = d.zones.map(z => ordered(z as unknown as Record<string, unknown>, "zone"));
  return top;
}

const INLINE = 100;

/** The design's text: an object's members a line each, an array of numbers or strings (a point, a lane's arrows) on one line while short. */
export function writeDesign(d: Design): string {
  return pretty(canonical(d), 0);
}

function pretty(v: unknown, depth: number): string {
  const indent = "  ".repeat(depth + 1), close = "  ".repeat(depth);
  if (Array.isArray(v)) {
    const line = inline(v);
    if (line !== null) return line;
    return "[\n" + v.map(x => indent + pretty(x, depth + 1)).join(",\n") + "\n" + close + "]";
  }
  if (v !== null && typeof v === "object") {
    const entries = Object.entries(v as Record<string, unknown>);
    if (entries.length === 0) return "{}";
    return "{\n" + entries.map(([k, x]) => indent + JSON.stringify(k) + ": " + pretty(x, depth + 1)).join(",\n") + "\n" + close + "}";
  }
  return JSON.stringify(v);
}

function inline(a: unknown[]): string | null {
  const parts: string[] = [];
  for (const x of a) {
    if (x !== null && typeof x === "object" && !Array.isArray(x)) return null;
    if (Array.isArray(x)) {
      if (x.some(y => y !== null && typeof y === "object")) return null;
      parts.push("[" + x.map(y => JSON.stringify(y)).join(", ") + "]");
    } else parts.push(JSON.stringify(x));
  }
  const line = "[" + parts.join(", ") + "]";
  return line.length <= INLINE || parts.every(p => !p.startsWith("[")) && line.length <= 2 * INLINE ? line : null;
}

/** A fresh id with this prefix, not yet in `taken`: R1, R2, ... */
export function freshId(prefix: string, taken: Iterable<string>): string {
  const used = new Set(taken);
  for (let i = 1; ; i++) if (!used.has(prefix + i)) return prefix + i;
}

/** The road a DesignError names, or the signal or crossing, from its path (roads[J1S].stretches[0].lanes). */
export function errorTarget(e: DesignError): { list: string; id: string; point?: number } | null {
  const m = /^(roads|signals|crossings|tramStops|buildings)\[([^\]]+)\](?:\.points\[(\d+)\])?/.exec(e.path);
  if (!m) return e.id ? { list: "", id: e.id } : null;
  // the id the error carries first: a duplicate-id error's path holds the list index (roads[3].id)
  return { list: m[1], id: e.id || m[2], point: m[3] !== undefined ? Number(m[3]) : undefined };
}
