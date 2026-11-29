// #2061: the traffic-lights test region from above, built by RoadGen in a Web Worker (worker.ts) or loaded from a prebuilt
// region.json (?prebuilt), with every junction's lights cycling on a play/pause clock: lanes and junction paths coloured by their
// group's aspect (signals.ts: SignalPlan.State's maths). Pick a junction in the list or click near one on the map.

import type { Aspect, Pts, Region, Signal } from "./region.ts";
import { aspectColour, cycleTime, stateAt } from "./signals.ts";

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
        .then(design => worker.postMessage({ cmd: "build", design, blocks, verbose }))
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

// ---- the plan view: static paths built once ----

interface Layer { fill?: string; stroke?: string; width?: number; dash?: number[]; path: Path2D }
let layers: Layer[] = [];

function poly(p: Path2D, pts: Pts) {
  for (let i = 0; i + 1 < pts.length; i += 2) i === 0 ? p.moveTo(pts[0], -pts[1]) : p.lineTo(pts[i], -pts[i + 1]);
}

function tris(p: Path2D, pts: Pts, idx: number[]) {
  for (let i = 0; i + 2 < idx.length; i += 3) {
    const a = idx[i] * 2, b = idx[i + 1] * 2, c = idx[i + 2] * 2;
    p.moveTo(pts[a], -pts[a + 1]); p.lineTo(pts[b], -pts[b + 1]); p.lineTo(pts[c], -pts[c + 1]); p.closePath();
  }
}

const bandColour: Record<string, string> = {
  carriageway: "#5d6168", carLane: "#5d6168", bikeLane: "#5d6168", hatch: "#5d6168",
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

function buildLayers(r: Region) {
  layers = [];
  const byColour = new Map<string, Path2D>();
  const fillOf = (c: string) => { let p = byColour.get(c); if (!p) byColour.set(c, p = new Path2D()); return p; };
  // side bands first, carriageway over them, caps, areas
  const order = ["verge", "buffer", "sidewalk", "path", "island", "carriageway", "carLane", "bikeLane", "hatch"];
  for (const kind of order)
    for (const b of r.plan.bands) if (b.kind === kind) { const p = fillOf(bandColour[kind] ?? "#5d6168"); poly(p, b.polygon); p.closePath(); }
  for (const c of r.caps) tris(fillOf("#5d6168"), c.points, c.triangles);
  for (const a of r.plan.areas) tris(fillOf(areaColour[a.type] ?? "#cfccc4"), a.points, a.triangles);
  for (const [fill, path] of byColour) layers.push({ fill, path });
  // tracks
  const rail = new Path2D();
  for (const s of r.segments) if (s.class === "railway") poly(rail, s.points);
  layers.push({ stroke: "#6b4f3a", width: 1.5, path: rail });
  const kerb = new Path2D();
  for (const k of r.plan.kerbs) poly(kerb, k.points);
  layers.push({ stroke: "#3c3f44", width: 0.15, path: kerb });
  // paint: one layer per colour, width and dash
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
}

// ---- the lights: lanes and paths per group ----

interface Lit { signal: number; group: number; path: Path2D; width: number; dash?: number[] }
let lit: Lit[] = [];

function buildLit(r: Region) {
  lit = [];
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
  // the approach lanes, 25 m back from the stop line at their offsets (around the middle of the approach's lanes)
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
  // the walkers' crossings: their conflict lines
  r.signals.forEach((s, k) => s.conflictLines.forEach(l => {
    if (l.mover === "walker" && l.group >= 0) poly(add(k, l.group, 0.5, [0.6, 0.6]), l.points);
  }));
}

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
  ctx.lineCap = "round";
  for (const l of lit) {
    const a = stateAt(region.signals[l.signal], l.group, t);
    ctx.strokeStyle = aspectColour(a);
    ctx.globalAlpha = l.signal === selected || selected < 0 ? 0.95 : 0.55;
    ctx.lineWidth = Math.max(l.width, 1.2 / s);
    ctx.setLineDash(l.dash ?? []);
    ctx.stroke(l.path);
  }
  ctx.globalAlpha = 1;
  ctx.setLineDash([]);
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
  car: "Car", leftArrow: "Left arrow", rightArrow: "Right arrow", pedestrian: "Walkers", bike: "Bikes", flasher: "Flasher", tram: "Tram",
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
  buildLayers(r);
  buildLit(r);
  resize();
  const named = r.signals.map((s, k) => ({ k, name: s.name || `signal ${k}` })).sort((a, b) =>
    a.name.localeCompare(b.name, "en", { numeric: true }));
  pick.innerHTML = named.map(n => `<option value="${n.k}">${n.name}</option>`).join("");
  const first = params.get("junction");
  const start = named.find(n => first && n.name.startsWith(first + "-")) ?? named[0];
  select(start.k);
  t = Number(params.get("t") ?? 0);
  if (params.has("paused")) { playing = false; playBtn.textContent = "Play"; }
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
  if (playing && region) t += dt * Number(speedSel.value);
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
(window as any).pageState = (signal: number, group: number, time: number) => region ? stateAt(region.signals[signal], group, time) : null;
