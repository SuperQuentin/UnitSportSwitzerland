// #2086: the inspector beside the plan: what is selected, edited field by field. Every control writes one RoadDesign member
// (named in its tooltip), so the panel edits the design exactly:
//   - a road: its kind, the TLM class, importance and owner, OSM highway, and the profile (one-way, sidewalk, cycleway, divided,
//     ring), with its stretches along it: lanes, lanes and turn arrows per direction, tram, sidewalk and cycleway there;
//     or an explicit cross section (#2113): its strips and widths, on the road or a stretch, edited as a list and by dragging;
//     members it has no control for (destinations, bicycle:lanes) are listed and kept as they are;
//   - a node: the roads meeting there, lights on it (a road end only), a crossing on each road at it;
//   - a crossing: its kind and place along its road;
//   - nothing: the design's name and area.

import {
  CLASSES, CROSSING_KINDS, CYCLEWAYS, HIGHWAYS, IMPORTANCES, OWNERS, SIDEWALKS, STRIP_KINDS,
  type Design, type DesignError, type DesignStrip, type Road, type Stretch,
} from "./design.ts";
import { addStretch, crossingFor, isRoadEnd, signalAt, toggleCrossing, toggleSignal, usesAt, deleteNode, deleteRoad } from "./edit.ts";
import { length } from "./geom.ts";
import { pieces, ruleProfile, section, type Section } from "./profile.ts";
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
  const label: Record<string, string> = { sidewalk: "walk", track: "bike", bikeLane: "bike", lane: "", busLane: "BUS", tram: "tram", parking: "P",
    verge: "", buffer: "", median: "", island: "" };
  const arrows = (t?: string[]) => (t ?? []).map(a => ({ left: "↰", through: "↑", right: "↱", slight_left: "↖", slight_right: "↗",
    sharp_left: "↲", sharp_right: "↳", reverse: "↶" } as Record<string, string>)[a] ?? "").join("");
  const cells = sec.strips.map((s, i) => {
    const text = s.kind === "lane" ? (arrows(s.turns) || (s.dir > 0 ? "↑" : "↓")) : s.kind === "busLane" ? `BUS ${s.dir < 0 ? "↓" : "↑"}` : label[s.kind] ?? s.kind;
    const turn = (s.kind === "lane" || s.kind === "bikeLane" || s.kind === "busLane") && s.dir < 0 ? " back" : "";
    const width = sec.explicit && s.width * 200 / total >= 22 ? `<small>${m2(s.width)}</small>` : "";
    return `<div class="strip ${s.kind}${turn}" style="flex:${s.width}" data-si="${i}" title="${esc(s.kind)} ${m2(s.width)} m">${esc(text)}${width}</div>`;
  }).join("");
  // explicit: a grip on every strip's right edge, dragged to resize it (the strips on its right move out)
  let grips = "";
  if (sec.explicit) {
    let at = 0;
    grips = sec.strips.map((s, i) => { at += s.width; return `<div class="grip" data-grip="${i}" style="left:${(100 * at / total).toFixed(3)}%" title="Drag to resize: ${esc(s.kind)} ${m2(s.width)} m"></div>`; }).join("");
  }
  const what = sec.explicit
    ? `${m2(total)} m across, carriageway ${m2(sec.carriageway)} m: RoadGen builds these widths`
    : `${m(total)} m across (preview: RoadGen sizes the strips by the Swiss rules)`;
  return `<div class="section${sec.explicit ? " edit" : ""}">${cells}${grips}</div><div class="hint">${what}, ` +
    `${sec.lanesForward} lane${sec.lanesForward === 1 ? "" : "s"} forward, ${sec.lanesBackward} backward${sec.mapped ? "" : ", not mapped"}.</div>`;
}

const m2 = (v: number) => (Math.round(v * 100) / 100).toString();

/** The explicit profile the panel edits for this selection: a stretch's own, else the road's (#2113). */
function profileHolder(r: Road, stretch: number | undefined): { holder: Road | Stretch; own: boolean } {
  const st = stretch !== undefined && stretch >= 0 ? r.stretches?.[stretch] : undefined;
  if (st && (st.profile || !r.profile)) return { holder: st, own: true };
  return { holder: r, own: !st };
}

/**
 * The cross section's editor (#2113): the rules' profile, or an explicit one: its strips left to right along the drawing, each a row to
 * change its kind, width, a lane's way and arrows, move it left or right, or remove it; strips added; back to the rules' profile.
 */
