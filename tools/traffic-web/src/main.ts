// #2061: the traffic-lights test region from above, built by RoadGen in a Web Worker (worker.ts) or loaded from a prebuilt
// region.json (?prebuilt), with every junction's lights cycling on a play/pause clock: lanes and junction paths coloured by their
// group's aspect (signals.ts: SignalPlan.State's maths). Pick a junction in the list or click near one on the map.

import type { Aspect, Region, Signal } from "./region.ts";
import { aspectColour, cycleTime, stateAt } from "./signals.ts";
import { StaticPicture } from "./picture.ts";
import { buildLayers, buildLit, drawLit, type Layer, type Lit } from "./plan.ts";
import { attributionHtml } from "./import/osm-dialog.ts";
import { Traffic } from "./traffic-view.ts";
import { BUS, CAR, RIDER, TRAM, WALKER } from "./sim/graph.ts";

const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T;
const canvas = $<HTMLCanvasElement>("map");
const ctx = canvas.getContext("2d")!;
const logEl = $<HTMLPreElement>("log");
const statusEl = $<HTMLDivElement>("status");
const pick = $<HTMLSelectElement>("junction");
const playBtn = $<HTMLButtonElement>("play");
const speedSel = $<HTMLSelectElement>("speed");
const clockEl = $<HTMLSpanElement>("clock");
const scrub = $<HTMLInputElement>("scrub");
const groupsEl = $<HTMLDivElement>("groups");
// the cars (#2085): with them on, the lights run on the simulation's clock
const traffic = new Traffic({ toggle: $("traffic"), seed: $("seed"), restart: $("restart"), count: $("cars"),
  modes: ([["mode-car", CAR], ["mode-rider", RIDER], ["mode-walker", WALKER], ["mode-tram", TRAM], ["mode-bus", BUS]] as const).map(([id, mode]) => ({ mode, box: $(id) as HTMLInputElement })) });

let region: Region | null = null;
let selected = -1;          // signal index
let t = 0;                  // the lights' clock (s)
let playing = true;
let last = performance.now();
const view = { x: 0, y: 0, scale: 1 };   // plan point at the canvas centre, pixels per metre

function log(line: string) {
  logEl.textContent += line + "\n";
  logEl.scrollTop = logEl.scrollHeight;
}

// ---- getting the region ----

const params = new URLSearchParams(location.search);
if (params.has("prebuilt")) {
  statusEl.textContent = "Loading the prebuilt region.json...";
  fetch(params.get("prebuilt") || "region.json").then(r => r.json()).then((r: Region) => {
    statusEl.textContent = "Prebuilt region.json (not built in this browser).";
    load(r);
  }).catch(e => { statusEl.textContent = "Could not load region.json: " + e; });
} else {
  build();
}

/** An imported design's attribution, linked, under the page's hint (#2090: OSM's ODbL asks for it wherever the design is shown). */
function credit(designText: string) {
  let html = "";
  try { html = attributionHtml(JSON.parse(designText)); } catch { return; }
  const el = $<HTMLParagraphElement>("attribution");
  el.innerHTML = html ? "Map data " + html : "";
  el.hidden = !html;
}

function build() {
  statusEl.textContent = params.get("source") === "region"
    ? "Building the test region through files in a Web Worker (RoadGen as WebAssembly)..."
    : "Building the design in memory in a Web Worker (RoadGen as WebAssembly)...";
  const started = performance.now();
  const worker = new Worker(new URL("./worker.js", import.meta.url), { type: "module" });
  worker.onmessage = (e: MessageEvent) => {
    const m = e.data;
    if (m.type === "ready") {
      const blocks = Number(params.get("blocks") ?? 3), verbose = params.has("verbose");
      // the design document (#2069) by default, as the editor will send it; ?source=region builds the test region through files
      if (params.get("source") === "region") worker.postMessage({ cmd: "build", blocks, verbose });
      else fetch(params.get("design") || "design.json").then(r => r.text())
        .then(design => { credit(design); worker.postMessage({ cmd: "build", design, blocks, verbose }); })
        .catch(e => { statusEl.textContent = "Could not load the design: " + e; });
    }
    else if (m.type === "log") log(m.line);
    else if (m.type === "error") { statusEl.textContent = "Build failed (see the log)."; log(m.message); }
    else if (m.type === "done") {
      const wall = (performance.now() - started) / 1000;
      const json = new TextDecoder().decode(m.json);
      log(m.summary);
      statusEl.innerHTML = `Built in this browser: ${wall.toFixed(1)} s in all (runtime start ${m.startup.toFixed(1)} s).<br>` +
        escapeHtml(m.summary.replace("[bench] ", ""));
      crypto.subtle.digest("SHA-256", m.json).then((d: ArrayBuffer) => {
        const hex = [...new Uint8Array(d)].map(b => b.toString(16).padStart(2, "0")).join("");
        log(`[page] region.json from the worker: ${m.json.byteLength} bytes, sha256 ${hex}`);
        (window as any).regionSha = hex;
      });
      (window as any).regionJson = json;         // for the checks
      (window as any).signalStates = new TextDecoder().decode(m.states);
      load(JSON.parse(json));
      worker.terminate();
    }
  };
  worker.onerror = e => { statusEl.textContent = "Worker error: " + e.message; };
}

