// #2085: the traffic simulation (src/sim/) on the lights page: the cars drawn on the plan view, the seed, a restart and the counts.
// #2101: riders, walkers and trams too (#2181: buses), each mode with its toggle (made and drawn only when on) and its count.
// #2757: a mover is drawn between where the last two steps had it (ten steps a second looked like it), worked out once a step and only
// for those in view.
// The lights and the movers share one clock: with traffic on, the page's clock is the simulation's (main.ts reads `time`).

import type { Box } from "./plan.ts";
import type { Region } from "./region.ts";
import { BUS, CAR, RIDER, TRAM, WALKER, buildGraph } from "./sim/graph.ts";
import type { Graph, Mode } from "./sim/graph.ts";
import { Simulation } from "./sim/sim.ts";
import type { Car } from "./sim/sim.ts";

/** Car colours (a car's habit picks one): mostly the greys, whites and blues of a Swiss road, a few brighter ones. */
const PAINT = ["#f4f4f2", "#d9dcdf", "#9aa3ab", "#5b636b", "#2f3439", "#1f4e8c", "#7a2027", "#2e6b4a", "#c9b38a", "#e8e2d4", "#3d5a80", "#b3412f"];
/** Riders' jerseys and walkers' coats: brighter than the cars, so they read among them. */
const JERSEY = ["#e4572e", "#f3a712", "#29bf12", "#1b98e0", "#e83f6f", "#ffd23f", "#00a6a6", "#8e44ad"];
const COAT = ["#c0392b", "#2c3e50", "#16a085", "#d35400", "#8e44ad", "#f1c40f", "#7f8c8d", "#2980b9", "#e67e22", "#27ae60"];
/** A tram's livery (a generic two-tone, no operator's) and its window band. */
const TRAM_BODY = "#f2efe6", TRAM_BAND = "#2f6f9f";
/** A bus's body (#2181: a generic orange-red, the plan's bus lane colour; no operator's livery) and its roof. */
const BUS_BODY = "#c8763a", BUS_ROOF = "#f2efe6";

const MODE_WORDS: Record<number, [string, string]> = { [CAR]: ["car", "cars"], [RIDER]: ["rider", "riders"], [WALKER]: ["walker", "walkers"], [TRAM]: ["tram", "trams"], [BUS]: ["bus", "buses"] };

/** A mover as drawn: its middle, its heading, and its sections' corners (none as a dot). */
interface Pose { x: number; y: number; dx: number; dy: number; parts: number[][] }

/** The longest a frame spends on steps (ms), one at least: past it the simulation runs slower than the clock, the page goes on. */
const STEP_BUDGET = 25;

export interface TrafficControls {
  toggle: HTMLInputElement;
  seed: HTMLInputElement;
  restart: HTMLButtonElement;
  count: HTMLElement;
  /** #2101: one box per mode (made and drawn only while ticked); without them every mode runs */
  modes?: { mode: Mode; box: HTMLInputElement }[];
}

export class Traffic {
  private graph: Graph | null = null;
  private sim: Simulation | null = null;
  private carry = 0;
  private readonly ui: TrafficControls;
  /** Why the region has no traffic (an older export, no endpoints), for the panel; "" when it has. */
  reason = "";

  constructor(ui: TrafficControls) {
    this.ui = ui;
    ui.restart.onclick = () => this.restart();
    ui.seed.onchange = () => this.restart();
    ui.toggle.onchange = () => this.show();
    for (const m of ui.modes ?? []) m.box.onchange = () => { if (this.sim) this.sim.modes = this.modes; this.show(); };
  }

  /** The modes ticked (bits). */
  private get modes(): number {
    if (!this.ui.modes) return CAR | RIDER | WALKER | TRAM | BUS;
    return this.ui.modes.reduce((a, m) => a | (m.box.checked ? m.mode : 0), 0);
  }

  /** Cars are on and the region has them. */
  get active(): boolean { return this.ui.toggle.checked && this.sim !== null; }

  /** The simulation's clock (s). */
  get time(): number { return this.sim?.t ?? 0; }

