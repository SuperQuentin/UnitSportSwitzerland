// #2086: the editor in a real browser, headless (Edge or Chrome over the DevTools protocol, no npm package), driven by mouse and
// key events as a person would: from an empty design it draws a crossroads (two roads across each other), puts lights on the
// junction, maps turn arrows on one arm, waits for RoadGen to build it in the worker, saves the .json (a download) and reloads
// the page (the autosave). Screenshots of each step go to OUT_DIR.
//   node tools/traffic-web/editor-browser.mjs <editor page url> <out dir> [timeout s]
// Serve the site first (tools/traffic-web/build.sh's OUT_DIR/site). BROWSER=<path> picks the browser.
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const [url, out, timeoutS = "600"] = process.argv.slice(2);
if (!url || !out) { console.error("usage: node editor-browser.mjs <url> <out dir> [timeout s]"); process.exit(1); }
mkdirSync(out, { recursive: true });
const exe = process.env.BROWSER ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const profile = mkdtempSync(join(tmpdir(), "road-editor-"));
const downloads = join(out, "downloads");
mkdirSync(downloads, { recursive: true });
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
  await send("Browser.setDownloadBehavior", { behavior: "allow", downloadPath: downloads });
  await send("Page.enable");
  await send("Page.navigate", { url: url + (url.includes("?") ? "&" : "?") + "new" });
  const up = await until("window.editor && editor.state !== 'starting'", "the worker's runtime");
  console.log(`[browser] RoadGen ready after ${up.toFixed(1)} s (state ${await evaluate("editor.state")})`);
  await evaluate("Object.assign(editor.view, { x: 560, y: 500, scale: 1.6 }), true");

  // draw: R, then the west-east road with a click per point and Enter, then the south-north one across it
  await key("r", "KeyR", 82, "r");
  await clickAt(300, 500); await clickAt(500, 500); await clickAt(700, 500);
  await key("Enter", "Enter", 13, "\r");
  await clickAt(500, 300); await clickAt(500, 420);
  const [mx, my] = await at(500, 640);
  await mouse("mouseMoved", mx, my);
  await sleep(300);
  await shot("1-drawing.png");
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

  // RoadGen: the build of this very design, with the lit junction in it
  const took = await until("editor.built && editor.state === 'built'", "RoadGen's build");
  const region = await evaluate("(() => { const r = window.lastBuild.region; return { signals: r.signals.length, arms: r.signals[0]?.arms.length, paths: r.junctionPaths.length, groups: r.signals[0]?.groups.length }; })()");
  console.log(`[browser] built ${took.toFixed(1)} s after the last edit: ${JSON.stringify(region)}; ${await evaluate("document.getElementById('status').textContent")}`);
  ok(region.signals === 1 && region.arms === 4 && region.groups > 0, "the build has the lit junction with four arms and its signal groups");
  ok((await evaluate("editor.errors.filter(e => e.severity === 'error').length")) === 0, "no design errors");
  await evaluate("editor.select(null); Object.assign(editor.view, { x: 520, y: 500, scale: 5 }), true");
  await sleep(800);
  await shot("3-built.png");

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
  // undo takes the last edit back
  await key("z", "KeyZ", 90, "z");
} catch (e) {
  console.log(`  FAIL ${e.message}`);
  bad++;
  await shot("failed.png").catch(() => { });
  console.log(await evaluate("document.getElementById('log').textContent").catch(() => ""));
}
console.log(bad === 0 ? "[editor-browser] RESULT: ok" : `[editor-browser] RESULT: FAILED ${bad}`);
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