function escapeHtml(s: string) {
  return s.replace(/[&<>]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;" }[c]!));
}

// ---- the plan view: static paths built once (plan.ts) ----

let layers: Layer[] = [];
let lit: Lit[] = [];
const picture = new StaticPicture();

// ---- drawing ----

function resize() {
  const dpr = window.devicePixelRatio || 1;
  canvas.width = Math.round(canvas.clientWidth * dpr);
  canvas.height = Math.round(canvas.clientHeight * dpr);
}
window.addEventListener("resize", resize);

function draw() {
  const dpr = window.devicePixelRatio || 1;
  if (canvas.width !== Math.round(canvas.clientWidth * dpr) || canvas.height !== Math.round(canvas.clientHeight * dpr)) resize();
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = "#dfe8cf";
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  if (!region) return;
  const s = view.scale * dpr;
  ctx.setTransform(s, 0, 0, s, canvas.width / 2 - view.x * s, canvas.height / 2 + view.y * s);
  const hw = canvas.width / s / 2 + 10, hh = canvas.height / s / 2 + 10;
  const box = { x0: view.x - hw, x1: view.x + hw, y0: view.y - hh, y1: view.y + hh };
  picture.draw(ctx, layers, view.x, view.y, s, canvas.width, canvas.height);
  drawLit(ctx, region, lit, t, selected, s, box);
  traffic.draw(ctx, s, box);
  // poles and names
  for (let k = 0; k < region.signals.length; k++) {
    const sg = region.signals[k];
    ctx.fillStyle = "#222";
    for (const p of sg.poles) { ctx.beginPath(); ctx.arc(p.at[0], -p.at[1], Math.max(0.3, 2 / s), 0, Math.PI * 2); ctx.fill(); }
  }
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.font = `${12 * dpr}px system-ui, sans-serif`;
  ctx.textAlign = "center";
  for (const j of region.junctions) {
    const px = canvas.width / 2 + (j.at[0] - view.x) * s, py = canvas.height / 2 - (j.at[1] - view.y) * s;
    if (px < -50 || py < -50 || px > canvas.width + 50 || py > canvas.height + 50) continue;
    const label = j.name.split("-")[0];
    ctx.lineWidth = 3 * dpr; ctx.strokeStyle = "rgba(255,255,255,0.85)"; ctx.strokeText(label, px, py - 14 * dpr);
    ctx.fillStyle = j.signal === selected ? "#0b5cad" : "#222"; ctx.fillText(label, px, py - 14 * dpr);
  }
}

// ---- the selected junction's groups ----

const kindLabel: Record<string, string> = {
  car: "Car", leftArrow: "Left arrow", rightArrow: "Right arrow", pedestrian: "Walkers", bike: "Bikes", flasher: "Flasher", tram: "Tram", bus: "Bus",
};
function movesLabel(m: number) { return (m & 1 ? "L" : "") + (m & 2 ? "T" : "") + (m & 4 ? "R" : ""); }

function groupsTable(sg: Signal) {
  const rows = sg.groups.map((g, i) => {
    const bars = g.intervals.map(([a, from, to]) =>
      `<span style="left:${(from / sg.cycle * 100).toFixed(2)}%;width:${((to - from) / sg.cycle * 100).toFixed(2)}%;background:${aspectColour(a)}"></span>`).join("");
    return `<tr><td><i class="dot" data-g="${i}"></i></td><td>${i}</td><td>${kindLabel[g.kind] ?? g.kind}</td><td>${g.arm}</td>` +
      `<td>${g.kind === "pedestrian" ? g.half : movesLabel(g.moves)}</td><td class="bar">${bars}<b class="cursor"></b></td></tr>`;
  }).join("");
  groupsEl.innerHTML = `<p class="hint">Cycle ${sg.cycle.toFixed(1)} s, ${sg.phases.length} phase slices, ${sg.groups.length} groups.</p>` +
    `<table><thead><tr><th></th><th>#</th><th>Group</th><th>Arm</th><th>Moves</th><th>Cycle</th></tr></thead><tbody>${rows}</tbody></table>`;
}

function updatePanel() {
  if (!region || selected < 0) return;
  const sg = region.signals[selected];
  const c = cycleTime(sg, t);
  clockEl.textContent = `t = ${t.toFixed(1)} s, cycle ${c.toFixed(1)} / ${sg.cycle.toFixed(1)} s`;
  scrub.max = String(sg.cycle);
  if (document.activeElement !== scrub) scrub.value = String(c);
  groupsEl.querySelectorAll<HTMLElement>(".dot").forEach(d => {
    const a: Aspect = stateAt(sg, Number(d.dataset.g), t);
    d.style.background = aspectColour(a);
    d.title = a;
  });
  groupsEl.querySelectorAll<HTMLElement>(".cursor").forEach(b => { b.style.left = (c / sg.cycle * 100).toFixed(2) + "%"; });
}

function select(signal: number, zoom = true) {
  if (!region) return;
  selected = signal;
  pick.value = String(signal);
  const sg = region.signals[signal];
  groupsTable(sg);
  if (zoom) { view.x = sg.at[0]; view.y = sg.at[1]; view.scale = Math.max(1, Math.min(canvas.clientWidth || innerWidth, canvas.clientHeight || innerHeight)) / 130; }
  updatePanel();
}

function load(r: Region) {
  region = r;
  layers = buildLayers(r);
  lit = buildLit(r);
  resize();
  const named = r.signals.map((s, k) => ({ k, name: s.name || `signal ${k}` })).sort((a, b) =>
    a.name.localeCompare(b.name, "en", { numeric: true }));
  pick.innerHTML = named.map(n => `<option value="${n.k}">${n.name}</option>`).join("");
  const first = params.get("junction");
  const start = named.find(n => first && n.name.startsWith(first + "-")) ?? named[0];
  select(start.k);
  t = Number(params.get("t") ?? 0);
  if (params.has("paused")) { playing = false; playBtn.textContent = "Play"; }
  if (params.has("seed")) $<HTMLInputElement>("seed").value = params.get("seed")!;
  if (params.get("cars") === "0") $<HTMLInputElement>("traffic").checked = false;
  traffic.load(r, t);
  draw();
  log(`[page] ${r.signals.length} signals, ${r.junctions.length} named junctions, ${r.junctionPaths.length} junction paths, ${r.approaches.length} approaches, ${r.plan.paint.length} paint primitives`);
}

// ---- input ----

pick.onchange = () => select(Number(pick.value));
playBtn.onclick = () => { playing = !playing; playBtn.textContent = playing ? "Pause" : "Play"; };
scrub.oninput = () => {
  if (!region || selected < 0) return;
  const sg = region.signals[selected];
  t = Number(scrub.value) - Math.fround(sg.offset);
};
$<HTMLButtonElement>("whole").onclick = () => {
  if (!region) return;
  const xs = region.tiles.map(([e]) => e * 1000 - region!.origin.e), ys = region.tiles.map(([, n]) => n * 1000 - region!.origin.n);
  view.x = (Math.min(...xs) + Math.max(...xs) + 1000) / 2; view.y = (Math.min(...ys) + Math.max(...ys) + 1000) / 2;
  view.scale = Math.min(canvas.clientWidth / (Math.max(...xs) - Math.min(...xs) + 1000), canvas.clientHeight / (Math.max(...ys) - Math.min(...ys) + 1000));
};

let drag: { x: number; y: number; vx: number; vy: number; moved: boolean } | null = null;
canvas.onpointerdown = e => { drag = { x: e.clientX, y: e.clientY, vx: view.x, vy: view.y, moved: false }; canvas.setPointerCapture(e.pointerId); };
canvas.onpointermove = e => {
  if (!drag) return;
  const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
  if (Math.abs(dx) + Math.abs(dy) > 3) drag.moved = true;
  view.x = drag.vx - dx / view.scale; view.y = drag.vy + dy / view.scale;
};
canvas.onpointerup = e => {
  if (drag && !drag.moved && region) {
    // a click picks the nearest lit junction within 80 m
    const rect = canvas.getBoundingClientRect();
    const px = view.x + (e.clientX - rect.left - rect.width / 2) / view.scale, py = view.y - (e.clientY - rect.top - rect.height / 2) / view.scale;
    let best = -1, bestD = 80 * 80;
    region.signals.forEach((s, k) => { const d = (s.at[0] - px) ** 2 + (s.at[1] - py) ** 2; if (d < bestD) { bestD = d; best = k; } });
    if (best >= 0) select(best, false);
  }
  drag = null;
};
canvas.onwheel = e => {
  e.preventDefault();
  const rect = canvas.getBoundingClientRect();
  const mx = e.clientX - rect.left - rect.width / 2, my = e.clientY - rect.top - rect.height / 2;
  const before = { x: view.x + mx / view.scale, y: view.y - my / view.scale };
  view.scale = Math.min(60, Math.max(0.05, view.scale * Math.exp(-e.deltaY * 0.0015)));
  view.x = before.x - mx / view.scale; view.y = before.y + my / view.scale;
};

function tick(now: number) {
  const dt = Math.min(0.5, (now - last) / 1000);
  last = now;
  if (playing && region) {
    if (traffic.active) traffic.advance(dt * Number(speedSel.value));
    else t += dt * Number(speedSel.value);
  }
  if (traffic.active) t = traffic.time;
  // the cars cannot jump in time: the cycle scrubber is for the lights alone
  if (scrub.disabled !== traffic.active) { scrub.disabled = traffic.active; scrub.title = traffic.active ? "Turn the cars off to scrub the lights" : ""; }
  updatePanel();
  draw();
}
function frame(now: number) {
  tick(now);
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
// a hidden page gets no animation frames: keep the clock and the picture going at a slower pace
setInterval(() => { if (document.hidden) tick(performance.now()); }, 250);

// for the checks: the page's own aspect of a group at a time
(window as any).view = view;
(window as any).traffic = traffic;
(window as any).pageState = (signal: number, group: number, time: number) => region ? stateAt(region.signals[signal], group, time) : null;
