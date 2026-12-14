// #2061, #2086: a built network from above, as the viewer (main.ts) and the editor (editor/) draw it: RoadGen's export
// (region.ts) turned once into canvas paths (bands, caps, areas, kerbs, paint), and the lit lanes and junction paths coloured
// by their signal group's aspect (signals.ts). Plan metres; the canvas transform flips north up (paths are built with -y).

import type { Pts, Region } from "./region.ts";
import { aspectColour, stateAt } from "./signals.ts";

export interface Layer { fill?: string; stroke?: string; width?: number; dash?: number[]; path: Path2D }
export interface Lit { signal: number; group: number; path: Path2D; width: number; dash?: number[] }

export function poly(p: Path2D, pts: Pts) {
  for (let i = 0; i + 1 < pts.length; i += 2) i === 0 ? p.moveTo(pts[0], -pts[1]) : p.lineTo(pts[i], -pts[i + 1]);
}

/**
 * Triangles into a path that is only filled. No closePath: a fill closes every subpath itself, and Chromium's closePath before
 * each moveTo made the test region's 36k area triangles take 3.4 s instead of 24 ms (#2097).
 */
export function tris(p: Path2D, pts: Pts, idx: number[]) {
  for (let i = 0; i + 2 < idx.length; i += 3) {
    const a = idx[i] * 2, b = idx[i + 1] * 2, c = idx[i + 2] * 2;
    p.moveTo(pts[a], -pts[a + 1]); p.lineTo(pts[b], -pts[b + 1]); p.lineTo(pts[c], -pts[c + 1]);
  }
}

const bandColour: Record<string, string> = {
  carriageway: "#5d6168", carLane: "#5d6168", bikeLane: "#5d6168", hatch: "#5d6168", parking: "#4f5359", tram: "#5d6168",   // (#2113: an explicit section's strips)
  busLane: "#6b5c57",   // (#2181: a bus lane, the asphalt warmed so it reads beside the car lanes)
  island: "#cfccc4", sidewalk: "#cfccc4", path: "#9a7f6e", verge: "#a8c48e", buffer: "#a8c48e",
};
const areaColour: Record<string, string> = {
  island: "#cfccc4", splitterIsland: "#cfccc4", sidewalk: "#cfccc4", pavement: "#5d6168", bikePath: "#9a7f6e",
  grass: "#a8c48e", kerb: "#bdb9b0", parkingPad: "#5d6168", parkingIsland: "#a8c48e",
};

function rgba(hex: string) {
  const v = parseInt(hex, 16);
  return `rgba(${(v >>> 24) & 255},${(v >>> 16) & 255},${(v >>> 8) & 255},${((v & 255) / 255).toFixed(3)})`;
}

/** The static picture: side bands first, the carriageway over them, caps, areas, tracks, kerbs, then paint by colour and dash. */
export function buildLayers(r: Region): Layer[] {
  const layers: Layer[] = [];
  const byColour = new Map<string, Path2D>();
  const fillOf = (c: string) => { let p = byColour.get(c); if (!p) byColour.set(c, p = new Path2D()); return p; };
  const order = ["verge", "buffer", "sidewalk", "path", "island", "carriageway", "carLane", "busLane", "bikeLane", "hatch", "parking", "tram"];
  for (const kind of order)
    for (const b of r.plan.bands) if (b.kind === kind) poly(fillOf(bandColour[kind] ?? "#5d6168"), b.polygon);   // filled: no closePath (tris)
  for (const c of r.caps) tris(fillOf("#5d6168"), c.points, c.triangles);
  for (const a of r.plan.areas) tris(fillOf(areaColour[a.type] ?? "#cfccc4"), a.points, a.triangles);
  for (const [fill, path] of byColour) layers.push({ fill, path });
  const rail = new Path2D();
  for (const s of r.segments) if (s.class === "railway") poly(rail, s.points);
  layers.push({ stroke: "#6b4f3a", width: 1.5, path: rail });
  const kerb = new Path2D();
  for (const k of r.plan.kerbs) poly(kerb, k.points);
  layers.push({ stroke: "#3c3f44", width: 0.15, path: kerb });
  const paint = new Map<string, Layer>();
  for (const p of r.plan.paint) {
    const colour = rgba(p.rgba);
    if (p.shape === "triangles") {
      const key = "t" + colour;
      let l = paint.get(key); if (!l) paint.set(key, l = { fill: colour, path: new Path2D() });
      tris(l.path, p.points, p.triangles ?? []);
    } else {
      const key = `l${colour}|${p.width}|${p.dash}|${p.gap}`;
      let l = paint.get(key);
      if (!l) paint.set(key, l = { stroke: colour, width: p.width, dash: p.dash > 0 ? [p.dash, p.gap] : undefined, path: new Path2D() });
      poly(l.path, p.points);
    }
  }
  layers.push(...paint.values());
  return layers;
}

