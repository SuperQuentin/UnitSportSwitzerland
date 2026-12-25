// #2086: the road-drawing editor (editor.html), phase 3 of #2066. It edits a RoadGen design (design.ts) on a plan view:
// roads drawn as polylines that snap into junctions (edit.ts), a cross-section panel (panel.ts), lights and crossings on nodes.
// While dragging it previews in TypeScript (profile.ts, render.ts); on release it asks RoadGen in the worker (build.ts) to check
// the design and build it, and draws the generated network from its export (../plan.ts), greyed while the next build runs.
// Files: new, open, save a .json, the test region's example, and an autosave in local storage. Undo and redo keep whole designs.

import type { Region } from "../region.ts";
import { buildLayers, buildLit } from "../plan.ts";
import { Builder, type BuildState } from "./build.ts";
import { DEFAULT_ROAD, errorTarget, newDesign, readDesign, writeDesign, type Design, type DesignError, type Pt, type Road } from "./design.ts";
import {
  addRoad, addStretch, clampToArea, isRoadEnd, staleTiles, toggleCrossing, clone, deleteNode, deleteRoad, insertPoint, isRoad, moveNode, settle, signalAt, toggleSignal, usesAt,
} from "./edit.ts";
import { dist, length, pointAlong, project, round, same } from "./geom.ts";
import { renderPanel } from "./panel.ts";
import { Traffic } from "../traffic-view.ts";
import { carryOver, type Carried } from "./carry.ts";
import { halfWidth } from "./profile.ts";
import { Renderer, type Built, type Selection, type View } from "./render.ts";
import { attributionHtml, importText, isOsmText, openOsmDialog, type OsmDialogHost } from "../import/osm-dialog.ts";

const STORE = "roadgen-editor.design";
const HISTORY = 300;
const SNAP_NODE_PX = 12, SNAP_LINE_PX = 10, HANDLE_PX = 11;

const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T;
const canvas = $<HTMLCanvasElement>("map");
const view: View = { x: 1000, y: 1000, scale: 0.5 };
const renderer = new Renderer(canvas, view);
const panelEl = $<HTMLDivElement>("inspector");
const statusEl = $<HTMLDivElement>("status");
const statusDot = $<HTMLSpanElement>("state");
const progressEl = $<HTMLDivElement>("progress");
const errorsEl = $<HTMLUListElement>("errors");
const attributionEl = $<HTMLDivElement>("attribution");
const logEl = $<HTMLPreElement>("log");
const drawBar = $<HTMLDivElement>("drawbar");

// ---- state

let design: Design = newDesign();
let current = writeDesign(design);     // the design's text: what history, autosave and the build hold
let history: string[] = [current];
let at = 0;                            // where in `history` the design is
let selection: Selection = null;
let errors: DesignError[] = [];
let errorsFor = "";                    // the design text `errors` are about
let built: Built | null = null;
let buildState: BuildState = "starting";
let tool: "select" | "draw" = "select";
let drawing: Pt[] | null = null;
let cursor: Pt | null = null;
let snap: { at: Pt; kind: "node" | "line" } | null = null;
let hoverRoad: string | null = null, hoverNode: Pt | null = null;
let draft: Design | null = null;       // the design while something is dragged (no RoadGen call until the release)
let brush: Partial<Road> = { ...DEFAULT_ROAD };
let t = 0;
/** Edits waiting for their build, by design text: when released, the area they grey (#2097). */
const released = new Map<string, { label: string; t0: number; stale: Set<string> | "all"; previewMs?: number }>();
/**
 * #2150: the newest edit's preview while its exact build runs: RoadGen's export of the edit's roads alone, drawn labelled over the
 * tiles it covers (area-relative "e,n"); never the traffic's. Gone when an exact build lands.
 */
let preview: { text: string; layers: ReturnType<typeof buildLayers>; tiles: Set<string>; roads: number } | null = null;
/** Every build's release-to-result time, for the measurements (editor-timing.mjs). */
const timings: Record<string, unknown>[] = [];
/** The tiles the last build replaced, outlined until `until`. */
let flash: { tiles: Set<string>; until: number } | null = null;

// the traffic on the build (#2109, ../traffic-view.ts and ../sim/): the cars and the lights share its clock while it runs
const traffic = new Traffic({ toggle: $("traffic"), seed: $("seed"), restart: $("restart"), count: $("cars") });
const trafficRow = $<HTMLDivElement>("trafficrow");
const playBtn = $<HTMLButtonElement>("play"), speedSel = $<HTMLSelectElement>("speed");
let playing = true;
/** What each rebuild did to the traffic, for the checks. */
const trafficLog: { t: number; kept: number; dropped: number; why: Record<string, number> }[] = [];

