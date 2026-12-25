// #2757: the static layers of a build (plan.ts) kept as a bitmap. A region's bands, areas, kerbs and dashed paint are a few big paths
// over every tile, so filling them each frame cost the same whatever was in view, while between two frames only the movers and the
// lights change. The bitmap holds the view and a margin round it: it is drawn again on a new build, a zoom, a resize or a pan past the margin.

import { drawLayers, type Layer } from "./plan.ts";

/** How far past each side of the view the bitmap reaches, of the view's size: a short pan only moves it. */
const MARGIN = 0.25;
/** While zooming the last bitmap is drawn stretched, and a sharp one made at most this often (ms). */
const ZOOM_EVERY = 90;

export class StaticPicture {
  private canvas: HTMLCanvasElement | null = null;
  private layers: Layer[] | null = null;
  /** What the bitmap shows: its centre (plan m), its scale (px per m) and the view's size (px). */
  private x = 0; private y = 0; private s = 0; private w = 0; private h = 0;
  private made = 0;
  /** How often the bitmap was drawn, for the checks. */
  renders = 0;

  /** The layers onto `ctx` (its canvas `w` x `h` px, centred on plan x, y at `s` px per m), under its alpha, filter and clip. */
  draw(ctx: CanvasRenderingContext2D, layers: Layer[], x: number, y: number, s: number, w: number, h: number): void {
    if (w === 0 || h === 0) return;
    const other = layers !== this.layers || w !== this.w || h !== this.h || !this.canvas;
    const zoomed = s !== this.s;
    const past = Math.abs(x - this.x) * s > w * MARGIN || Math.abs(y - this.y) * s > h * MARGIN;
    if (other || (!zoomed && past) || (zoomed && performance.now() - this.made > ZOOM_EVERY)) this.render(layers, x, y, s, w, h);
    const c = this.canvas!, k = s / this.s;
    // whole pixels where the scale is the bitmap's own: it stays as sharp as it was drawn
    let left = w / 2 + (this.x - x) * s - c.width / 2 * k, top = h / 2 - (this.y - y) * s - c.height / 2 * k;
    if (k === 1) { left = Math.round(left); top = Math.round(top); }
    const t = ctx.getTransform();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.drawImage(c, left, top, c.width * k, c.height * k);
    ctx.setTransform(t);
  }

  private render(layers: Layer[], x: number, y: number, s: number, w: number, h: number): void {
    const c = this.canvas ??= document.createElement("canvas");
    const cw = w + 2 * Math.ceil(w * MARGIN), ch = h + 2 * Math.ceil(h * MARGIN);
    const ctx = c.getContext("2d")!;
    if (c.width !== cw || c.height !== ch) { c.width = cw; c.height = ch; }
    else { ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.clearRect(0, 0, cw, ch); }
    ctx.setTransform(s, 0, 0, s, cw / 2 - x * s, ch / 2 + y * s);
    drawLayers(ctx, layers, s);
    this.layers = layers;
    this.x = x; this.y = y; this.s = s; this.w = w; this.h = h;
    this.made = performance.now();
    this.renders++;
  }
}
