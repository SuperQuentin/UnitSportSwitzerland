// #2086: the editor's plan view on a canvas. Under everything the design's area and its km grid; then RoadGen's last build
// (../plan.ts), greyed while it is stale (an edit is waiting for or in its build); over a stale build, or with none, the live
// preview: every road's section from its profile (profile.ts), lanes, bike lanes, sidewalks, tram, arrows, crossings. Then the
// signals and crossings as markers, errors, the selection's handles, the road being drawn and the snap mark.

import type { Region } from "../region.ts";
import { StaticPicture } from "../picture.ts";
import { drawLit, type Box, type Layer, type Lit } from "../plan.ts";
import type { Design, DesignError, Pt, Road } from "./design.ts";
import { errorTarget } from "./design.ts";
import { dist, length, offset, pointAlong, slice } from "./geom.ts";
import { halfWidth, pieces, section } from "./profile.ts";

export interface View { x: number; y: number; scale: number }

export type Selection =
  | { kind: "road"; id: string; stretch?: number }
  | { kind: "node"; at: Pt }
  | { kind: "crossing"; id: string }
  | null;

/** A build: RoadGen's export drawn once, and the design it was built from (its text and objects). */
export interface Built { region: Region; layers: Layer[]; lit: Lit[]; text: string; design: Design }

export interface Scene {
  design: Design;
  built: Built | null;
  /**
   * What of the build is stale (#2097): null nothing; the km tiles ("i,j" from the area's origin) the edits waiting for their build
   * may change, drawn grey with the preview over them; "all" (a design swapped in, the area changed) the whole build.
   */
  stale: Set<string> | "all" | null;
  /** The tiles the last build replaced, outlined while `alpha` fades from 1 to 0. */
  flash: { tiles: Set<string>; alpha: number } | null;
  /**
   * #2150: the newest edit's preview while its exact build runs (RoadGen's junctions for the edit's roads alone, not exact): drawn
   * over the grey of the stale tiles and the tiles it covers ("e,n"), hatched and labelled, instead of the plain preview there.
   */
  preview?: { layers: Layer[]; tiles: Set<string> } | null;
  selection: Selection;
  hoverRoad: string | null;
  hoverNode: Pt | null;
  errors: DesignError[];
  /** The road being drawn and where the cursor is. */
  drawing: Pt[] | null;
  cursor: Pt | null;
  snap: { at: Pt; kind: "node" | "line" } | null;
  /** The lights' clock (s). */
  t: number;
  /**
   * The cars (#2109, ../traffic-view.ts's draw), in plan space: the context in the plan's transform, `scale` its pixels per metre,
   * `box` what is in view (plan metres). Drawn over the build, under a stale area's grey.
   */
  cars?: (ctx: CanvasRenderingContext2D, scale: number, box: { x0: number; y0: number; x1: number; y1: number }) => void;
}

export const AMBER = "#f9b81a";
const ASPHALT = "#5d6168", SIDEWALK = "#cfccc4", TRACK = "#9a7f6e", KERB = "#3c3f44", RED = "#e5484d";
/** A bus lane (#2181): the asphalt warmed, as the built plan draws it (plan.ts). */
const BUS_LANE = "#6b5c57";
/** The fill of each strip kind (#2113's explicit kinds too): sidewalks paved, paths red-brown, grass green, parking a darker asphalt. */
const FILL: Record<string, string> = { sidewalk: SIDEWALK, track: TRACK, verge: "#6f8f4e", buffer: "#6f8f4e", parking: "#4f5359", island: "#a9a59b",
  busLane: BUS_LANE };
/** Strips with a kerb on their side: a line between one and the carriageway is the kerb. */
const KERBED = new Set(["sidewalk", "track", "verge", "buffer", "island"]);

export class Renderer {
  canvas: HTMLCanvasElement;
  ctx: CanvasRenderingContext2D;
  view: View;
  /** #2757: the build and an edit's preview, as bitmaps. */
  readonly built = new StaticPicture();
  private readonly preview = new StaticPicture();
  constructor(canvas: HTMLCanvasElement, view: View) {
    this.canvas = canvas;
    this.ctx = canvas.getContext("2d")!;
    this.view = view;
  }

