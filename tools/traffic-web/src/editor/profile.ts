// #2086: the cross section the editor previews for a road's profile, in TypeScript, while RoadGen is not asked: strips left to
// right across the road (looking along its drawing direction), each with a kind and a width. It follows the rules RoadGen uses
// closely enough to see what an edit does (lanes 3 m, #700; the TLM class's nominal width where lanes are not mapped; a bike lane
// 1.5 m, a track 2 m, a sidewalk 2 m), not RoadGen's exact layout: that comes with the build. An explicit profile (#2113) is drawn as
// it is: its strips and widths are what RoadGen builds. The carriageway's middle lies on the drawn line, as RoadGen lays it. No DOM.

import { STRIP_KINDS, type DesignStrip, type Road, type Stretch } from "./design.ts";
import { length } from "./geom.ts";

export type StripKind = "sidewalk" | "track" | "bikeLane" | "lane" | "busLane" | "tram" | "parking" | "verge" | "buffer" | "median" | "island";
/** The preview kind of an explicit strip's design kind (a bike path is the preview's track). */
const PREVIEW_KIND: Record<string, StripKind> = { bikePath: "track" };
const DESIGN_KIND: Record<string, string> = { track: "bikePath" };
/** A strip across the road: `dir` +1 forward (the drawing direction), -1 backward, 0 both; `turns` a lane's arrows. */
export interface Strip { kind: StripKind; width: number; dir: number; turns?: string[] }
export interface Section {
  strips: Strip[];
  /** The carriageway's width (lanes, bike lanes, tram, parking, medians) and the whole width. */
  carriageway: number; width: number;
  /** The first strip's left edge, metres right of the drawn line (negative): the carriageway's middle is on the line. */
  left: number;
  /** An explicit profile (#2113): the widths are RoadGen's, not a preview. */
  explicit: boolean;
  oneWay: number; lanesForward: number; lanesBackward: number; mapped: boolean;
}

const NOMINAL: Record<string, number> = {
  "10m Strasse": 10, "8m Strasse": 8, "6m Strasse": 6, "4m Strasse": 4, "3m Strasse": 3, "2m Weg": 2, "1m Weg": 1,
  "Autobahn": 7.5, "Autostrasse": 7.5, "Einfahrt": 4, "Ausfahrt": 4, "Verbindung": 4, "Platz": 8,
};

/** The direction a road's traffic may go: +1 forward only, -1 backward only, 0 both. */
export function oneWayOf(r: Road): number {
  if (r.oneWay === "yes" || r.oneWay === "1" || r.oneWay === "true") return 1;
  if (r.oneWay === "-1") return -1;
  if (r.oneWay === undefined && (r.class === "Autobahn" || r.class === "Einfahrt" || r.class === "Ausfahrt" || r.divided || r.ring)) return 1;
  return 0;
}

function sides(v: string | undefined): [boolean, boolean] {
  switch (v) {
    case "both": case "yes": return [true, true];
    case "left": return [true, false];
    case "right": return [false, true];
    default: return [false, false];
  }
}

/** The explicit profile holding where stretch `s` (or none) is: its own, else the road's; undefined for the rules'. */
export function profileOf(r: Road, s?: Stretch): DesignStrip[] | undefined {
  return s?.profile ?? r.profile;
}

const IN_CARRIAGEWAY = new Set<StripKind>(["lane", "busLane", "bikeLane", "tram", "parking", "median", "island"]);

/** Where the first strip starts: the strips left of the carriageway, and half the carriageway, left of the line. */
function leftOf(strips: Strip[]): number {
  const first = strips.findIndex(x => IN_CARRIAGEWAY.has(x.kind));
  const last = strips.length - 1 - [...strips].reverse().findIndex(x => IN_CARRIAGEWAY.has(x.kind));
  if (first < 0) return -strips.reduce((a, x) => a + x.width, 0) / 2;
  let before = 0, carriageway = 0;
  strips.forEach((x, i) => { if (i < first) before += x.width; else if (i <= last) carriageway += x.width; });
  return -before - carriageway / 2;
}

