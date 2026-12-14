// #2181: a bus lane in the editor, in a real browser, headless (cdp.mjs): the example (tools/RoadGen/Design/examples/bus-lane.json:
// a bus lane each way at the kerb of a road at lights) is opened and built by RoadGen in the worker; its export's streets must hold
// the bus lanes as given, and its lane graph bus lanes and bus endpoints. The panel lists the strips with the bus lanes, a strip is
// turned into a bus lane through its kind menu (it takes the side's way), undone; then the traffic runs with buses in it: buses
// start and arrive, no two bodies overlap, none runs a red. Screenshots to OUT_DIR: the panel (panel.png), the junction with its
// traffic (junction.png) and a bus close up (bus.png).
//   node tools/traffic-web/bus-browser.mjs <editor page url> <out dir> [timeout s] [--minutes N]
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { launch, sleep } from "./cdp.mjs";

const args = process.argv.slice(2);
const minutes = args.includes("--minutes") ? Number(args[args.indexOf("--minutes") + 1]) : 4;
const [url, out, timeoutS = "600"] = args.filter((a, i) => !a.startsWith("--") && args[i - 1] !== "--minutes");
if (!url || !out) { console.error("usage: node bus-browser.mjs <url> <out dir> [timeout s] [--minutes N]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const example = readFileSync(fileURLToPath(new URL("../RoadGen/Design/examples/bus-lane.json", import.meta.url)), "utf8");
const page = await launch({ width: 1600, height: 1300 });
const { send, evaluate } = page;
const until = (expr, what, s = Number(timeoutS)) => page.until(expr, what, s);
const rect = sel => evaluate(`(() => { const b = document.querySelector(${JSON.stringify(sel)}); if (!b) return null; b.scrollIntoView({ block: "center" }); const r = b.getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; })()`);
const shot = name => page.shot(join(out, name));
const shotOf = async (sel, name, margin = 8) => {
  const r = await rect(sel);
  if (!r) throw new Error(`no ${sel}`);
  await sleep(150);
  const s = await send("Page.captureScreenshot", { format: "png", clip: { x: Math.max(0, r[0] - margin), y: Math.max(0, r[1] - margin), width: r[2] + 2 * margin, height: r[3] + 2 * margin, scale: 1 } });
  writeFileSync(join(out, name), Buffer.from(s.result.data, "base64"));
};
const built = what => until("editor.built && editor.state === 'built'", what);
// the traffic's state: clock, buses and every mover, red runs, overlapping bodies (sim-check's separating-axis test, shrunk 5 %)
const SAMPLE = `(() => {
  const sim = editor.traffic.simulation;
  if (!sim) return null;
  const bodies = sim.cars.map(c => sim.body(c)).map(b => { const c = b.corners.slice();
    for (let i = 0; i < 4; i++) { c[i * 2] += (b.x - c[i * 2]) * 0.05; c[i * 2 + 1] += (b.y - c[i * 2 + 1]) * 0.05; } return { x: b.x, y: b.y, c }; });
  const sep = (a, b) => { for (const poly of [a, b]) for (let i = 0; i < 4; i++) { const j = (i + 1) % 4, nx = -(poly[j * 2 + 1] - poly[i * 2 + 1]), ny = poly[j * 2] - poly[i * 2];
    let amin = Infinity, amax = -Infinity, bmin = Infinity, bmax = -Infinity;
    for (let k = 0; k < 4; k++) { const p = a[k * 2] * nx + a[k * 2 + 1] * ny; amin = Math.min(amin, p); amax = Math.max(amax, p); }
    for (let k = 0; k < 4; k++) { const p = b[k * 2] * nx + b[k * 2 + 1] * ny; bmin = Math.min(bmin, p); bmax = Math.max(bmax, p); }
    if (amax < bmin || bmax < amin) return true; } return false; };
  let overlaps = 0;
  for (let i = 0; i < bodies.length; i++) for (let j = i + 1; j < bodies.length; j++)
    if (sim.cars[i].mode !== 4 && sim.cars[j].mode !== 4 && Math.hypot(bodies[i].x - bodies[j].x, bodies[i].y - bodies[j].y) < 14 && !sep(bodies[i].c, bodies[j].c)) overlaps++;
  const st = sim.stats;
  return { t: sim.t, buses: sim.cars.filter(c => c.mode === 16).length, busesMade: st.made[16] ?? 0, busesDone: st.done[16] ?? 0,
    movers: sim.cars.length, redRuns: st.redRuns.length, overlaps, busGenerators: sim.graph.generators.filter(g => g.mode === 16).length };
})()`;

let bad = 0;
const ok = (cond, what) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };

try {
  await send("Page.navigate", { url: url + (url.includes("?") ? "&" : "?") + "new&nohint" });
  await until("window.editor && editor.state !== 'starting'", "the worker's runtime");
  await evaluate(`editor.open(${JSON.stringify(example)}), true`);
  await built("RoadGen's build of the bus lane example");
  ok((await evaluate("editor.errors.filter(e => e.severity === 'error').length")) === 0, "the bus lane example has no design errors");
  const streets = await evaluate(`window.lastBuild.region.transitions.filter(t => t.stations.length === 2 && t.stations[1] > 50)
    .map(t => t.strips.map(s => s.kind + " " + s.widths[0]).join(", "))`);
  const busStreet = "sidewalk 2, busLane 3.25, carLane 3, carLane 3, carLane 3, carLane 3, busLane 3.25, sidewalk 2";
  ok(streets.filter(s => s === busStreet).length === 2, `the export's bus streets hold the strips as given (${busStreet})`);
  const graph = await evaluate(`(() => { const g = window.lastBuild.region.laneGraph; return { bus: g.modes.bus,
    busLanes: g.lanes.filter(l => l.kind === "busLane").length, busPaths: g.lanes.filter(l => l.kind === "path" && l.modes === 16).length,
    busEndpoints: window.lastBuild.region.endpoints.filter(e => e.mode === "bus").length } })()`);
  ok(graph.bus === 16 && graph.busLanes > 0 && graph.busPaths >= 2 && graph.busEndpoints === 2,
    `the lane graph has bus lanes, bus paths through the core and bus endpoints (${JSON.stringify(graph)})`);

  // the panel: the bus street's strips, the bus lanes in the section and in the rows
  await evaluate(`editor.select({ kind: "road", id: "A1" }); Object.assign(editor.view, { x: 470, y: 600, scale: 9 }), true`);
  await sleep(400);
  ok(await evaluate("document.querySelectorAll('.srow').length === 8 && document.querySelectorAll('.section.edit .strip.busLane').length === 2"),
    "the panel shows the eight strips, the two bus lanes drawn in the section");
  ok(await evaluate(`[...document.querySelectorAll('select[data-sk]')].filter(s => s.value === 'busLane').length === 2`), "both rows read Bus lane");
  await shotOf("#side", "panel.png", 0);

  // a lane turned into a bus lane through its kind menu (the strip right of the middle: forward), then undone
  await evaluate(`(() => { const s = document.querySelector('select[data-sk="5"]'); s.value = 'busLane'; s.dispatchEvent(new Event('change')); })()`);
  await sleep(200);
  const strip = await evaluate("JSON.stringify(editor.design.roads.find(r => r.id === 'A1').profile[5])");
  ok(/"kind":"busLane"/.test(strip) && /"travel":"forward"/.test(strip) && !/"turn"/.test(strip), `a lane made a bus lane keeps its way, loses its arrows (${strip})`);
  await evaluate("editor.undo(), true");
  await until("editor.design.roads.find(r => r.id === 'A1').profile[5].kind === 'lane'", "the undo", 30);
  await built("the build after the undo");

  // the traffic with its buses
  await evaluate(`editor.select(null); Object.assign(editor.view, { x: 500, y: 600, scale: 5 }), true`);
  const t0 = (await evaluate(SAMPLE))?.t ?? 0;
  await evaluate("editor.setSpeed(10), true");
  let last = null, overlaps = 0, mostBuses = 0;
  const started = Date.now();
  while (Date.now() - started < Number(timeoutS) * 1000) {
    last = await evaluate(SAMPLE);
    if (!last) throw new Error("no traffic simulation in the page");
    overlaps += last.overlaps; mostBuses = Math.max(mostBuses, last.buses);
    if (last.t >= t0 + minutes * 60) break;
    await sleep(250);
  }
  console.log(`[bus] traffic after ${((last.t - t0) / 60).toFixed(1)} min: ${last.busGenerators} bus generators, ${last.busesMade} buses started, ` +
    `${last.busesDone} arrived (at most ${mostBuses} at once), ${last.movers} movers, ${last.redRuns} red runs, ${overlaps} overlapping pairs`);
  ok(last.busesMade > 0 && last.busesDone > 0, "buses start and arrive");
  ok(overlaps === 0, "no two bodies overlap");
  ok(last.redRuns === 0, "nobody runs a red light");
  // a picture with a bus in it: run on until one is near the junction, then pause and shoot
  await evaluate("editor.setSpeed(1), true");
  await until(`(() => { const s = editor.traffic.simulation; return s.cars.some(c => c.mode === 16 && Math.abs(s.body(c).x - 500) < 60 && Math.abs(s.body(c).y - 600) < 20); })()`, "a bus near the junction", 300);
  const bus = await evaluate(`(() => { const s = editor.traffic.simulation; const c = s.cars.find(c => c.mode === 16 && Math.abs(s.body(c).x - 500) < 60 && Math.abs(s.body(c).y - 600) < 20); const b = s.body(c); return [b.x, b.y]; })()`);
  await evaluate("editor.setSpeed(0), true");
  await evaluate(`Object.assign(editor.view, { x: 500, y: 600, scale: 5 }), true`);
  await sleep(800);
  await shot("junction.png");
  await evaluate(`Object.assign(editor.view, { x: ${bus[0]}, y: ${bus[1]}, scale: 18 }), true`);
  await sleep(800);
  await shot("bus.png");
} catch (e) {
  bad++;
  console.log(`  FAIL ${e.message}`);
  await shot("failed.png").catch(() => { });
} finally {
  await page.close();
}
console.log(bad === 0 ? "[bus] RESULT: ok" : `[bus] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