  get dpr() { return window.devicePixelRatio || 1; }

  /** A plan point to CSS pixels in the canvas, and back. */
  toScreen(p: Pt): [number, number] {
    const v = this.view;
    return [this.canvas.clientWidth / 2 + (p[0] - v.x) * v.scale, this.canvas.clientHeight / 2 - (p[1] - v.y) * v.scale];
  }
  toPlan(x: number, y: number): Pt {
    const v = this.view;
    return [v.x + (x - this.canvas.clientWidth / 2) / v.scale, v.y - (y - this.canvas.clientHeight / 2) / v.scale];
  }

  private picture(of: StaticPicture, layers: Layer[], s: number) {
    of.draw(this.ctx, layers, this.view.x, this.view.y, s, this.canvas.width, this.canvas.height);
  }

  private planTransform() {
    const s = this.view.scale * this.dpr;
    this.ctx.setTransform(s, 0, 0, s, this.canvas.width / 2 - this.view.x * s, this.canvas.height / 2 + this.view.y * s);
    return s;
  }

  draw(sc: Scene) {
    const { ctx, canvas } = this;
    const dpr = this.dpr;
    const w = Math.round(canvas.clientWidth * dpr), h = Math.round(canvas.clientHeight * dpr);
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.fillStyle = "#c9d3b8";
    ctx.fillRect(0, 0, w, h);
    const s = this.planTransform();
    this.area(sc.design, s);

    const all = sc.stale === "all" || !sc.built;
    if (sc.built) {
      if (all) { ctx.filter = "grayscale(1)"; ctx.globalAlpha = 0.45; }
      const hw = canvas.clientWidth / 2 / this.view.scale, hh = canvas.clientHeight / 2 / this.view.scale;
      const box = { x0: this.view.x - hw, x1: this.view.x + hw, y0: this.view.y - hh, y1: this.view.y + hh };
      this.picture(this.built, sc.built.layers, s);
      if (!all) drawLit(ctx, sc.built.region, sc.built.lit, sc.t, -1, s, box);
      ctx.filter = "none"; ctx.globalAlpha = 1;
      if (!all) this.poles(sc.built.region, s, box);
      if (sc.cars) {
        sc.cars(ctx, s, box);
        ctx.lineWidth = 1; ctx.globalAlpha = 1;
      }
    }
    if (all) {
      for (const r of sc.design.roads) this.road(r, s);
      for (const c of sc.design.crossings) this.zebra(sc.design, c.road, c.along, s);
    } else {
      // only the tiles a running rebuild will replace: the build grey there, the preview over it
      const greyed = sc.stale instanceof Set ? new Set([...sc.stale, ...(sc.preview?.tiles ?? [])]) : null;
      if (greyed && greyed.size > 0) {
        ctx.save();
        this.tilePath(greyed);
        ctx.clip();
        ctx.fillStyle = "#dfe8cf";
        ctx.fill();
        ctx.filter = "grayscale(1)"; ctx.globalAlpha = 0.45;
        this.picture(this.built, sc.built!.layers, s);
        ctx.filter = "none"; ctx.globalAlpha = 1;
        if (sc.preview) {
          // #2150: RoadGen's preview of the edit's roads, hatched: its junctions are the planner's, but what lies beyond it was
          // left out, so it is not the result (the label says so in words too, in the status)
          this.picture(this.preview, sc.preview.layers, s);
          // the stripes in screen pixels whatever the zoom (the clip stays where it was set)
          ctx.setTransform(1, 0, 0, 1, 0, 0);
          ctx.fillStyle = this.hatch();
          ctx.fillRect(0, 0, this.canvas.width, this.canvas.height);
        } else {
          for (const r of sc.design.roads) this.road(r, s);
          for (const c of sc.design.crossings) this.zebra(sc.design, c.road, c.along, s);
        }
        ctx.restore();
        this.planTransform();
        this.tilePath(greyed);
        ctx.strokeStyle = "rgba(60,70,50,0.5)"; ctx.lineWidth = 1.5 / s; ctx.setLineDash([6 / s, 4 / s]);
        ctx.stroke();
        ctx.setLineDash([]);
      }
      for (const r of sc.design.roads) this.centreline(r, s);
    }
    if (sc.flash && sc.flash.tiles.size > 0) {
      this.tilePath(sc.flash.tiles);
      ctx.strokeStyle = `rgba(249,184,26,${(0.9 * sc.flash.alpha).toFixed(3)})`;
      ctx.lineWidth = 3 / s;
      ctx.stroke();
    }
    this.errors(sc, s);
    this.selection(sc, s);
    this.drawingLine(sc, s);
    // markers in screen space
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    for (const c of sc.design.crossings) {
      const r = sc.design.roads.find(x => x.id === c.road);
      if (!r) continue;
      const at = pointAlong(r.points, c.along).p;
      const sel = sc.selection?.kind === "crossing" && sc.selection.id === c.id;
      this.diamond(this.toScreen(at), sel ? 7 : 5, sel ? AMBER : "#f2d33a");
    }
    for (const sg of sc.design.signals) this.signalGlyph(this.toScreen(sg.at), sc.selection?.kind === "node" && sc.selection.at[0] === sg.at[0] && sc.selection.at[1] === sg.at[1]);
    this.handles(sc);
    if (sc.snap) {
      const [x, y] = this.toScreen(sc.snap.at);
      ctx.strokeStyle = AMBER; ctx.lineWidth = 2;
      ctx.beginPath();
      if (sc.snap.kind === "node") ctx.arc(x, y, 9, 0, Math.PI * 2);
      else { ctx.moveTo(x - 7, y); ctx.lineTo(x, y - 7); ctx.lineTo(x + 7, y); ctx.lineTo(x, y + 7); ctx.closePath(); }
      ctx.stroke();
    }
    this.scaleBar();
  }

