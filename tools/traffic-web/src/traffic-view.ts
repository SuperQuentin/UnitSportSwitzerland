// #2085: the traffic simulation (src/sim/) on the lights page: the cars drawn on the plan view, the seed, a restart and the counts.
// The lights and the cars share one clock: with cars on, the page's clock is the simulation's (main.ts reads `time`).

import type { Region } from "./region.ts";
import { buildGraph } from "./sim/graph.ts";
import type { Graph } from "./sim/graph.ts";
import { Simulation } from "./sim/sim.ts";

/** Car colours (a car's habit picks one): mostly the greys, whites and blues of a Swiss road, a few brighter ones. */
const PAINT = ["#f4f4f2", "#d9dcdf", "#9aa3ab", "#5b636b", "#2f3439", "#1f4e8c", "#7a2027", "#2e6b4a", "#c9b38a", "#e8e2d4", "#3d5a80", "#b3412f"];

export interface TrafficControls {
  toggle: HTMLInputElement;
  seed: HTMLInputElement;
  restart: HTMLButtonElement;
  count: HTMLElement;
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
  }

  /** Cars are on and the region has them. */
  get active(): boolean { return this.ui.toggle.checked && this.sim !== null; }

  /** The simulation's clock (s). */
  get time(): number { return this.sim?.t ?? 0; }

  load(region: Region, t: number): void {
    this.graph = null;
    this.sim = null;
    this.reason = "";
    if (!region.carGraph) this.reason = `This region.json is schema ${region.version}: no lane graph (RoadGen export 2 or later, #2085).`;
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
    this.sim.record = false;
    this.show();
  }

  /** The seed the controls hold. */
  get seed(): number { return Math.max(0, Math.floor(Number(this.ui.seed.value) || 0)); }

  restart(t = this.sim?.t ?? 0): void {
    if (!this.graph || this.graph.generators.length === 0) { this.sim = null; this.show(); return; }
    const seed = Math.max(0, Math.floor(Number(this.ui.seed.value) || 0));
    this.ui.seed.value = String(seed);
    this.sim = new Simulation(this.graph, seed, { start: t });
    this.sim.record = false;
    this.carry = 0;
    this.show();
  }

  /** Runs the simulation on by `seconds` of its clock in its fixed steps (at most `maxSteps` this frame: a slow machine slows it). */
  advance(seconds: number, maxSteps = 60): void {
    if (!this.active || !this.sim) return;
    this.carry += seconds;
    let n = 0;
    while (this.carry >= this.sim.dt && n < maxSteps) { this.sim.step(); this.carry -= this.sim.dt; n++; }
    if (n === maxSteps) this.carry = 0;
    this.show();
  }

  private shown = "";

  private show(): void {
    let text: string;
    if (!this.sim) text = this.reason || "No traffic.";
    else if (!this.ui.toggle.checked) text = "Cars hidden.";
    else {
      const s = this.sim.stats, waiting = this.sim.waiting();
      text = `${this.sim.cars.length.toLocaleString("en")} cars driving · ${s.arrived.toLocaleString("en")} arrived`
        + (waiting > 0 ? ` · ${waiting.toLocaleString("en")} waiting to start` : "");
    }
    if (text !== this.shown) { this.ui.count.textContent = text; this.shown = text; }
    this.ui.restart.disabled = this.ui.seed.disabled = !this.graph || this.graph.generators.length === 0;
  }

  /** Draws the cars in plan coordinates (the context already in the plan's transform: x east, -y north; `scale` px per m). */
  draw(ctx: CanvasRenderingContext2D, scale: number, box: { x0: number; y0: number; x1: number; y1: number }): void {
    if (!this.active || !this.sim) return;
    const sim = this.sim;
    // too far out to see a car's shape: a dot each
    const dots = scale < 1.2;
    ctx.lineWidth = Math.max(0.08, 0.6 / scale);
    for (const c of sim.cars) {
      const b = sim.body(c);
      if (b.x < box.x0 || b.x > box.x1 || b.y < box.y0 || b.y > box.y1) continue;
      ctx.fillStyle = PAINT[c.habit % PAINT.length];
      if (dots) {
        ctx.beginPath();
        ctx.arc(b.x, -b.y, Math.max(1.2, 1.6 / scale), 0, Math.PI * 2);
        ctx.fill();
        continue;
      }
      const k = b.corners;
      ctx.beginPath();
      ctx.moveTo(k[0], -k[1]); ctx.lineTo(k[2], -k[3]); ctx.lineTo(k[4], -k[5]); ctx.lineTo(k[6], -k[7]); ctx.closePath();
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
  }

  /** For the checks (browser-bench and the screenshots): the simulation itself. */
  get simulation(): Simulation | null { return this.sim; }
}