function crossSection(r: Road, stretch: number | undefined, errors: DesignError[]) {
  const st = stretch !== undefined && stretch >= 0 ? r.stretches?.[stretch] : undefined;
  const sec = section(r, st);
  const { holder } = profileHolder(r, stretch);
  const profile = holder.profile;
  const where = holder === r ? "the whole road" : "this stretch";
  const modes = `<div class="segs" role="group" aria-label="Cross section mode">
      <button class="seg${profile ? "" : " on"}" data-pmode="rules" aria-pressed="${!profile}" title="profile unset: the class and the counts, sized by the Swiss rules">By the rules</button>
      <button class="seg${profile ? " on" : ""}" data-pmode="explicit" aria-pressed="${!!profile}" title="profile: explicit strips and widths for ${where}">Explicit strips</button>
    </div>`;
  if (!profile) {
    const inherited = st && !st.profile && r.profile ? `<p class="hint">This stretch has the road's explicit strips.</p>` : "";
    return modes + sectionDiagram(sec) + inherited;
  }
  const bad = new Set<number>();
  const prefix = holder === r ? `roads[${r.id}].profile[` : `roads[${r.id}].stretches[${stretch}].profile[`;
  for (const e of errors) if (e.path.startsWith(prefix)) bad.add(Number(e.path.slice(prefix.length).split("]")[0]));
  const kinds = Object.entries(STRIP_KINDS);
  const rows = profile.map((s, i) => {
    const b = STRIP_KINDS[s.kind];
    const kindSel = `<select data-sk="${i}" aria-label="Strip ${i + 1} kind" title="profile[${i}].kind">${kinds.map(([k, v]) => `<option value="${k}"${k === s.kind ? " selected" : ""}>${esc(v.label)}</option>`).join("")}${b ? "" : `<option selected>${esc(s.kind)}</option>`}</select>`;
    const width = `<input type="number" step="0.05" min="${b?.least ?? 0.1}" max="${b?.most ?? 60}" data-sw="${i}" value="${m2(s.width)}" aria-label="Strip ${i + 1} width" title="profile[${i}].width: metres (${b ? `${b.least} to ${b.most}` : "?"})">`;
    let travel = "";
    if (s.kind === "lane" || s.kind === "bikeLane" || s.kind === "busLane") {
      const t = s.travel ?? (s.kind === "bikeLane" ? "" : "forward");
      const label = t === "forward" ? "↑ fwd" : t === "backward" ? "↓ back" : "side's";
      travel = `<button class="travel" data-st="${i}" title="profile[${i}].travel: forward (the drawing direction), backward${s.kind === "bikeLane" ? ", or the side's (keep right)" : ""}">${label}</button>`;
    }
    const arrows = s.kind === "lane" ? `<div class="lane">${(["left", "through", "right"] as const).map((a, k) =>
      `<button class="arrow${s.turn?.includes(a) ? " on" : ""}" data-sa="${i}" data-a="${a}" aria-pressed="${!!s.turn?.includes(a)}" title="profile[${i}].turn: ${a}">${["↰", "↑", "↱"][k]}</button>`).join("")}</div>` : "";
    return `<div class="srow${bad.has(i) ? " bad" : ""}" data-row="${i}">
      <i class="swatch ${esc(s.kind)}"></i>${kindSel}${width}<span class="unit">m</span>
      <span class="moves"><button data-sm="${i}" data-d="-1" aria-label="Move strip ${i + 1} left" title="Move left"${i === 0 ? " disabled" : ""}>&larr;</button><button data-sm="${i}" data-d="1" aria-label="Move strip ${i + 1} right" title="Move right"${i === profile.length - 1 ? " disabled" : ""}>&rarr;</button><button class="danger" data-sx="${i}" aria-label="Remove strip ${i + 1}" title="Remove the strip">&times;</button></span>
      ${travel || arrows ? `<div class="way">${travel}${arrows}</div>` : ""}
    </div>`;
  }).join("");
  return `${modes}
    ${sectionDiagram(sec)}
    <p class="hint">Strips left to right looking along the drawing (its first point behind you); the carriageway's middle is on the line. Explicit for ${where}.</p>
    <div class="strips">${rows}</div>
    <div class="row"><select data-add-kind aria-label="Kind of strip to add">${kinds.map(([k, v]) => `<option value="${k}"${k === "lane" ? " selected" : ""}>${esc(v.label)}</option>`).join("")}</select>
      <button data-act="add-strip" title="Add a strip at the right edge's carriageway side (a band at the right edge)">+ Add strip</button>
      <button data-act="reset-profile" title="Remove the explicit strips: the class and the counts, sized by the Swiss rules">Reset to the rule's profile</button></div>`;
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
    ${crossSection(r, stretch, errors)}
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
  if (sec.explicit) return `<div class="card">
    <div class="grid2">
      <label class="field"><span>From (m)</span><input type="number" step="0.5" min="0" data-num="from" value="${m(s.from)}" title="from: metres from the road's first point"></label>
      <label class="field"><span>To (m)</span><input type="number" step="0.5" min="0" data-num="to" value="${m(s.to)}" title="to"></label>
    </div>
    <p class="hint">Explicit strips hold here: the lanes, their arrows, the sidewalks and bike lanes are the strips above.</p>
    <div class="row">${toggle("tram", !!s.tram, "Tram in the road", "tram: railway=tram mapped on the street")}</div>
    <div class="row end"><button class="danger" data-act="delete-stretch">Delete stretch</button></div>
  </div>`;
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
    else if (act === "add-strip") {
      const kind = el.querySelector<HTMLSelectElement>("select[data-add-kind]")?.value ?? "lane";
      withProfile("Add a strip", p => addStrip(p, kind));
    } else if (act === "reset-profile") withRoad("Back to the rule's profile", r => toRules(profileHolder(r, stretchIx).holder));
  });

  // ---- explicit cross sections (#2113): every control one edit of the profile the selection holds
  const withProfile = (label: string, fn: (p: DesignStrip[], holder: Road | Stretch) => void) =>
    withRoad(label, r => { const { holder } = profileHolder(r, stretchIx); if (holder.profile) fn(holder.profile, holder); });
  el.querySelectorAll<HTMLButtonElement>("button[data-pmode]").forEach(b => b.onclick = () => withRoad(b.dataset.pmode === "explicit" ? "Explicit strips" : "Back to the rule's profile", r => {
    const { holder } = profileHolder(r, stretchIx);
    if (b.dataset.pmode === "rules") { toRules(holder); return; }
    if (holder.profile) return;
    const st = holder === r ? undefined : holder as Stretch;
    holder.profile = ruleProfile(r, st);
    // what the strips now carry is not said twice (RoadGen reads a stretch's own counts beside its strips as a contradiction)
    for (const k of ["lanes", "lanesForward", "lanesBackward", "turnForward", "turnBackward", "sidewalk", "sidewalkLeft", "sidewalkRight", "cycleway", "cyclewayLeft", "cyclewayRight", "width"])
      delete (holder as Record<string, unknown>)[k];
  }));
  el.querySelectorAll<HTMLSelectElement>("select[data-sk]").forEach(x => x.onchange = () => withProfile("Set a strip's kind", p => {
    const i = Number(x.dataset.sk), strip = p[i], b = STRIP_KINDS[x.value];
    strip.kind = x.value;
    if (b) strip.width = Math.min(b.most, Math.max(b.least, strip.width));
    if (x.value === "lane" || x.value === "busLane") strip.travel ??= sideTravel(p, i);
    if (x.value !== "lane") delete strip.turn;
    if (x.value !== "lane" && x.value !== "bikeLane" && x.value !== "busLane") delete strip.travel;
  }));
  el.querySelectorAll<HTMLInputElement>("input[data-sw]").forEach(x => x.onchange = () => {
    const v = Number(x.value);
    if (Number.isFinite(v) && v > 0) withProfile("Resize a strip", p => { p[Number(x.dataset.sw)].width = Math.min(60, Math.round(v * 100) / 100); });
  });
  el.querySelectorAll<HTMLButtonElement>("button[data-st]").forEach(b => b.onclick = () => withProfile("Set a strip's way", p => {
    const strip = p[Number(b.dataset.st)];
    if (strip.kind === "lane" || strip.kind === "busLane") strip.travel = strip.travel === "backward" ? "forward" : "backward";
    else strip.travel = strip.travel === undefined ? "forward" : strip.travel === "forward" ? "backward" : undefined;
    if (strip.travel === undefined) delete strip.travel;
  }));
  el.querySelectorAll<HTMLButtonElement>("button[data-sa]").forEach(b => b.onclick = () => withProfile("Set a lane's arrows", p => {
    const strip = p[Number(b.dataset.sa)], a = b.dataset.a!;
    const t = [...(strip.turn ?? [])];
    const i = t.indexOf(a);
    if (i >= 0) t.splice(i, 1); else t.push(a);
    t.sort((x, y) => ["left", "through", "right"].indexOf(x) - ["left", "through", "right"].indexOf(y));
    if (t.length) strip.turn = t; else delete strip.turn;
  }));
  el.querySelectorAll<HTMLButtonElement>("button[data-sm]").forEach(b => b.onclick = () => withProfile("Move a strip", p => {
    const i = Number(b.dataset.sm), j = i + Number(b.dataset.d);
    if (j >= 0 && j < p.length) [p[i], p[j]] = [p[j], p[i]];
  }));
  el.querySelectorAll<HTMLButtonElement>("button[data-sx]").forEach(b => b.onclick = () => withRoad("Remove a strip", r => {
    const { holder } = profileHolder(r, stretchIx);
    holder.profile?.splice(Number(b.dataset.sx), 1);
    if (holder.profile?.length === 0) delete holder.profile;
  }));
  // a grip on a strip's right edge: dragged, the strip grows or shrinks live under the pointer, the strips right of it moving out;
  // one edit on release
  el.querySelectorAll<HTMLElement>(".grip[data-grip]").forEach(g => g.onpointerdown = e => {
    const r = roadId ? api.design().roads.find(x => x.id === roadId) : undefined;
    const profile = r ? profileHolder(r, stretchIx).holder.profile : undefined;
    const box = g.parentElement;
    if (!profile || !box) return;
    e.preventDefault();
    g.setPointerCapture(e.pointerId);
    const i = Number(g.dataset.grip), widths = profile.map(x => x.width), w0 = widths[i];
    const perMetre = box.clientWidth / widths.reduce((a, x) => a + x, 0);
    const b = STRIP_KINDS[profile[i].kind];
    const x0 = e.clientX;
    const draw = () => {
      const total = widths.reduce((a, x) => a + x, 0);
      box.querySelectorAll<HTMLElement>(".strip[data-si]").forEach(c => { c.style.flex = String(widths[Number(c.dataset.si)]); });
      let at = 0;
      box.querySelectorAll<HTMLElement>(".grip[data-grip]").forEach(c => { at += widths[Number(c.dataset.grip)]; c.style.left = (100 * at / total).toFixed(3) + "%"; });
      const label = box.querySelector<HTMLElement>('.strip[data-si="' + i + '"] small');
      if (label) label.textContent = m2(widths[i]);
      const input = el.querySelector<HTMLInputElement>('input[data-sw="' + i + '"]');
      if (input) input.value = m2(widths[i]);
    };
    g.onpointermove = ev => {
      // 5 cm steps, within the kind's bounds
      const w = Math.round((w0 + (ev.clientX - x0) / perMetre) * 20) / 20;
      widths[i] = Math.min(b?.most ?? 60, Math.max(b?.least ?? 0.1, w));
      draw();
    };
    g.onpointerup = g.onpointercancel = () => {
      g.onpointermove = g.onpointerup = g.onpointercancel = null;
      if (Math.abs(widths[i] - w0) > 1e-9) withProfile("Resize a strip", p => { p[i].width = widths[i]; });
    };
  });
}