  /** The km tiles ("i,j" from the area's origin) as one path of squares, in plan space. */
  private hatchPattern: CanvasPattern | null = null;

  /** #2150: thin diagonal stripes over a preview (not the result yet), a dark grey that reads on asphalt and grass alike. */
  private hatch(): CanvasPattern | string {
    if (!this.hatchPattern) {
      const c = document.createElement("canvas");
      c.width = c.height = 12;
      const g = c.getContext("2d")!;
      g.strokeStyle = "rgba(35,40,55,0.32)";
      g.lineWidth = 2;
      g.beginPath();
      for (const o of [-12, 0, 12]) { g.moveTo(o, 12); g.lineTo(o + 12, 0); }
      g.stroke();
      this.hatchPattern = this.ctx.createPattern(c, "repeat");
    }
    return this.hatchPattern ?? "rgba(35,40,55,0.12)";
  }

  private tilePath(tiles: Set<string>) {
    const { ctx } = this;
    ctx.beginPath();
    for (const k of tiles) {
      const [i, j] = k.split(",").map(Number);
      ctx.rect(i * 1000, -(j + 1) * 1000, 1000, 1000);
    }
  }

  private area(d: Design, s: number) {
    const { ctx } = this;
    const W = d.area.tilesE * 1000, H = d.area.tilesN * 1000;
    ctx.fillStyle = "#dfe8cf";
    ctx.fillRect(0, -H, W, H);
    ctx.strokeStyle = "rgba(60,70,50,0.18)";
    ctx.lineWidth = 1 / s;
    ctx.beginPath();
    // the km grid, and 100 m lines once they are far enough apart to help
    const step = this.view.scale > 0.4 ? 100 : 1000;
    for (let e = 0; e <= W; e += step) { ctx.moveTo(e, 0); ctx.lineTo(e, -H); }
    for (let n = 0; n <= H; n += step) { ctx.moveTo(0, -n); ctx.lineTo(W, -n); }
    ctx.stroke();
    ctx.strokeStyle = "rgba(60,70,50,0.45)";
    ctx.lineWidth = 1.5 / s;
    ctx.strokeRect(0, -H, W, H);
  }

