// #2757: the frame rate of the editor while the traffic runs, in headless Edge: the signal test region built by the page itself, the
// traffic run on for --warm simulated minutes, then at three zooms (the whole design, 2 and 12 px per m at a lit junction) the
// frames and the simulation's share of the time, running and paused. Fails when a static picture is drawn again on every frame.
// The numbers depend on the machine's load: compare two sites one after the other.
//   node tools/traffic-web/editor-fps.mjs <editor page url> [out dir for pictures] [--warm N] [--ms N]
import { mkdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { launch, sleep } from "./cdp.mjs";

const argv = process.argv.slice(2);
const flag = (name, other) => { const i = argv.indexOf(name); return i >= 0 ? Number(argv[i + 1]) : other; };
const warm = flag("--warm", 1.5), ms = flag("--ms", 3000);
const [url, out] = argv.filter((a, i) => !a.startsWith("--") && !argv[i - 1]?.startsWith("--"));
if (!url) { console.error("usage: node editor-fps.mjs <url> [out dir] [--warm minutes] [--ms N]"); process.exit(1); }
const design = readFileSync(new URL("../RoadGen/Design/examples/signal-test-region.json", import.meta.url), "utf8");
const page = await launch();
let bad = 0;
try {
  await page.navigate(url + (url.includes("?") ? "&" : "?") + "new&nohint");
  await page.until("window.editor && editor.state === 'idle' || window.editor && editor.state === 'built'", "RoadGen", 120);
  await page.evaluate(`editor.open(${JSON.stringify(design)}), true`);
  const took = await page.until("editor.built && editor.state === 'built' && editor.design.roads.length > 100 && editor.traffic.simulation", "the build", 900);
  console.log(`[fps] built in ${took.toFixed(0)} s`);
  // in slices: one long evaluate would block the page past the protocol's patience
  for (let i = 0; i < warm * 6; i++) await page.evaluate("(() => { for (let i = 0; i < 100; i++) editor.traffic.simulation.step(); return true; })()");
  await page.evaluate(`window.measure = async ms => {
    const T = editor.traffic, advance = T.advance;
    let sim = 0;
    T.advance = function (x) { const a = performance.now(); advance.call(this, x); sim += performance.now() - a; };
    const gaps = [], from = await new Promise(requestAnimationFrame), drawn = editor.pictures ? editor.pictures() : 0;
    let last = from;
    while (last - from < ms) { const t = await new Promise(requestAnimationFrame); gaps.push(t - last); last = t; }
    delete T.advance;
    gaps.sort((a, b) => a - b);
    return { fps: +(1000 * gaps.length / (last - from)).toFixed(1), frames: gaps.length, p95: +gaps[Math.floor(gaps.length * 0.95)].toFixed(0),
      simMsPerS: +(1000 * sim / (last - from)).toFixed(0), pictures: editor.pictures ? editor.pictures() - drawn : -1, movers: T.simulation.cars.length };
  }, true`);
  const at = await page.evaluate("editor.built.region.signals[3].at");
  for (const [name, scale] of [["fit", 0], ["2pxm", 2], ["12pxm", 12]]) {
    await page.evaluate(scale ? `Object.assign(editor.view, { x: ${at[0]}, y: ${at[1]}, scale: ${scale} }), true` : "editor.fit(), true");
    for (const play of [true, false]) {
      await page.evaluate(`editor.setPlaying(${play}), true`);
      await sleep(400);
      const m = await page.evaluate(`measure(${ms})`);
      console.log(`[fps] ${name} ${play ? "running" : "paused"}: ${m.fps} fps (95% of frames under ${m.p95} ms), simulation ${m.simMsPerS} ms a second, ${m.movers} movers, static picture drawn ${m.pictures}x in ${m.frames} frames`);
      if (m.pictures > 1) { bad++; console.log("  FAIL the static picture is drawn again while the view stands still"); }
    }
    if (out) { mkdirSync(out, { recursive: true }); await page.shot(join(out, `fps-${name}.png`)); }
  }
} catch (e) { bad++; console.log(`  FAIL ${e.message}`); }
console.log(bad === 0 ? "[editor-fps] RESULT: ok" : `[editor-fps] RESULT: FAILED ${bad}`);
await page.close();
process.exit(bad === 0 ? 0 : 2);