  load(region: Region, t: number): void {
    this.graph = null;
    this.sim = null;
    this.reach = [];
    this.reason = "";
    if (!region.carGraph && !region.laneGraph) this.reason = `This region.json is schema ${region.version}: no lane graph (RoadGen export 2 or later, #2085).`;
    else {
      try {
        this.graph = buildGraph(region);
        if (this.graph.generators.length === 0) this.reason = "The region has no car generators (traffic endpoints).";
      } catch (e) {
        this.reason = `The lane graph could not be built: ${e}`;
        this.graph = null;
      }
    }
    this.restart(t);
  }

  /**
   * #2109: a region replacing the one running (the editor's live rebuild): `carry` makes the new simulation from the old one and
   * the new lane graph (the editor keeps the cars on lanes that did not change). Without a simulation running, a plain load.
   */
  carryTo(region: Region, carry: (old: Simulation, graph: Graph) => Simulation): void {
    const old = this.sim;
    this.load(region, old?.t ?? 0);
    if (!old || !this.graph || this.graph.generators.length === 0) return;
    this.sim = carry(old, this.graph);
    this.now.clear(); this.before.clear();
    this.sim.record = false;
    this.sim.modes = this.modes;
    this.show();
  }

  /** The seed the controls hold. */
  get seed(): number { return Math.max(0, Math.floor(Number(this.ui.seed.value) || 0)); }

  restart(t = this.sim?.t ?? 0): void {
    if (!this.graph || this.graph.generators.length === 0) { this.sim = null; this.show(); return; }
    const seed = Math.max(0, Math.floor(Number(this.ui.seed.value) || 0));
    this.ui.seed.value = String(seed);
    this.sim = new Simulation(this.graph, seed, { start: t });
    this.now.clear(); this.before.clear();
    this.sim.record = false;
    this.sim.modes = this.modes;
    this.carry = 0;
    this.show();
  }

  /** Runs the simulation on by `seconds` of its clock in its fixed steps (at most `maxSteps` this frame: a slow machine slows it). */
  advance(seconds: number, maxSteps = 60): void {
    if (!this.active || !this.sim) return;
    this.carry += seconds;
    const dt = this.sim.dt, start = performance.now();
    let n = 0;
    while (this.carry >= dt && n < maxSteps) {
      // the last step of the frame: from where the movers drawn stand before it
      if (this.carry < 2 * dt && n > 0) for (const c of this.before.keys()) this.pose(c);
      [this.before, this.now] = [this.now, new Map()];
      this.sim.step();
      this.carry -= dt;
      n++;
      // a page out of sight has no frames to keep: it runs all its steps
      if (!document.hidden && performance.now() - start > STEP_BUDGET) { this.carry = Math.min(this.carry, dt * 0.99); break; }
    }
    if (n === maxSteps) this.carry = 0;
    this.show();
  }

  private shown = "";

  private show(): void {
    let text: string;
    if (!this.sim) text = this.reason || "No traffic.";
    else if (!this.ui.toggle.checked) text = "Cars hidden.";
    else {
      // per mode that the region has: how many are out (a mode switched off says so)
      const sim = this.sim, on = this.modes, parts: string[] = [];
      for (const m of [CAR, BUS, RIDER, WALKER, TRAM] as Mode[]) {
        if (!sim.graph.generators.some(g => g.mode === m)) continue;
        const n = sim.count(m), [one, many] = MODE_WORDS[m];
        parts.push(!(on & m) && n === 0 ? `no ${many}` : `${n.toLocaleString("en")} ${n === 1 ? one : many}`);
      }
      const waiting = sim.waiting();
      text = parts.join(" · ") + ` · ${sim.stats.arrived.toLocaleString("en")} arrived`
        + (waiting > 0 ? ` · ${waiting.toLocaleString("en")} waiting to start` : "");
    }
    if (text !== this.shown) { this.ui.count.textContent = text; this.shown = text; }
    this.ui.restart.disabled = this.ui.seed.disabled = !this.graph || this.graph.generators.length === 0;
    for (const m of this.ui.modes ?? []) m.box.disabled = !this.graph || !this.graph.generators.some(g => g.mode === m.mode);
  }