  private path(pts: Pt[]) {
    const { ctx } = this;
    ctx.beginPath();
    pts.forEach((p, i) => i === 0 ? ctx.moveTo(p[0], -p[1]) : ctx.lineTo(p[0], -p[1]));
  }

  private stroke(pts: Pt[], colour: string, width: number, dash?: number[]) {
    const { ctx } = this;
    this.path(pts);
    ctx.strokeStyle = colour;
    ctx.lineWidth = width;
    ctx.setLineDash(dash ?? []);
    ctx.stroke();
    ctx.setLineDash([]);
  }

  /** A road's preview: each piece along it with its section's strips, lines and arrows; a track as its rails. */
  road(r: Road, s: number) {
    const { ctx } = this;
    ctx.lineJoin = "round"; ctx.lineCap = "butt";
    if ((r.kind ?? "road") !== "road") {
      const gauge = r.narrowGauge ? 1.0 : 1.435;
      const tracks = r.tracks === 2 ? [-2, 2] : [0];
      for (const o of tracks) for (const side of [-gauge / 2, gauge / 2])
        this.stroke(offset(r.points, o + side), "#6b4f3a", Math.max(0.15, 1 / s));
      return;
    }
    for (const piece of pieces(r)) {
      const st = piece.stretch >= 0 ? r.stretches![piece.stretch] : undefined;
      const sec = section(r, st);
      const line = slice(r.points, piece.from, piece.to);
      let x = sec.left;
      const edges: number[] = [];
      for (const strip of sec.strips) {
        const mid = x + strip.width / 2;
        const colour = FILL[strip.kind] ?? ASPHALT;
        this.stroke(offset(line, mid), colour, strip.width + 0.05);
        edges.push(x);
        x += strip.width;
      }
      edges.push(x);
      // lines between strips: lanes the same way dashed, the two ways' line longer, a bike lane's yellow, kerbs dark
      const minW = 1 / s;
      for (let i = 1; i < sec.strips.length; i++) {
        const a = sec.strips[i - 1], b = sec.strips[i], o = edges[i];
        if (KERBED.has(a.kind) || KERBED.has(b.kind)) this.stroke(offset(line, o), KERB, Math.max(0.15, minW));
        else if (a.kind === "median" || b.kind === "median" || a.kind === "parking" || b.kind === "parking" || a.kind === "tram" || b.kind === "tram")
          this.stroke(offset(line, o), "#f4f4f4", Math.max(0.15, minW));
        else if (a.kind === "busLane" || b.kind === "busLane") this.stroke(offset(line, o), "#f2d33a", Math.max(0.2, minW));
        else if (a.kind === "bikeLane" || b.kind === "bikeLane") this.stroke(offset(line, o), "#f2d33a", Math.max(0.15, minW), [1, 1]);
        else if (a.kind === "lane" && b.kind === "lane") this.stroke(offset(line, o), "#f4f4f4", Math.max(0.15, minW), a.dir === b.dir ? [3, 6] : [6, 3]);
      }
      // a striped median's stripes: one every 2.5 m across it, leaning
      sec.strips.forEach((strip, i) => {
        if (strip.kind !== "median" || strip.width < 1 || s * strip.width < 4) return;
        const len = piece.to - piece.from;
        for (let a = 1; a + strip.width < len - 1; a += 2.5) {
          const p0 = pointAlong(line, a), p1 = pointAlong(line, a + strip.width);
          const r0: Pt = [Math.sin(p0.heading), -Math.cos(p0.heading)], r1: Pt = [Math.sin(p1.heading), -Math.cos(p1.heading)];
          const o0 = edges[i] + 0.15, o1 = edges[i + 1] - 0.15;
          this.stroke([[p0.p[0] + r0[0] * o0, p0.p[1] + r0[1] * o0], [p1.p[0] + r1[0] * o1, p1.p[1] + r1[1] * o1]], "#f4f4f4", Math.max(0.3, minW));
        }
      });
      for (const strip of sec.strips) if (strip.kind === "tram") {
        const mid = edges[sec.strips.indexOf(strip)] + strip.width / 2;
        for (const side of [-0.72, 0.72]) this.stroke(offset(line, mid + side), "#3a2f27", Math.max(0.12, minW));
      }
      if (s * sec.width > 14) this.arrows(r, piece.from, piece.to, sec, edges, s);
    }
  }

