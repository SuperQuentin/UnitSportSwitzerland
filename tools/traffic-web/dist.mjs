// #2095: tools/traffic-web as one self-contained static folder, ready for any static host (GitHub Pages under /<repo>/, Netlify,
// nginx, a USB stick behind `python -m http.server`). Run by `build.sh dist OUT_DIR`; by hand:
//   node dist.mjs --framework <publish/wwwroot/_framework> --out <site dir> [--dotnet-pack <runtime pack dir>]
// What it writes (relative paths only, so any sub-path works):
//   index.html            the road editor (editor.html)        region.html   the traffic-lights region viewer (index.html)
//   about.html            licences and the OSM attribution     licenses/     the licence texts
//   app-<hash>/           the stripped TypeScript              dotnet-<hash>/ RoadGenWasm's _framework, with its .br and .gz
//   design.json           the example design                   sw.js         the service worker (hashed folders cached for good)
//   _headers, .nojekyll   cache headers for Netlify/Cloudflare; GitHub Pages' Jekyll would drop folders starting with "_"
// The hashes are of the folders' contents, so a folder's name changes exactly when one of its files does.
import { createHash } from "node:crypto";
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith("--") && a.push([v.slice(2), all[i + 1]]), a), []));
const framework = args.framework, out = args.out;
if (!framework || !out) { console.error("usage: node dist.mjs --framework <_framework dir> --out <site dir> [--dotnet-pack <dir>]"); process.exit(1); }
if (!existsSync(join(framework, "dotnet.js"))) { console.error(`no dotnet.js in ${framework}`); process.exit(1); }

const files = dir => readdirSync(dir, { recursive: true }).map(f => String(f)).filter(f => statSync(join(dir, f)).isFile()).sort();
const hashDir = dir => {
  const h = createHash("sha256");
  for (const f of files(dir)) h.update(f.replaceAll("\\", "/") + "\0").update(readFileSync(join(dir, f))).update("\0");
  return h.digest("hex").slice(0, 12);
};
const swap = (text, from, to, what) => {
  const n = text.split(from).length - 1;
  if (n !== 1) throw new Error(`${what}: expected "${from}" once, found it ${n} times`);
  return text.replace(from, to);
};

rmSync(out, { recursive: true, force: true });
mkdirSync(out, { recursive: true });

// the .NET runtime under its content hash
const fw = `dotnet-${hashDir(framework)}`;
cpSync(framework, join(out, fw), { recursive: true });

// the TypeScript stripped (strip.mjs), the worker pointed at the hashed runtime, then hashed itself
const tmp = join(out, ".js-tmp");
execFileSync(process.execPath, [join(here, "strip.mjs"), join(here, "src"), tmp], { stdio: "inherit" });
const workerJs = join(tmp, "worker.js");
writeFileSync(workerJs, swap(readFileSync(workerJs, "utf8"), `"../_framework/dotnet.js"`, `"../${fw}/dotnet.js"`, "worker.js"));
const app = `app-${hashDir(tmp)}`;
cpSync(tmp, join(out, app), { recursive: true });
rmSync(tmp, { recursive: true, force: true });

// the pages: renamed (the editor is the entry page), scripts pointed at the hashed folder, the service worker registered
const pages = { "editor.html": ["index.html", "js/editor/app.js"], "index.html": ["region.html", "js/main.js"], "about.html": ["about.html", null] };
const register = `<script>if ("serviceWorker" in navigator) navigator.serviceWorker.register("sw.js").catch(e => console.warn("service worker:", e));</script>\n</body>`;
for (const [src, [name, script]] of Object.entries(pages)) {
  let html = readFileSync(join(here, src), "utf8");
  if (script) html = swap(html, `src="${script}"`, `src="${app}/${script.slice(3)}"`, src);
  // links between the pages follow the renames (one pass, so editor.html -> index.html is not renamed again)
  html = html.replace(/href="(editor|index|about)\.html"/g, (_, p) => `href="${pages[p + ".html"][0]}"`);
  html = swap(html, "</body>", register, src);
  writeFileSync(join(out, name), html);
}
cpSync(join(here, "../RoadGen/Design/examples/signal-test-region.json"), join(out, "design.json"));
// the editor's OSM starting points (#2109): the importer's fixtures and their README (ODbL)
cpSync(join(here, "../RoadGen/Design/Osm/fixtures"), join(out, "examples"), { recursive: true, filter: f => !f.endsWith("fetch.mjs") });

