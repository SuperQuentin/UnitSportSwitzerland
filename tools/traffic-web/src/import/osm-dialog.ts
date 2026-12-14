// #2090: the editor's "Import from OSM": a place (latitude and longitude, or an openstreetmap.org link) and a size become a box,
// Overpass is asked for it from this browser (overpass.ts), RoadGen's importer turns the answer into a design in the worker
// (RoadGenWasm's ImportOsm), and the editor opens it. The editor draws no map, so the place is typed or pasted rather than boxed
// on a map. Erasable TypeScript only (strip.mjs).

import { bboxAround, bboxText, fetchOverpass, OSM_ATTRIBUTION, OSM_COPYRIGHT_URL, type Bbox } from "./overpass.ts";

/** What RoadGen's ImportOsm answers (OsmCommands.ResultJson). */
export interface ImportResult {
  ok: boolean;
  design?: Record<string, unknown>;
  warnings: { severity: "error" | "warning"; id: string; path: string; message: string }[];
  counts?: Record<string, number>;
}

export interface ImportOptions { bbox?: number[]; paths?: boolean; buildings?: boolean; tracks?: boolean; name?: string }

export interface OsmDialogHost {
  /** RoadGen's importer (in the worker): the OSM text and the options, its answer's JSON text. */
  importOsm(osm: string, options: ImportOptions): Promise<string>;
  /** The design imported, as text, and what to call the change. */
  open(designText: string, label: string, result: ImportResult): void;
  status(line: string): void;
  log(line: string): void;
}

/**
 * A place from what the user typed: `46.2010, 6.1535`, or an openstreetmap.org link (`#map=17/46.2010/6.1535`, `?mlat=..&mlon=..`).
 * Null when it holds none.
 */
export function parsePlace(text: string): { lat: number; lon: number } | null {
  const t = text.trim();
  const map = /#map=\d+(?:\.\d+)?\/(-?\d+(?:\.\d+)?)\/(-?\d+(?:\.\d+)?)/.exec(t);
  if (map) return ok(Number(map[1]), Number(map[2]));
  const m = /mlat=(-?\d+(?:\.\d+)?).*?mlon=(-?\d+(?:\.\d+)?)/.exec(t);
  if (m) return ok(Number(m[1]), Number(m[2]));
  const pair = /^(-?\d+(?:\.\d+)?)\s*[,;\s]\s*(-?\d+(?:\.\d+)?)$/.exec(t);
  if (pair) return ok(Number(pair[1]), Number(pair[2]));
  return null;

  function ok(lat: number, lon: number) {
    return Math.abs(lat) <= 85 && Math.abs(lon) <= 180 ? { lat, lon } : null;
  }
}

/** A design's name from a place: osm-46.2010-6.1535. */
export function placeName(lat: number, lon: number): string {
  return `osm-${lat.toFixed(4)}-${lon.toFixed(4)}`;
}

/** The box's options for the importer. */
export function boxOptions(b: Bbox, name: string, buildings: boolean, paths: boolean): ImportOptions {
  return { bbox: [b.south, b.west, b.north, b.east], buildings, paths, name };
}

/** OSM data (Overpass JSON or a .osm file's XML) imported and opened: the step a dropped file and the dialog share. */
export async function importText(host: OsmDialogHost, osm: string, options: ImportOptions, from: string): Promise<boolean> {
  host.status(`Importing ${from} in RoadGen...`);
  const started = performance.now();
  const result = JSON.parse(await host.importOsm(osm, options)) as ImportResult;
  for (const w of result.warnings) host.log(`[osm] ${w.severity} ${w.path}: ${w.message}`);
  if (!result.ok || !result.design) {
    const first = result.warnings.find(w => w.severity === "error");
    host.status(`Could not import ${from}: ${first?.message ?? "no design"}`);
    return false;
  }
  const d = result.design as { roads?: unknown[] };
  host.log(`[osm] ${from}: ${d.roads?.length ?? 0} roads in ${((performance.now() - started) / 1000).toFixed(1)} s`);
  host.open(JSON.stringify(result.design), `Imported ${from} from OpenStreetMap`, result);
  return true;
}

/** True for text that looks like OSM data rather than a design: XML, or JSON with Overpass's `elements`. */
export function isOsmText(text: string): boolean {
  const head = text.slice(0, 4000).trimStart();
  return head.startsWith("<") || /"elements"\s*:/.test(head) && !/"schema"\s*:/.test(head);
}