const builder = new Builder({
  state(s, detail) { buildState = s; setStatus(detail); },
  progress: showProgress,
  checked(list, text) {
    if (text !== current) return;
    errors = list; errorsFor = text;
    showErrors();
    panel();
  },
  preview(json, result, text) {
    // a preview of a design already left behind (undone, edited again) is not drawn: the newer one's comes
    if (text !== current) return;
    const region = JSON.parse(json) as Region;
    const a = design.area.origin;
    preview = { text, layers: buildLayers(region), roads: result.roads ?? 0,
      tiles: new Set((result.covers ?? []).map(([e, n]) => `${e - a[0] / 1000},${n - a[1] / 1000}`)) };
    const edit = released.get(text);
    if (edit) edit.previewMs = performance.now() - edit.t0;
    log(`[editor] preview in ${((edit?.previewMs ?? result.arrivedMs ?? 0) / 1000).toFixed(2)} s from the release (RoadGen ${result.buildSeconds?.toFixed(2)} s, ` +
      `${result.roads} roads, ${preview.tiles.size} tiles): not exact, the exact rebuild follows`);
  },
  built(json, result, text, wall) {
    const arrived = performance.now();
    preview = null;   // an exact build supersedes every preview before it
    const region = json === null && built ? built.region : JSON.parse(json!) as Region;
    const fresh = json === null && built ? built : { region, layers: buildLayers(region), lit: buildLit(region), text };
    built = { ...fresh, text, design: JSON.parse(text) as Design };
    // the traffic on it: a whole build starts it on the lights' clock; a rebuild carries the cars on the lanes it kept (#2109)
    if (json !== null) {
      if (result.mode === "rebuild" && traffic.simulation) {
        const box: { carried: Carried | null } = { carried: null };
        traffic.carryTo(region, (old, graph) => (box.carried = carryOver(old, graph, traffic.seed)).sim);
        const c = box.carried;
        if (c) {
          trafficLog.push({ t: traffic.time, kept: c.kept, dropped: c.dropped, why: c.why });
          log(`[traffic] across the rebuild: ${c.kept} cars kept, ${c.dropped} dropped` +
            (c.dropped ? ` (${Object.entries(c.why).map(([k, n]) => `${n} ${k}`).join(", ")})` : "") + "; the generators refill the rest");
        }
      } else traffic.load(region, t);
      if (traffic.reason) log(`[traffic] ${traffic.reason}`);
      // no cars: say why in the editor's terms (RoadGen puts the traffic's endpoints on the arms of lit junctions, #2085)
      if (!traffic.simulation && /no car generators/.test(traffic.reason))
        $("cars").textContent = "No cars: traffic starts and ends on the arms of lit junctions. Put lights on a junction (L) for cars.";
      trafficRow.hidden = false;
    }
    const pageMs = performance.now() - arrived;
    (window as any).lastBuild = { text, region, json, result };
    const o = region.origin, a = design.area.origin;
    if (o && (o.e !== a[0] || o.n !== a[1])) log(`[editor] the export's origin (${o.e}, ${o.n}) is not the area's (${a[0]}, ${a[1]})`);
    // the tiles RoadGen replaced, outlined for a moment; and whether the grey guessed them
    const tiles = (result.changed ?? []).map(([e, n]) => `${e - a[0] / 1000},${n - a[1] / 1000}`);
    flash = { tiles: new Set(tiles), until: performance.now() + 1500 };
    const edit = released.get(text);
    // this build holds every edit released before it too (a rebuild diffs whole designs): they are no longer waiting
    if (edit) for (const k of [...released.keys()]) { released.delete(k); if (k === text) break; }
    const guessed = edit?.stale;
    const missed = guessed && guessed !== "all" ? tiles.filter(t => !guessed.has(t)).length : 0;
    if (missed) log(`[editor] ${missed} of the ${tiles.length} rebuilt tiles were outside the greyed area`);
    const ms = edit ? performance.now() - edit.t0 : wall * 1000;
    timings.push({ label: edit?.label ?? "build", mode: result.mode, ms: Math.round(ms), roadgenMs: Math.round((result.buildSeconds ?? 0) * 1000),
      exportMs: Math.round((result.exportSeconds ?? 0) * 1000), tiles: tiles.length, missed, phases: result.phases,
      // #2150: release to this edit's preview, when one was drawn (the exact build's entry: .at(-1) stays the exact one)
      previewMs: edit?.previewMs !== undefined ? Math.round(edit.previewMs) : undefined,
      previewRoadgenMs: result.previewSeconds !== undefined ? Math.round(result.previewSeconds * 1000) : undefined,
      roads: result.roads, reach: result.reach, context: result.context,
      // where release to result goes: before the post (the queue behind a running build), the worker, the page's own drawing setup
      queuedMs: edit ? Math.round(ms - (performance.now() - arrived) - (result.arrivedMs ?? 0)) : 0,
      checkedMs: Math.round(result.checkedMs ?? 0), arrivedMs: Math.round(result.arrivedMs ?? 0), pageMs: Math.round(pageMs) });
    log(`[editor] ${result.mode} in ${(ms / 1000).toFixed(2)} s from the release (RoadGen ${result.buildSeconds?.toFixed(2)} s, export ${result.exportSeconds?.toFixed(2)} s, ${tiles.length} tiles): ` +
      `${region.signals.length} lit junctions, ${region.junctionPaths.length} junction paths`);
  },
  log,
});

function log(line: string) {
  logEl.textContent = (logEl.textContent + line + "\n").slice(-20000);
  logEl.scrollTop = logEl.scrollHeight;
}

function setStatus(detail: string) {
  statusEl.textContent = detail;
  statusDot.dataset.state = buildState;
}

/** #2760: the build's bar: its stage, its share and how long it has run. The share is RoadGen's estimate, so no time left is promised. */
let progressAt: { since: number; done: number; stage: string } | null = null;
function showProgress(done: number | null, stage: string) {
  progressAt = done === null ? null : { since: progressAt?.since ?? performance.now(), done, stage };
  tickProgress();
}
function tickProgress() {
  progressEl.hidden = progressAt === null;
  if (!progressAt) return;
  const percent = Math.floor(progressAt.done * 100), s = Math.floor((performance.now() - progressAt.since) / 1000);
  const time = s < 60 ? `${s} s` : `${Math.floor(s / 60)} min ${s % 60} s`;
  progressEl.querySelector("progress")!.value = progressAt.done;
  progressEl.querySelector("span")!.textContent = `${progressAt.stage}: ${percent} %, ${time} so far`;
}
setInterval(() => { if (progressAt) tickProgress(); }, 1000);