/** The lit pieces: junction paths, approach lanes 25 m back from their stop lines, the walkers' crossings, each on its group. */
export function buildLit(r: Region): Lit[] {
  const lit: Lit[] = [];
  const add = (signal: number, group: number, width: number, dash?: number[]) => {
    const l: Lit = { signal, group, path: new Path2D(), width, dash };
    lit.push(l);
    return l.path;
  };
  for (const jp of r.junctionPaths) {
    if (jp.signal < 0 || jp.group < 0) continue;
    const w = jp.kind === "car" ? 0.7 : jp.kind === "tram" ? 0.9 : 0.4;
    poly(add(jp.signal, jp.group, w, jp.kind === "bike" || jp.kind === "path" ? [1.2, 0.8] : undefined), jp.points);
  }
  for (const a of r.approaches) {
    if (a.signal < 0 || a.lanes.length === 0) continue;
    const back = { x: Math.cos(a.heading), y: Math.sin(a.heading) };      // out of the junction, along the arm
    const right = { x: back.y, y: -back.x };                              // the arriving driver's right
    const mean = a.lanes.reduce((s, l) => s + l.offset, 0) / a.lanes.length;
    for (const lane of a.lanes) {
      const g = lane.groups.through ?? lane.groups.left ?? lane.groups.right ?? -1;
      if (g < 0) continue;
      const o = lane.offset - mean, len = Math.max(8, Math.min(25, lane.fullFrom || 25));
      const x0 = a.stop[0] + right.x * o, y0 = a.stop[1] + right.y * o;
      const p = add(a.signal, g, lane.kind === "car" ? 1.6 : 0.8);
      p.moveTo(x0, -y0);
      p.lineTo(x0 + back.x * len, -(y0 + back.y * len));
    }
  }
  r.signals.forEach((s, k) => s.conflictLines.forEach(l => {
    if (l.mover === "walker" && l.group >= 0) poly(add(k, l.group, 0.5, [0.6, 0.6]), l.points);
  }));
  return lit;
}

/** The static layers, under a transform already set to `s` pixels per metre (lines stay at least a pixel or so wide). */
export function drawLayers(ctx: CanvasRenderingContext2D, layers: Layer[], s: number) {
  ctx.lineJoin = "round";
  for (const l of layers) {
    if (l.fill) { ctx.fillStyle = l.fill; ctx.fill(l.path); }
    if (l.stroke) {
      ctx.strokeStyle = l.stroke;
      ctx.lineWidth = Math.max(l.width ?? 0.15, 0.8 / s);
      ctx.setLineDash(l.dash ?? []);
      ctx.stroke(l.path);
    }
  }
  ctx.setLineDash([]);
}

/** The lit pieces at time t; `selected` (a signal index, -1 for none) full strength, the others dimmed. */
export function drawLit(ctx: CanvasRenderingContext2D, region: Region, lit: Lit[], t: number, selected: number, s: number, alpha = 1) {
  ctx.lineCap = "round";
  for (const l of lit) {
    ctx.strokeStyle = aspectColour(stateAt(region.signals[l.signal], l.group, t));
    ctx.globalAlpha = alpha * (l.signal === selected || selected < 0 ? 0.95 : 0.55);
    ctx.lineWidth = Math.max(l.width, 1.2 / s);
    ctx.setLineDash(l.dash ?? []);
    ctx.stroke(l.path);
  }
  ctx.globalAlpha = 1;
  ctx.setLineDash([]);
  ctx.lineCap = "butt";
}