  /** One-way chevrons along the road and each lane's turn arrows near the end of its stretch (the backward lanes' near its start). */
  private arrows(r: Road, from: number, to: number, sec: ReturnType<typeof section>, edges: number[], s: number) {
    const { ctx } = this;
    const glyph = (turns: string[]) => turns.map(t => ({ left: "↰", through: "↑", right: "↱", slight_left: "↖",
      slight_right: "↗", sharp_left: "↲", sharp_right: "↳", reverse: "↶", merge_to_left: "⬉", merge_to_right: "⬈" } as Record<string, string>)[t] ?? "").join("");
    const len = to - from;
    sec.strips.forEach((strip, i) => {
      if (strip.kind !== "lane" || !strip.turns?.length) return;
      const along = strip.dir > 0 ? to - Math.min(15, len / 3) : from + Math.min(15, len / 3);
      const { p, heading } = pointAlong(r.points, along);
      const mid = edges[i] + strip.width / 2;
      const right: Pt = [Math.sin(heading), -Math.cos(heading)];
      this.text(glyph(strip.turns), [p[0] + right[0] * mid, p[1] + right[1] * mid], heading + (strip.dir > 0 ? 0 : Math.PI), 2.6 * s, "#ffffff");
    });
    if (sec.oneWay !== 0 && len > 30) {
      for (let a = from + 25; a < to - 10; a += 60) {
        const { p, heading } = pointAlong(r.points, a);
        this.text("▲", p, heading + (sec.oneWay > 0 ? 0 : Math.PI), 1.8 * s, "rgba(255,255,255,0.75)");
      }
    }
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    this.planTransform();
  }

  /** Text at a plan point, turned so that "up" in the glyph points along `heading`, `px` CSS pixels high. */
  private text(t: string, at: Pt, heading: number, px: number, colour: string) {
    if (px < 7 || !t) return;
    const { ctx } = this;
    const [x, y] = this.toScreen(at);
    const dpr = this.dpr;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.translate(x, y);
    ctx.rotate(Math.PI / 2 - heading);
    ctx.font = `600 ${Math.min(px, 40)}px system-ui, sans-serif`;
    ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.fillStyle = colour;
    ctx.fillText(t, 0, 0);
  }

  /** A road over a fresh build: its centreline, thin, so the design stays visible on RoadGen's picture. */
  private centreline(r: Road, s: number) {
    this.stroke(r.points, (r.kind ?? "road") === "road" ? "rgba(20,24,30,0.35)" : "rgba(80,50,30,0.4)", 1.5 / s);
  }

  private zebra(d: Design, roadId: string, along: number, s: number) {
    const r = d.roads.find(x => x.id === roadId);
    if (!r || (r.kind ?? "road") !== "road") return;
    const sec = section(r, r.stretches?.find(st => along >= st.from && along <= st.to));
    const len = length(r.points);
    const a0 = Math.max(0, along - 2), a1 = Math.min(len, along + 2);
    const line = slice(r.points, a0, a1);
    // yellow bars along the road, 0.5 m wide every metre across the carriageway (Swiss zebras are yellow)
    const half = sec.carriageway / 2 - 0.25;
    for (let o = -half; o <= half + 1e-6; o += 1) this.stroke(offset(line, o), "#f2c200", 0.5);
    void s;
  }

  private poles(region: Region, s: number, box: Box) {
    const { ctx } = this;
    ctx.fillStyle = "#222";
    for (const sg of region.signals) for (const p of sg.poles) {
      if (p.at[0] < box.x0 - 1 || p.at[0] > box.x1 + 1 || p.at[1] < box.y0 - 1 || p.at[1] > box.y1 + 1) continue;
      ctx.beginPath(); ctx.arc(p.at[0], -p.at[1], Math.max(0.3, 2 / s), 0, Math.PI * 2); ctx.fill();
    }
  }

