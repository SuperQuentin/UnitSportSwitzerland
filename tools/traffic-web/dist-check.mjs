// #2095: the hosted folder (build.sh dist's OUT_DIR/site) as a visitor gets it: served from a plain static server under a
// sub-path, opened in headless Edge (Chrome) over the DevTools protocol, no npm package. The editor (index.html) builds the
// test region's design (?example) in its worker; this takes the JSON export back and its sha256, checks how _framework came
// (decoded in the worker from .br/.gz, or by the host), reloads and checks the service worker served the hashed folders, opens the
// viewer and the about page and fetches every local link. A screenshot of the built design goes to OUT_DIR.
//   node tools/traffic-web/dist-check.mjs <site dir> <out dir> [--server python|negotiate] [--timeout s]
// --server python (default): `python -m http.server` on the site's parent: no compression, the page at /<site folder>/.
// --server negotiate: a small Node server under /a/sub/path/ that serves X.br (or X.gz) for X with a Content-Encoding, as
// Netlify or nginx's brotli_static do. BROWSER=<path> picks the browser.
import { spawn } from "node:child_process";
import { createReadStream, existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import { basename, dirname, extname, join, resolve } from "node:path";

const argv = process.argv.slice(2);
const opt = (k, d) => { const i = argv.indexOf(`--${k}`); return i >= 0 ? argv[i + 1] : d; };
const [site, out] = argv.filter((a, i) => !a.startsWith("--") && !argv[i - 1]?.startsWith("--"));
if (!site || !out) { console.error("usage: node dist-check.mjs <site dir> <out dir> [--server python|negotiate] [--timeout s]"); process.exit(1); }
const server = opt("server", "python"), timeoutS = Number(opt("timeout", "900"));
mkdirSync(out, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms));
const port = 8700 + Math.floor(Math.random() * 500);
const procs = [];
const served = [];   // { path, bytes } of every GET the server answered, from its own log (python) or its own count (negotiate)

// ---- the static server
let base;
if (server === "python") {
  const py = spawn(process.platform === "win32" ? "python" : "python3",
    ["-m", "http.server", String(port), "--bind", "127.0.0.1", "--directory", dirname(resolve(site))], { stdio: ["ignore", "ignore", "pipe"] });
  procs.push(py);
  // http.server logs each request to stderr: '... "GET /site/x HTTP/1.1" 200 -' (the whole file) or 304 (revalidated, no body)
  let rest = "";
  py.stderr.on("data", d => {
    const lines = (rest + d).split(/\r?\n/); rest = lines.pop();
    for (const l of lines) {
      const m = /"GET (\S+) HTTP\/[\d.]+" (200|304)/.exec(l);
      if (!m) continue;
      const file = join(dirname(resolve(site)), decodeURIComponent(m[1].split("?")[0]));
      served.push({ path: m[1], bytes: m[2] === "304" ? 0 : existsSync(file) && statSync(file).isFile() ? statSync(file).size : 0 });
    }
  });
  base = `http://127.0.0.1:${port}/${basename(resolve(site))}/`;
} else {
  const types = { ".html": "text/html", ".js": "text/javascript", ".json": "application/json", ".wasm": "application/wasm", ".txt": "text/plain", ".dat": "application/octet-stream" };
  const mount = "/a/sub/path/";
  createServer((req, res) => {
    const path = decodeURIComponent(new URL(req.url, "http://x").pathname);
    if (!path.startsWith(mount)) { res.writeHead(404).end(); return; }
    let file = join(resolve(site), path.slice(mount.length) || "index.html");
    if (existsSync(file) && statSync(file).isDirectory()) file = join(file, "index.html");
    if (!existsSync(file)) { res.writeHead(404).end(); return; }
    const headers = { "content-type": types[extname(file)] ?? "application/octet-stream", vary: "accept-encoding" };
    const accept = req.headers["accept-encoding"] ?? "";
    for (const [enc, ext] of [["br", ".br"], ["gzip", ".gz"]])
      if (accept.includes(enc) && existsSync(file + ext)) { file += ext; headers["content-encoding"] = enc; break; }
    headers["content-length"] = statSync(file).size;
    if (req.method === "GET") served.push({ path, bytes: statSync(file).size });
    res.writeHead(200, headers);
    if (req.method === "HEAD") res.end(); else createReadStream(file).pipe(res);
  }).listen(port, "127.0.0.1");
  base = `http://127.0.0.1:${port}${mount}`;
}
for (let i = 0; i < 50; i++) { try { if ((await fetch(base)).ok) break; } catch { } await sleep(200); }
console.log(`[dist-check] ${server} server: ${base}`);