  /** Draws the movers in plan coordinates (the context already in the plan's transform: x east, -y north; `scale` px per m). */
  draw(ctx: CanvasRenderingContext2D, scale: number, box: Box): void {
    if (!this.active || !this.sim) return;
    const sim = this.sim, on = this.modes;
    // too far out to see a shape: a dot each; walkers first, then riders, cars and trams over them
    const dots = scale < 1.2, part = Math.min(1, this.carry / sim.dt);
    ctx.lineWidth = Math.max(0.08, 0.6 / scale);
    for (const order of [WALKER, RIDER, CAR, BUS, TRAM] as Mode[]) {
      if (!(on & order)) continue;
      const byColour = new Map<string, Path2D>();
      for (const c of sim.cars) {
        if (c.mode !== order || !this.near(c, box)) continue;
        const b = this.between(c, part);
        if (b.x < box.x0 - 30 || b.x > box.x1 + 30 || b.y < box.y0 - 30 || b.y > box.y1 + 30) continue;
        if (dots) this.dot(byColour, c, b.x, b.y, scale);
        else if (c.mode === CAR) this.car(ctx, c, b.parts[0]);
        else if (c.mode === BUS) this.bus(ctx, c, b.parts[0]);
        else if (c.mode === RIDER) this.rider(ctx, c, b.parts[0], scale);
        else if (c.mode === WALKER) this.walker(ctx, c, b.x, b.y, b.dx, b.dy, scale);
        else this.tram(ctx, c, b.parts);
      }
      for (const [colour, path] of byColour) { ctx.fillStyle = colour; ctx.fill(path); }
    }
  }

  /** The movers' poses at the last step and the one before it, those drawn. */
  private now = new Map<Car, Pose>();
  private before = new Map<Car, Pose>();
  /** Each lane's box in the plan (x0, y0, x1, y1), made when first asked for. */
  private reach: [number, number, number, number][] = [];

  /** Whether a mover on its lane may be in the box (its body reaches back at most a tram's length). */
  private near(c: Car, box: Box): boolean {
    let r = this.reach[c.lane];
    if (!r) {
      const p = this.sim!.graph.lanes[c.lane].pts;
      r = [Infinity, Infinity, -Infinity, -Infinity];
      for (let i = 0; i + 1 < p.length; i += 2) {
        r[0] = Math.min(r[0], p[i]); r[2] = Math.max(r[2], p[i]); r[1] = Math.min(r[1], p[i + 1]); r[3] = Math.max(r[3], p[i + 1]);
      }
      this.reach[c.lane] = r;
    }
    return r[0] < box.x1 + 60 && r[2] > box.x0 - 60 && r[1] < box.y1 + 60 && r[3] > box.y0 - 60;
  }

  private pose(c: Car): Pose {
    let p = this.now.get(c);
    if (!p) { const b = this.sim!.body(c); this.now.set(c, p = { x: b.x, y: b.y, dx: b.dx, dy: b.dy, parts: b.parts }); }
    return p;
  }

  /** The mover `part` of a step past the step before (where that one is not known, or it jumped: where it is). */
  private between(c: Car, part: number): Pose {
    const b = this.pose(c), a = this.before.get(c);
    if (!a || part >= 1 || a.parts.length !== b.parts.length || Math.abs(a.x - b.x) + Math.abs(a.y - b.y) > 12) return b;
    const mid = (u: number, v: number) => u + (v - u) * part;
    return { x: mid(a.x, b.x), y: mid(a.y, b.y), dx: mid(a.dx, b.dx), dy: mid(a.dy, b.dy),
      parts: b.parts.map((k, i) => k.map((v, j) => mid(a.parts[i][j], v))) };
  }