// licence texts: the app's, and the .NET runtime pack's (its LICENSE and THIRD-PARTY-NOTICES)
mkdirSync(join(out, "licenses"));
cpSync(join(here, "../../LICENSE"), join(out, "licenses/LICENSE.txt"));
const pack = args["dotnet-pack"] ?? findRuntimePack();
for (const [from, to] of [["LICENSE.TXT", "dotnet-LICENSE.txt"], ["THIRD-PARTY-NOTICES.TXT", "dotnet-THIRD-PARTY-NOTICES.txt"]]) {
  if (!pack || !existsSync(join(pack, from))) throw new Error(`the .NET runtime pack's ${from} not found (--dotnet-pack <dir>)`);
  cpSync(join(pack, from), join(out, "licenses", to));
}

// the service worker: what sits in a hashed folder never changes, so it is served from the cache once fetched (the ~5-7 MB
// runtime downloads once); everything else (pages, design.json) from the network first, the cache only when offline
writeFileSync(join(out, "sw.js"), `// #2095, written by tools/traffic-web/dist.mjs
const KEEP = ${JSON.stringify([app, fw])};
const HASHED = /\\/(app|dotnet)-[0-9a-f]{12}\\//;
self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil((async () => {
  const hashed = await caches.open("hashed");
  for (const r of await hashed.keys()) if (!KEEP.some(k => r.url.includes("/" + k + "/"))) await hashed.delete(r);
  await self.clients.claim();
})()));
self.addEventListener("fetch", e => {
  const r = e.request;
  if (r.method !== "GET" || new URL(r.url).origin !== location.origin) return;
  if (HASHED.test(r.url)) e.respondWith((async () => {
    const c = await caches.open("hashed");
    const hit = await c.match(r, { ignoreSearch: true });
    if (hit) return hit;
    const res = await fetch(r);
    if (res.ok && res.status === 200) await c.put(r, res.clone());
    return res;
  })());
  else e.respondWith((async () => {
    try {
      const res = await fetch(r);
      if (res.ok && res.status === 200) { const c = await caches.open("pages"); await c.put(r, res.clone()); }
      return res;
    } catch (err) {
      const hit = await (await caches.open("pages")).match(r, { ignoreSearch: true });
      if (hit) return hit;
      throw err;
    }
  })());
});
`);

// hosts that read _headers (Netlify, Cloudflare Pages): the hashed folders for a year; GitHub Pages ignores it (10 min max-age)
writeFileSync(join(out, "_headers"), [
  `/${app}/*`, "  Cache-Control: public, max-age=31536000, immutable",
  `/${fw}/*`, "  Cache-Control: public, max-age=31536000, immutable",
  "/sw.js", "  Cache-Control: no-cache", "",
].join("\n"));
writeFileSync(join(out, ".nojekyll"), "");

const size = dir => files(dir).reduce((s, f) => s + statSync(join(dir, f)).size, 0);
const br = files(join(out, fw)).filter(f => f.endsWith(".br")).reduce((s, f) => s + statSync(join(out, fw, f)).size, 0);
console.log(`dist: ${out}\n  ${app}/ ${(size(join(out, app)) / 1e3).toFixed(0)} KB, ${fw}/ ${(size(join(out, fw)) / 1e6).toFixed(1)} MB on disk (${(br / 1e6).toFixed(2)} MB brotli to download)`);

/** The browser-wasm runtime pack of the SDK on the PATH, the newest version. */
function findRuntimePack() {
  try {
    const sdks = execFileSync("dotnet", ["--list-sdks"], { encoding: "utf8" }).trim().split(/\r?\n/);
    const root = dirname(sdks.at(-1).replace(/^.*\[(.*)\]$/, "$1"));
    const packs = join(root, "packs", "Microsoft.NETCore.App.Runtime.Mono.browser-wasm");
    const v = readdirSync(packs).sort((a, b) => a.localeCompare(b, "en", { numeric: true })).at(-1);
    return join(packs, v);
  } catch { return null; }
}