/** An explicit profile as the preview's section: its strips as they are, a bike lane's travel its side's where it names none. */
export function explicitSection(profile: DesignStrip[]): Section {
  const fwd = profile.filter(x => x.kind === "lane" && x.travel === "forward").length;
  const bwd = profile.filter(x => x.kind === "lane" && x.travel === "backward").length;
  const oneWay = fwd > 0 && bwd === 0 ? 1 : bwd > 0 && fwd === 0 ? -1 : 0;
  const strips: Strip[] = profile.map(x => ({ kind: PREVIEW_KIND[x.kind] ?? (x.kind as StripKind), width: x.width,
    dir: x.travel === "forward" ? 1 : x.travel === "backward" ? -1 : 0, turns: x.turn }));
  const carriageway = strips.filter(x => IN_CARRIAGEWAY.has(x.kind)).reduce((a, x) => a + x.width, 0);
  // a bike lane's riders: the cars' way on a one-way road, else keep right (left of the middle against the drawing)
  let at = leftOf(strips);
  for (const x of strips) {
    if (x.kind === "bikeLane" && x.dir === 0) x.dir = oneWay !== 0 ? oneWay : at + x.width / 2 < 0 ? -1 : 1;
    if (x.kind === "busLane" && x.dir === 0) x.dir = at + x.width / 2 < 0 ? -1 : 1;   // (#2181: RoadGen asks for its travel)
    at += x.width;
  }
  return { strips, carriageway, width: strips.reduce((a, x) => a + x.width, 0), left: leftOf(strips), explicit: true,
    oneWay, lanesForward: fwd, lanesBackward: bwd, mapped: true };
}

/**
 * The rules' preview of the road at stretch `s` as an explicit profile (#2113): where explicit mode starts from, so switching to it keeps
 * what the road showed. Widths are clamped into each kind's bounds (a 2 m unmapped lane becomes 2.75).
 */
export function ruleProfile(r: Road, s?: Stretch): DesignStrip[] {
  const sec = ruleSection(r, s);
  return sec.strips.map(x => {
    const kind = DESIGN_KIND[x.kind] ?? x.kind;
    const b = STRIP_KINDS[kind];
    const strip: DesignStrip = { kind, width: Math.round(Math.min(b.most, Math.max(b.least, x.width)) * 100) / 100 };
    if (kind === "lane") strip.travel = x.dir < 0 ? "backward" : "forward";
    if (kind === "lane" && x.turns?.length) strip.turn = [...x.turns];
    return strip;
  });
}

/** The section of `r` where stretch `s` (or nothing mapped) holds: its explicit profile (#2113) as given, else the rules' preview. */
export function section(r: Road, s?: Stretch): Section {
  const profile = profileOf(r, s);
  return profile && profile.length > 0 ? explicitSection(profile) : ruleSection(r, s);
}

