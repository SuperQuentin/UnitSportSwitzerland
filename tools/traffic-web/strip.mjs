// #2061: the page's TypeScript to JavaScript with Node's own type stripper (no compiler, no npm): erasable syntax only
// (types, interfaces, `as`, `!`; no enums, namespaces or parameter properties). Imports of "./x.ts" or "../x.ts" become ".js".
// Subfolders (src/editor/, src/sim/) keep their place under the out dir.
//   node strip.mjs <src dir> <out dir>
import { readdirSync, readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { join } from "node:path";
import { stripTypeScriptTypes } from "node:module";

function strip(src, out) {
  mkdirSync(out, { recursive: true });
  for (const e of readdirSync(src, { withFileTypes: true })) {
    if (e.isDirectory()) { strip(join(src, e.name), join(out, e.name)); continue; }
    if (!e.name.endsWith(".ts")) continue;
    const js = stripTypeScriptTypes(readFileSync(join(src, e.name), "utf8"), { mode: "strip" })
      .replace(/(from\s+["']\.\.?\/[^"']+)\.ts(["'])/g, "$1.js$2");
    writeFileSync(join(out, e.name.replace(/\.ts$/, ".js")), js);
  }
}
const [src, out] = process.argv.slice(2);
strip(src, out);
