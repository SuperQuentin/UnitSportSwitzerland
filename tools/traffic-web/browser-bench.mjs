// #2061: the page in a real browser, headless (Edge or Chrome over the DevTools protocol, no npm package): it builds the region
// in its Web Worker; this waits for the build, prints the page's status and log, the region.json's sha256 from the worker, checks
// the page's light states against .NET's (signal_states.json from the same worker), and saves a screenshot.
//   node tools/traffic-web/browser-bench.mjs <page url> <screenshot.png> [timeout s] [profile dir]
// BROWSER=<path> picks the browser (default: Edge's usual place). The profile dir (default: a temp dir) is deleted after.
import { spawn } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const [url, png, timeoutS = "1800", profileArg] = process.argv.slice(2);
if (!url || !png) { console.error("usage: node browser-bench.mjs <url> <png> [timeout s] [profile dir]"); process.exit(1); }
const exe = process.env.BROWSER ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const profile = profileArg ?? mkdtempSync(join(tmpdir(), "traffic-web-"));
const port = 9300 + Math.floor(Math.random() * 500);
const browser = spawn(exe, [
  "--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
  "--disable-background-timer-throttling", "--disable-renderer-backgrounding", "--window-size=1400,860", "about:blank",
], { stdio: "ignore" });
console.log(`[browser] pid ${browser.pid}, port ${port}`);

const sleep = ms => new Promise(r => setTimeout(r, ms));
let target;
for (let i = 0; i < 100 && !target; i++) {
  await sleep(200);
  try { target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === "page"); } catch { }
}
if (!target) { console.error("no DevTools target"); browser.kill(); process.exit(2); }

const ws = new WebSocket(target.webSocketDebuggerUrl);
await new Promise(r => ws.addEventListener("open", r, { once: true }));
let id = 0;
const pending = new Map();
ws.addEventListener("message", e => {
  const m = JSON.parse(e.data);
  if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
});
const send = (method, params = {}) => new Promise(r => { const k = ++id; pending.set(k, r); ws.send(JSON.stringify({ id: k, method, params })); });
const evaluate = async expr => (await send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true })).result?.result?.value;

await send("Emulation.setDeviceMetricsOverride", { width: 1400, height: 860, deviceScaleFactor: 1, mobile: false });
const started = Date.now();
await send("Page.navigate", { url });
let status = "";
while (Date.now() - started < Number(timeoutS) * 1000) {
  await sleep(1000);
  status = (await evaluate("document.getElementById('status')?.textContent ?? ''")) ?? "";
  if (/^Built|failed|error|could not|^Prebuilt/i.test(status)) break;
}
await sleep(1500);   // the sha256 and a few frames of the lights
console.log(`[browser] status after ${((Date.now() - started) / 1000).toFixed(1)} s: ${status}`);
console.log(await evaluate("document.getElementById('log').textContent"));
// the page's light states against .NET's, from the worker's own signal_states.json
const check = await evaluate(`(() => {
  if (!window.signalStates) return 'no signal_states from the worker';
  const rows = JSON.parse(window.signalStates).states; let bad = 0;
  for (const [k, g, t, want] of rows) if (window.pageState(k, g, t) !== want) bad++;
  return rows.length + ' samples, ' + bad + ' differ';
})()`);
console.log(`[browser] light states (page vs .NET in the worker): ${check}`);
console.log(`[browser] region.json sha256 ${await evaluate("window.regionSha ?? ''")}`);
const shot = await send("Page.captureScreenshot", { format: "png" });
writeFileSync(png, Buffer.from(shot.result.data, "base64"));
console.log(`[browser] screenshot ${png}`);
ws.close();
// the browser's whole process tree, by its pid (never by name: other sessions run the same browser)
if (process.platform === "win32") spawn("taskkill", ["/PID", String(browser.pid), "/T", "/F"], { stdio: "ignore" });
else browser.kill();
await sleep(2000);
if (!profileArg) try { rmSync(profile, { recursive: true, force: true }); } catch { }
process.exit(/^Built|^Prebuilt/.test(status) && / 0 differ/.test(check ?? "") ? 0 : 2);
