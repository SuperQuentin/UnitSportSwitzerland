// #2086, #2097: RoadGen for the editor, in the page's Web Worker (../worker.ts, RoadGenWasm's Validate and BuildDesign). The
// worker keeps its last build and builds each released edit from it with #2077's rebuild: the edited design, whole, diffed by id,
// only the edit's context built again (a second or so in the browser; byte for byte a full build). One build at a time: the
// worker is single-threaded, so an edit made while one runs waits, and only the newest one waiting is built after it. Each
// design is checked first (DesignValidator: fast), so its errors come before its build. A design swapped in (new, open, the
// example, an OSM import) is built whole (`reset`), and so is an edit whose rebuild fails (the bridge retries it whole).
// #2150: each released edit is previewed first (RoadGenWasm's PreviewDesign: its changed roads and a street round them, inexact,
// seconds where the exact rebuild of a dense design takes minutes), then rebuilt exactly. One job: check, preview, exact. A newer
// edit released while the preview runs supersedes the job (its exact rebuild is never started: the newer one's covers it, since a
// rebuild diffs whole designs); one released while the exact rebuild runs waits for it (the worker cannot stop a call), and the
// result is still drawn: it is exact. No preview for a reset (built whole) or before the first build.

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
  /** #2150: the job's preview, when one was drawn: the page's clock to its answer (ms), and RoadGen's own seconds. */
  previewMs?: number; previewSeconds?: number;
}

/** #2150: a preview's answer (RoadGenWasm's PreviewDesign). */
export interface PreviewResult {
  ok: boolean;
  /** `preview` a preview built; `none` nothing to preview (no build yet, an edit built whole, errors). */
  mode: "preview" | "none";
  /** The km tiles (LV95 E, N) the preview stands in for: the last build's there is out of date. */
  covers?: [number, number][];
  /** The roads it planned (the changed ones and a street round them). */
  roads?: number; buildSeconds?: number; exportSeconds?: number;
  /** The page's clock from the release's post to this answer (ms). */
  arrivedMs?: number;
}

/** #2760: what a person reads of RoadGen's stages (BuildProgress.Stage). */
const STAGES: Record<string, string> = {
  Roads: "Reading the roads", Streets: "Laying out the streets", Plan: "Planning the junctions", Merge: "Joining close junctions",
  Junctions: "Building the junctions", Paint: "Painting the markings", Lights: "Setting the lights and signs",
  Corners: "Finishing pavements and slopes", Tiles: "Assembling the map", Export: "Handing the map over",
};

export interface BuildEvents {
  /** #2760: how far the running build is: `done` 0 to 1 (null: no build runs), and its stage in words. */
  progress(done: number | null, stage: string): void;
  /** The worker's state changed (`detail`: a line for the status bar). */
  state(s: BuildState, detail: string): void;
  /** A design's errors and warnings (`text`: the design they are about). */
  checked(errors: DesignError[], text: string): void;
  /** A design built: RoadGen's export (region.ts's Region) as text (null: the same as the last one), and what the build did. */
  built(regionJson: string | null, result: BuildResult, text: string, wallSeconds: number): void;
  /**
   * #2150: a released edit's preview (RoadGen's export of its roads alone: draw it over `covers`, labelled; never the traffic's),
   * before its exact build. Not called for a job a newer edit superseded.
   */
  preview(regionJson: string, result: PreviewResult, text: string): void;
  log(line: string): void;
}

export class Builder {
  private on: BuildEvents;
  private worker: Worker;
  private ready = false;
  private busy = false;
  private id = 0;
  private sent = new Map<number, { text: string; started: number; checked?: number; preview?: PreviewResult }>();
  /** Whether the worker holds a build to rebuild and preview from (none before the first build, or after a failed one). */
  private based = false;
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
    // at once: the worker answers in order, the check (milliseconds) before the preview or the build
    this.worker.postMessage({ cmd: "validate", id, design: text });
    // #2150: a preview first where there is a build to preview from; the exact build is posted when it lands (pump's `previewed`)
    if (!reset && this.based) this.worker.postMessage({ cmd: "preview", id, design: text });
    else this.worker.postMessage({ cmd: "design", id, design: text, reset });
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
    if (m.type === "progress") { if (job) this.on.progress(m.done, STAGES[m.stage] ?? m.stage); return; }
    if (m.type === "built" || m.type === "error") this.on.progress(null, "");
    if (m.type === "checked" && job) {
      job.checked = performance.now();
      const errors = JSON.parse(m.errors) as DesignError[];
      this.on.checked(errors, job.text);
      const bad = errors.filter(e => e.severity === "error").length;
      if (bad === 0) this.on.state("building", "Building in RoadGen...");
      return;
    }
    if (m.type === "previewed" && job) {
      const p = JSON.parse(m.result) as PreviewResult;
      p.arrivedMs = performance.now() - job.started;
      // a newer edit released meanwhile: this job is superseded (the newer one's build holds this edit too, and its preview comes
      // sooner without this one's exact rebuild in between)
      if (this.waiting) {
        this.sent.delete(m.id);
        this.busy = false;
        this.on.log(`[editor] an edit superseded before its exact rebuild started: the newer one builds both`);
        this.pump();
        return;
      }
      if (p.ok && p.mode === "preview" && m.json) {
        job.preview = p;
        this.on.preview(new TextDecoder().decode(m.json), p, job.text);
        this.on.state("building", `Preview (${p.roads} roads, ${(p.arrivedMs / 1000).toFixed(1)} s) — exact rebuild running…`);
      }
      this.worker.postMessage({ cmd: "design", id: m.id, design: job.text, reset: false });
      return;
    }
    if (m.type === "built" && job) {
      this.sent.delete(m.id);
      this.busy = false;
      const result = JSON.parse(m.result) as BuildResult;
      this.based = result.ok;
      if (job.preview) { result.previewMs = Math.round(job.preview.arrivedMs ?? 0); result.previewSeconds = job.preview.buildSeconds; }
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
      this.based = false;
      this.on.log(m.message);
      this.on.state("failed", "RoadGen failed on this design (RoadGen's log below has why). Edit it, or undo, to try again; the last build stays.");
      this.pump();
    }
  }
}
