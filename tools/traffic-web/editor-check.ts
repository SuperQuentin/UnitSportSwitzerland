// #2086: the editor's model in Node, no browser: the design text written as RoadGen writes it (the example read and written back
// byte for byte), and the edits that make junctions (a crossroads drawn as two crossing roads, a T, lights, a crossing, a node
// moved, a stretch following its road's end, a junction taken apart).
//   node tools/traffic-web/editor-check.ts
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { newDesign, readDesign, writeDesign, type Pt } from "./src/editor/design.ts";
import { addRoad, clone, deleteNode, isRoadEnd, moveNode, signalAt, staleTiles, toggleCrossing, toggleSignal, usesAt } from "./src/editor/edit.ts";
import { length } from "./src/editor/geom.ts";
import { ruleProfile, section } from "./src/editor/profile.ts";

let bad = 0;
const ok = (cond: boolean, what: string) => { console.log(`  ${cond ? "ok  " : "FAIL"} ${what}`); if (!cond) bad++; };

// the example (DesignJson.Write's text) read and written back unchanged
const examplePath = fileURLToPath(new URL("../RoadGen/Design/examples/signal-test-region.json", import.meta.url));
const example = readFileSync(examplePath, "utf8").replace(/\r\n/g, "\n");
const written = writeDesign(readDesign(example));
ok(written === example.replace(/\n$/, ""), `the example round-trips byte for byte (${example.length} bytes)`);

// a crossroads from two roads drawn across each other
const d = newDesign("check");
addRoad(d, [[100, 500], [900, 500]]);
addRoad(d, [[500, 100], [500, 900]]);
const centre: Pt = [500, 500];
ok(d.roads.length === 4, `two crossing roads make four arms (${d.roads.map(r => r.id).join(", ")})`);
ok(usesAt(d, centre).length === 4 && d.roads.every(r => isRoadEnd(d, centre) && (r.points[0][0] === 500 && r.points[0][1] === 500 || r.points.at(-1)![0] === 500 && r.points.at(-1)![1] === 500)),
  "every arm ends at the centre");
ok(toggleSignal(d, centre) && d.signals.length === 1, "lights on the centre");
const arm = d.roads[0].id;
const c = toggleCrossing(d, arm, centre);
ok(!!c && Math.abs(c.along - (length(d.roads[0].points) - 8)) < 0.01, `a crossing on ${arm} 8 m in from the junction (along ${c?.along})`);

// a T: an end dropped on a road's line cuts that road
addRoad(d, [[300, 100], [300, 500]]);
ok(usesAt(d, [300, 500]).length === 3, "an end on a road's line makes a T (three roads meet)");

// the junction moved: every arm and the lights follow
moveNode(d, centre, [520, 510]);
ok(usesAt(d, [520, 510]).length === 4 && !!signalAt(d, [520, 510]), "the junction moved with its four arms and its lights");

// a stretch to the road's end follows the end
const e = newDesign("check2");
const id = addRoad(e, [[100, 100], [400, 100]]);
e.roads[0].stretches = [{ from: 0, to: 300, lanesForward: 2, lanesBackward: 1, turnForward: [["left"], ["through", "right"]] }];
moveNode(e, [400, 100], [500, 100]);
ok(e.roads[0].stretches?.[0].to === 400, `a stretch that ran to the end runs to the new end (to ${e.roads[0].stretches?.[0].to})`);
const sec = section(e.roads[0], e.roads[0].stretches![0]);
ok(sec.lanesForward === 2 && sec.lanesBackward === 1 && sec.strips.length === 3 && sec.carriageway === 9, `the preview section: 2 + 1 lanes, 9 m (${sec.carriageway})`);
void id;

// the junction taken apart: its lights go with it
deleteNode(d, [520, 510]);
ok(d.signals.length === 0, "deleting the junction's point drops its lights");
ok(d.crossings.every(x => d.roads.some(r => r.id === x.road)), "no crossing left on a road that is gone");

// the stale area a rebuild greys (#2097): an edit's tiles and their margin, not the whole plan; the frame changed: all of it
const ex = readDesign(example);
const moved = clone(ex);
const a0 = moved.roads.find(r => r.id === "A0")!;
moveNode(moved, a0.points[0], [a0.points[0][0] + 20, a0.points[0][1]]);
const changedRoads = ex.roads.filter(r => JSON.stringify(r) !== JSON.stringify(moved.roads.find(x => x.id === r.id))).map(r => r.id);
ok(changedRoads.join() === "A0", `an edit of a loaded design changes that road alone, the others byte for byte as loaded (${changedRoads.length}: ${changedRoads.slice(0, 5).join(", ")})`);
const stale = staleTiles(ex, moved);
ok(stale !== "all" && stale.size >= 1 && stale.size <= 4 && stale.has("0,2"), `a dead end moved greys its own tiles only (${stale === "all" ? "all" : [...stale].join(" ")} of ${ex.area.tilesE * ex.area.tilesN})`);
const renamed = clone(ex);
renamed.name = "other";
ok(staleTiles(ex, renamed) === "all", "a renamed design (a whole build) greys all of it");
ok((staleTiles(ex, clone(ex)) as Set<string>).size === 0, "no edit, nothing grey");

// explicit cross sections (#2113): the example with them round-trips, its section is its strips as given, centred on the
// carriageway's middle; the rules' preview turned into strips keeps the road's counts; a schema 1 design reads as 2
const explicitPath = fileURLToPath(new URL("../RoadGen/Design/examples/explicit-sections.json", import.meta.url));
const explicitText = readFileSync(explicitPath, "utf8").replace(/\r\n/g, "\n");
const xd = readDesign(explicitText);
ok(writeDesign(xd) === explicitText.replace(/\n$/, ""), `the explicit example round-trips byte for byte (${explicitText.length} bytes)`);
const a1 = section(xd.roads.find(r => r.id === "A1")!);
ok(a1.explicit && a1.strips.map(x => `${x.kind} ${x.width}`).join(", ") === "sidewalk 2, lane 3, lane 3.25, bikeLane 1.5, sidewalk 2",
  `the 3.0 + 3.25 m road's section is its strips (${a1.strips.map(x => x.width).join(" ")})`);
ok(Math.abs(a1.carriageway - 7.75) < 1e-9 && Math.abs(a1.left - (-2 - 7.75 / 2)) < 1e-9 && a1.strips[3].dir === 1,
  `its carriageway 7.75 m on the line's middle (left edge ${a1.left}), the bike lane going forward`);
const b1 = section(xd.roads.find(r => r.id === "B1")!);
ok(b1.strips[1].kind === "parking" && Math.abs(b1.left - (-3 - 8 / 2)) < 1e-9, `the asymmetric road: parking on the left, carriageway 8 m centred (left edge ${b1.left})`);
const ruled = xd.roads.find(r => r.id === "C1")!;
const rp = ruleProfile(ruled);
ok(rp.filter(x => x.kind === "lane").length === 2 && rp.filter(x => x.kind === "sidewalk").length === 2 && rp.every(x => x.width >= 1.5),
  `the rules' preview as strips: ${rp.map(x => `${x.kind} ${x.width}`).join(", ")}`);
const old = readDesign(example.replace("\"schema\": 2", "\"schema\": 1"));
ok(old.schema === 2, "a schema 1 design reads as schema 2");

console.log(bad === 0 ? "[editor-check] RESULT: ok" : `[editor-check] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