let dialog: HTMLDialogElement | null = null;

/** The dialog, made on first use (its look comes from the page's own buttons and inputs). */
export function openOsmDialog(host: OsmDialogHost) {
  if (!dialog) dialog = make(host);
  dialog.showModal();
  dialog.querySelector<HTMLInputElement>("#osm-place")!.focus();
}

function make(host: OsmDialogHost): HTMLDialogElement {
  const d = document.createElement("dialog");
  d.id = "osm-dialog";
  d.className = "glass";
  d.setAttribute("aria-labelledby", "osm-title");
  d.innerHTML = `
    <form method="dialog">
      <h2 id="osm-title">Import from OpenStreetMap</h2>
      <label for="osm-place">Place: latitude, longitude, or an openstreetmap.org link</label>
      <input id="osm-place" type="text" placeholder="46.2010, 6.1535" autocomplete="off" required>
      <label for="osm-size">Size</label>
      <select id="osm-size">
        <option value="250">500 m square: a junction or two (fast)</option>
        <option value="500" selected>1 km square: a neighbourhood</option>
        <option value="1000">2 km square: a town centre (slow in the browser)</option>
      </select>
      <label class="check"><input id="osm-buildings" type="checkbox" checked> Buildings (as boxes)</label>
      <label class="check"><input id="osm-paths" type="checkbox"> Footways, paths and cycleways</label>
      <p class="osm-note">The roads keep the Swiss rules wherever the place is. Data from the Overpass API, fetched by this browser.</p>
      <p class="osm-note">Map data <a href="${OSM_COPYRIGHT_URL}" target="_blank" rel="noopener">${OSM_ATTRIBUTION}</a>, ODbL.</p>
      <p id="osm-error" class="osm-error" role="alert"></p>
      <div class="osm-buttons">
        <button value="cancel" formnovalidate>Cancel</button>
        <button id="osm-go" class="primary" value="import">Import</button>
      </div>
    </form>`;
  document.body.appendChild(d);
  const place = d.querySelector<HTMLInputElement>("#osm-place")!;
  const err = d.querySelector<HTMLParagraphElement>("#osm-error")!;
  const go = d.querySelector<HTMLButtonElement>("#osm-go")!;
  d.addEventListener("close", async () => {
    if (d.returnValue !== "import") return;
    const at = parsePlace(place.value);
    if (!at) return;
    const half = Number(d.querySelector<HTMLSelectElement>("#osm-size")!.value);
    const buildings = d.querySelector<HTMLInputElement>("#osm-buildings")!.checked;
    const paths = d.querySelector<HTMLInputElement>("#osm-paths")!.checked;
    const box = bboxAround(at.lat, at.lon, half);
    const name = placeName(at.lat, at.lon);
    host.status(`Fetching ${bboxText(box)} from Overpass...`);
    try {
      const osm = await fetchOverpass(box, { buildings, paths });
      host.log(`[osm] Overpass: ${(osm.length / 1024).toFixed(0)} KB for ${bboxText(box)}`);
      await importText(host, osm, boxOptions(box, name, buildings, paths), name);
    } catch (e) {
      host.status(`Could not import: ${(e as Error).message.split("\n")[0]}`);
      host.log(`[osm] ${(e as Error).message}`);
    }
  });
  place.addEventListener("input", () => { err.textContent = ""; });
  // a place that cannot be read keeps the dialog open with why
  go.addEventListener("click", e => {
    if (parsePlace(place.value)) { err.textContent = ""; return; }
    e.preventDefault();
    err.textContent = "Type a latitude and a longitude (46.2010, 6.1535) or paste an openstreetmap.org link.";
    place.focus();
  });
  return d;
}

/** The attribution line a page shows under an imported design: its source's text, linked; empty for a drawn design. */
export function attributionHtml(design: { source?: { attribution?: string; url?: string } } | null | undefined): string {
  const s = design?.source;
  if (!s?.attribution) return "";
  const esc = (v: string) => v.replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;" }[c]!));
  return s.url ? `<a href="${esc(s.url)}" target="_blank" rel="noopener">${esc(s.attribution)}</a>` : esc(s.attribution);
}