/** The scene's design: the draft while dragging, else the design. */
const shown = () => draft ?? design;

// ---- edits, history, autosave, the build

/** One undoable edit of a copy of the design; the selection after it (default: kept if it still exists). */
function edit(label: string, fn: (d: Design) => void, sel?: Selection) {
  const next = clone(design);
  fn(next);
  // the roads the edit changed (a field in the panel, a stretch) tidied: their stretches and crossings inside them
  const was = new Map(design.roads.map(r => [r.id, JSON.stringify(r)]));
  settle(next, new Set(next.roads.filter(r => was.get(r.id) !== JSON.stringify(r)).map(r => r.id)));
  const text = writeDesign(next);
  if (sel !== undefined) selection = sel;
  if (text === current) { selection = valid(selection, design); panel(); return; }
  history = history.slice(0, at + 1);
  history.push(text);
  if (history.length > HISTORY) history.shift();
  at = history.length - 1;
  apply(next, text, label);
}

function apply(next: Design, text: string, label: string, reset = false) {
  if (text !== current || reset) {
    // release to result (#2097): timed from here to the build of this very text; the area the rebuild may change, greyed meanwhile
    const stale = reset || !built ? "all" as const : staleTiles(built.design, next);
    released.set(text, { label, t0: performance.now(), stale });
    if (released.size > 50) released.delete(released.keys().next().value!);
  }
  design = next;
  current = text;
  selection = valid(selection, design);
  try { localStorage.setItem(STORE, text); } catch { /* a full or blocked store: the file is still there */ }
  log(`[editor] ${label}`);
  // an imported design shows where it came from, linked (#2090: OSM's ODbL asks for it wherever the design is shown)
  const credit = attributionHtml(design as { source?: { attribution?: string; url?: string } });
  attributionEl.innerHTML = credit ? "Map data " + credit : "";
  attributionEl.hidden = !credit;
  panel();
  undoBtn.disabled = at === 0;
  redoBtn.disabled = at === history.length - 1;
  rebuild(reset);
}

/** RoadGen asked for the design as it is now: the one place the editor builds (build.ts says what runs). */
function rebuild(reset = false) {
  if (design.roads.length === 0) {
    built = null; errors = []; errorsFor = current; showErrors();
    setStatus("Draw a road to start (R).");
    return;
  }
  builder.rebuild(current, reset);
}

function valid(sel: Selection, d: Design): Selection {
  if (!sel) return null;
  if (sel.kind === "road") {
    const r = d.roads.find(x => x.id === sel.id);
    if (!r) return null;
    return sel.stretch !== undefined && !r.stretches?.[sel.stretch] ? { kind: "road", id: sel.id } : sel;
  }
  if (sel.kind === "node") return usesAt(d, sel.at).length ? sel : null;
  return d.crossings.some(c => c.id === sel.id) ? sel : null;
}

function undo() { if (at > 0) goTo(at - 1, "Undo"); }
function redo() { if (at < history.length - 1) goTo(at + 1, "Redo"); }
function goTo(i: number, label: string) {
  at = i;
  apply(readDesign(history[at]), history[at], label);
}

/** Another design in place of this one (new, opened, the example): undoable, built whole. */
function replace(next: Design, label: string) {
  trafficRow.hidden = true;
  const text = writeDesign(next);
  history = history.slice(0, at + 1);
  history.push(text);
  at = history.length - 1;
  selection = null;
  built = null;
  apply(next, text, label, true);
  fit();
}

function panel() {
  renderPanel(panelEl, {
    design: () => design,
    selection: () => selection,
    errors: () => (errorsFor === current ? errors : []),
    edit,
    select: s => { select(s); },
  });
}

function select(s: Selection) {
  selection = valid(s, design);
  if (selection?.kind === "road") {
    const r = design.roads.find(x => x.id === (selection as { id: string }).id);
    // new roads take the last selected road's profile
    if (r && isRoad(r)) brush = { class: r.class, importance: r.importance, owner: r.owner, highway: r.highway, oneWay: r.oneWay, sidewalk: r.sidewalk, cycleway: r.cycleway };
  }
  panel();
}

function showErrors() {
  const list = errorsFor === current ? errors : [];
  errorsEl.innerHTML = list.map((e, i) => `<li class="${e.severity}" data-i="${i}" tabindex="0">${e.severity === "error" ? "Error" : "Warning"} ` +
    `<code>${escapeHtml(e.path || "design")}</code>: ${escapeHtml(e.message)}</li>`).join("");
  errorsEl.querySelectorAll<HTMLLIElement>("li").forEach(li => li.onclick = () => {
    const tg = errorTarget(list[Number(li.dataset.i)]);
    if (!tg) return;
    if (design.roads.some(r => r.id === tg.id)) { select({ kind: "road", id: tg.id }); focusOn(design.roads.find(r => r.id === tg.id)!.points); }
    else if (design.crossings.some(c => c.id === tg.id)) select({ kind: "crossing", id: tg.id });
    else { const s = design.signals.find(x => x.id === tg.id); if (s) { select({ kind: "node", at: s.at }); focusOn([s.at]); } }
  });
}

