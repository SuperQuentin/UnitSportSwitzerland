// #2086, #2097: a headless Edge or Chrome driven over the DevTools protocol, with no npm package: the editor's browser checks
// (editor-browser.mjs, editor-timing.mjs) share it. BROWSER=<path> picks the browser (default: Edge's usual place). The browser's
// process tree is killed by its pid (never by name: other sessions run the same browser) and its profile deleted.
import { spawn, spawnSync } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

export const sleep = ms => new Promise(r => setTimeout(r, ms));

/** A browser with one page at W x H (its window larger: a window no larger than the emulated size tiles the screenshots). */
export async function launch({ width = 1500, height = 900, downloads } = {}) {
  const exe = process.env.BROWSER ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
  const profile = mkdtempSync(join(tmpdir(), "road-editor-"));
  const port = 9300 + Math.floor(Math.random() * 500);
  const browser = spawn(exe, [
    "--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
    "--disable-background-timer-throttling", "--disable-renderer-backgrounding", `--window-size=${width},${height + 200}`, "about:blank",
  ], { stdio: "ignore", detached: process.platform !== "win32" }); // its own group elsewhere, so the group is killed
  console.log(`[browser] pid ${browser.pid}, port ${port}`);
  // Kills the browser, synchronously so it also runs from the process's exit: on Windows the msedge.exe spawned here hands
  // the browser to another process and exits, so a kill of its own tree misses the browser (#2181: three headless GPU
  // processes left at 100 % CPU). The run's profile directory is unique to it: every process whose command line names it
  // is this run's, killed with its tree by pid (never by name: other sessions run the same browser).
  let reaped = false;
  const reap = () => {
    if (reaped) return;
    reaped = true;
    try { ws?.close(); } catch { }
    if (process.platform === "win32") {
      const dir = profile.replace(/'/g, "''");
      const list = spawnSync("powershell", ["-NoProfile", "-Command",
        `Get-CimInstance Win32_Process -Filter "Name='msedge.exe' OR Name='chrome.exe'" | ` +
        `Where-Object { $_.CommandLine -and $_.CommandLine.Contains('${dir}') } | ForEach-Object { $_.ProcessId }`], { encoding: "utf8" });
      const pids = new Set([String(browser.pid), ...(list.stdout ?? "").split(/\s+/).filter(Boolean)]);
      for (const pid of pids) spawnSync("taskkill", ["/PID", pid, "/T", "/F"], { stdio: "ignore" });
    } else {
      try { process.kill(-browser.pid, "SIGKILL"); } catch { try { browser.kill("SIGKILL"); } catch { } }
    }
    try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); } catch { }
  };
  // Whatever ends the check (its own exit, a throw, an unhandled rejection, Ctrl+C, a closed console, a kill) reaps the browser
  // first. Only a forced kill of node itself (taskkill /F, SIGKILL) skips it: kill such a run's browser by its profile's pids.
  process.on("exit", reap);
  for (const sig of ["SIGINT", "SIGTERM", "SIGHUP", "SIGBREAK"])
    process.on(sig, () => { reap(); process.exit(sig === "SIGINT" ? 130 : 143); });
  const close = async () => { reap(); await sleep(200); };
  let target, ws;
  for (let i = 0; i < 100 && !target; i++) {
    await sleep(200);
    try { target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === "page"); } catch { }
  }
  if (!target) { await close(); throw new Error("no DevTools target"); }
  ws = new WebSocket(target.webSocketDebuggerUrl);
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
    if (r.result?.exceptionDetails) throw new Error(`${expr.slice(0, 120)}: ${r.result.exceptionDetails.exception?.description ?? JSON.stringify(r.result.exceptionDetails)}`);
    return r.result?.result?.value;
  };
  /** Polls `expr` every 100 ms until it is truthy; returns the seconds it took. */
  const until = async (expr, what, seconds = 600) => {
    const t0 = Date.now();
    while (Date.now() - t0 < seconds * 1000) { if (await evaluate(expr)) return (Date.now() - t0) / 1000; await sleep(100); }
    throw new Error(`timed out waiting for ${what}`);
  };
  const shot = async file => {
    const s = await send("Page.captureScreenshot", { format: "png" });
    writeFileSync(file, Buffer.from(s.result.data, "base64"));
    console.log(`[browser] screenshot ${file}`);
  };
  await send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
  if (downloads) await send("Browser.setDownloadBehavior", { behavior: "allow", downloadPath: downloads });
  await send("Page.enable");
  return { send, evaluate, until, shot, close, navigate: url => send("Page.navigate", { url }) };
}