  private dot(byColour: Map<string, Path2D>, c: Car, x: number, y: number, scale: number): void {
    const colour = c.mode === CAR ? PAINT[c.habit % PAINT.length] : c.mode === RIDER ? JERSEY[c.habit % JERSEY.length]
      : c.mode === WALKER ? COAT[c.habit % COAT.length] : c.mode === BUS ? BUS_BODY : TRAM_BAND;
    const r = c.mode === CAR || c.mode === TRAM || c.mode === BUS ? Math.max(1.2, 1.6 / scale) : Math.max(0.6, 1.0 / scale);
    let p = byColour.get(colour); if (!p) byColour.set(colour, p = new Path2D());
    p.moveTo(x + r, -y);
    p.arc(x, -y, r, 0, Math.PI * 2);
  }

  private quad(ctx: CanvasRenderingContext2D, k: number[]): void {
    ctx.beginPath();
    ctx.moveTo(k[0], -k[1]); ctx.lineTo(k[2], -k[3]); ctx.lineTo(k[4], -k[5]); ctx.lineTo(k[6], -k[7]); ctx.closePath();
  }

  private car(ctx: CanvasRenderingContext2D, c: Car, k: number[]): void {
    ctx.fillStyle = PAINT[c.habit % PAINT.length];
    this.quad(ctx, k);
    ctx.fill();
    ctx.strokeStyle = "#1d2126";
    ctx.stroke();
    // the windscreen, and brake lights on a car slowing or standing
    ctx.fillStyle = "rgba(40,60,80,0.75)";
    const fx = (k[0] + k[2]) / 2, fy = (k[1] + k[3]) / 2, rx = (k[4] + k[6]) / 2, ry = (k[5] + k[7]) / 2;
    const wx = fx + (rx - fx) * 0.22, wy = fy + (ry - fy) * 0.22;
    ctx.beginPath(); ctx.arc(wx, -wy, 0.55, 0, Math.PI * 2); ctx.fill();
    if (c.v < 1 || c.why === "red" || c.why === "amber") {
      ctx.fillStyle = "#e0301e";
      ctx.beginPath(); ctx.arc(k[4] + (k[6] - k[4]) * 0.15, -(k[5] + (k[7] - k[5]) * 0.15), 0.3, 0, Math.PI * 2); ctx.fill();
      ctx.beginPath(); ctx.arc(k[4] + (k[6] - k[4]) * 0.85, -(k[5] + (k[7] - k[5]) * 0.85), 0.3, 0, Math.PI * 2); ctx.fill();
    }
  }

  /** A bus (#2181): its body, a pale roof inset, the windscreen across its front, brake lights as a car's. */
  private bus(ctx: CanvasRenderingContext2D, c: Car, k: number[]): void {
    ctx.fillStyle = BUS_BODY;
    this.quad(ctx, k);
    ctx.fill();
    ctx.strokeStyle = "#1d2126";
    ctx.stroke();
    // (the roof: the body pulled in toward its middle line; the windscreen: its first tenth)
    const mid = (a: number, b: number, t: number) => a + (b - a) * t;
    const fx = (k[0] + k[2]) / 2, fy = (k[1] + k[3]) / 2, rx = (k[4] + k[6]) / 2, ry = (k[5] + k[7]) / 2;
    const roof = [0, 1, 2, 3].flatMap(i => {
      const x = k[i * 2], y = k[i * 2 + 1], cx = (fx + rx) / 2, cy = (fy + ry) / 2;
      return [mid(cx, x, 0.7), mid(cy, y, 0.7)];
    });
    ctx.fillStyle = BUS_ROOF;
    this.quad(ctx, roof);
    ctx.fill();
    ctx.fillStyle = "rgba(40,60,80,0.85)";
    this.quad(ctx, [k[0], k[1], k[2], k[3], mid(k[2], k[4], 0.1), mid(k[3], k[5], 0.1), mid(k[0], k[6], 0.1), mid(k[1], k[7], 0.1)]);
    ctx.fill();
    if (c.v < 1 || c.why === "red" || c.why === "amber") {
      ctx.fillStyle = "#e0301e";
      ctx.beginPath(); ctx.arc(k[4] + (k[6] - k[4]) * 0.12, -(k[5] + (k[7] - k[5]) * 0.12), 0.35, 0, Math.PI * 2); ctx.fill();
      ctx.beginPath(); ctx.arc(k[4] + (k[6] - k[4]) * 0.88, -(k[5] + (k[7] - k[5]) * 0.88), 0.35, 0, Math.PI * 2); ctx.fill();
    }
  }