function escapeHtml(s: string) { return s.replace(/[&<>]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;" }[c]!)); }

// ---- files

function download() {
  const blob = new Blob([current + "\n"], { type: "application/json" });
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = `${design.name || "design"}.json`;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  log(`[editor] saved ${a.download} (${current.length} bytes)`);
}

function openText(text: string, from: string) {
  if (isOsmText(text)) {   // OSM data (a .osm file, an Overpass answer): imported, its own box (#2090)
    importText(osmHost, text, { name: from.replace(/\.[^.]*$/, "").replace(/[^A-Za-z0-9_.-]/g, "-") || "osm" }, from)
      .catch(e => setStatus(`Could not import ${from}: ${(e as Error).message}`));
    return;
  }
  try { replace(readDesign(text), `Opened ${from}`); }
  catch (e) { setStatus(`Could not open ${from}: ${(e as Error).message}`); }
}

const fileInput = $<HTMLInputElement>("file");
fileInput.onchange = async () => {
  const f = fileInput.files?.[0];
  if (f) openText(await f.text(), f.name);
  fileInput.value = "";
};

/** #2090: the OSM import's way into the editor: RoadGen's importer in the worker, the design opened as a new one (undoable). */
const osmHost: OsmDialogHost = {
  importOsm: (osm, options) => builder.importOsm(osm, options),
  open: (text, label) => {
    try { replace(readDesign(text), label); }
    catch (e) { setStatus(`Could not open the imported design: ${(e as Error).message}`); }
  },
  status: line => setStatus(line),
  log,
};

async function loadExample() {
  setStatus("Loading the test region's design...");
  try { openText(await (await fetch("design.json")).text(), "the test region (example)"); }
  catch (e) { setStatus("Could not load the example: " + e); }
}

// ---- view

function fit() {
  const pts = design.roads.flatMap(r => r.points);
  const W = design.area.tilesE * 1000, H = design.area.tilesN * 1000;
  let [x0, y0, x1, y1] = pts.length ? [Infinity, Infinity, -Infinity, -Infinity] : [0, 0, W, H];
  for (const p of pts) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); }
  focusOn([[x0, y0], [x1, y1]]);
}

function focusOn(pts: Pt[]) {
  let [x0, y0, x1, y1] = [Infinity, Infinity, -Infinity, -Infinity];
  for (const p of pts) { x0 = Math.min(x0, p[0]); y0 = Math.min(y0, p[1]); x1 = Math.max(x1, p[0]); y1 = Math.max(y1, p[1]); }
  const pad = 60;
  view.x = (x0 + x1) / 2; view.y = (y0 + y1) / 2;
  const w = Math.max(x1 - x0, 80), h = Math.max(y1 - y0, 80);
  const room = visibleRoom();
  view.scale = Math.min(40, Math.max(0.02, Math.min((room.w - 2 * pad) / w, (room.h - 2 * pad) / h)));
  // the centre of the free room (the inspector covers the right)
  view.x += (canvas.clientWidth / 2 - room.cx) / view.scale;
}

function visibleRoom() {
  const right = window.innerWidth > 760 ? panelEl.parentElement!.getBoundingClientRect().width + 24 : 0;
  const w = canvas.clientWidth - right;
  return { w, h: canvas.clientHeight - (window.innerWidth > 760 ? 0 : canvas.clientHeight * 0.45), cx: w / 2 };
}

function zoomAt(x: number, y: number, factor: number) {
  const before = renderer.toPlan(x, y);
  view.scale = Math.min(60, Math.max(0.02, view.scale * factor));
  const after = renderer.toPlan(x, y);
  view.x += before[0] - after[0]; view.y += before[1] - after[1];
}

// ---- hit tests (CSS pixels)

function local(e: { clientX: number; clientY: number }): [number, number] {
  const r = canvas.getBoundingClientRect();
  return [e.clientX - r.left, e.clientY - r.top];
}

/** The road point nearest the pointer within the handle radius (the selected road's first). */
function nodeAt(x: number, y: number, d = design, except?: Pt): Pt | null {
  let best: Pt | null = null, bestD = HANDLE_PX;
  const sel = selection?.kind === "road" ? selection.id : null;
  for (const r of d.roads) for (const p of r.points) {
    if (except && same(p, except)) continue;
    const [px, py] = renderer.toScreen(p);
    const dd = Math.hypot(px - x, py - y) - (r.id === sel ? 3 : 0);
    if (dd < bestD) { bestD = dd; best = p; }
  }
  return best;
}

function roadAt(x: number, y: number, d = design): Road | null {
  const p = renderer.toPlan(x, y);
  let best: Road | null = null, bestD = Infinity;
  for (const r of d.roads) {
    const hit = project(r.points, p);
    const reach = halfWidth(r) + 6 / view.scale;
    if (hit.d <= reach && hit.d - halfWidth(r) < bestD) { bestD = hit.d - halfWidth(r); best = r; }
  }
  return best;
}

function midpointAt(x: number, y: number): { road: string; seg: number; at: Pt } | null {
  if (selection?.kind !== "road") return null;
  const r = design.roads.find(q => q.id === (selection as { id: string }).id);
  if (!r) return null;
  for (let i = 1; i < r.points.length; i++) {
    const a = r.points[i - 1], b = r.points[i];
    if (dist(a, b) * view.scale <= 30) continue;
    const m: Pt = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    const [px, py] = renderer.toScreen(m);
    if (Math.hypot(px - x, py - y) < 9) return { road: r.id, seg: i - 1, at: m };
  }
  return null;
}

function crossingAt(x: number, y: number): string | null {
  for (const c of design.crossings) {
    const r = design.roads.find(q => q.id === c.road);
    if (!r) continue;
    const [px, py] = renderer.toScreen(pointAlong(r.points, c.along).p);
    if (Math.hypot(px - x, py - y) < 9) return c.id;
  }
  return null;
}

function signalGlyphAt(x: number, y: number): Pt | null {
  for (const s of design.signals) {
    const [px, py] = renderer.toScreen(s.at);
    if (x >= px + 8 && x <= px + 24 && y >= py - 34 && y <= py - 4) return s.at;
  }
  return null;
}

