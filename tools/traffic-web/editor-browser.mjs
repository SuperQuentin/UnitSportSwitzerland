// #2086, #2109: the editor in a real browser, headless (Edge or Chrome over the DevTools protocol, no npm package), driven by mouse
// and key events as a person would: from an empty design (the first-run hint showing) it draws a crossroads (two roads across each
// other), puts lights on the junction, maps turn arrows on one arm, waits for RoadGen to build it in the worker, then runs the
// traffic on it for --minutes simulated minutes at 10x: cars must flow (start and arrive), no two overlap (their bodies, sampled),
// none crosses a stop line on red. Then it drags an arm's end (a live rebuild) and checks the traffic goes on: the same clock, cars
// carried, flowing again, still no overlap or red run. Then it saves the .json (a download), reloads the page (the autosave) and
// starts from Geneva Rive (an OSM fixture with lights) through the Start from menu: imported, built, traffic on it for a minute.
// Screenshots of each step go to OUT_DIR; --gif also keeps frames of the whole flow in OUT_DIR/frames (ffmpeg makes the GIF).
//   node tools/traffic-web/editor-browser.mjs <editor page url> <out dir> [timeout s] [--minutes N] [--gif]
// Serve the site first (tools/traffic-web/build.sh's OUT_DIR/site). BROWSER=<path> picks the browser.
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { launch, sleep } from "./cdp.mjs";