  /**
   * A rider: the bike's dark line, the jersey over its middle, the head a pale dot ahead of it. Never under 16 px long (at true size a
   * rider is a fleck beside the cars), drawn grown about its middle.
   */
  private rider(ctx: CanvasRenderingContext2D, c: Car, k: number[], scale: number): void {
    const fx = (k[0] + k[2]) / 2, fy = (k[1] + k[3]) / 2, rx = (k[4] + k[6]) / 2, ry = (k[5] + k[7]) / 2;
    const mx = (fx + rx) / 2, my = (fy + ry) / 2;
    const g = Math.max(1, 16 / (scale * Math.max(0.5, Math.hypot(fx - rx, fy - ry))));
    const hx = (fx - rx) / 2 * g, hy = (fy - ry) / 2 * g;
    ctx.strokeStyle = "#1d2126";
    ctx.lineWidth = 0.14 * g;
    ctx.beginPath(); ctx.moveTo(mx + hx, -(my + hy)); ctx.lineTo(mx - hx, -(my - hy)); ctx.stroke();
    ctx.fillStyle = JERSEY[c.habit % JERSEY.length];
    ctx.beginPath(); ctx.ellipse(mx, -my, 0.42 * g, 0.28 * g, Math.atan2(-hy, hx), 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = "#f0d9b5";
    ctx.beginPath(); ctx.arc(mx + hx * 0.24, -(my + hy * 0.24), 0.17 * g, 0, Math.PI * 2); ctx.fill();
  }

  /** A walker: shoulders in its coat's colour across its way, its head; never under 9 px across. */
  private walker(ctx: CanvasRenderingContext2D, c: Car, x: number, y: number, dx: number, dy: number, scale: number): void {
    const g = Math.max(1, 9 / (scale * 0.6));
    ctx.fillStyle = COAT[c.habit % COAT.length];
    ctx.beginPath(); ctx.ellipse(x, -y, 0.18 * g, 0.3 * g, Math.atan2(-dy, dx), 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = "#3b2a20";
    ctx.beginPath(); ctx.arc(x, -y, 0.13 * g, 0, Math.PI * 2); ctx.fill();
  }

  /** A tram: its sections, each with its window band; the front end dark, and a lit dot while its doors are open at a stop. */
  private tram(ctx: CanvasRenderingContext2D, c: Car, parts: number[][]): void {
    ctx.strokeStyle = "#1d2126";
    const toward = (a: number, b: number) => a + (b - a) * 0.28;
    for (const k of parts) {
      ctx.fillStyle = TRAM_BODY;
      this.quad(ctx, k);
      ctx.fill();
      ctx.stroke();
      ctx.fillStyle = TRAM_BAND;
      this.quad(ctx, [toward(k[0], k[2]), toward(k[1], k[3]), toward(k[2], k[0]), toward(k[3], k[1]),
        toward(k[4], k[6]), toward(k[5], k[7]), toward(k[6], k[4]), toward(k[7], k[5])]);
      ctx.fill();
    }
    const k = parts[0];
    const fx = (k[0] + k[2]) / 2, fy = (k[1] + k[3]) / 2;
    ctx.fillStyle = "#1d2126";
    ctx.beginPath(); ctx.arc(fx, -fy, 0.45, 0, Math.PI * 2); ctx.fill();
    if (c.why === "halt") {
      const mx = (k[0] + k[2] + k[4] + k[6]) / 4, my = (k[1] + k[3] + k[5] + k[7]) / 4;
      ctx.fillStyle = "#ffd23f";
      ctx.beginPath(); ctx.arc(mx, -my, 0.5, 0, Math.PI * 2); ctx.fill();
    }
  }

  /** For the checks (browser-bench and the screenshots): the simulation itself. */
  get simulation(): Simulation | null { return this.sim; }
}