/** Where a point dropped at (x, y) goes: onto a road point, onto a road's line, or where it is (clamped to the area). */
function snapAt(x: number, y: number, alt: boolean, except?: Pt, d = design): { at: Pt; kind: "node" | "line" | "free" } {
  const free = round(clampToArea(renderer.toPlan(x, y)));
  if (alt) return { at: free, kind: "free" };
  let best: Pt | null = null, bestD = SNAP_NODE_PX;
  for (const r of d.roads) r.points.forEach((p, i) => {
    if (except && same(p, except)) return;
    const [px, py] = renderer.toScreen(p);
    const end = i === 0 || i === r.points.length - 1;
    const dd = Math.hypot(px - x, py - y) - (end ? 3 : 0);
    if (dd < bestD) { bestD = dd; best = p; }
  });
  if (best) return { at: best, kind: "node" };
  const p = renderer.toPlan(x, y);
  let line: Pt | null = null, lineD = SNAP_LINE_PX / view.scale;
  for (const r of d.roads) {
    if (!isRoad(r)) continue;
    if (except && r.points.some(q => same(q, except))) continue;
    const hit = project(r.points, p);
    if (hit.d < lineD) { lineD = hit.d; line = round(hit.at); }
  }
  return line ? { at: line, kind: "line" } : { at: free, kind: "free" };
}

// ---- drawing a road

function setTool(t: "select" | "draw") {
  if (tool === "draw" && t !== "draw") finishDrawing();
  tool = t;
  if (t !== "draw") drawing = null;
  document.body.dataset.tool = t;
  toolSelect.setAttribute("aria-pressed", String(t === "select"));
  toolDraw.setAttribute("aria-pressed", String(t === "draw"));
  if (t === "draw") drawing = [];
  setDrawBar();
  snap = null;
}

function setDrawBar() {
  drawBar.hidden = drawing === null;
  const n = drawing?.length ?? 0;
  $<HTMLSpanElement>("drawhint").textContent = n === 0 ? "Click where the road starts." :
    n === 1 ? "Click the next point." : `${n} points: click on, or Enter / a click on another road to end it.`;
  $<HTMLButtonElement>("finish").disabled = n < 2;
}

function addDrawPoint(p: { at: Pt; kind: string }) {
  if (!drawing) drawing = [];
  const last = drawing[drawing.length - 1];
  if (last && dist(last, p.at) < 0.05) { finishDrawing(); return; }    // a click on the last point ends the road
  drawing.push(p.at);
  // ending on another road (a point or its line) makes a junction and ends the road
  if (drawing.length >= 2 && p.kind !== "free") { finishDrawing(); return; }
  setDrawBar();
}

function finishDrawing() {
  if (!drawing) return;
  const pts = drawing.filter((p, i, a) => i === 0 || dist(a[i - 1], p) >= 0.05);
  drawing = tool === "draw" ? [] : null;
  if (pts.length >= 2) {
    let id = "";
    edit("Draw a road", d => { id = addRoad(d, pts, brush); });
    const r = design.roads.find(x => x.id === id);
    selection = r ? { kind: "road", id } : null;
    panel();
  }
  setDrawBar();
}

function cancelDrawing() {
  drawing = tool === "draw" ? [] : null;
  setDrawBar();
}

// ---- pointer input: mouse, pen and touch

type Drag =
  | { kind: "pan"; x: number; y: number; vx: number; vy: number; moved: boolean; click?: () => void }
  | { kind: "node"; from: Pt; moved: boolean; x: number; y: number }
  | { kind: "insert"; road: string; seg: number; moved: boolean; x: number; y: number; at: Pt }
  | { kind: "crossing"; id: string; moved: boolean; x: number; y: number }
  | { kind: "pinch"; d0: number; s0: number; mid: [number, number]; vx: number; vy: number };
let drag: Drag | null = null;
const pointers = new Map<number, [number, number]>();
let spaceDown = false;

canvas.addEventListener("pointerdown", e => {
  canvas.setPointerCapture(e.pointerId);
  const [x, y] = local(e);
  pointers.set(e.pointerId, [x, y]);
  if (pointers.size === 2) {
    const [a, b] = [...pointers.values()];
    drag = { kind: "pinch", d0: Math.hypot(a[0] - b[0], a[1] - b[1]), s0: view.scale, mid: [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], vx: view.x, vy: view.y };
    draft = null;
    return;
  }
  if (pointers.size > 2) return;
  const pan = (click?: () => void): Drag => ({ kind: "pan", x, y, vx: view.x, vy: view.y, moved: false, click });
  if (e.button === 1 || spaceDown) { drag = pan(); return; }
  if (e.button === 2) return;
  if (tool === "draw") { drag = pan(() => addDrawPoint(snapAt(x, y, e.altKey))); return; }
  const node = nodeAt(x, y);
  if (node) { drag = { kind: "node", from: node, moved: false, x, y }; return; }
  const mid = midpointAt(x, y);
  if (mid) { drag = { kind: "insert", road: mid.road, seg: mid.seg, moved: false, x, y, at: mid.at }; return; }
  const crossing = crossingAt(x, y);
  if (crossing) { drag = { kind: "crossing", id: crossing, moved: false, x, y }; return; }
  const sig = signalGlyphAt(x, y);
  if (sig) { drag = pan(() => select({ kind: "node", at: sig })); return; }
  const r = roadAt(x, y);
  drag = pan(() => select(r ? { kind: "road", id: r.id, stretch: undefined } : null));
});

