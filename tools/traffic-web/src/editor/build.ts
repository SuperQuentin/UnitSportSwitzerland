// #2086, #2097: RoadGen for the editor, in the page's Web Worker (../worker.ts, RoadGenWasm's Validate and BuildDesign). The
// worker keeps its last build and builds each released edit from it with #2077's rebuild: the edited design, whole, diffed by id,
// only the edit's context built again (a second or so in the browser; byte for byte a full build). One build at a time: the
// worker is single-threaded, so an edit made while one runs waits, and only the newest one waiting is built after it. Each
// design is checked first (DesignValidator: fast), so its errors come before its build. A design swapped in (new, open, the
// example, an OSM import) is built whole (`reset`), and so is an edit whose rebuild fails (the bridge retries it whole).

import type { DesignError } from "./design.ts";

export type BuildState = "starting" | "idle" | "checking" | "building" | "built" | "errors" | "failed";

export interface BuildResult {
  ok: boolean; errors: DesignError[];
  /** `full` built whole, `rebuild` the edit's context alone (#2077), `same` nothing to build. */
  mode?: "full" | "rebuild" | "same";
  /** The km tiles (LV95 E, N) the build replaced: all of them for a whole build. */
  changed?: [number, number][];
  tiles?: number; buildSeconds?: number; exportSeconds?: number;
  /** A rebuild's phases in ms (compile, diff, scope, context, build). */
  phases?: Record<string, number>;
  /** The design's roads, and a rebuild's: those the edit reached, those built again (#2077's context). */
  roads?: number; reach?: number; context?: number;
  /** The page's clock (ms from the post): the check's answer, the build's (with its export, copied out of the worker). */
  checkedMs?: number; arrivedMs?: number;
}

export interface BuildEvents {
  /** The worker's state changed (`detail`: a line for the status bar). */
  state(s: BuildState, detail: string): void;
  /** A design's errors and warnings (`text`: the design they are about). */
  checked(errors: DesignError[], text: string): void;
  /** A design built: RoadGen's export (region.ts's Region) as text (null: the same as the last one), and what the build did. */
  built(regionJson: string | null, result: BuildResult, text: string, wallSeconds: number): void;
  log(line: string): void;
}

export class Builder {
  private on: BuildEvents;
  private worker: Worker;
  private ready = false;
  private busy = false;
  private id = 0;
  private sent = new Map<number, { text: string; started: number; checked?: number }>();
  private waiting: { text: string; reset: boolean } | null = null;

  constructor(on: BuildEvents) {
    this.on = on;
    this.worker = new Worker(new URL("../worker.js", import.meta.url), { type: "module" });
    this.on.state("starting", "Starting RoadGen (WebAssembly) in a worker...");
    this.worker.onmessage = (e: MessageEvent) => this.message(e.data);
    this.worker.onerror = e => this.on.state("failed", "Worker error: " + e.message);
  }

  /**
   * The design (its text, writeDesign's) checked and built. `reset` forgets the last build first (a design opened or started
   * anew): the next build is whole. While a build runs, the newest call waits and the ones before it are dropped.
   */
  rebuild(text: string, reset = false) {
    const pendingReset = reset || (this.waiting?.reset ?? false);
    this.waiting = { text, reset: pendingReset };
    this.pump();
  }

  get running() { return this.busy || this.waiting !== null; }

  private imports = new Map<number, { resolve: (r: string) => void; reject: (e: Error) => void }>();
  private early: (() => void)[] = [];

  /**
   * #2090: OSM data (Overpass JSON or .osm XML) turned into a design by RoadGen in the worker (RoadGenWasm's ImportOsm, options as
   * JSON); resolves with its answer's text. Queued behind a running build: the worker does one thing at a time.
   */
  importOsm(osm: string, options: unknown): Promise<string> {
    return new Promise((resolve, reject) => {
      const id = ++this.id;
      this.imports.set(id, { resolve, reject });
      const send = () => this.worker.postMessage({ cmd: "importOsm", id, osm, options: JSON.stringify(options ?? {}) });
      if (this.ready) send(); else this.early.push(send);
    });
  }

  private pump() {
    if (!this.ready || this.busy || !this.waiting) return;
    const { text, reset } = this.waiting;
    this.waiting = null;
    this.busy = true;
    const id = ++this.id;
    this.sent.set(id, { text, started: performance.now() });
    this.on.state("checking", "Checking the design...");
    // both at once: the worker answers in order, the check (milliseconds) before the build
    this.worker.postMessage({ cmd: "validate", id, design: text });
    this.worker.postMessage({ cmd: "design", id, design: text, reset });
  }

  private message(m: any) {
    if (m.type === "ready") { this.ready = true; this.on.state("idle", "RoadGen is ready."); for (const f of this.early.splice(0)) f(); this.pump(); return; }
    const imported = this.imports.get(m.id);
    if (imported && (m.type === "imported" || m.type === "error")) {
      this.imports.delete(m.id);
      if (m.type === "imported") imported.resolve(m.result); else imported.reject(new Error(m.message));
      return;
    }
    if (m.type === "log") { this.on.log(m.line); return; }
    const job = this.sent.get(m.id);
    if (m.type === "checked" && job) {
      job.checked = performance.now();
      const errors = JSON.parse(m.errors) as DesignError[];
      this.on.checked(errors, job.text);
      const bad = errors.filter(e => e.severity === "error").length;
      if (bad === 0) this.on.state("building", "Building in RoadGen...");
      return;
    }
    if (m.type === "built" && job) {
      this.sent.delete(m.id);
      this.busy = false;
      const result = JSON.parse(m.result) as BuildResult;
      result.checkedMs = job.checked !== undefined ? job.checked - job.started : undefined;
      result.arrivedMs = performance.now() - job.started;
      if (result.ok) {
        const wall = (performance.now() - job.started) / 1000;
        this.on.built(m.json ? new TextDecoder().decode(m.json) : null, result, job.text, wall);
        const n = result.changed?.length ?? 0;
        this.on.state("built", result.mode === "same" ? "Built: the edit changes nothing RoadGen builds." :
          result.mode === "rebuild" ? `Rebuilt ${n} tile${n === 1 ? "" : "s"} in ${wall.toFixed(1)} s (RoadGen ${result.buildSeconds?.toFixed(1)} s)` :
          `Built the whole design in ${wall.toFixed(1)} s (${result.tiles} tiles)`);
      } else {
        this.on.checked(result.errors, job.text);
        const n = result.errors.filter(e => e.severity === "error").length;
        this.on.state("errors", `Not built: ${n} error${n === 1 ? "" : "s"} (listed below, marked on the plan). Fix ${n === 1 ? "it" : "them"} to build; ` +
          "the last build stays, greyed where it is out of date, and its traffic runs on.");
      }
      this.pump();
      return;
    }
    if (m.type === "error") {
      if (job) this.sent.delete(m.id);
      this.busy = false;
      this.on.log(m.message);
      this.on.state("failed", "RoadGen failed on this design (RoadGen's log below has why). Edit it, or undo, to try again; the last build stays.");
      this.pump();
    }
  }
}