// ---- the browser
const exe = process.env.BROWSER ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
const profile = mkdtempSync(join(tmpdir(), "traffic-dist-"));
const dport = 9300 + Math.floor(Math.random() * 500);
const W = 1500, H = 900;
const browser = spawn(exe, [
  "--headless=new", `--remote-debugging-port=${dport}`, `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
  "--disable-background-timer-throttling", "--disable-renderer-backgrounding", `--window-size=${W},${H + 200}`, "about:blank",
], { stdio: "ignore" });
procs.push(browser);
let target;
for (let i = 0; i < 100 && !target; i++) {
  await sleep(200);
  try { target = (await (await fetch(`http://127.0.0.1:${dport}/json/list`)).json()).find(t => t.type === "page"); } catch { }
}
if (!target) { console.error("no DevTools target"); end(2); }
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
  if (r.result?.exceptionDetails) throw new Error(`${expr}: ${r.result.exceptionDetails.exception?.description ?? JSON.stringify(r.result.exceptionDetails)}`);
  return r.result?.result?.value;
};
const until = async (expr, what, s = timeoutS) => {
  const t0 = Date.now();
  while (Date.now() - t0 < s * 1000) { if (await evaluate(expr)) return (Date.now() - t0) / 1000; await sleep(250); }
  throw new Error(`timed out waiting for ${what}`);
};
const shot = async name => {
  const s = await send("Page.captureScreenshot", { format: "png" });
  writeFileSync(join(out, name), Buffer.from(s.result.data, "base64"));
  console.log(`[dist-check] screenshot ${join(out, name)}`);
};
const log = () => evaluate("document.getElementById('log')?.textContent ?? ''");
const runtimeGets = () => served.filter(r => /\/dotnet-[0-9a-f]{12}\//.test(r.path));
const mb = list => (list.reduce((s, r) => s + r.bytes, 0) / 1e6).toFixed(2);

let bad = 0;
const ok = (cond, what) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };
try {
  await send("Emulation.setDeviceMetricsOverride", { width: W, height: H, deviceScaleFactor: 1, mobile: false });
  await send("Page.enable");

  // 1. the editor, first visit: the example design built in the worker, its export back
  const t0 = Date.now();
  await send("Page.navigate", { url: base + "?example" });
  await until("window.editor && editor.state === 'built' && window.lastBuild", "the example's build");
  const wall = (Date.now() - t0) / 1000;
  const exp = await evaluate(`(async () => {
    const b = new TextEncoder().encode(window.lastBuild.json);
    const h = [...new Uint8Array(await crypto.subtle.digest("SHA-256", b))].map(x => x.toString(16).padStart(2, "0")).join("");
    const r = window.lastBuild.region;
    return { bytes: b.length, sha: h, signals: r.signals.length, paths: r.junctionPaths.length };
  })()`);
  console.log(`[dist-check] built in ${wall.toFixed(1)} s from the first request: ${JSON.stringify(exp)}; ${await evaluate("document.getElementById('status').textContent")}`);
  ok(exp.signals > 0 && exp.paths > 0 && exp.bytes > 1e6, "the editor built the test region's design and handed its JSON export back");
  const mode = /framework: (\w+)/.exec(await log())?.[1];
  ok(server === "python" ? (mode === "brotli" || mode === "gzip") : mode === "host",
    `_framework ${server === "python" ? "decoded in the worker (the host does not compress)" : "decoded by the host's Content-Encoding"}: ${mode}`);
  await sleep(500);
  const first = runtimeGets();
  console.log(`[dist-check] first visit: ${first.length} runtime files served, ${mb(first)} MB (${first.filter(r => /\.(br|gz)$/.test(r.path)).length} of them .br/.gz)`);
  const fwDir = readdirSync(site).find(d => /^dotnet-[0-9a-f]{12}$/.test(d));
  const raw = readdirSync(join(site, fwDir)).filter(f => !/\.(br|gz)$/.test(f)).reduce((s, f) => s + statSync(join(site, fwDir, f)).size, 0);
  ok(Number(mb(first)) > 0.5 && Number(mb(first)) * 1e6 < raw / 2, `the runtime came compressed (${mb(first)} MB, under half the raw ${(raw / 1e6).toFixed(1)} MB)`);
  await evaluate("editor.select && editor.select(null), true").catch(() => { });
  await sleep(600);
  await shot("dist-editor-built.png");

  // 2. reload: the service worker serves the hashed folders, nothing big comes over the network again
  await until("navigator.serviceWorker.ready.then(r => !!r.active)", "the service worker", 30);
  served.length = 0;
  await send("Page.navigate", { url: base + "?new" });
  await until("window.editor && editor.state !== 'starting'", "the editor after the reload", 120);
  // the runtime starts with the first check: open the example again so the worker fetches its files
  await evaluate("document.getElementById('example').click(), true");
  await until("editor.state === 'built' || editor.state === 'building'", "the runtime after the reload", 300);
  await until("editor.state === 'built'", "the example's second build");
  await sleep(500);
  const second = runtimeGets();
  console.log(`[dist-check] reload: ${second.length} runtime files served, ${mb(second)} MB; all GETs: ${served.map(r => r.path.replace(base.replace(/^http:\/\/[^/]+/, ""), "")).join(" ")}`);
  ok(await evaluate("!!navigator.serviceWorker.controller"), "the reloaded page is controlled by the service worker");
  ok(second.length === 0, "the runtime came from the service worker's cache on the reload (no runtime file served again)");

  // 3. the viewer and the about page load, every local link resolves
  for (const page of ["region.html", "about.html"]) {
    await send("Page.navigate", { url: base + page });
    await until("document.readyState === 'complete'", page, 60);
    const broken = await evaluate(`(async () => {
      const links = [...document.querySelectorAll("a[href], script[src]")].map(a => a.href || a.src).filter(u => u.startsWith(location.origin));
      const bad = [];
      for (const u of new Set(links)) { const r = await fetch(u, { method: "GET" }); if (!r.ok) bad.push(u + " " + r.status); }
      return { n: new Set(links).size, bad };
    })()`);
    ok(broken.bad.length === 0, `${page}: ${broken.n} local links and scripts resolve${broken.bad.length ? ": " + broken.bad.join(", ") : ""}`);
  }
  ok(await evaluate("document.body.innerText.includes('OpenStreetMap contributors')"), "about.html carries the OpenStreetMap attribution");
} catch (e) {
  console.log(`  FAIL ${e.message}`);
  bad++;
  await shot("dist-failed.png").catch(() => { });
  console.log(await log().catch(() => ""));
}
console.log(bad === 0 ? "[dist-check] RESULT: ok" : `[dist-check] RESULT: FAILED ${bad}`);
end(bad === 0 ? 0 : 2);

async function end(code) {
  try { ws?.close(); } catch { }
  // the processes by pid, never by name (other sessions run the same browser and Python)
  for (const p of procs) {
    if (process.platform === "win32") spawn("taskkill", ["/PID", String(p.pid), "/T", "/F"], { stdio: "ignore" });
    else p.kill();
  }
  await sleep(1500);
  try { rmSync(profile, { recursive: true, force: true }); } catch { }
  process.exit(code);
}