canvas.addEventListener("pointermove", e => {
  const [x, y] = local(e);
  if (pointers.has(e.pointerId)) pointers.set(e.pointerId, [x, y]);
  if (drag?.kind === "pinch") {
    if (pointers.size < 2) return;
    const [a, b] = [...pointers.values()];
    const dd = Math.hypot(a[0] - b[0], a[1] - b[1]), mid: [number, number] = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    view.scale = Math.min(60, Math.max(0.02, drag.s0 * dd / Math.max(drag.d0, 1)));
    view.x = drag.vx - (mid[0] - drag.mid[0]) / view.scale;
    view.y = drag.vy + (mid[1] - drag.mid[1]) / view.scale;
    return;
  }
  cursor = tool === "draw" ? snapAt(x, y, e.altKey).at : null;
  if (tool === "draw") { const s = snapAt(x, y, e.altKey); snap = s.kind === "free" ? null : { at: s.at, kind: s.kind }; }
  if (!drag) {
    hoverNode = tool === "select" ? nodeAt(x, y) : null;
    hoverRoad = tool === "select" && !hoverNode ? roadAt(x, y)?.id ?? null : null;
    canvas.style.cursor = tool === "draw" ? "crosshair" : hoverNode || midpointAt(x, y) || crossingAt(x, y) ? "move" : hoverRoad ? "pointer" : "grab";
    return;
  }
  const moved = Math.hypot(x - ("x" in drag ? drag.x : x), y - ("y" in drag ? drag.y : y)) > 4;
  if (drag.kind === "pan") {
    if (moved) drag.moved = true;
    if (drag.moved) { view.x = drag.vx - (x - drag.x) / view.scale; view.y = drag.vy + (y - drag.y) / view.scale; canvas.style.cursor = "grabbing"; }
    return;
  }
  if (!drag.moved && !moved) return;
  drag.moved = true;
  draft = clone(design);
  if (drag.kind === "node") {
    const s = snapAt(x, y, e.altKey, drag.from);
    snap = s.kind === "free" ? null : { at: s.at, kind: s.kind };
    moveNode(draft, drag.from, s.at, false);
  } else if (drag.kind === "insert") {
    const s = snapAt(x, y, e.altKey);
    snap = s.kind === "free" ? null : { at: s.at, kind: s.kind };
    const r = draft.roads.find(q => q.id === (drag as { road: string }).road)!;
    r.points.splice(drag.seg + 1, 0, s.at);
  } else if (drag.kind === "crossing") {
    const c = draft.crossings.find(q => q.id === (drag as { id: string }).id)!;
    const r = draft.roads.find(q => q.id === c.road)!;
    c.along = Math.round(project(r.points, renderer.toPlan(x, y)).along * 100) / 100;
  }
});

function release(e: PointerEvent) {
  const [x, y] = local(e);
  pointers.delete(e.pointerId);
  const d = drag;
  if (d?.kind === "pinch") { if (pointers.size === 0) drag = null; return; }
  drag = null;
  draft = null;
  snap = null;
  if (!d || e.type === "pointercancel") return;
  if (d.kind === "pan") { if (!d.moved) d.click?.(); canvas.style.cursor = ""; return; }
  if (!d.moved) {
    if (d.kind === "node") select({ kind: "node", at: d.from });
    else if (d.kind === "crossing") select({ kind: "crossing", id: d.id });
    else if (d.kind === "insert") select({ kind: "road", id: d.road });
    return;
  }
  if (d.kind === "node") {
    const s = snapAt(x, y, e.altKey, d.from);
    edit("Move a point", dd => { moveNode(dd, d.from, s.at); }, { kind: "node", at: s.at });
  } else if (d.kind === "insert") {
    const s = snapAt(x, y, e.altKey);
    edit("Insert a point", dd => { insertPoint(dd, d.road, d.seg, s.at); }, { kind: "road", id: d.road });
  } else if (d.kind === "crossing") {
    const c = design.crossings.find(q => q.id === d.id), r = c && design.roads.find(q => q.id === c.road);
    if (r) {
      const along = Math.round(project(r.points, renderer.toPlan(x, y)).along * 100) / 100;
      edit("Move a crossing", dd => { const cc = dd.crossings.find(q => q.id === d.id); if (cc) cc.along = along; }, { kind: "crossing", id: d.id });
    }
  }
}
canvas.addEventListener("pointerup", release);
canvas.addEventListener("pointercancel", release);
canvas.addEventListener("pointerleave", () => { if (!drag) { hoverNode = null; hoverRoad = null; cursor = null; snap = null; } });
canvas.addEventListener("contextmenu", e => { e.preventDefault(); if (tool === "draw") finishDrawing(); });
canvas.addEventListener("dblclick", e => {
  const [x, y] = local(e);
  if (tool === "draw") { finishDrawing(); return; }
  // a double-click on a road puts a point there
  const r = roadAt(x, y);
  if (!r || nodeAt(x, y)) return;
  const hit = project(r.points, renderer.toPlan(x, y));
  if (hit.t > 0 && hit.t < 1) edit("Insert a point", d => { insertPoint(d, r.id, hit.seg, hit.at); }, { kind: "road", id: r.id });
});
canvas.addEventListener("wheel", e => {
  e.preventDefault();
  const [x, y] = local(e);
  zoomAt(x, y, Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0015)));
}, { passive: false });

// files dropped on the page
document.addEventListener("dragover", e => e.preventDefault());
document.addEventListener("drop", async e => {
  e.preventDefault();
  const f = e.dataTransfer?.files?.[0];
  if (f) openText(await f.text(), f.name);
});

// ---- keyboard

