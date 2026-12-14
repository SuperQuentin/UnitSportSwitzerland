// #2090: the editor's OSM import in a real browser, headless (Edge or Chrome over the DevTools protocol, no npm package): the
// "Import OSM" dialog opens and refuses a place it cannot read; a fixture's Overpass JSON dropped into the editor is imported by
// RoadGen in the worker (RoadGenWasm's ImportOsm) into the same design as the native importer's, its attribution shown and
// linked, and the design builds. With ONLINE=1 it also fetches a 500 m box from Overpass through the dialog.
//   node tools/traffic-web/import-browser.mjs <editor page url> <out dir> <fixture.json> <native design.json> [timeout s]
// Serve the site first (tools/traffic-web/build.sh's OUT_DIR/site). BROWSER=<path> picks the browser. RoadGen
// --design-from-osm FIXTURE --out DESIGN gives the native design.
import { spawn } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const [url, out, fixture, native, timeoutS = "900"] = process.argv.slice(2);
if (!url || !out || !fixture || !native) { console.error("usage: node import-browser.mjs <url> <out dir> <fixture.json> <native design.json> [timeout s]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const exe = process.env.BROWSER ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const profile = mkdtempSync(join(tmpdir(), "road-import-"));
const port = 9300 + Math.floor(Math.random() * 500);
const W = 1500, H = 900;
const browser = spawn(exe, [
  "--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
  "--disable-background-timer-throttling", "--disable-renderer-backgrounding", `--window-size=${W},${H + 200}`, "about:blank",
], { stdio: "ignore" });
console.log(`[browser] pid ${browser.pid}, port ${port}`);

const sleep = ms => new Promise(r => setTimeout(r, ms));
let target;
for (let i = 0; i < 100 && !target; i++) {
  await sleep(200);
  try { target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === "page"); } catch { }
}
if (!target) { console.error("no DevTools target"); kill(); process.exit(2); }

const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise(r => ws.addEventListener("open", r, { once: true }));
let id = 0;
const pending = new Map();
ws.addEventListener("message", e => {
  const m = JSON.parse(e.data);
  if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
});
const send = (method, params = {}) => new Promise(r => { const k = ++id; pending.set(k, r); ws.send(JSON.stringify({ id: k, method, params })); });
const evaluate = async expr => {
  const r = await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true });
  if (r.result?.exceptionDetails) throw new Error(`${expr}: ${JSON.stringify(r.result.exceptionDetails.exception?.description ?? r.result.exceptionDetails)}`);
  return r.result?.result?.value;
};
const until = async (expr, what, s = Number(timeoutS)) => {
  const t0 = Date.now();
  while (Date.now() - t0 < s * 1000) { if (await evaluate(expr)) return (Date.now() - t0) / 1000; await sleep(250); }
  throw new Error(`timed out waiting for ${what}`);
};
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
const shot = async name => {
  const s = await send("Page.captureScreenshot", { format: "png" });
  writeFileSync(join(out, name), Buffer.from(s.result.data, "base64"));
  console.log(`[browser] screenshot ${join(out, name)}`);
};

let bad = 0;
const ok = (cond, what) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };

try {
  await send("Emulation.setDeviceMetricsOverride", { width: W, height: H, deviceScaleFactor: 1, mobile: false });
  await send("Page.enable");
  await send("Page.navigate", { url: url + (url.includes("?") ? "&" : "?") + "new" });
  const up = await until("window.editor && editor.state !== 'starting'", "the worker's runtime");
  console.log(`[browser] RoadGen ready after ${up.toFixed(1)} s`);

  // the dialog: opens, refuses what is no place, closes on Cancel
  await clickSel("#osm");
  ok(await evaluate("document.getElementById('osm-dialog')?.open === true"), "Import OSM opens its dialog");
  await evaluate("document.getElementById('osm-place').value = 'Geneva', true");
  await clickSel("#osm-go");
  ok(await evaluate("document.getElementById('osm-dialog').open && document.getElementById('osm-error').textContent.length > 0"), "a place it cannot read keeps the dialog open with why");
  await evaluate("document.getElementById('osm-place').value = 'https://www.openstreetmap.org/#map=17/46.20100/6.15350', true");
  await shot("import-dialog.png");
  await clickSel("#osm-dialog button[value=cancel]");
  ok(await evaluate("!document.getElementById('osm-dialog').open"), "Cancel closes it");

  // a fixture's Overpass JSON as a dropped file would arrive: imported in the worker
  const t0 = Date.now();
  await evaluate(`editor.open(${JSON.stringify(readFileSync(fixture, "utf8"))}), true`);
  await until("editor.design.source?.kind === 'osm'", "the imported design", 300);
  const seconds = (Date.now() - t0) / 1000;
  // (the name comes from the file, here "a text": compared without it)
  const unnamed = t => JSON.stringify({ ...JSON.parse(t), name: "" });
  const mine = unnamed(await evaluate("editor.text"));
  const theirs = unnamed(readFileSync(native, "utf8"));
  console.log(`[browser] imported in ${seconds.toFixed(1)} s: ${await evaluate("editor.design.roads.length")} roads`);
  ok(mine === theirs, "the design equals the native importer's (the editor's text, RoadGen's order)");
  ok(await evaluate("(() => { const a = document.querySelector('#attribution a'); return !document.getElementById('attribution').hidden && a?.textContent === '© OpenStreetMap contributors' && a.href === 'https://www.openstreetmap.org/copyright'; })()"),
    "the attribution shows, linked to the copyright page");
  ok(await evaluate("document.getElementById('log').textContent.includes('[osm] warning import.roads')"), "the import's report is in the log");
  await evaluate("editor.fit(), true");
  await shot("imported.png");
  const took = await until("editor.built && editor.state === 'built'", "RoadGen's build of the imported design");
  console.log(`[browser] built ${took.toFixed(1)} s after the import: ${await evaluate("document.getElementById('status').textContent")}`);
  ok((await evaluate("editor.errors.filter(e => e.severity === 'error').length")) === 0, "no design errors");
  await shot("imported-built.png");

  if (process.env.ONLINE === "1") {
    await clickSel("#osm");
    await evaluate("document.getElementById('osm-place').value = '46.2282, 7.3573'; document.getElementById('osm-size').value = '250'; document.getElementById('osm-buildings').checked = false; true");
    await clickSel("#osm-go");
    await until("editor.design.name === 'osm-46.2282-7.3573'", "a box fetched from Overpass and imported", 240);
    ok(await evaluate("editor.design.roads.length > 10"), `a 500 m box from Overpass: ${await evaluate("editor.design.roads.length")} roads`);
    await shot("imported-online.png");
  }
} catch (e) {
  console.log(`  FAIL ${e.message}`);
  bad++;
  await shot("failed.png").catch(() => { });
  console.log(await evaluate("document.getElementById('log').textContent").catch(() => ""));
}
console.log(bad === 0 ? "[import-browser] RESULT: ok" : `[import-browser] RESULT: FAILED ${bad}`);
ws.close();
kill();
await sleep(1500);
try { rmSync(profile, { recursive: true, force: true }); } catch { }
process.exit(bad === 0 ? 0 : 2);

// the browser's whole process tree, by its pid (never by name: other sessions run the same browser)
function kill() {
  if (process.platform === "win32") spawn("taskkill", ["/PID", String(browser.pid), "/T", "/F"], { stdio: "ignore" });
  else browser.kill();
}