function ruleSection(r: Road, s?: Stretch): Section {
  const ow = oneWayOf(r);
  const laneW = r.class === "Autobahn" || r.class === "Autostrasse" ? 3.75 : 3;
  let fwd = s?.lanesForward ?? s?.turnForward?.length, bwd = s?.lanesBackward ?? s?.turnBackward?.length;
  const all = s?.lanes;
  const mapped = fwd !== undefined || bwd !== undefined || all !== undefined;
  if (all !== undefined) {
    if (fwd === undefined && bwd === undefined) {
      if (ow === 1) { fwd = all; bwd = 0; } else if (ow === -1) { fwd = 0; bwd = all; } else { fwd = Math.ceil(all / 2); bwd = all - fwd; }
    } else if (fwd === undefined) fwd = Math.max(0, all - bwd!);
    else if (bwd === undefined) bwd = Math.max(0, all - fwd);
  }
  if (!mapped) { fwd = ow === -1 ? 0 : 1; bwd = ow === 1 ? 0 : 1; }
  fwd ??= ow === -1 ? 0 : 1;
  bwd ??= ow === 1 ? 0 : 1;
  if (ow === 1) bwd = 0;
  if (ow === -1) fwd = 0;

  // lanes: mapped ones are 3 m each; unmapped, the class's nominal width shared between them
  const nominal = NOMINAL[r.class ?? ""] ?? 6;
  const unmappedW = (fwd + bwd) > 0 ? Math.max(nominal / (fwd + bwd), 1) : nominal;
  const w = mapped ? laneW : unmappedW;
  const strips: Strip[] = [];
  const turnsB = s?.turnBackward, turnsF = s?.turnForward;
  // backward lanes, seen along the drawing direction: OSM lists them left to right for their own traffic, so reversed here
  for (let i = bwd - 1; i >= 0; i--) strips.push({ kind: "lane", width: w, dir: -1, turns: turnsB?.[i] });
  if (s?.tram) strips.push({ kind: "tram", width: 3, dir: 0 });
  for (let i = 0; i < fwd; i++) strips.push({ kind: "lane", width: w, dir: 1, turns: turnsF?.[i] });

  const cw = s?.cycleway ?? r.cycleway;
  const bike = cw === "lane" || cw === "shared_lane" || cw === "opposite_lane" ? "bikeLane" : cw === "track" || cw === "opposite_track" ? "track" : null;
  if (bike) {
    const bw = bike === "track" ? 2 : 1.5;
    // a one-way road's bike lane runs on its traffic's right only, unless the cycleway is the opposite way's
    const opposite = (cw ?? "").startsWith("opposite");
    const left = ow === 0 || opposite, right = ow === 0 || !opposite;
    if (right) strips.push({ kind: bike, width: bw, dir: 1 });
    if (left) strips.unshift({ kind: bike, width: bw, dir: -1 });
  }
  const [swL, swR] = sides(s?.sidewalk ?? r.sidewalk);
  if (swL) strips.unshift({ kind: "sidewalk", width: 2, dir: 0 });
  if (swR) strips.push({ kind: "sidewalk", width: 2, dir: 0 });
  const carriageway = strips.filter(x => x.kind === "lane" || x.kind === "tram" || x.kind === "bikeLane").reduce((a, x) => a + x.width, 0);
  return { strips, carriageway, width: strips.reduce((a, x) => a + x.width, 0), left: leftOf(strips), explicit: false,
    oneWay: ow, lanesForward: fwd, lanesBackward: bwd, mapped };
}

/** The road in pieces along it, each with its stretch (index) or none: a gap between stretches is the road's own tags. */
export function pieces(r: Road): { from: number; to: number; stretch: number }[] {
  const len = length(r.points);
  const out: { from: number; to: number; stretch: number }[] = [];
  let at = 0;
  (r.stretches ?? []).forEach((s, i) => {
    const from = Math.max(at, Math.min(len, s.from)), to = Math.max(from, Math.min(len, s.to));
    if (from > at + 0.01) out.push({ from: at, to: from, stretch: -1 });
    if (to > from) out.push({ from, to, stretch: i });
    at = Math.max(at, to);
  });
  if (len > at + 0.01 || out.length === 0) out.push({ from: at, to: len, stretch: -1 });
  return out;
}

/** The stretch holding the point `along` metres along, or -1. */
export function stretchAt(r: Road, along: number): number {
  return (r.stretches ?? []).findIndex(s => along >= s.from && along <= s.to);
}

/** The road's widest section: how far from its centreline a click still picks it. */
export function halfWidth(r: Road): number {
  if ((r.kind ?? "road") !== "road") return 2;
  let w = 0;
  for (const p of pieces(r)) {
    const sec = section(r, p.stretch >= 0 ? r.stretches![p.stretch] : undefined);
    w = Math.max(w, -sec.left, sec.left + sec.width);
  }
  return w;
}