function deleteSelection() {
  const sel = selection;
  if (!sel) return;
  if (sel.kind === "road") edit("Delete the road", d => deleteRoad(d, sel.id), null);
  else if (sel.kind === "node") edit("Delete the point", d => deleteNode(d, sel.at), null);
  else edit("Delete the crossing", d => { d.crossings = d.crossings.filter(c => c.id !== sel.id); }, null);
}

window.addEventListener("keydown", e => {
  if (e.key === " ") spaceDown = true;
  const tg = e.target as HTMLElement;
  if (tg && (tg.tagName === "INPUT" || tg.tagName === "SELECT" || tg.tagName === "TEXTAREA")) {
    if (e.key === "Escape") tg.blur();
    return;
  }
  const ctrl = e.ctrlKey || e.metaKey;
  const k = e.key.toLowerCase();
  if (ctrl && k === "z") { e.preventDefault(); e.shiftKey ? redo() : undo(); return; }
  if (ctrl && k === "y") { e.preventDefault(); redo(); return; }
  if (ctrl && k === "s") { e.preventDefault(); download(); return; }
  if (ctrl && k === "o") { e.preventDefault(); fileInput.click(); return; }
  if (ctrl || e.altKey) return;
  if (k === "v") setTool("select");
  else if (k === "r" || k === "d") setTool("draw");
  else if (k === "f") fit();
  else if (k === "enter" && drawing) finishDrawing();
  else if (k === "escape") {
    if (drawing && drawing.length > 0) { drawing.length >= 2 ? finishDrawing() : cancelDrawing(); }
    else if (tool === "draw") setTool("select");
    else select(null);
  } else if (k === "backspace" && drawing && drawing.length > 0) { drawing.pop(); setDrawBar(); }
  else if (k === "delete" || k === "backspace") deleteSelection();
  else if (k === "p" && built) setPlaying(!playing);
  else if (k === "l" && selection?.kind === "node") { const p = selection.at; edit("Toggle the lights", d => { toggleSignal(d, p); }); }
  else if (k === "+" || k === "=") zoomAt(canvas.clientWidth / 2, canvas.clientHeight / 2, 1.25);
  else if (k === "-") zoomAt(canvas.clientWidth / 2, canvas.clientHeight / 2, 0.8);
  else if (k.startsWith("arrow")) {
    const step = 80 / view.scale;
    if (k === "arrowleft") view.x -= step; else if (k === "arrowright") view.x += step;
    else if (k === "arrowup") view.y += step; else view.y -= step;
  } else if (k === "?") $<HTMLDetailsElement>("keys").open = !$<HTMLDetailsElement>("keys").open;
  else return;
  e.preventDefault();
});
window.addEventListener("keyup", e => { if (e.key === " ") spaceDown = false; });

// ---- the toolbar

const undoBtn = $<HTMLButtonElement>("undo"), redoBtn = $<HTMLButtonElement>("redo");
const toolSelect = $<HTMLButtonElement>("tool-select"), toolDraw = $<HTMLButtonElement>("tool-draw");
undoBtn.onclick = undo;
redoBtn.onclick = redo;
toolSelect.onclick = () => setTool("select");
toolDraw.onclick = () => setTool(tool === "draw" ? "select" : "draw");
$<HTMLButtonElement>("new").onclick = () => replace(newDesign(), "New design");
$<HTMLButtonElement>("open").onclick = () => fileInput.click();
$<HTMLButtonElement>("save").onclick = download;
$<HTMLButtonElement>("example").onclick = () => { showStarts(false); loadExample(); };
$<HTMLButtonElement>("osm").onclick = () => openOsmDialog(osmHost);
$<HTMLButtonElement>("fit").onclick = fit;
$<HTMLButtonElement>("finish").onclick = finishDrawing;
$<HTMLButtonElement>("cancel").onclick = () => { cancelDrawing(); setTool("select"); };

// ---- the traffic's controls (#2109)

function setPlaying(on: boolean) {
  playing = on;
  playBtn.innerHTML = on ? "&#x275A;&#x275A; Pause" : "&#x25B6; Play";
  playBtn.setAttribute("aria-label", on ? "Pause" : "Play");
  playBtn.classList.toggle("primary", !on);
}
playBtn.onclick = () => setPlaying(!playing);
setPlaying(true);

// ---- "Start from": the examples and the OSM fixtures (#2109; the fixtures are build.sh's examples/, ODbL)

const startsBtn = $<HTMLButtonElement>("starts"), startMenu = $<HTMLDivElement>("startmenu");
function showStarts(on: boolean) {
  startMenu.hidden = !on;
  startsBtn.setAttribute("aria-expanded", String(on));
  if (on) startMenu.querySelector<HTMLButtonElement>("button")?.focus();
}
startsBtn.onclick = e => { e.stopPropagation(); showStarts(startMenu.hidden); };
document.addEventListener("pointerdown", e => { if (!startMenu.hidden && !startMenu.contains(e.target as Node) && e.target !== startsBtn) showStarts(false); });
startMenu.addEventListener("keydown", e => {
  const items = [...startMenu.querySelectorAll<HTMLButtonElement>("button")], i = items.indexOf(document.activeElement as HTMLButtonElement);
  if (e.key === "Escape") { showStarts(false); startsBtn.focus(); e.stopPropagation(); }
  else if (e.key === "ArrowDown") { items[(i + 1) % items.length].focus(); e.preventDefault(); }
  else if (e.key === "ArrowUp") { items[(i - 1 + items.length) % items.length].focus(); e.preventDefault(); }
});
$<HTMLButtonElement>("start-empty").onclick = () => { showStarts(false); replace(newDesign(), "New design"); };
startMenu.querySelectorAll<HTMLButtonElement>("button[data-fixture]").forEach(b => b.onclick = async () => {
  showStarts(false);
  const name = b.dataset.fixture!;
  setStatus(`Loading ${b.querySelector("b")?.textContent ?? name}...`);
  try { openText(await (await fetch(`examples/${name}.json`)).text(), `${name}.json`); }
  catch (e) { setStatus(`Could not load ${name}: ${e}`); }
});

