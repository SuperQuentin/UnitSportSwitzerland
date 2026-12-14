// #2097: release to result in the editor, in headless Edge: a design opened (the test region's example, or OSM fixtures through
// the editor's own import), then edits of nine kinds, three each spread over the design, each made as a release makes it
// (editor.apply) and timed until the worker's rebuild (#2077) of that very design is drawn. Then three edits in a burst (they must
// coalesce: at most two builds, the last of the newest design). Prints each edit and the median and maximum per kind and overall,
// and writes timing.json and two screenshots (a rebuild under way, only its tiles grey; and its result outlined) to OUT_DIR.
// #2150: each edit's preview too (release to the preview drawn, then release to the exact result), and a third screenshot: the
// preview drawn, hatched, while the exact rebuild runs.
//   node tools/traffic-web/editor-timing.mjs <editor page url> <out dir> [--per-kind=N] [example | <osm fixture .json> ...]
// (--per-kind: edits of each kind, 3 by default; a dense OSM square rebuilds in about a minute each.)
// Serve the AOT site first (tools/traffic-web/build.sh's OUT_DIR/site).
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { basename, join } from "node:path";
import { launch, sleep } from "./cdp.mjs";

const args = process.argv.slice(2);
const perKind = Number(args.find(a => a.startsWith("--per-kind="))?.split("=")[1] ?? 3);
const [url, out, ...sources] = args.filter(a => !a.startsWith("--"));
if (!url || !out) { console.error("usage: node editor-timing.mjs <url> <out dir> [example | fixture.json ...]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const page = await launch();
const { evaluate, until } = page;
let bad = 0;
const results = [];

// the page side: what each edit kind picks, from the design as it is now (roads only, spread by `k` of 3)
const PICK = `
window.__pick = (kind, k) => {
  const d = editor.design, ops = editor.ops;
  const roads = d.roads.filter(r => (r.kind ?? "road") === "road").sort((a, b) => a.id < b.id ? -1 : 1);
  const nodes = new Map();
  for (const r of roads) r.points.forEach((p, i) => { const key = p[0] + "," + p[1]; const n = nodes.get(key) ?? { p, roads: new Set(), end: false }; n.roads.add(r.id); if (i === 0 || i === r.points.length - 1) n.end = true; nodes.set(key, n); });
  const list = [...nodes.values()].sort((a, b) => a.p[0] - b.p[0] || a.p[1] - b.p[1]);
  const deadEnds = list.filter(n => n.roads.size === 1 && n.end && !ops.signalAt(d, n.p));
  const junctions = list.filter(n => n.roads.size >= 3 && n.end && !ops.signalAt(d, n.p));
  const long = roads.filter(r => { let s = 0; for (let i = 1; i < r.points.length; i++) s += Math.hypot(r.points[i][0] - r.points[i-1][0], r.points[i][1] - r.points[i-1][1]); return s > 60; });
  const at = a => a.length ? a[Math.min(a.length - 1, Math.floor(a.length * (k + 0.5) / ${perKind}))] : null;
  const len = r => { let s = 0; for (let i = 1; i < r.points.length; i++) s += Math.hypot(r.points[i][0] - r.points[i-1][0], r.points[i][1] - r.points[i-1][1]); return Math.round(s * 100) / 100; };
  switch (kind) {
    case "end moved": { const n = at(deadEnds); return n && { where: n.p, fn: dd => ops.moveNode(dd, n.p, [n.p[0] + 6, n.p[1] + 4]) }; }
    case "junction moved": { const n = at(junctions); return n && { where: n.p, fn: dd => ops.moveNode(dd, n.p, [n.p[0] + 2, n.p[1] - 1.5]) }; }
    case "lanes": { const r = at(long); return r && { where: r.points[0], fn: dd => { const x = dd.roads.find(q => q.id === r.id); const s = x.stretches?.[0]; if (s) s.lanes = (s.lanes ?? 2) + 1; else x.stretches = [{ from: 0, to: len(x), lanesForward: 2, lanesBackward: 1 }]; } }; }
    case "sidewalks": { const r = at(long); return r && { where: r.points[0], fn: dd => { const x = dd.roads.find(q => q.id === r.id); x.sidewalk = x.sidewalk === "both" ? "no" : "both"; } }; }
    case "road added": { const n = at(deadEnds); return n && { where: n.p, fn: dd => ops.addRoad(dd, [n.p, [n.p[0] + 35, n.p[1] + 35]]) }; }
    case "road removed": { const n = at(deadEnds); const r = n && roads.find(q => n.roads.has(q.id)); return r && { where: n.p, fn: dd => ops.deleteRoad(dd, r.id) }; }
    case "lights added": { const n = at(junctions); return n && { where: n.p, fn: dd => ops.toggleSignal(dd, n.p) }; }
    case "lights removed": { const s = at([...d.signals].sort((a, b) => a.id < b.id ? -1 : 1)); return s && { where: s.at, fn: dd => ops.toggleSignal(dd, s.at) }; }
    case "crossing added": { const r = at(long); return r && { where: r.points[0], fn: dd => ops.toggleCrossing(dd, r.id, r.points[r.points.length - 1]) }; }
  }
  return null;
};`;
const KINDS = ["end moved", "junction moved", "lanes", "sidewalks", "road added", "road removed", "lights added", "lights removed", "crossing added"];

const settled = "editor.built && !editor.running && editor.state === 'built'";
const median = a => { const s = [...a].sort((x, y) => x - y); return s.length ? (s.length % 2 ? s[s.length >> 1] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2) : NaN; };

try {
  await page.navigate(url + (url.includes("?") ? "&" : "?") + "new");
  await until("window.editor && editor.state !== 'starting'", "the worker's runtime", 120);
  await evaluate(PICK + "; true");
  for (const source of sources.length ? sources : ["example"]) {
    const name = source === "example" ? "test region (example)" : basename(source, ".json");
    const n0 = await evaluate("editor.timings.length");
    const opened = Date.now();
    if (source === "example") await evaluate("fetch('design.json').then(r => r.text()).then(t => (editor.open(t), true))");
    else await evaluate(`(editor.open(${JSON.stringify(readFileSync(source, "utf8"))}), true)`);
    await until(`editor.timings.length > ${n0} && ${settled}`, `the first build of ${name}`, 900);
    const first = await evaluate("editor.timings.at(-1)");
    const size = await evaluate("({ roads: editor.design.roads.length, signals: editor.design.signals.length, tiles: editor.design.area.tilesE * editor.design.area.tilesN })");
    console.log(`\n[timing] ${name}: ${size.roads} roads, ${size.signals} lit junctions, a ${size.tiles}-tile area; opened and built whole in ${((Date.now() - opened) / 1000).toFixed(1)} s (${first.mode}, RoadGen ${first.roadgenMs} ms)`);
    const edits = [];
    for (const kind of KINDS) for (let k = 0; k < perKind; k++) {
      const pick = await evaluate(`(() => { const p = __pick(${JSON.stringify(kind)}, ${k}); if (!p) return null; window.__fn = p.fn; return p.where; })()`);
      if (!pick) { console.log(`  ${kind} #${k + 1}: nothing to edit`); continue; }
      const before = await evaluate("editor.timings.length");
      const text0 = await evaluate("editor.text");
      await evaluate(`editor.apply(${JSON.stringify(`${kind} (timing)`)}, window.__fn), true`);
      if (await evaluate("editor.text") === text0) { console.log(`  ${kind} #${k + 1}: the edit changed nothing`); continue; }
      await until(`editor.timings.length > ${before} && ${settled}`, `the rebuild after ${kind}`, 600);
      const t = await evaluate("editor.timings.at(-1)");
      const errors = await evaluate("(editor.errors ?? []).filter(e => e.severity === 'error').length");
      edits.push({ kind, ...t, where: pick, errors });
      const ph = Object.entries(t.phases ?? {}).map(([n, v]) => `${n} ${Math.round(v)}`).join(", ");
      const pre = t.previewMs !== undefined ? `preview ${String(t.previewMs).padStart(6)} ms (RoadGen ${t.previewRoadgenMs} ms), ` : "no preview, ";
      console.log(`  ${kind.padEnd(15)} #${k + 1} at (${pick.map(v => Math.round(v)).join(", ")}): ${pre}${String(t.ms).padStart(6)} ms release to result ` +
        `(check ${t.checkedMs}, worker ${t.arrivedMs}, page ${t.pageMs}, queued ${t.queuedMs}); RoadGen ${t.roadgenMs} ms [${ph}], export ${t.exportMs} ms; ` +
        `${t.mode}, ${t.tiles} tiles${t.missed ? ` (${t.missed} outside the grey)` : ""}, reach ${t.reach} and context ${t.context} of ${t.roads} roads`);
      if (t.mode !== "rebuild" && t.mode !== "same") { console.log(`    FAIL expected a rebuild, got ${t.mode}`); bad++; }
    }
    // a burst: three edits without waiting; they coalesce
    const before = await evaluate("editor.timings.length");
    for (let k = 0; k < 3; k++) {
      await evaluate(`(() => { const p = __pick("sidewalks", ${k}); if (p) editor.apply("burst", p.fn); return true; })()`);
      await sleep(30);
    }
    await until(settled, "the burst's builds", 600);
    const builds = (await evaluate("editor.timings.length")) - before;
    const last = await evaluate("window.lastBuild.text === editor.text");
    console.log(`  burst of 3 edits: ${builds} build(s), the last of the newest design: ${last}`);
    if (builds > 2 || !last) { console.log("    FAIL the burst did not coalesce"); bad++; }

    const ms = edits.map(e => e.ms), rg = edits.map(e => e.roadgenMs);
    const pv = edits.filter(e => e.previewMs !== undefined).map(e => e.previewMs);
    console.log(`[timing] ${name}: ${pv.length} of ${edits.length} edits previewed, release to preview median ${median(pv)} ms, max ${pv.length ? Math.max(...pv) : NaN} ms`);
    const missed = edits.filter(e => e.missed > 0).length;
    const byKind = KINDS.map(kind => {
      const of = edits.filter(e => e.kind === kind), m = of.map(e => e.ms), p = of.filter(e => e.previewMs !== undefined).map(e => e.previewMs);
      return { kind, n: m.length, median: median(m), max: Math.max(...m), previewMedian: median(p), previewMax: p.length ? Math.max(...p) : NaN };
    });
    console.log(`[timing] ${name}: ${edits.length} edits, release to result median ${median(ms)} ms, max ${Math.max(...ms)} ms ` +
      `(RoadGen alone median ${median(rg)} ms, max ${Math.max(...rg)} ms); the first build ${first.ms} ms; ` +
      `${missed} edit(s) rebuilt a tile outside the grey; page overhead median ${median(edits.map(e => e.ms - e.roadgenMs - e.exportMs))} ms`);
    for (const r of byKind) if (r.n) console.log(`    ${r.kind.padEnd(15)} preview median ${String(r.previewMedian).padStart(6)} ms, max ${String(r.previewMax).padStart(6)} ms; ` +
      `exact median ${String(r.median).padStart(6)} ms, max ${String(r.max).padStart(6)} ms (${r.n})`);
    results.push({ name, size, first, edits, byKind, burst: { builds, last } });
  }

  // pictures: a rebuild under way on the last design (only its tiles grey), then its result outlined
  const pick = await evaluate(`(() => { const p = __pick("lanes", 1); if (!p) return null; window.__fn = p.fn; return p.where; })()`);
  if (pick) {
    await evaluate(`Object.assign(editor.view, { x: ${pick[0]}, y: ${pick[1]}, scale: 0.35 }), true`);
    await sleep(600);
    const n = await evaluate("editor.timings.length");
    await evaluate(`editor.apply("lanes (picture)", window.__fn), true`);
    await sleep(120);
    await page.shot(join(out, "rebuild-stale.png"));
    // the preview drawn, hatched, while the exact rebuild runs (#2150): taken if it lands before the exact result
    if (await until(`editor.preview !== null || editor.timings.length > ${n}`, "the pictured preview", 600).then(() => evaluate("editor.preview !== null"))) {
      await sleep(150);
      await page.shot(join(out, "rebuild-preview.png"));
    }
    await until(`editor.timings.length > ${n} && ${settled}`, "the pictured rebuild", 600);
    await sleep(250);
    await page.shot(join(out, "rebuild-result.png"));
  }
} catch (e) {
  console.log(`  FAIL ${e.message}`);
  bad++;
  await page.shot(join(out, "failed.png")).catch(() => { });
  console.log(await evaluate("document.getElementById('log').textContent").catch(() => ""));
}
writeFileSync(join(out, "timing.json"), JSON.stringify(results, null, 2));
console.log(bad === 0 ? "[editor-timing] RESULT: ok" : `[editor-timing] RESULT: FAILED ${bad}`);
await page.close();
process.exit(bad === 0 ? 0 : 2);