/** A lane's travel by where it lies: right of the carriageway's middle forward (keep right), left of it backward. */
function sideTravel(p: DesignStrip[], i: number): "forward" | "backward" {
  const inCarriageway = (x: DesignStrip) => STRIP_KINDS[x.kind]?.carriageway ?? false;
  const first = p.findIndex(inCarriageway), last = p.length - 1 - [...p].reverse().findIndex(inCarriageway);
  let before = 0, total = 0;
  p.forEach((x, k) => { if (k >= first && k <= last) { total += x.width; if (k < i) before += x.width; } });
  return before + p[i].width / 2 >= total / 2 ? "forward" : "backward";
}

/** A new strip of a kind: a band at the right edge, a carriageway strip at the carriageway's right (a lane going forward). */
function addStrip(p: DesignStrip[], kind: string) {
  const b = STRIP_KINDS[kind];
  const strip: DesignStrip = { kind, width: b?.width ?? 1 };
  if (kind === "lane" || kind === "busLane") strip.travel = "forward";
  if (!b?.carriageway) { p.push(strip); return; }
  let last = -1;
  p.forEach((x, k) => { if (STRIP_KINDS[x.kind]?.carriageway) last = k; });
  p.splice(last + 1, 0, strip);
}

/** Back to the rules' profile: the strips gone, the sides' sidewalks and bike lanes kept as the tags the rules read. */
function toRules(holder: Road | Stretch) {
  const p = holder.profile;
  if (!p) return;
  delete holder.profile;
  const inCarriageway = (x: DesignStrip) => STRIP_KINDS[x.kind]?.carriageway ?? false;
  const first = p.findIndex(inCarriageway), last = p.length - 1 - [...p].reverse().findIndex(inCarriageway);
  if (first < 0) return;
  const left = p.slice(0, first), right = p.slice(last + 1);
  const walkL = left.some(x => x.kind === "sidewalk"), walkR = right.some(x => x.kind === "sidewalk");
  const o = holder as Record<string, unknown>;
  o.sidewalk = walkL && walkR ? "both" : walkL ? "left" : walkR ? "right" : "no";
  const path = left.concat(right).some(x => x.kind === "bikePath"), lane = p.slice(first, last + 1).some(x => x.kind === "bikeLane");
  if (path || lane) o.cycleway = path ? "track" : "lane";
}
