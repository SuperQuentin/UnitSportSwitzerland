// #2086: the inspector beside the plan: what is selected, edited field by field. Every control writes one RoadDesign member
// (named in its tooltip), so the panel edits the design exactly:
//   - a road: its kind, the TLM class, importance and owner, OSM highway, and the profile (one-way, sidewalk, cycleway, divided,
//     ring), with its stretches along it: lanes, lanes and turn arrows per direction, tram, sidewalk and cycleway there;
//     members it has no control for (destinations, bicycle:lanes) are listed and kept as they are;
//   - a node: the roads meeting there, lights on it (a road end only), a crossing on each road at it;
//   - a crossing: its kind and place along its road;
//   - nothing: the design's name and area.

import {
  CLASSES, CROSSING_KINDS, CYCLEWAYS, HIGHWAYS, IMPORTANCES, OWNERS, SIDEWALKS,
  type Design, type DesignError, type Road, type Stretch,
} from "./design.ts";
import { addStretch, crossingFor, isRoadEnd, signalAt, toggleCrossing, toggleSignal, usesAt, deleteNode, deleteRoad } from "./edit.ts";
import { length } from "./geom.ts";
import { pieces, section, type Section } from "./profile.ts";
import type { Selection } from "./render.ts";

export interface PanelApi {
  design(): Design;
  selection(): Selection;
  errors(): DesignError[];
  /** One undoable edit: `fn` changes a copy of the design; the selection after it (default: unchanged). */
  edit(label: string, fn: (d: Design) => void, select?: Selection): void;
  select(sel: Selection): void;
}

const esc = (s: unknown) => String(s ?? "").replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]!));
const m = (v: number) => (Math.round(v * 10) / 10).toString();

function options(values: string[], current: string | undefined, unset = "not mapped") {
  const list = current !== undefined && !values.includes(current) ? [current, ...values] : values;
  return `<option value=""${current === undefined ? " selected" : ""}>${esc(unset)}</option>` +
    list.map(v => `<option value="${esc(v)}"${v === current ? " selected" : ""}>${esc(v)}</option>`).join("");
}

function select(field: string, values: string[], current: string | undefined, label: string, member: string, unset?: string) {
  return `<label class="field"><span>${esc(label)}</span><select data-f="${field}" title="${esc(member)}">${options(values, current, unset)}</select></label>`;
}

function toggle(field: string, on: boolean, label: string, member: string, disabled = "") {
  return `<button class="toggle${on ? " on" : ""}" data-t="${field}" aria-pressed="${on}" title="${esc(disabled || member)}"${disabled ? " disabled" : ""}>` +
    `<i></i>${esc(label)}</button>`;
}

function stepper(field: string, value: number | undefined, label: string, member: string, min: number, max: number, placeholder = "auto") {
  return `<div class="field stepper" title="${esc(member)}"><span>${esc(label)}</span>` +
    `<button data-step="${field}" data-d="-1" aria-label="${esc(label)} minus"${value === undefined || value <= min ? " disabled" : ""}>&minus;</button>` +
    `<b>${value ?? `<em>${esc(placeholder)}</em>`}</b>` +
    `<button data-step="${field}" data-d="1" aria-label="${esc(label)} plus"${value !== undefined && value >= max ? " disabled" : ""}>+</button>` +
    `<button class="clear" data-step="${field}" data-d="0" title="Unset (RoadGen decides)" aria-label="${esc(label)} unset"${value === undefined ? " disabled" : ""}>&times;</button></div>`;
}

/** The cross section drawn as strips, widths to scale, with each lane's direction and arrows. */
export function sectionDiagram(sec: Section): string {
  const total = Math.max(sec.width, 1);
  const label: Record<string, string> = { sidewalk: "walk", track: "bike", bikeLane: "bike", lane: "", tram: "tram" };
  const arrows = (t?: string[]) => (t ?? []).map(a => ({ left: "↰", through: "↑", right: "↱", slight_left: "↖", slight_right: "↗",
    sharp_left: "↲", sharp_right: "↳", reverse: "↶" } as Record<string, string>)[a] ?? "").join("");
  const cells = sec.strips.map(s => {
    const text = s.kind === "lane" ? (arrows(s.turns) || (s.dir > 0 ? "↑" : "↓")) : label[s.kind];
    const turn = s.kind === "lane" && s.dir < 0 ? " back" : "";
    return `<div class="strip ${s.kind}${turn}" style="flex:${s.width}" title="${s.kind} ${m(s.width)} m">${esc(text)}</div>`;
  }).join("");
  return `<div class="section">${cells}</div><div class="hint">${m(total)} m across (preview: RoadGen sizes the strips by the Swiss rules), ` +
    `${sec.lanesForward} lane${sec.lanesForward === 1 ? "" : "s"} forward, ${sec.lanesBackward} backward${sec.mapped ? "" : ", not mapped"}.</div>`;
}

