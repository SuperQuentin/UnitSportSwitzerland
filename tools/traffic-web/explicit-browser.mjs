// #2113: explicit cross sections in the editor, in a real browser, headless (cdp.mjs): the example with explicit profiles
// (tools/RoadGen/Design/examples/explicit-sections.json: a 3.0 + 3.25 m two-lane road with a 1.5 m bike lane and 2 m sidewalks, an
// asymmetric one with parking, both across a road the rules size) is opened and built by RoadGen in the worker; its export's street
// sections must hold the strips as given. Then, through the panel as a person would: a strip resized by dragging its grip in the
// section drawing (the design and the next build take the new width), a lane made too narrow by typing (its row marked, the error
// named by its path, undone), a road of the rules switched to explicit strips and reset back to the rules. Screenshots to OUT_DIR:
// the panel (panel.png) and the built junctions (junction.png, parking.png).
//   node tools/traffic-web/explicit-browser.mjs <editor page url> <out dir> [timeout s]
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { launch, sleep } from "./cdp.mjs";

const [url, out, timeoutS = "600"] = process.argv.slice(2);
if (!url || !out) { console.error("usage: node explicit-browser.mjs <url> <out dir> [timeout s]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const example = readFileSync(fileURLToPath(new URL("../RoadGen/Design/examples/explicit-sections.json", import.meta.url)), "utf8");
const page = await launch({ width: 1600, height: 1500 });   // tall: the panel's cross section whole in its shot
const { send, evaluate } = page;
const until = (expr, what, s = Number(timeoutS)) => page.until(expr, what, s);
const mouse = (type, x, y) => send("Input.dispatchMouseEvent", { type, x, y, button: type === "mouseMoved" ? "none" : "left", buttons: type === "mouseReleased" ? 0 : type === "mousePressed" ? 1 : 1, clickCount: 1 });
const click = async (x, y) => { await mouse("mouseMoved", x, y); await mouse("mousePressed", x, y); await mouse("mouseReleased", x, y); await sleep(80); };
const rect = sel => evaluate(`(() => { const b = document.querySelector(${JSON.stringify(sel)}); if (!b) return null; b.scrollIntoView({ block: "center" }); const r = b.getBoundingClientRect(); return [r.x, r.y, r.width, r.height]; })()`);
const clickSel = async sel => { const r = await rect(sel); if (!r) throw new Error(`no ${sel}`); await click(r[0] + r[2] / 2, r[1] + r[3] / 2); };
const shot = name => page.shot(join(out, name));
/** A screenshot of one element (with a margin), as PNG. */
const shotOf = async (sel, name, margin = 8) => {
  const r = await rect(sel);
  if (!r) throw new Error(`no ${sel}`);
  await sleep(150);
  const s = await send("Page.captureScreenshot", { format: "png", clip: { x: Math.max(0, r[0] - margin), y: Math.max(0, r[1] - margin), width: r[2] + 2 * margin, height: r[3] + 2 * margin, scale: 1 } });
  writeFileSync(join(out, name), Buffer.from(s.result.data, "base64"));
};
/** The export's sections over one road's streets (two stations: a street, not a junction's transition), their strips' kinds and widths. */
const sectionsOf = id => evaluate(`(() => {
  const r = window.lastBuild.region, design = editor.design;
  return r.transitions.filter(t => t.stations.length === 2 && t.stations[1] > 50)
    .map(t => t.strips.map(s => s.kind + " " + s.widths[0]).join(", "));
})()`);
const built = async what => {
  await until("editor.built && editor.state === 'built'", what);
  return evaluate("(() => { const r = window.lastBuild.region; return { signals: r.signals.length, transitions: r.transitions.length } })()");
};

let bad = 0;
const ok = (cond, what) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };

try {
  await send("Page.navigate", { url: url + (url.includes("?") ? "&" : "?") + "new&nohint" });
  await until("window.editor && editor.state !== 'starting'", "the worker's runtime");
  await evaluate(`editor.open(${JSON.stringify(example)}), true`);
  const first = await built("RoadGen's build of the explicit example");
  console.log(`[explicit] built: ${JSON.stringify(first)}; ${await evaluate("document.getElementById('status').textContent")}`);
  ok((await evaluate("editor.errors.filter(e => e.severity === 'error').length")) === 0, "the explicit example has no design errors");
  const streets = await sectionsOf();
  const twoLane = "sidewalk 2, carLane 3, carLane 3.25, bikeLane 1.5, sidewalk 2", parking = "sidewalk 3, parking 2, carLane 3, carLane 3, sidewalk 1.5";
  ok(streets.filter(s => s === twoLane).length === 2, `the export's two-lane streets hold the strips as given (${twoLane})`);
  ok(streets.filter(s => s === parking).length === 2, `the export's asymmetric streets with parking too (${parking})`);

  // the panel on the two-lane road: its strips, the section drawn to scale
  await evaluate(`editor.select({ kind: "road", id: "A1" }); Object.assign(editor.view, { x: 470, y: 600, scale: 9 }), true`);
  await sleep(400);
  ok(await evaluate("!!document.querySelector('.section.edit') && document.querySelectorAll('.srow').length === 5"), "the panel shows the explicit strips (five rows, the section editable)");
  await shotOf("#side", "panel.png", 0);
  await shot("1-explicit-road.png");

  // a grip dragged: the forward lane (strip 2) from 3.25 m to 3.5 m
  const box = await rect(".section.edit");
  const total = await evaluate("editor.design.roads.find(r => r.id === 'A1').profile.reduce((a, x) => a + x.width, 0)");
  const g = await rect('.grip[data-grip="2"]');
  const perMetre = box[2] / total, x0 = g[0] + g[2] / 2, y0 = g[1] + g[3] / 2;
  await mouse("mouseMoved", x0, y0);
  await mouse("mousePressed", x0, y0);
  for (let k = 1; k <= 5; k++) { await mouse("mouseMoved", x0 + perMetre * 0.25 * k / 5, y0); await sleep(30); }
  await mouse("mouseReleased", x0 + perMetre * 0.25, y0);
  await sleep(200);
  const w = await evaluate("editor.design.roads.find(r => r.id === 'A1').profile[2].width");
  ok(Math.abs(w - 3.5) < 1e-9, `dragging the forward lane's grip a quarter metre makes it 3.5 m (${w})`);
  await built("the rebuild after the drag");
  const after = await sectionsOf();
  ok(after.includes("sidewalk 2, carLane 3, carLane 3.5, bikeLane 1.5, sidewalk 2"), "the next build has the dragged lane 3.5 m wide");

  // a lane typed too narrow: its row marked, the error named by its path; undone
  await evaluate(`(() => { const i = document.querySelector('input[data-sw="1"]'); i.value = '2.5'; i.dispatchEvent(new Event('change')); })()`);
  await until("editor.errors && editor.errors.some(e => e.path === 'roads[A1].profile[1].width')", "the validator's error on the narrow lane", 60);
  await sleep(200);
  ok(await evaluate("document.querySelector('.srow[data-row=\"1\"]').classList.contains('bad')"), "a 2.5 m lane: its row is marked and the error names roads[A1].profile[1].width");
  await shotOf("#side", "panel-error.png", 0);
  await evaluate("editor.undo(), true");
  await until("editor.design.roads.find(r => r.id === 'A1').profile[1].width === 3", "the undo", 30);

  // a road of the rules to explicit strips, and back
  await evaluate(`editor.select({ kind: "road", id: "C1" }), true`);
  await sleep(200);
  await clickSel('button[data-pmode="explicit"]');
  const c1 = await evaluate("JSON.stringify(editor.design.roads.find(r => r.id === 'C1').profile)");
  ok(/"kind":"lane"/.test(c1) && /"kind":"sidewalk"/.test(c1) && !(await evaluate("'sidewalk' in editor.design.roads.find(r => r.id === 'C1')")),
    `Explicit strips on a road of the rules starts from its preview (${c1})`);
  await clickSel('button[data-act="add-strip"]');
  ok(await evaluate("editor.design.roads.find(r => r.id === 'C1').profile.filter(x => x.kind === 'lane').length") === 3, "+ Add strip adds a lane in the carriageway");
  await clickSel('button[data-act="reset-profile"]');
  ok(await evaluate("!editor.design.roads.find(r => r.id === 'C1').profile && editor.design.roads.find(r => r.id === 'C1').sidewalk === 'both'"),
    "Reset to the rule's profile takes the strips off and keeps the sidewalks as the rules' tag");
  await built("the build after the reset");

  // the built junctions: the lit one of the two-lane road, the unlit one of the road with parking
  await evaluate(`editor.select(null); Object.assign(editor.view, { x: 500, y: 600, scale: 7 }), true`);
  await sleep(1200);
  await shot("junction.png");
  await evaluate(`Object.assign(editor.view, { x: 500, y: 300, scale: 7 }), true`);
  await sleep(1200);
  await shot("parking.png");
} catch (e) {
  bad++;
  console.log(`  FAIL ${e.message}`);
  await shot("failed.png").catch(() => { });
  console.log(await evaluate("document.getElementById('log').textContent").catch(() => ""));
} finally {
  await page.close();
}
console.log(bad === 0 ? "[explicit] RESULT: ok" : `[explicit] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