const argv = process.argv.slice(2);
const flag = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
const minutes = Number(flag("--minutes") ?? 3), gif = argv.includes("--gif");
const [url, out, timeoutS = "600"] = argv.filter((a, i) => !a.startsWith("--") && argv[i - 1] !== "--minutes");
if (!url || !out) { console.error("usage: node editor-browser.mjs <url> <out dir> [timeout s]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const downloads = join(out, "downloads");
mkdirSync(downloads, { recursive: true });
const page = await launch({ downloads });
const { send, evaluate } = page;
const until = (expr, what, s = Number(timeoutS)) => page.until(expr, what, s);
const mouse = async (type, x, y, clickCount = 1) =>
  send("Input.dispatchMouseEvent", { type, x, y, button: type === "mouseMoved" ? "none" : "left", buttons: type === "mousePressed" ? 1 : 0, clickCount });
const click = async (x, y) => { await mouse("mouseMoved", x, y); await mouse("mousePressed", x, y); await mouse("mouseReleased", x, y); await sleep(60); };
const key = async (k, code = k, vk = 0, text) => {
  await send("Input.dispatchKeyEvent", { type: "keyDown", key: k, code, windowsVirtualKeyCode: vk, text });
  await send("Input.dispatchKeyEvent", { type: "keyUp", key: k, code, windowsVirtualKeyCode: vk });
  await sleep(60);
};
/** A plan point to page pixels. */
const at = async (e, n) => evaluate(`editor.toScreen([${e}, ${n}])`);
const clickAt = async (e, n) => { const [x, y] = await at(e, n); await click(x, y); };
const clickSel = async sel => {
  const r = await evaluate(`(() => { const b = document.querySelector(${JSON.stringify(sel)}); if (!b) return null; b.scrollIntoView({ block: "center" }); const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; })()`);
  if (!r) throw new Error(`no ${sel}`);
  await click(r[0], r[1]);
};
const shot = name => page.shot(join(out, name));
// frames for a GIF of the flow (--gif): numbered screenshots, at the moments the flow passes and every 120 ms of traffic
let frameNo = 0;
const frame = async () => {
  if (!gif) return;
  mkdirSync(join(out, "frames"), { recursive: true });
  const s = await send("Page.captureScreenshot", { format: "png" });
  writeFileSync(join(out, "frames", `${String(frameNo++).padStart(4, "0")}.png`), Buffer.from(s.result.data, "base64"));
};

// the traffic's state, sampled in the page: its clock, cars, counts, red runs and the car pairs whose bodies overlap (shrunk 10 cm
// all round: touching is not overlapping; the separating-axis test of sim-check.ts on the page's own simulation)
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
    if (Math.hypot(bodies[i].x - bodies[j].x, bodies[i].y - bodies[j].y) < 6 && !sep(bodies[i].c, bodies[j].c)) overlaps++;
  const st = sim.stats;
  return { t: sim.t, cars: sim.cars.length, spawned: st.spawned, arrived: st.arrived, redRuns: st.redRuns.length, overlaps,
    generators: sim.graph.generators.length };
})()`;
/** Runs the traffic until its clock passes `untilT` (s), sampling every 250 ms; returns the last sample, the most cars and the overlaps. */
const runTraffic = async untilT => {
  let last = null, most = 0, overlaps = 0, samples = 0;
  const t0 = Date.now();
  while (Date.now() - t0 < Number(timeoutS) * 1000) {
    last = await evaluate(SAMPLE);
    if (!last) throw new Error("no traffic simulation in the page");
    samples++; most = Math.max(most, last.cars); overlaps += last.overlaps;
    if (last.t >= untilT) break;
    await sleep(250);
  }
  return { ...last, most, overlaps, samples };
};

let bad = 0;
const ok = (cond, what) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };

try {
  await send("Page.navigate", { url: url + (url.includes("?") ? "&" : "?") + "new" });
  const up = await until("window.editor && editor.state !== 'starting'", "the worker's runtime");
  console.log(`[browser] RoadGen ready after ${up.toFixed(1)} s (state ${await evaluate("editor.state")})`);
  ok(await evaluate("!document.getElementById('hint').hidden"), "the first-run hint shows on an empty design");
  await evaluate("Object.assign(editor.view, { x: 560, y: 500, scale: 1.6 }), true");
  await frame();

  // draw: R, then the west-east road with a click per point and Enter, then the south-north one across it
  await key("r", "KeyR", 82, "r");
  await clickAt(300, 500); await frame(); await clickAt(500, 500); await frame(); await clickAt(700, 500); await frame();
  await key("Enter", "Enter", 13, "\r");
  await clickAt(500, 300); await frame(); await clickAt(500, 420); await frame();
  const [mx, my] = await at(500, 640);
  await mouse("mouseMoved", mx, my);
  await sleep(300);
  await shot("1-drawing.png");
  await frame();
  await clickAt(500, 700);
  await key("Enter", "Enter", 13, "\r");
  await key("v", "KeyV", 86, "v");
  const arms = await evaluate("editor.design.roads.filter(r => r.points.some(p => p[0] === 500 && p[1] === 500)).length");
  ok(arms === 4, `two roads drawn across each other: four arms at the junction (${arms}; roads ${await evaluate("editor.design.roads.map(r => r.id).join(', ')")})`);

  // lights: select the junction, then the panel's toggle
  await clickAt(500, 500);
  ok((await evaluate("JSON.stringify(editor.selection)")).includes('"node"'), "a click on the junction selects it");
  await clickSel("button[data-t=signal]");
  ok(await evaluate("editor.signalAt([500, 500])"), "lights on the junction from the panel");
  await frame();
  await sleep(500);   // the hint follows twice a second (the build of the roads alone may have ticked "build" already)
  const ticked = await evaluate("[...document.querySelectorAll('#hint li.done')].map(l => l.dataset.step).join()");
  ok(/draw/.test(ticked) && /lights/.test(ticked) && !/play/.test(ticked), `the hint ticks drawing and lights off (${ticked})`);

  // the west arm's cross section: a stretch near the junction with a left pocket, arrows L | T+R forward
  await clickAt(380, 500);
  ok((await evaluate("JSON.stringify(editor.selection)")).includes('"road"'), "a click on a road selects it");
  const west = await evaluate("editor.selection.id");
  await clickSel("button[data-act=add-stretch]");
  await evaluate(`(() => { const i = document.querySelector('input[data-num=from]'); i.value = '120'; i.dispatchEvent(new Event('change')); })()`);
  await clickSel('button[data-step=lanesForward][data-d="1"]');
  await clickSel('button[data-turn=Forward][data-lane="0"][data-a=left]');
  await clickSel('button[data-turn=Forward][data-lane="1"][data-a=through]');
  await clickSel('button[data-turn=Forward][data-lane="1"][data-a=right]');
  const st = await evaluate(`JSON.stringify(editor.design.roads.find(r => r.id === ${JSON.stringify(west)}).stretches)`);
  ok(/"lanesForward":2/.test(st) && /"turnForward":\[\["left"\],\["through","right"\]\]/.test(st), `the stretch on ${west}: ${st}`);
  await sleep(300);
  await shot("2-cross-section.png");
  await frame();

  // RoadGen: the build of this very design, with the lit junction in it
  const took = await until("editor.built && editor.state === 'built'", "RoadGen's build");
  const region = await evaluate("(() => { const r = window.lastBuild.region; return { signals: r.signals.length, arms: r.signals[0]?.arms.length, paths: r.junctionPaths.length, groups: r.signals[0]?.groups.length }; })()");
  console.log(`[browser] built ${took.toFixed(1)} s after the last edit: ${JSON.stringify(region)}; ${await evaluate("document.getElementById('status').textContent")}`);
  ok(region.signals === 1 && region.arms === 4 && region.groups > 0, "the build has the lit junction with four arms and its signal groups");
  ok((await evaluate("editor.errors.filter(e => e.severity === 'error').length")) === 0, "no design errors");
  await evaluate("editor.select(null); Object.assign(editor.view, { x: 500, y: 500, scale: 3.2 }), true");
  await sleep(800);
  await shot("3-built.png");
  await frame();

  // the traffic on it (#2109): cars flow for --minutes at 10x, no overlap, no red run
  ok(await evaluate("!document.getElementById('trafficrow').hidden"), "the traffic controls show once built");
  const t0 = (await evaluate(SAMPLE))?.t ?? 0;
  if (gif) {
    // the first seconds at 2x, a frame each 120 ms of real time, for the GIF
    await evaluate("editor.setSpeed(2), true");
    for (let i = 0; i < 70; i++) { await frame(); await sleep(120); }
  }
  await evaluate("editor.setSpeed(10), true");
  const a = await runTraffic(t0 + minutes * 60);
  console.log(`[browser] traffic: ${a.generators} generators; after ${((a.t - t0) / 60).toFixed(1)} min ${a.cars} cars driving (at most ${a.most}), ` +
    `${a.spawned} started, ${a.arrived} arrived, ${a.redRuns} red runs, ${a.overlaps} overlapping pairs over ${a.samples} samples`);
  ok(a.generators > 0 && a.spawned > 0 && a.arrived > 0, "cars start and arrive");
  ok(a.overlaps === 0, "no two cars overlap");
  ok(a.redRuns === 0, "no car runs a red light");
  ok(await evaluate("[...document.querySelectorAll('#hint li.done')].length === 4"), "the hint ticks all four steps off");
  await evaluate("editor.setSpeed(1), true");
  await sleep(500);
  await shot("4-traffic.png");
  await frame();
  await clickSel("#hint-close");
  ok(await evaluate("document.getElementById('hint').hidden"), "Got it closes the hint");

  // a live rebuild while the cars run: the south arm's end dragged; the traffic goes on, carried
  const before = await evaluate(SAMPLE), rebuilds = await evaluate("editor.timings.length");
  await key("v", "KeyV", 86, "v");
  await evaluate("Object.assign(editor.view, { x: 560, y: 500, scale: 1.6 }), true");
  await sleep(200);
  const [ex, ey] = await at(500, 300), [tx, ty] = await at(515, 290);
  await mouse("mouseMoved", ex, ey); await mouse("mousePressed", ex, ey);
  for (let i = 1; i <= 6; i++) await mouse("mouseMoved", ex + (tx - ex) * i / 6, ey + (ty - ey) * i / 6);
  await mouse("mouseReleased", tx, ty);
  await until(`editor.timings.length > ${rebuilds} && editor.built && !editor.running && editor.state === 'built'`, "the rebuild after the drag");
  const carried = await evaluate("editor.trafficLog.at(-1)");
  const mode = await evaluate("editor.timings.at(-1).mode");
  const after = await evaluate(SAMPLE);
  console.log(`[browser] the drag rebuilt (${mode}): ${carried ? `${carried.kept} cars kept, ${carried.dropped} dropped ${JSON.stringify(carried.why)}` : "no carry"}; ` +
    `the clock ${before.t.toFixed(1)} s before, ${after.t.toFixed(1)} s after`);
  ok(mode === "rebuild" && !!carried && carried.kept > 0, "the rebuild carries cars over");
  ok(after.t >= before.t, "the traffic's clock goes on across the rebuild");
  await evaluate("editor.setSpeed(10), true");
  const b = await runTraffic(after.t + 120);
  console.log(`[browser] two minutes after the rebuild: ${b.cars} cars, ${b.arrived - before.arrived} more arrived, ${b.redRuns} red runs, ${b.overlaps} overlapping pairs over ${b.samples} samples`);
  ok(b.arrived > before.arrived && b.spawned > before.spawned, "cars keep starting and arriving after the rebuild");
  ok(b.overlaps === 0 && b.redRuns === 0, "and still no overlap or red run");
  await evaluate("editor.setSpeed(1), true");

  // save (a download) and reload (the autosave)
  const text = await evaluate("editor.text");
  await clickSel("#save");
  const file = join(downloads, "my-design.json");
  for (let i = 0; i < 40 && !existsSync(file); i++) await sleep(250);
  ok(existsSync(file) && readFileSync(file, "utf8").trim() === text, `Save wrote ${file}, the design's text`);
  await send("Page.navigate", { url });
  await until("window.editor && editor.text && editor.design.roads.length > 0", "the page after the reload");
  ok(await evaluate("editor.text") === text, "the reloaded page has the design back (the autosave)");
  await until("editor.built && editor.state === 'built'", "the rebuild after the reload");
  ok(await evaluate("window.lastBuild.region.signals.length") === 1, "and builds it again");

  // a starting point one click away (#2109): Start from > Geneva Rive (an OSM fixture with lights), imported, built whole, traffic
  await clickSel("#starts");
  ok(await evaluate("!document.getElementById('startmenu').hidden"), "Start from opens its menu");
  // #2760: what the build's bar shows while it builds: read live, so a bar told only at the end would show nothing
  await evaluate(`(() => { const p = document.getElementById("progress"); window.barSeen = [];
    new MutationObserver(() => { if (!p.hidden) barSeen.push([p.querySelector("progress").value, p.querySelector("span").textContent]); })
      .observe(p, { subtree: true, childList: true, characterData: true, attributes: true }); })()`);
  await clickSel('#startmenu button[data-fixture="geneva-rive"]');
  await until("barSeen.some(b => b[0] > 0.2)", "the build's bar");
  await shot("5-progress.png");
  const imported = await until("editor.design.roads.length > 100 && editor.built && !editor.running && editor.state === 'built'", "the Geneva fixture's build");
  await evaluate("editor.setSpeed(10), true");
  const g0 = await evaluate(SAMPLE);
  const osm = g0 ? await runTraffic(g0.t + 60) : null;
  console.log(`[browser] Geneva Rive from Start from: ${await evaluate("editor.design.roads.length")} roads, built ${imported.toFixed(1)} s after the click; ` +
    (osm ? `${osm.generators} generators, after a minute ${osm.cars} cars, ${osm.spawned} started, ${osm.arrived} arrived, ${osm.redRuns} red runs, ${osm.overlaps} overlapping pairs` : "no traffic"));
  const bar = await evaluate("({ seen: barSeen, hidden: document.getElementById('progress').hidden })");
  const stages = new Set(bar.seen.map(b => b[1].split(":")[0]));
  console.log(`[browser] the bar: ${bar.seen.length} changes, ${stages.size} stages (${[...stages].join(", ")}), up to ${bar.seen.at(-1)?.[1]}`);
  ok(stages.size >= 5 && bar.seen.every((b, i) => i === 0 || b[0] >= bar.seen[i - 1][0]), "the bar names the build's stages and never goes back");
  ok(bar.hidden, "and is gone once built");
  ok(await evaluate("!document.getElementById('attribution').hidden"), "the OSM place shows its map data credit");
  ok(!!osm && osm.generators > 0 && osm.spawned > 0, "and traffic runs on it");
  // undo takes the last edit back
  await key("z", "KeyZ", 90, "z");
} catch (e) {
  console.log(`  FAIL ${e.message}`);
  bad++;
  await shot("failed.png").catch(() => { });
  console.log(await evaluate("document.getElementById('log').textContent").catch(() => ""));
}
console.log(bad === 0 ? "[editor-browser] RESULT: ok" : `[editor-browser] RESULT: FAILED ${bad}`);
await page.close();
process.exit(bad === 0 ? 0 : 2);