export function renderPanel(el: HTMLElement, api: PanelApi) {
  const d = api.design(), sel = api.selection();
  let html = "";
  if (sel?.kind === "road") {
    const r = d.roads.find(x => x.id === sel.id);
    if (r) html = roadPanel(d, r, sel.stretch, api.errors().filter(e => e.id === r.id));
  } else if (sel?.kind === "node") html = nodePanel(d, sel.at);
  else if (sel?.kind === "crossing") {
    const c = d.crossings.find(x => x.id === sel.id);
    if (c) html = crossingPanel(d, c.id);
  }
  if (!html) html = designPanel(d);
  el.innerHTML = html;
  wire(el, api);
}

function designPanel(d: Design) {
  return `<h2>Design</h2>
  <label class="field"><span>Name</span><input data-f="name" value="${esc(d.name)}" title="name: no spaces (the generated sources' header)" spellcheck="false"></label>
  <div class="facts">${d.area.tilesE} &times; ${d.area.tilesN} km area (it grows as you draw east or north) &middot; ${d.roads.length} roads &middot;
    ${d.signals.length} lit junctions &middot; ${d.crossings.length} crossings</div>
  <h3>Draw</h3>
  <ul class="howto">
    <li><b>Draw road</b> (<kbd>R</kbd>): click to add points; <kbd>Enter</kbd>, a double-click or a click on another road ends it.</li>
    <li>Ends snap onto other roads and their points (hold <kbd>Alt</kbd> not to). Roads drawn across each other meet.</li>
    <li><b>Select</b> (<kbd>V</kbd>): click a road for its cross section, a point or a junction for its lights and crossings.</li>
    <li>Drag points; drag a small midpoint to insert one; <kbd>Del</kbd> deletes what is selected.</li>
    <li>Drag empty ground or use two fingers to pan, the wheel or a pinch to zoom; <kbd>F</kbd> fits the design.</li>
  </ul>`;
}

function roadPanel(d: Design, r: Road, stretch: number | undefined, errors: DesignError[]) {
  const kind = r.kind ?? "road";
  const len = length(r.points);
  const err = errors.length ? `<ul class="errors">${errors.map(e => `<li class="${e.severity}">${esc(e.path.replace(/^roads\[[^\]]+\]\.?/, "") || "road")}: ${esc(e.message)}</li>`).join("")}</ul>` : "";
  let body = "";
  if (kind === "road") {
    const ow = r.oneWay;
    const dir = (v: string | undefined, label: string, title: string) =>
      `<button class="seg${ow === v ? " on" : ""}" data-oneway="${v ?? ""}" aria-pressed="${ow === v}" title="${esc(title)}">${label}</button>`;
    const st = stretch !== undefined ? r.stretches?.[stretch] : undefined;
    body = `
    <div class="grid2">
      ${select("class", CLASSES, r.class, "Class", "class: TLM objektart (sizes the road)", "choose")}
      ${select("importance", IMPORTANCES, r.importance, "Importance", "importance: TLM verkehrsbedeutung (junction priority)", "choose")}
      ${select("owner", OWNERS, r.owner, "Owner", "owner: TLM eigentuemer", "choose")}
      ${select("highway", HIGHWAYS, r.highway, "OSM highway", "highway: OSM highway", "choose")}
    </div>
    <h3>Profile</h3>
    <div class="segs" role="group" aria-label="Direction">
      ${dir(undefined, "Not mapped", "oneWay unset: the rules decide")}${dir("no", "Two-way", "oneWay=no")}${dir("yes", "One-way →", "oneWay=yes: the drawing direction")}${dir("-1", "One-way ←", "oneWay=-1: against the drawing direction")}
    </div>
    <div class="grid2">
      ${select("sidewalk", SIDEWALKS, r.sidewalk, "Sidewalk", "sidewalk: OSM sidewalk (left/right of the drawing direction)")}
      ${select("cycleway", CYCLEWAYS, r.cycleway, "Cycleway", "cycleway: OSM cycleway")}
    </div>
    <div class="row">${toggle("divided", !!r.divided, "Divided carriageway", "divided: TLM richtungsgetrennt (one carriageway, drawn in its traffic's direction)")}
      ${toggle("ring", !!r.ring, "Roundabout piece", "ring: TLM kreisel (drawn counter-clockwise)")}</div>
    <h3>Cross section${st ? ` at ${m(st.from)}&ndash;${m(st.to)} m` : stretch === -1 || !r.stretches?.length ? "" : " (unmapped part)"}</h3>
    ${sectionDiagram(section(r, st))}
    ${stretchesBlock(r, stretch, len)}`;
  } else {
    body = `
    <div class="row">${stepper("tracks", r.tracks ?? 1, "Tracks", "tracks: TLM anzahl_spuren", 1, 2, "1")}</div>
    <div class="row">${toggle("narrowGauge", !!r.narrowGauge, "Metre gauge", "narrowGauge: TLM Schmalspur")}
      ${toggle("onStreet", !!r.onStreet, "In the street", "onStreet: TLM auf_strasse (a road drawn along it carries it)")}</div>`;
  }
  return `<div class="head"><h2>Road <code>${esc(r.id)}</code></h2><button class="danger" data-act="delete-road" title="Delete the road (Del)">Delete</button></div>
  <div class="facts">${m(len)} m, ${r.points.length} points</div>
  ${err}
  <div class="segs" role="group" aria-label="Kind">
    ${["road", "tram", "rail"].map(k => `<button class="seg${kind === k ? " on" : ""}" data-kind="${k}" aria-pressed="${kind === k}" title="kind: ${k}">${k[0].toUpperCase() + k.slice(1)}</button>`).join("")}
  </div>
  ${body}`;
}

