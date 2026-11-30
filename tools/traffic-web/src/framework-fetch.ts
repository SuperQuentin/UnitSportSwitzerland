// #2095: the .NET runtime's big files (_framework's .wasm, ~21 MB raw, 4.6 MB brotli) from any static host. The publish writes
// a .br and a .gz beside each file. A host that serves them itself (Netlify, Cloudflare, nginx's brotli_static/gzip_static) or
// compresses on the fly answers with a Content-Encoding: then the plain URL is fetched and the browser decodes it. A host that does
// neither (GitHub Pages for .wasm, `python -m http.server`) would send the raw bytes: then this fetches the .br (or the .gz) and
// decodes it here with DecompressionStream. Every decoded file is checked against the boot manifest's sha256; on any doubt it
// falls back to the plain URL. Handed to the runtime with `dotnet.withResourceLoader(loadFramework)` (worker.ts).

type Mode = "host" | "brotli" | "gzip" | "plain";

let mode: Promise<Mode> | null = null;

/** How this host serves _framework, from one HEAD of the first .wasm the runtime asks for. */
async function probe(url: string): Promise<Mode> {
  try {
    const r = await fetch(url, { method: "HEAD", cache: "no-store" });
    const enc = r.headers.get("content-encoding");
    if (enc && enc !== "identity") return "host";
  } catch { /* offline: the service worker has the files */ }
  for (const f of ["brotli", "gzip"] as const) {
    try { new DecompressionStream(f as CompressionFormat); return f; } catch { }
  }
  return "plain";
}

async function sha256(bytes: ArrayBuffer): Promise<string> {
  const h = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
  let s = "";
  for (const b of h) s += String.fromCharCode(b);
  return "sha256-" + btoa(s);
}

async function decoded(url: string, format: "brotli" | "gzip", integrity: string): Promise<ArrayBuffer | null> {
  const r = await fetch(url + (format === "brotli" ? ".br" : ".gz"));
  if (!r.ok) return null;
  const packed = await r.arrayBuffer();
  let bytes: ArrayBuffer;
  try {
    bytes = await new Response(new Blob([packed]).stream().pipeThrough(new DecompressionStream(format as CompressionFormat))).arrayBuffer();
  } catch {
    bytes = packed;   // a host that sent the .br/.gz with a Content-Encoding: the browser already decoded it
  }
  return !integrity || (await sha256(bytes)) === integrity ? bytes : null;
}

/** A `LoadBootResourceCallback` for `dotnet.withResourceLoader`: undefined leaves a file to the runtime's own fetch. */
export function loadFramework(type: string, _name: string, url: string, integrity: string): Promise<Response> | undefined {
  if (type !== "dotnetwasm" && type !== "assembly") return undefined;
  return (async () => {
    const m = await (mode ??= probe(url));
    if (m === "brotli" || m === "gzip") {
      const bytes = await decoded(url, m, integrity).catch(() => null);
      if (bytes) return new Response(bytes, { headers: { "content-type": "application/wasm" } });
    }
    return fetch(url, integrity ? { integrity } : {});
  })();
}

/** What `loadFramework` chose, for the page's log. */
export const frameworkMode = () => mode;