  private errors(sc: Scene, s: number) {
    const { ctx } = this;
    const dpr = this.dpr;
    const marks: { at: Pt; error: boolean }[] = [];
    for (const e of sc.errors) {
      const t = errorTarget(e);
      if (!t) continue;
      const error = e.severity === "error";
      if (t.list === "roads" || t.list === "") {
        const r = sc.design.roads.find(x => x.id === t.id);
        if (r) {
          this.stroke(r.points, error ? RED : "#f0a500", 2 * halfWidth(r) + 6 / s, [8 / s, 5 / s]);
          const at = t.point !== undefined && r.points[t.point] ? r.points[t.point] : pointAlong(r.points, length(r.points) / 2).p;
          marks.push({ at, error });
          continue;
        }
      }
      if (t.list === "signals" || t.list === "") {
        const sg = sc.design.signals.find(x => x.id === t.id);
        if (sg) { marks.push({ at: sg.at, error }); continue; }
      }
      if (t.list === "crossings" || t.list === "") {
        const c = sc.design.crossings.find(x => x.id === t.id);
        const r = c && sc.design.roads.find(x => x.id === c.road);
        if (c && r) marks.push({ at: pointAlong(r.points, c.along).p, error });
      }
    }
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    for (const m of marks) {
      const [x, y] = this.toScreen(m.at);
      ctx.fillStyle = m.error ? RED : "#f0a500";
      ctx.beginPath(); ctx.arc(x, y - 18, 9, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = "white"; ctx.font = "700 13px system-ui, sans-serif"; ctx.textAlign = "center"; ctx.textBaseline = "middle";
      ctx.fillText("!", x, y - 17.5);
    }
    this.planTransform();
  }

  private selection(sc: Scene, s: number) {
    const sel = sc.selection;
    const halo = (r: Road, colour: string, extra: number) => {
      this.ctx.lineCap = "round";
      this.stroke(r.points, colour, 2 * halfWidth(r) + extra / s);
      this.ctx.lineCap = "butt";
    };
    if (sc.hoverRoad && !(sel?.kind === "road" && sel.id === sc.hoverRoad)) {
      const r = sc.design.roads.find(x => x.id === sc.hoverRoad);
      if (r) halo(r, "rgba(249,184,26,0.35)", 4);
    }
    if (sel?.kind === "road") {
      const r = sc.design.roads.find(x => x.id === sel.id);
      if (!r) return;
      halo(r, "rgba(249,184,26,0.55)", 6);
      this.stroke(r.points, AMBER, 2 / s);
      if (sel.stretch !== undefined && r.stretches?.[sel.stretch]) {
        const st = r.stretches[sel.stretch];
        this.ctx.lineCap = "round";
        this.stroke(slice(r.points, st.from, st.to), "rgba(255,255,255,0.9)", 5 / s);
        this.ctx.lineCap = "butt";
      }
    }
  }

  private drawingLine(sc: Scene, s: number) {
    if (!sc.drawing || sc.drawing.length === 0) return;
    const pts = sc.cursor ? [...sc.drawing, sc.cursor] : sc.drawing;
    this.ctx.lineCap = "round";
    this.stroke(pts, "rgba(249,184,26,0.5)", 8 / s + 6);
    this.stroke(pts, AMBER, 2.5 / s, [8 / s, 6 / s]);
    this.ctx.lineCap = "butt";
    if (sc.cursor && sc.drawing.length > 0) {
      const d = dist(sc.drawing[sc.drawing.length - 1], sc.cursor);
      const [x, y] = this.toScreen(sc.cursor);
      const { ctx } = this;
      ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
      ctx.font = "600 12px system-ui, sans-serif"; ctx.textAlign = "left"; ctx.textBaseline = "middle";
      ctx.lineWidth = 3; ctx.strokeStyle = "rgba(20,22,26,0.8)"; ctx.strokeText(`${d.toFixed(1)} m`, x + 14, y + 14);
      ctx.fillStyle = "white"; ctx.fillText(`${d.toFixed(1)} m`, x + 14, y + 14);
      this.planTransform();
    }
  }

  /** The handles of the selected road (its points, and the midpoints that insert one) and of the hovered or selected node. */
  private handles(sc: Scene) {
    const { ctx } = this;
    const circle = (p: Pt, r: number, fill: string, stroke: string, lw = 2) => {
      const [x, y] = this.toScreen(p);
      ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2);
      ctx.fillStyle = fill; ctx.fill();
      ctx.lineWidth = lw; ctx.strokeStyle = stroke; ctx.stroke();
    };
    const sel = sc.selection;
    if (sel?.kind === "road") {
      const r = sc.design.roads.find(x => x.id === sel.id);
      if (r) {
        for (let i = 1; i < r.points.length; i++) {
          const a = r.points[i - 1], b = r.points[i];
          if (dist(a, b) * this.view.scale > 30) circle([(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], 3.5, "rgba(255,255,255,0.75)", "rgba(20,22,26,0.6)", 1);
        }
        r.points.forEach((p, i) => circle(p, i === 0 || i === r.points.length - 1 ? 6 : 5, "white", AMBER));
      }
    }
    if (sc.hoverNode) circle(sc.hoverNode, 7, "rgba(255,255,255,0.6)", AMBER, 2);
    if (sel?.kind === "node") circle(sel.at, 8, AMBER, "white", 2.5);
  }

  private signalGlyph([x, y]: [number, number], selected: boolean) {
    const { ctx } = this;
    const w = 12, h = 26, bx = x + 10, by = y - h - 6;
    ctx.fillStyle = "#1d2126";
    ctx.strokeStyle = selected ? AMBER : "rgba(255,255,255,0.85)";
    ctx.lineWidth = selected ? 2.5 : 1.5;
    ctx.beginPath(); ctx.roundRect(bx, by, w, h, 3); ctx.fill(); ctx.stroke();
    ["#e5484d", "#f0a500", "#30a46c"].forEach((c, i) => { ctx.fillStyle = c; ctx.beginPath(); ctx.arc(bx + w / 2, by + 5 + i * 8, 2.8, 0, Math.PI * 2); ctx.fill(); });
    ctx.strokeStyle = "rgba(29,33,38,0.7)"; ctx.lineWidth = 1.5;
    ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(bx + w / 2, by + h); ctx.stroke();
  }

  private diamond([x, y]: [number, number], r: number, fill: string) {
    const { ctx } = this;
    ctx.beginPath(); ctx.moveTo(x - r, y); ctx.lineTo(x, y - r); ctx.lineTo(x + r, y); ctx.lineTo(x, y + r); ctx.closePath();
    ctx.fillStyle = fill; ctx.fill();
    ctx.lineWidth = 1.5; ctx.strokeStyle = "rgba(29,33,38,0.85)"; ctx.stroke();
  }

  private scaleBar() {
    const { ctx, canvas } = this;
    const target = 120 / this.view.scale;
    const nice = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000].find(v => v >= target * 0.6) ?? 10000;
    const px = nice * this.view.scale;
    // bottom centre: the inspector covers the right, the status the left
    const x = canvas.clientWidth / 2 - px / 2, y = canvas.clientHeight - 22;
    ctx.fillStyle = "rgba(18,20,24,0.72)";
    ctx.beginPath(); ctx.roundRect(x - 10, y - 20, px + 20, 30, 8); ctx.fill();
    ctx.strokeStyle = "white"; ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(x, y - 4); ctx.lineTo(x, y); ctx.lineTo(x + px, y); ctx.lineTo(x + px, y - 4); ctx.stroke();
    ctx.fillStyle = "white"; ctx.font = "11px system-ui, sans-serif"; ctx.textAlign = "center"; ctx.textBaseline = "alphabetic";
    ctx.fillText(nice >= 1000 ? `${nice / 1000} km` : `${nice} m`, x + px / 2, y - 7);
  }
}