function stretchesBlock(r: Road, stretch: number | undefined, len: number) {
  const list = r.stretches ?? [];
  const bar = pieces(r).map(p => {
    const on = p.stretch >= 0 && p.stretch === stretch;
    return `<button class="piece${p.stretch < 0 ? " gap" : ""}${on ? " on" : ""}" style="flex:${Math.max(p.to - p.from, len / 60)}" data-stretch="${p.stretch}"
      title="${p.stretch < 0 ? "not mapped: the road's own tags" : `stretch ${p.stretch + 1}`}: ${m(p.from)}-${m(p.to)} m"></button>`;
  }).join("");
  const rows = list.map((s, i) => {
    const sec = section(r, s);
    const turns = (t?: string[][]) => t ? t.map(l => l.map(a => a[0].toUpperCase()).join("") || "-").join("|") : "";
    const tf = turns(s.turnForward), tb = turns(s.turnBackward);
    return `<button class="stretch-row${i === stretch ? " on" : ""}" data-stretch="${i}"><b>${m(s.from)}&ndash;${m(s.to)} m</b>
      <span>${sec.lanesForward}+${sec.lanesBackward} lanes${tf ? ` &middot; fwd ${tf}` : ""}${tb ? ` &middot; back ${tb}` : ""}${s.tram ? " &middot; tram" : ""}</span></button>`;
  }).join("");
  const st = stretch !== undefined && stretch >= 0 ? list[stretch] : undefined;
  return `<h3>Stretches along the road</h3>
  <div class="pieces" role="group" aria-label="Stretches">${bar}</div>
  <div class="stretches">${rows || `<p class="hint">No stretch: the whole road has its own tags only. Add one to map lanes and turn arrows.</p>`}</div>
  <div class="row"><button data-act="add-stretch" title="A new stretch over the first unmapped part (or the selected one cut in two)">+ Add stretch</button></div>
  ${st ? stretchEditor(r, st) : ""}`;
}

const KNOWN_STRETCH = new Set(["from", "to", "lanes", "lanesForward", "lanesBackward", "turnForward", "turnBackward", "tram", "sidewalk", "cycleway"]);