// ---- the first-run hint: draw, lights, build, traffic, each ticked as it is done (#2109)

const HINT = "roadgen-editor.hint";
const hintEl = $<HTMLDivElement>("hint");
let hintAt = 0;
function hintSteps() {
  if (hintEl.hidden) return;
  const done: Record<string, boolean> = {
    draw: design.roads.length > 0, lights: design.signals.length > 0, build: !!built,
    play: !!traffic.simulation && playing && traffic.simulation.stats.spawned > 0,
  };
  let next = true;
  hintEl.querySelectorAll<HTMLLIElement>("li[data-step]").forEach(li => {
    const d = done[li.dataset.step!];
    li.classList.toggle("done", d);
    li.classList.toggle("next", !d && next);
    if (!d) next = false;
  });
}
function showHint(on: boolean) { hintEl.hidden = !on; if (on) hintSteps(); }
$<HTMLButtonElement>("hint-close").onclick = () => { showHint(false); try { localStorage.setItem(HINT, "done"); } catch { /* no storage */ } };
$<HTMLButtonElement>("help").onclick = () => showHint(hintEl.hidden);
$<HTMLAnchorElement>("hint-starts").onclick = e => { e.preventDefault(); showStarts(true); };

// ---- start: ?example the test region, ?new an empty design, else the autosave, else an empty design

const params = new URLSearchParams(location.search);
let saved: string | null = null;
try { saved = localStorage.getItem(STORE); } catch { /* no storage */ }
if (params.has("example")) loadExample();
else if (!params.has("new") && saved) {
  try { const d = readDesign(saved); history = [saved]; at = 0; apply(d, saved, "Restored the autosave", true); fit(); }
  catch { apply(newDesign(), writeDesign(newDesign()), "New design (the autosave could not be read)"); }
} else { apply(design, current, "New design"); fit(); }
setTool("select");
let hintSeen: string | null = null;
try { hintSeen = localStorage.getItem(HINT); } catch { /* no storage */ }
// the first visit with nothing drawn: how to start (?nohint for the checks; the ? button brings it back)
if (hintSeen !== "done" && !params.has("example") && !params.has("nohint") && design.roads.length === 0) showHint(true);

/** What of the build is stale now: nothing, the tiles the waiting edits may change, or all of it. */
function staleNow(): Set<string> | "all" | null {
  if (!built) return "all";
  if (built.text === current && !builder.running) return null;
  const union = new Set<string>();
  for (const r of released.values()) {
    if (r.stale === "all") return "all";
    for (const k of r.stale) union.add(k);
  }
  // an edit undone back to the build's text while another builds: nothing of it to grey
  return union;
}

let last = performance.now();
function frame(now: number) {
  const dt = Math.min(0.5, (now - last) / 1000);
  last = now;
  // the lights' clock, and the cars' while they run (one clock: a car at a stop line sees the light drawn)
  if (playing && built) {
    const step = dt * Number(speedSel.value);
    if (traffic.active) { traffic.advance(step); t = traffic.time; }
    else t += step;
  }
  if (now - hintAt > 400) { hintAt = now; hintSteps(); }
  renderer.draw({
    design: shown(), built, stale: staleNow(), flash: flash && flash.until > now ? { tiles: flash.tiles, alpha: (flash.until - now) / 1500 } : null,
    preview: preview && preview.text === current && !draft ? preview : null,
    selection, hoverRoad, hoverNode,
    errors: errorsFor === current ? errors : [], drawing: tool === "draw" ? drawing : null, cursor, snap, t,
    cars: (ctx, scale, box) => traffic.draw(ctx, scale, box),
  });
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
setInterval(() => { if (document.hidden) frame(performance.now()); }, 500);

// for the checks (editor-check.mjs) and the console
(window as any).editor = {
  get design() { return design; },
  get text() { return current; },
  get state() { return buildState; },
  /** #2150: the preview drawn now (its design text, roads and tiles), or null. */
  get preview() { return preview && { text: preview.text, roads: preview.roads, tiles: [...preview.tiles] }; },
  get errors() { return errorsFor === current ? errors : null; },
  get built() { return built ? built.text === current : false; },
  get timings() { return timings; },
  traffic, trafficLog,
  get playing() { return playing; },
  setPlaying, setSpeed: (x: number) => { speedSel.value = String(x); },
  /** An edit as a release makes it (the timing harness, editor-timing.mjs): `fn` changes a copy of the design. */
  apply: (label: string, fn: (d: Design) => void) => edit(label, fn),
  ops: { moveNode, toggleSignal, toggleCrossing, addRoad, deleteRoad, insertPoint, addStretch, usesAt, isRoadEnd, signalAt },
  get running() { return builder.running; },
  /** #2757: how often the build's static picture was drawn (editor-fps.mjs). */
  pictures: () => renderer.built.renders,
  get selection() { return selection; },
  view, toScreen: (p: Pt) => renderer.toScreen(p), select, setTool, undo, redo, fit,
  open: (text: string) => openText(text, "a text"),
  toggleSignal: (p: Pt) => edit("Toggle the lights", d => { toggleSignal(d, p); }),
  signalAt: (p: Pt) => !!signalAt(design, p),
  length: (id: string) => length(design.roads.find(r => r.id === id)?.points ?? []),
};
