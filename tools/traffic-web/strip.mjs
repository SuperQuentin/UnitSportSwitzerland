// #2061: the page's TypeScript to JavaScript with Node's own type stripper (no compiler, no npm): erasable syntax only
// (types, interfaces, `as`, `!`; no enums, namespaces or parameter properties). Imports of "./x.ts" become "./x.js".
//   node strip.mjs <src dir> <out dir>
import { readdirSync, readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { join } from "node:path";
import { stripTypeScriptTypes } from "node:module";

const [src, out] = process.argv.slice(2);
mkdirSync(out, { recursive: true });
for (const f of readdirSync(src).filter(f => f.endsWith(".ts"))) {
  const js = stripTypeScriptTypes(readFileSync(join(src, f), "utf8"), { mode: "strip" })
    .replace(/(from\s+["']\.\/[^"']+)\.ts(["'])/g, "$1.js$2");
  writeFileSync(join(out, f.replace(/\.ts$/, ".js")), js);
}