function stretchEditor(r: Road, s: Stretch) {
  const sec = section(r, s);
  const lanesOf = (dir: "Forward" | "Backward") => {
    const n = dir === "Forward" ? sec.lanesForward : sec.lanesBackward;
    const turns = (dir === "Forward" ? s.turnForward : s.turnBackward) ?? [];
    const chip = (i: number) => {
      const t = turns[i] ?? [];
      const b = (a: string, l: string) => `<button class="arrow${t.includes(a) ? " on" : ""}" data-turn="${dir}" data-lane="${i}" data-a="${a}" aria-pressed="${t.includes(a)}" title="${a}">${l}</button>`;
      return `<div class="lane" title="turn:lanes:${dir.toLowerCase()} lane ${i + 1} (left to right for its traffic)">${b("left", "↰")}${b("through", "↑")}${b("right", "↱")}</div>`;
    };
    return `<div class="dir"><div class="row">${stepper("lanes" + dir, s[("lanes" + dir) as "lanesForward"], dir === "Forward" ? "Forward lanes" : "Backward lanes",
      `lanes${dir}: OSM lanes:${dir.toLowerCase()}`, 0, 8, String(n))}</div>
      <div class="lanes">${Array.from({ length: n }, (_, i) => chip(i)).join("") || `<span class="hint">no lanes this way</span>`}</div></div>`;
  };
  const extra = Object.keys(s).filter(k => !KNOWN_STRETCH.has(k));
  return `<div class="card">
    <div class="grid2">
      <label class="field"><span>From (m)</span><input type="number" step="0.5" min="0" data-num="from" value="${m(s.from)}" title="from: metres from the road's first point"></label>
      <label class="field"><span>To (m)</span><input type="number" step="0.5" min="0" data-num="to" value="${m(s.to)}" title="to"></label>
    </div>
    <div class="row">${stepper("lanes", s.lanes, "Lanes (both ways)", "lanes: OSM lanes", 1, 12)}</div>
    ${lanesOf("Forward")}
    ${lanesOf("Backward")}
    <div class="row">${toggle("tram", !!s.tram, "Tram in the road", "tram: railway=tram mapped on the street")}</div>
    <div class="grid2">
      ${select("s.sidewalk", SIDEWALKS, s.sidewalk, "Sidewalk here", "sidewalk (overrides the road's)", "as the road")}
      ${select("s.cycleway", CYCLEWAYS, s.cycleway, "Cycleway here", "cycleway (overrides the road's)", "as the road")}
    </div>
    ${extra.length ? `<p class="hint">Also mapped here, kept as it is: ${extra.map(k => `<code>${esc(k)}</code>`).join(", ")}.</p>` : ""}
    <div class="row end"><button class="danger" data-act="delete-stretch">Delete stretch</button></div>
  </div>`;
}

function nodePanel(d: Design, at: [number, number]) {
  const uses = usesAt(d, at);
  const end = isRoadEnd(d, at);
  const lit = !!signalAt(d, at);
  const roads = [...new Map(uses.map(u => [u.road.id, u])).values()];
  const crossings = roads.filter(u => (u.road.kind ?? "road") === "road").map(u => {
    const c = crossingFor(d, u.road.id, at);
    return `<div class="row crossing-row">${toggle("crossing:" + u.road.id, !!c, `Crossing on ${u.road.id}`, "crossings[]: a walkers' crossing node on the road, 8 m in from a junction")}
      ${c ? `<select data-ckind="${esc(c.id)}" aria-label="Crossing kind" title="kind: OSM crossing=*">${CROSSING_KINDS.map(k => `<option${k === c.kind ? " selected" : ""}>${k}</option>`).join("")}</select>` : ""}</div>`;
  }).join("");
  return `<div class="head"><h2>${roads.length > 1 ? "Junction" : "Point"}</h2><button class="danger" data-act="delete-node" title="Take the point out of every road through it (Del)">Delete point</button></div>
  <div class="facts">${m(at[0])} m E, ${m(at[1])} m N &middot; ${roads.map(u => `<a href="#" data-road="${esc(u.road.id)}">${esc(u.road.id)}</a>`).join(", ")}</div>
  <h3>Lights</h3>
  <div class="row">${toggle("signal", lit, "Traffic lights", "signals[]: highway=traffic_signals on this node",
    end || lit ? "" : "Lights stand where roads end: put this point at a road's end (or a junction) first")}<span class="hint">${lit ? "RoadGen plans the heads, groups and phases." : ""}</span></div>
  <h3>Crossings</h3>
  ${crossings || `<p class="hint">No road here.</p>`}`;
}

