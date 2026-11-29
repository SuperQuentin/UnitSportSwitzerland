// #2086: plan geometry for the editor: polylines in metres (east, north), lengths and distances along, projections, crossings
// and offset lines for the preview. No DOM.

import type { Pt } from "./design.ts";

/** Points are kept to the centimetre: the design's text stays short and two roads meet where their points are equal. */
export const cm = (v: number) => Math.round(v * 100) / 100;
export const round = (p: Pt): Pt => [cm(p[0]), cm(p[1])];
export const same = (a: Pt, b: Pt) => a[0] === b[0] && a[1] === b[1];
export const key = (p: Pt) => p[0] + "," + p[1];
export const dist = (a: Pt, b: Pt) => Math.hypot(b[0] - a[0], b[1] - a[1]);

export function length(pts: Pt[]): number {
  let s = 0;
  for (let i = 1; i < pts.length; i++) s += dist(pts[i - 1], pts[i]);
  return s;
}

/** Metres from the first point to each point. */
export function alongs(pts: Pt[]): number[] {
  const out = [0];
  for (let i = 1; i < pts.length; i++) out.push(out[i - 1] + dist(pts[i - 1], pts[i]));
  return out;
}

/** The point `s` metres along, and the heading there (radians, east 0, north pi/2). */
export function pointAlong(pts: Pt[], s: number): { p: Pt; heading: number; seg: number } {
  let acc = 0;
  for (let i = 1; i < pts.length; i++) {
    const d = dist(pts[i - 1], pts[i]);
    if (acc + d >= s || i === pts.length - 1) {
      const t = d > 0 ? Math.max(0, Math.min(1, (s - acc) / d)) : 0;
      const a = pts[i - 1], b = pts[i];
      return { p: [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t], heading: Math.atan2(b[1] - a[1], b[0] - a[0]), seg: i - 1 };
    }
    acc += d;
  }
  return { p: pts[0], heading: 0, seg: 0 };
}

/** The nearest point of the polyline to `p`: which segment, how far along it (0-1), the point, the distance and the metres along. */
export function project(pts: Pt[], p: Pt): { seg: number; t: number; at: Pt; d: number; along: number } {
  let best = { seg: 0, t: 0, at: pts[0], d: Infinity, along: 0 };
  let acc = 0;
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1], b = pts[i];
    const dx = b[0] - a[0], dy = b[1] - a[1], l2 = dx * dx + dy * dy;
    const t = l2 > 0 ? Math.max(0, Math.min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l2)) : 0;
    const at: Pt = [a[0] + dx * t, a[1] + dy * t];
    const d = dist(at, p);
    if (d < best.d) best = { seg: i - 1, t, at, d, along: acc + Math.sqrt(l2) * t };
    acc += Math.sqrt(l2);
  }
  return best;
}

/** Where segments ab and cd cross: the fractions along each, or null when they do not (parallel ones never do). */
export function cross(a: Pt, b: Pt, c: Pt, d: Pt): { t: number; u: number; at: Pt } | null {
  const rx = b[0] - a[0], ry = b[1] - a[1], sx = d[0] - c[0], sy = d[1] - c[1];
  const den = rx * sy - ry * sx;
  if (Math.abs(den) < 1e-9 * Math.hypot(rx, ry) * Math.hypot(sx, sy)) return null;
  const qx = c[0] - a[0], qy = c[1] - a[1];
  const t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
  if (t < 0 || t > 1 || u < 0 || u > 1) return null;
  return { t, u, at: [a[0] + rx * t, a[1] + ry * t] };
}

/** The part of the polyline from `s0` to `s1` metres along. */
export function slice(pts: Pt[], s0: number, s1: number): Pt[] {
  const out: Pt[] = [pointAlong(pts, s0).p];
  const at = alongs(pts);
  for (let i = 1; i < pts.length - 1; i++) if (at[i] > s0 && at[i] < s1) out.push(pts[i]);
  out.push(pointAlong(pts, s1).p);
  return out;
}

/** The polyline moved `o` metres to its right (negative: left), mitred, the mitre held to 3x the offset at sharp bends. */
export function offset(pts: Pt[], o: number): Pt[] {
  if (o === 0 || pts.length < 2) return pts;
  const out: Pt[] = [];
  const normal = (a: Pt, b: Pt): Pt => { const l = dist(a, b) || 1; return [(b[1] - a[1]) / l, -(b[0] - a[0]) / l]; };
  for (let i = 0; i < pts.length; i++) {
    const n0 = i > 0 ? normal(pts[i - 1], pts[i]) : null, n1 = i < pts.length - 1 ? normal(pts[i], pts[i + 1]) : null;
    let n: Pt;
    if (n0 && n1) {
      const mx = n0[0] + n1[0], my = n0[1] + n1[1], ml = Math.hypot(mx, my);
      const cos = ml / 2;   // cos of half the turn
      const k = ml > 1e-6 ? Math.min(3, 1 / Math.max(cos, 1e-6)) / ml : 0;
      n = ml > 1e-6 ? [mx * k, my * k] : n1;
    } else n = (n0 ?? n1)!;
    out.push([pts[i][0] + n[0] * o, pts[i][1] + n[1] * o]);
  }
  return out;
}