function crossingPanel(d: Design, id: string) {
  const c = d.crossings.find(x => x.id === id)!;
  const r = d.roads.find(x => x.id === c.road);
  return `<div class="head"><h2>Crossing <code>${esc(c.id)}</code></h2><button class="danger" data-act="delete-crossing" title="Delete the crossing (Del)">Delete</button></div>
  <div class="facts">on <a href="#" data-road="${esc(c.road)}">${esc(c.road)}</a>${r ? `, ${m(length(r.points))} m long` : ""}</div>
  <div class="grid2">
    <label class="field"><span>Kind</span><select data-ckind="${esc(c.id)}" title="kind: OSM crossing=*">${CROSSING_KINDS.map(k => `<option${k === c.kind ? " selected" : ""}>${k}</option>`).join("")}</select></label>
    <label class="field"><span>Along (m)</span><input type="number" step="0.5" min="0" data-num="along" value="${m(c.along)}" title="along: metres from the road's first point (or drag it)"></label>
  </div>
  ${c.tags ? `<p class="hint">Its own tags, kept: ${Object.entries(c.tags).map(([k, v]) => `<code>${esc(k)}=${esc(v)}</code>`).join(" ")}</p>` : ""}`;
}

// ---- events: each control is one edit

function wire(el: HTMLElement, api: PanelApi) {
  const sel = api.selection();
  const roadId = sel?.kind === "road" ? sel.id : null;
  const stretchIx = sel?.kind === "road" ? sel.stretch : undefined;
  const withRoad = (label: string, fn: (r: Road, d: Design) => void, next?: Selection) =>
    roadId && api.edit(label, d => { const r = d.roads.find(x => x.id === roadId); if (r) fn(r, d); }, next);
  const withStretch = (label: string, fn: (s: Stretch, r: Road) => void) =>
    withRoad(label, r => { const s = stretchIx !== undefined ? r.stretches?.[stretchIx] : undefined; if (s) fn(s, r); });
  const setOrDelete = (o: Record<string, unknown>, k: string, v: unknown) => { if (v === undefined || v === "") delete o[k]; else o[k] = v; };

  el.querySelectorAll<HTMLSelectElement>("select[data-f]").forEach(s => s.onchange = () => {
    const f = s.dataset.f!, v = s.value || undefined;
    if (f.startsWith("s.")) withStretch(`Set ${f.slice(2)}`, st => setOrDelete(st, f.slice(2), v));
    else withRoad(`Set ${f}`, r => setOrDelete(r, f, v));
  });
  el.querySelectorAll<HTMLInputElement>("input[data-f=name]").forEach(i => i.onchange = () => {
    const v = i.value.trim().replace(/\s+/g, "-");
    if (v) api.edit("Rename the design", d => { d.name = v; });
  });
  el.querySelectorAll<HTMLButtonElement>("button[data-oneway]").forEach(b => b.onclick = () =>
    withRoad("Set the direction", r => setOrDelete(r, "oneWay", b.dataset.oneway || undefined)));
  el.querySelectorAll<HTMLButtonElement>("button[data-kind]").forEach(b => b.onclick = () => withRoad("Set the kind", r => {
    const k = b.dataset.kind!;
    if (k === "road") delete r.kind; else r.kind = k as "tram" | "rail";
    if (k === "road") { r.class ??= "6m Strasse"; r.importance ??= "Verbindungsstrasse"; r.owner ??= "Gemeinde"; r.highway ??= "tertiary"; delete r.tracks; delete r.narrowGauge; delete r.onStreet; }
    else for (const f of ["class", "importance", "owner", "highway", "oneWay", "sidewalk", "cycleway", "divided", "ring", "stretches"]) delete r[f];
  }));
  el.querySelectorAll<HTMLButtonElement>("button[data-t]").forEach(b => b.onclick = () => {
    const t = b.dataset.t!;
    if (t === "divided" || t === "ring" || t === "narrowGauge" || t === "onStreet") withRoad(`Toggle ${t}`, r => setOrDelete(r, t, r[t] ? undefined : true));
    else if (t === "tram") withStretch("Toggle the tram", s => setOrDelete(s, "tram", s.tram ? undefined : true));
    else if (t === "signal" && sel?.kind === "node") api.edit("Toggle the lights", d => { toggleSignal(d, sel.at); });
    else if (t.startsWith("crossing:") && sel?.kind === "node") api.edit("Toggle a crossing", d => { toggleCrossing(d, t.slice(9), sel.at); });
  });
  el.querySelectorAll<HTMLButtonElement>("button[data-step]").forEach(b => b.onclick = () => {
    const f = b.dataset.step!, dd = Number(b.dataset.d);
    if (f === "tracks") { withRoad("Set the tracks", r => { const v = (r.tracks ?? 1) + dd; if (dd === 0 || v <= 1) delete r.tracks; else r.tracks = Math.min(2, v); }); return; }
    withStretch(`Set ${f}`, (s, r) => {
      const sec = section(r, s);
      const current = s[f as "lanes"] as number | undefined;
      const derived = f === "lanesForward" ? sec.lanesForward : f === "lanesBackward" ? sec.lanesBackward : sec.lanesForward + sec.lanesBackward;
      if (dd === 0) { delete s[f]; return; }
      const v = Math.max(f === "lanes" ? 1 : 0, Math.min(f === "lanes" ? 12 : 8, (current ?? derived) + dd));
      s[f] = v;
      // the arrows follow the lane count: a list per lane
      const tk = f === "lanesForward" ? "turnForward" : f === "lanesBackward" ? "turnBackward" : null;
      if (tk && s[tk]) {
        const list = s[tk] as string[][];
        while (list.length < v) list.push([]);
        list.length = v;
        if (list.length === 0 || list.every(l => l.length === 0)) delete s[tk];
      }
    });
  });
  el.querySelectorAll<HTMLButtonElement>("button[data-turn]").forEach(b => b.onclick = () => {
    const dir = b.dataset.turn as "Forward" | "Backward", lane = Number(b.dataset.lane), a = b.dataset.a!;
    withStretch("Set a lane's arrows", (s, r) => {
      const sec = section(r, s);
      const n = dir === "Forward" ? sec.lanesForward : sec.lanesBackward;
      const key = ("turn" + dir) as "turnForward";
      const list = (s[key] ?? []).map(l => [...l]);
      while (list.length < n) list.push([]);
      list.length = n;
      const l = list[lane];
      const i = l.indexOf(a);
      if (i >= 0) l.splice(i, 1);
      else { l.push(a); l.sort((x, y) => ["left", "through", "right"].indexOf(x) - ["left", "through", "right"].indexOf(y)); }
      if (list.every(x => x.length === 0)) delete s[key]; else s[key] = list;
      // the lane count the arrows were set on, written down: OSM's turn:lanes counts the lanes
      const lk = ("lanes" + dir) as "lanesForward";
      if (s[key] && s[lk] === undefined && s.lanes === undefined) s[lk] = n;
    });
  });
  el.querySelectorAll<HTMLInputElement>("input[data-num]").forEach(i => i.onchange = () => {
    const f = i.dataset.num!, v = Number(i.value);
    if (!Number.isFinite(v)) return;
    if (f === "along" && sel?.kind === "crossing") api.edit("Move the crossing", d => { const c = d.crossings.find(x => x.id === sel.id); if (c) c.along = Math.max(0, v); });
    else withStretch(`Set ${f}`, s => { s[f as "from"] = Math.max(0, Math.round(v * 100) / 100); });
  });
  el.querySelectorAll<HTMLSelectElement>("select[data-ckind]").forEach(s => s.onchange = () =>
    api.edit("Set the crossing's kind", d => { const c = d.crossings.find(x => x.id === s.dataset.ckind); if (c) c.kind = s.value; }));
  el.querySelectorAll<HTMLButtonElement>("button[data-stretch]").forEach(b => b.onclick = () => {
    const i = Number(b.dataset.stretch);
    if (roadId) api.select({ kind: "road", id: roadId, stretch: i >= 0 ? i : undefined });
  });
  el.querySelectorAll<HTMLAnchorElement>("a[data-road]").forEach(a => a.onclick = e => { e.preventDefault(); api.select({ kind: "road", id: a.dataset.road! }); });
  el.querySelectorAll<HTMLButtonElement>("button[data-act]").forEach(b => b.onclick = () => {
    const act = b.dataset.act;
    if (act === "delete-road" && roadId) api.edit("Delete the road", d => deleteRoad(d, roadId), null);
    else if (act === "delete-node" && sel?.kind === "node") api.edit("Delete the point", d => deleteNode(d, sel.at), null);
    else if (act === "delete-crossing" && sel?.kind === "crossing") api.edit("Delete the crossing", d => { d.crossings = d.crossings.filter(c => c.id !== sel.id); }, null);
    else if (act === "add-stretch" && roadId) {
      let added = 0;
      withRoad("Add a stretch", r => { added = addStretch(r, stretchIx); });
      api.select({ kind: "road", id: roadId, stretch: added });
    } else if (act === "delete-stretch" && roadId && stretchIx !== undefined)
      withRoad("Delete the stretch", r => { r.stretches!.splice(stretchIx, 1); if (r.stretches!.length === 0) delete r.stretches; }, { kind: "road", id: roadId });
  });
}
