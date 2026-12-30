// Building body, shared by every style's building wrapper (ps1_building). Each wrapper is
// shader_type, render_mode, its defines, then this include.

#include "res://shaders/common/world.gdshaderinc"
// where the far buildings turn into their boxes, m (Terrain/ChunkManager from LodPolicy.BuildingBoxFromM, #1216)
global uniform float world_building_box_from;
// the night windows' clock (#3284, World/DayNight): the local hour, 1 on a Saturday or Sunday; written on change
global uniform vec2 world_clock;
#include "res://shaders/common/retro.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/common/sightline.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"
#include "res://shaders/world_origin.gdshaderinc"

// Buildings take their base colour from baked vertex colours (kind + roof/wall + age)
// and get the same PS1 treatment as the terrain: vertex snap, quantised sun from a
// screen-derivative flat normal, Bayer dither, distance fog.

uniform float light_levels = 5.0;
uniform float fog_start = 3500.0;
uniform float fog_end = 8000.0;
uniform vec3 fog_color : source_color = vec3(0.72, 0.78, 0.86);

uniform vec3 window_color : source_color = vec3(0.16, 0.19, 0.24);
uniform vec3 window_lit : source_color = vec3(0.95, 0.82, 0.52);
uniform float window_spacing = 3.2;
// how deep the fake room behind a window runs, metres (min, max; picked per window)
uniform vec2 room_depth = vec2(3.0, 5.5);

// --- occupied buildings (Interiors/InteriorManager, via ChunkManager.SetOccupancy) --------
// Buildings with players inside: their plan box (world xz centre, half width along the axis,
// half depth across it) and (axis cos, axis sin, how busy 0..1). More of their windows are lit
// and some show a figure moving about the fake room behind the glass.
uniform vec4 occupied_box[8];
uniform vec4 occupied_axis[8];
uniform int occupied_count = 0;

// --- open doors (Interiors/DoorPortals, via ChunkManager.SetOpenDoors) --------------------
// Doors whose portal is showing: the doorway frame's origin (on the sill, in the facade's plane)
// and half its width, then (outward x, outward z, its height). Their baked closed leaf and handle
// (BuildingMeshBuilder.AppendDoor: 6..11 cm proud, inside the opening) are dropped, so the
// portal can stand right on the facade. The frame, lintel and doorstep stay: beside, above and
// below the opening. The leaf's foot, inside the doorstep, goes too, but only in the leaf's own
// plane: the step has no back face, and looking out from inside, the foot showed through it.
uniform vec4 open_door_box[16];
uniform vec4 open_door_axis[16];
uniform int open_door_count = 0;

bool open_door_leaf(vec3 p) {
    for (int i = 0; i < 16; i++) {
        if (i >= open_door_count) {
            break;
        }
        vec3 d = p - open_door_box[i].xyz;
        vec2 o = open_door_axis[i].xy;
        float out_ = d.x * o.x + d.z * o.y;
        float along = d.z * o.x - d.x * o.y;
        // a hair inside the opening: the jambs' and the lintel's own faces bound it exactly
        if (abs(along) >= open_door_box[i].w - 0.002 || d.y >= open_door_axis[i].z - 0.002) {
            continue;
        }
        // leaf and handles above the step; below its top (12 cm), the leaf's plane alone
        if ((out_ > 0.045 && out_ < 0.125 && d.y > 0.125)
            || (out_ > 0.05 && out_ < 0.07 && d.y > -0.01 && d.y < 0.119)) {
            return true;
        }
    }
    return false;
}

// garages (BuildingMeshBuilder flags them in UV2.y): the sign's light face over the door (lit
// from behind at night), and a painted stripe under the eave that reads from across the valley
uniform vec3 garage_sign : source_color = vec3(0.97, 0.95, 0.88);
uniform vec3 garage_stripe : source_color = vec3(0.82, 0.24, 0.12);

varying vec3 world_pos;
// What a wall's vertices say of it, in one varying: 32 is the limit, the renderer's own ones counted (Mobile has more of
// them), and over it the shader does not compile and only an error line says so (tools/shadercheck.sh, #3367). A new
// number goes into a free component, not into a varying of its own.
varying vec4 wall_says;
#define storey_count wall_says.x   // whole storeys in the wall; grid stops below this
#define relief_dress wall_says.y   // (town_dress)
#define relief_len wall_says.z
#define blind_from wall_says.w     // from which storey its windows have blinds (#3253, WindowBlinds.From): 0 none, 1 every storey, 2 from the first

#ifdef STYLE_REAL
#include "res://shaders/body/building_real.gdshaderinc"
varying flat vec2 rs_says;
#define rs_clad rs_says.x      // 1 a glass tower banded with bright panels (real_clad_tower), of its baked colour: weather would shift it
#define rs_house rs_says.y     // a number of the building's own, 0 without storeys: its storey height, as measured, is no other's
varying flat vec3 rs_plaster;   // a village house's own render (real_plaster), r < 0 where the baked colour stays
varying flat vec4 rs_corner;    // where the triangle's first vertex stands on the map: the same for all of a door's leaf; zw: 1 where the wall run only bends at its start, its far end (BuildingMeshBuilder.BluntEndStep). One varying: 32 is the limit
// the realistic styles' surface goes through every wall function; the other styles' have no such argument
#define SURF_ARG , inout RealSurf rs
#define SURF , rs
#else
#define SURF_ARG
#define SURF
#endif

varying vec2 facade_in;   // x = metres along the facade, y = storey coordinate (<0 = none); fragment() reads it as `facade`
varying float base_drop;  // a plain wall's, a dressed base's, a semi-basement wall's (#2777): metres the ground lies under the floor here (under 0: over it), -100 not known
varying vec4 wall_frame; // xy = the wall's horizontal tangent (x, z), z = storey height in metres (the mesh's own frame);
                         // w = its building's night windows (#3284, CUSTOM3: the use whole, the building's seed in the fraction; 0 the old rule).
                         // A vec4 takes the one slot a vec3 did: no varying more (#3367)
// wall_frame's direction in world space (#1799): the wall's tangent, a pitched roof's up-slope, a solar roof's across
// direction, turned by MODEL_MATRIX. A building mesh is built in its tile's frame, and an earth leaf's stand-in node is
// turned in the world (far from Switzerland by a lot): read as a world direction, the fake rooms behind the glass and
// the window reveals were turned against their wall. A flat-world tile's node is not turned: the same values.
varying vec3 wall_dir;

float hash(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

// A house's own number, 0..1, from what the bytes of its baked colour leave over 5, its seed (FacadeColours.Own): one choice for the
// whole house, the same on the flat map and on Earth (#3052, #3089; a hash of a 24 m ground cell split a house at the cell's
// edge, and its storey height is a centimetre other on the two maps).
float own_number(vec3 baked) {
    vec3 digit = mod(floor(baked * 255.0 + 0.5), 5.0);
    return (dot(digit, vec3(1.0, 5.0, 25.0)) + 0.5) / 125.0;
}

// How busy the building at p is: 0 nobody inside, up to 1.
float occupancy(vec3 p) {
    float busy = 0.0;
    for (int i = 0; i < 8; i++) {
        if (i >= occupied_count) {
            break;
        }
        vec2 d = p.xz - occupied_box[i].xy;
        vec2 ax = occupied_axis[i].xy;
        if (abs(dot(d, ax)) < occupied_box[i].z + 0.6 && abs(dot(d, vec2(-ax.y, ax.x))) < occupied_box[i].w + 0.6) {
            busy = max(busy, occupied_axis[i].z);
        }
    }
    return busy;
}

// --- night windows by the hour and the building's use (#3284; Terrain/NightWindows is the twin on the CPU: keep the two alike)
// wall_frame.w: 1 a home, 2 offices, 3 a shop under homes or offices, 4 works, 5 a public building; 0 the old rule. A window
// is lit where its own hash is over night_lit_from: the hour slides the threshold, so the same windows go out first every night.

float nw_home(float t) {
    float late = smoothstep(21.5, 25.0, t);
    float morning = 0.25 * smoothstep(29.5, 30.5, t) * (1.0 - smoothstep(31.0, 33.0, t));
    return 0.10 + 0.60 * smoothstep(15.5, 19.5, t) * (1.0 - late) + 0.02 * late + morning;
}

float nw_office(float t) {
    float working = (1.0 - smoothstep(17.5, 19.5, t)) + smoothstep(30.5, 32.0, t);
    float evening = 1.0 - smoothstep(20.5, 21.5, t);
    return 0.03 + mix(1.0, 0.15, world_clock.y) * (0.55 * working + 0.12 * evening);
}

// the hour from noon to the next noon (12..36), shifted by the building's own habit, up to 3/4 h either way
float nw_hours(float seed) {
    float h = mod(world_clock.x + (seed - 0.5) * 1.5 + 48.0, 24.0);
    return h < 12.0 ? h + 24.0 : h;
}

// the use and seed as the mesh stores them (NightWindows.Code: the seed in thousandths). The varying drifts in its last bits
// across a triangle, and the hash makes that drift a lit or dark pixel: a speckled window. Back on the grid, a facade is one value.
float nw_code() {
    return floor(wall_frame.w * 1000.0 + 0.5) / 1000.0;
}

// a window's own salt: its building's seed, so two houses' windows are not lit alike
vec2 nw_salt() {
    float seed = fract(nw_code());
    return vec2(seed * 61.7, seed * 13.1);
}

// the share of this window's kind lit at full night; cell = (column along the wall, under 0 the mean over the columns; storey,
// 0 the ground floor)
float night_share(vec2 cell) {
    float code = nw_code();
    if (code < 0.5) return 0.65;
    float use = floor(code), seed = fract(code);
    float t = nw_hours(seed);
    bool ground = cell.y < 1.0;
    if (use < 1.5) return nw_home(t);
    if (use > 2.5 && use < 3.5) {
        // a shop's window: lit while open and through the evening, then one in three keeps its display lit
        if (ground) return 0.33 + 0.55 * ((1.0 - smoothstep(21.5, 22.5, t)) + smoothstep(30.5, 31.5, t));
        if (seed < 0.5) return nw_home(t);
    }
    if (use > 3.5 && use < 4.5)
        return 0.03 + mix(1.0, 0.15, world_clock.y) * 0.25 * ((1.0 - smoothstep(17.5, 19.5, t)) + smoothstep(30.5, 32.0, t));
    float s = nw_office(t);
    if (use > 4.5) return max(0.10, s * 0.8) + (ground ? 0.15 : 0.0);
    // offices: the lobby, a cleaners' floor in five from half past six to nine, a stairwell's column in fourteen all night
    if (ground) s = max(s, 0.25 + 0.20 * (1.0 - smoothstep(21.5, 22.5, t)));
    if (hash(vec2(cell.y, seed * 71.0)) < 0.2) s = mix(s, 0.9, smoothstep(18.5, 19.0, t) * (1.0 - smoothstep(21.0, 21.5, t)));
    // (cell.x under 0: a far facade's mean over its columns, ont_tower_far: the stairwells at their share, never one column's
    // draw for the whole wall, which lit a far office block all night)
    if (cell.x < 0.0) s = mix(s, 0.95, 0.07);
    else if (hash(vec2(cell.x, seed * 53.0 + 1.7)) < 0.07) s = 0.95;
    return s;
}

// a window's hash is over this, it is lit (before the players inside)
float night_lit_from(vec2 cell) {
    return mix(0.86, 1.0 - night_share(cell) - 0.2 * world_lights, world_night * world_lamps);
}

// the window's light: warm in a home, now and then cooler or a television's blue; neutral white in offices and works
vec3 night_tone(vec2 cell) {
    float code = nw_code();
    if (code < 0.5) return vec3(1.0);
    float use = floor(code), seed = fract(code);
    bool home = use < 1.5 || use > 2.5 && use < 3.5 && cell.y >= 1.0 && seed < 0.5;
    if (use > 2.5 && use < 3.5 && cell.y < 1.0) return vec3(1.0);
    vec3 lit = max(window_lit, vec3(0.05));
    vec2 c = cell + nw_salt();
    // offices, works, public: a neutral white near 4000 K, about two thirds as bright as a home's window (luminance 0.54 against
    // 0.83), each pane a little brighter or dimmer than the next
    if (!home) return vec3(0.62, 0.53, 0.43) * (0.88 + 0.24 * hash(c + 6.7)) / lit;
    float r = hash(c + 5.1);
    if (r < 0.06) return vec3(0.42, 0.56, 0.95) * 0.75 / lit;
    if (r < 0.30) return vec3(0.93, 0.88, 0.74) / lit;
    return vec3(0.85 + 0.30 * hash(c + 8.8));
}

#ifdef STYLE_REAL
#define ROOM_REAL_GLASS
#endif
#include "res://shaders/common/room_behind.gdshaderinc"

// A church nave's one tall window row: leaded coloured glass, no room behind it.
vec3 stained_glass(vec2 q, vec2 cell, bool lit) {
    vec2 g = floor(q / 0.32);
    vec2 f = fract(q / 0.32);
    float k = hash(g + cell * 3.1);
    vec3 c = k < 0.25 ? vec3(0.55, 0.10, 0.10) : k < 0.5 ? vec3(0.12, 0.22, 0.55)
           : k < 0.75 ? vec3(0.70, 0.55, 0.12) : vec3(0.14, 0.42, 0.20);
    if (f.x < 0.1 || f.y < 0.1) {
        c = vec3(0.05); // lead
    }
    return c * (lit ? 1.4 : mix(0.7, 0.25, world_night));
}

// --- facade relief ---------------------------------------------------------------------
// Depth without geometry, in the facade frame the windows use (u along, v up the storey, d into
// the wall): the glass sits `window_recess` behind the facade and the view ray is traced into
// the opening, so the jambs, the head and the sill show and shift with the camera; a stone sill
// stands under each window, a string course at each floor slab, a plinth at the foot, and part
// of the houses have louvred shutters. All of it fades with the window grid at a distance.
uniform float window_recess = 0.22;
uniform float plinth_height = 0.45;

// Follows the view ray d (along, up, into) from q on the facade into an opening [lo, hi] set
// `depth` into the wall. Returns the distance travelled; side 0 = the glass, 1 = a jamb,
// 2 = the head, 3 = the sill.
float recess_trace(vec2 q, vec3 d, vec2 lo, vec2 hi, float depth, out int side) {
    float tg = depth / max(d.z, 1e-4);
    float tu = d.x > 1e-4 ? (hi.x - q.x) / d.x : (d.x < -1e-4 ? (lo.x - q.x) / d.x : 1e6);
    float tv = d.y > 1e-4 ? (hi.y - q.y) / d.y : (d.y < -1e-4 ? (lo.y - q.y) / d.y : 1e6);
    float t = min(tg, min(tu, tv));
    side = t == tg ? 0 : (t == tu ? 1 : (d.y > 0.0 ? 2 : 3));
    return t;
}

// 0 where a point z deep in the recess is in the reveals' shadow, else 1. s = the sun in the
// facade frame (along, up, out of the wall); a sun behind the wall or below the horizon leaves
// the whole wall in shade already, so nothing more is taken off.
float recess_sun(vec2 q, float z, vec3 s, vec2 lo, vec2 hi) {
    if (s.z <= 0.02 || s.y <= 0.0) {
        return 1.0;
    }
    vec2 e = q + s.xy * (z / s.z);
    return (e.x > lo.x && e.x < hi.x && e.y > lo.y && e.y < hi.y) ? 1.0 : 0.0;
}

// Louvred shutter at q (metres inside the leaf of width w, height h): a frame and slats whose
// tops catch the sky and whose undersides fall into shade. `fine` fades the slats into the
// leaf's average shade as they near a pixel.
vec3 shutter(vec2 q, float w, float h, vec3 paint, float fine) {
    if (q.x < 0.05 || q.x > w - 0.05 || q.y < 0.05 || q.y > h - 0.05) {
        return paint;
    }
    float f = fract(q.y / 0.075);
    return paint * mix(0.93, mix(0.68, 1.18, f), fine);
}

// How fully a feature of `size` metres shows when a pixel spans px metres: gone under ~1 px.
float fine_detail(float size, float px) {
    return clamp(size / max(px, 1e-4) - 1.0, 0.0, 1.0);
}

// 0 below `edge`, 1 above, blended over `w` (a pixel in the same units) instead of a hard step
float band(float edge, float x, float w) {
    return smoothstep(edge - w * 0.5, edge + w * 0.5, x);
}

// --- the plinth under a lifted ground floor (#2423) ----------------------------------------
// Where the street falls away under a building's lifted ground floor (#2271), facade v < 0 shows: once a plain band up to
// a storey tall on a sloped street. It is a dressed stone base in courses, its top a water table at the floor; a cellar
// vent with iron bars under most window columns; and on a sloped old town's semi-basement run
// (BuildingMeshBuilder.SemiBasementFlag) a row of windows of its own instead. Under the ground it is never seen.
// Outside a town over ground falling 3 m or more under the floor (#2777, `raised`: a dressed base) it is metres of base:
// in the wall's own material (`mat` 0 stone, a regional look's or a town's; 1 render; 2 concrete), its ledge at the floor,
// a few small cellar openings in each storey's depth of it, fewer lower down.
// u metres along the run (the window grid's), d metres under the floor; px metres a pixel spans.
// drop: the ground's depth under the floor here (-100 not known), slope its change along u, off the metres of storeys carried
// down over this base (#2777): an opening whose lower edge the ground covers at either corner is left out (Saillon, Lutry)
vec3 plinth_facade(vec3 col, float u, float d, float storey_h, float px, float legible, bool semi, bool openings,
        bool raised, int mat, float drop, float slope, float off, inout float glass, inout vec3 glow SURF_ARG) {
    vec3 stone = mix(col, vec3(0.70, 0.67, 0.61), 0.6) * 0.86;
    const float course = 0.42;
    const float block = 1.15;
    const float joint = 0.035;
    float k = floor(d / course);
    float f = fract(d / course) * course;     // metres under the course's top
    float bx = u / block + (mod(k, 2.0) > 0.5 ? 0.5 : 0.0);
    float jl = fine_detail(0.05, px) * legible;
    float fd = d;                             // metres under the base's top
    vec3 c = stone * mix(0.95, 1.05, hash(vec2(floor(bx), k) + 3.1) * legible + (1.0 - legible) * 0.5);
#ifdef STYLE_REAL
    c = real_stone_pale(stone, vec2(u, -d), rs);
    if (d < 0.14) c *= 1.12;
    else if (d < 0.18) c *= 0.7;
    rs.wall = c;
#else
    if (raised && mat != 0) {
        // render or concrete, the wall's own tone gone grey and darker toward the ground's splash
        vec3 m = mat == 2 ? mix(col, vec3(0.66, 0.65, 0.62), 0.75) * 0.92 : col * 0.84;
        float grain = hash(floor(vec2(u, d) / 0.25) + 7.7);
        c = m * mix(1.0, mix(0.96, 1.04, grain), legible);
        if (mat == 2) {
            float bd = fract(d / 0.6) * 0.6, bu = fract(u / 1.2) * 1.2;
            if (bd < 0.02) c *= mix(1.0, 0.9, jl);                                          // a formwork board's joint
            else if (abs(bd - 0.3) < 0.025 && abs(bu - 0.6) < 0.025) c *= mix(1.0, 0.55, jl); // a tie hole
        }
        if (fd >= 0.0 && fd < 0.14) {
            c = mix(m, vec3(0.80, 0.78, 0.74), 0.45) * 1.08;                               // the ledge where it begins
            if (fd > 0.10) c *= mix(1.0, 0.65, jl);                                        // its shadow under it
        }
    } else if (d < 0.14) {
        c = mix(stone, mix(col, vec3(0.80, 0.78, 0.73), 0.6), 0.7);                        // the water table at the floor
        if (d > 0.10) c *= mix(1.0, 0.65, jl);                                             // its shadow on the course below
    } else if (f < joint) {
        c *= mix(1.0, 0.62, jl);                                                           // a bed joint, sunk
    } else if (f < joint + 0.05) {
        c *= mix(1.0, 1.10, jl);                                                           // the block's chamfered top in the light
    } else if (fract(bx) * block < joint) {
        c *= mix(1.0, 0.72, jl);                                                           // a head joint
    }
#endif
    if (!openings) return c;

    float cu = fract(u / window_spacing) * window_spacing;   // metres into the window column
    float column = floor(u / window_spacing);
    float r = hash(vec2(column, -1.0) + 11.3);
    if (semi && d < storey_h) {
        // a semi-basement's window under each column, its stone surround, two bars
        float x0 = 0.32 * window_spacing, x1 = 0.68 * window_spacing;
        float y0 = 0.25, y1 = min(storey_h - 0.6, 1.75);   // its head just under the water table: most of it shows where a street meets the wall a metre down
        float full = y1 - y0;
        float sur = 0.12;
        // StoreyFoot.SemiWindowFoot (#2777): its sill and surround over the ground at both its corners, the window shortened
        // to it where a street meets the wall less deep (a Geneva front, Lutry); left out where under a third of it would
        // show. The ground is the walked surface where a road or pavement stands over the terrain (#3238)
        if (drop > -50.0) y1 = min(y1, min(drop + (x0 - cu) * slope, drop + (x1 - cu) * slope) - off - 0.15);
        bool clear = y1 - y0 >= full / 3.0;   // a sliver over the pavement is a slot, not a window (#3238)
        if (clear && cu > x0 - sur && cu < x1 + sur && d > y0 - sur && d < y1 + sur) {
            if (cu > x0 && cu < x1 && d > y0 && d < y1) {
                bool lit = hash(vec2(column, -1.0) + 11.3 + nw_salt()) > night_lit_from(vec2(column, 0.0));
                vec3 win = lit ? window_lit : window_color;
                float bw = (x1 - x0) / 3.0;
                bool bar = abs(fract((cu - x0) / bw + 0.5) - 0.5) * bw < 0.025;
                c = mix(c, bar ? vec3(0.10, 0.10, 0.11) : win, legible);
                glass = bar ? 0.0 : legible;
                if (lit && !bar) glow = win * legible;
            } else {
                c = mix(c, mix(col, vec3(0.82, 0.80, 0.75), 0.65), legible);               // the dressed surround
            }
        }
    } else {
        // a cellar vent under most columns; in a dressed base a few in each storey's depth of it, fewer lower down
        float level = raised ? floor(max(fd, 0.0) / storey_h) : 0.0;
        float vd = raised ? fd - level * storey_h : d;     // metres under the vents' level's top
        float vr = raised ? hash(vec2(column, -2.0 - level) + 11.3) : r;
        float odds = raised ? (level < 0.5 ? 0.45 : 0.2) : 0.72;
        float x0 = 0.40 * window_spacing, x1 = 0.60 * window_spacing;
        float y0 = 0.32, y1 = 0.72, sur = 0.07;
        float vbottom = (raised ? level * storey_h : d - vd) + y1 + off;   // its lower edge, metres under the floor
        bool clear = drop < -50.0 || min(drop + (x0 - cu) * slope, drop + (x1 - cu) * slope) >= vbottom;
        if (clear && fd > 0.0 && vr < odds && cu > x0 - sur && cu < x1 + sur && vd > y0 - sur && vd < y1 + sur) {
            if (cu > x0 && cu < x1 && vd > y0 && vd < y1) {
                float bw = (x1 - x0) / 4.0;
                bool bar = abs(fract((cu - x0) / bw + 0.5) - 0.5) * bw < 0.02;
                vec3 dark = mix(vec3(0.05, 0.05, 0.06), vec3(0.12), clamp((vd - y0) / (y1 - y0), 0.0, 1.0));
                c = mix(c, bar ? vec3(0.22, 0.22, 0.24) : dark, legible);
            } else {
                c = mix(c, mix(col, vec3(0.82, 0.80, 0.75), 0.65), legible);
            }
        }
    }
    return c;
}

// A wall run's length where the vertex knows it (#3052): a town dress's run (1-5) and a regional stone house's (9, 10,
// 11, 15) carry it in relief_len; 0 elsewhere (a plain wall's is unknown, a barn's relief_len is its place).
float known_run(int reg, int dress, float run_len) {
    if (reg == 0 && dress >= 1 && dress <= 5) return run_len;
    if ((reg == 9 || reg == 10 || reg == 11 || reg == 15) && run_len < 998.5) return run_len;
    return 0.0;
}

#ifndef STANDALONE
// --- external blinds (#3253, WindowBlinds): stores a lamelles and roller shutters on a block or house since 1930 ------
// How far down a window's blind is, of its opening's height (0 up in its box, 1 down to the sill): from the window and
// the house, most up by day, more down at night and where the sun stands on the wall; a lit window's at most half down.
float blind_down(vec2 cell, float house, float sun_on, bool lit) {
    float r = hash(cell + vec2(house * 37.0, 3.3));
    float full = mix(0.07, 0.33, world_night) + 0.30 * sun_on;
    float part = mix(0.20, 0.24, world_night) + 0.18 * sun_on;
    float down = r < full ? 1.0 : r < full + part ? 0.2 + 0.6 * hash(cell + vec2(9.1, house * 53.0)) : 0.0;
    return lit ? min(down, 0.5) : down;
}

// A house's blinds (one colour, one kind): aluminium, beige, brown, slate, an old roller's grey-green or, seldom, off-white;
// a third of the houses rollers (flat strips into a box in the lintel), the rest lamellae (a packet at the head when up).
// Darker than a rendered wall, so a lowered one reads as a blind in its opening, not as the wall.
vec3 blind_tone(float house) {
    float k = fract(house * 13.7);
    return k < 0.28 ? vec3(0.50, 0.51, 0.51) : k < 0.46 ? vec3(0.55, 0.49, 0.38) : k < 0.64 ? vec3(0.30, 0.22, 0.15)
         : k < 0.8 ? vec3(0.27, 0.28, 0.29) : k < 0.92 ? vec3(0.36, 0.40, 0.34) : vec3(0.66, 0.65, 0.61);
}

// A blind at y metres under the opening's head: its slats, each lit at its top and shaded under, the line between them
// a gap (lamellae: a lit room shows through it at night) or a groove (a roller); the lines fade out with distance.
vec3 blind_slats(float y, vec3 tone, bool roller, float px, out float gap) {
    float pitch = roller ? 0.05 : 0.08;
    float f = fract(y / pitch);
    float line = fine_detail(pitch * 0.5, px);
    float edge = roller ? smoothstep(0.82, 1.0, f) : smoothstep(0.68, 0.95, f);
    gap = roller ? 0.0 : edge * line;
    vec3 c = tone * mix(1.0, 1.04 - 0.12 * f, line);
    return mix(c, tone * 0.5, edge * line * 0.75);
}

#endif

// A balcony's awning (#3253, Balconies.AwningOf): its house's muted canvas (orange-brown, olive, grey-blue, beige, wine,
// grey), a code from 6 up striped with cream every 0.2 m along. How far out it is, of the way to the balcony's front, from
// the balcony's own fraction: most out on a sunny day, nearly all rolled in at night; rolled in, only its box shows.
float awning_out(float own) {
    float sun_day = smoothstep(0.08, 0.35, normalize(world_sun_dir).y) * (1.0 - world_night);
    float out_share = 0.15 + 0.6 * sun_day;
    return own < out_share ? 0.45 + 0.55 * fract(own * 7.31) : 0.0;
}

vec3 awning_tone(int code, float along) {
    int k = code % 6;
    vec3 c = k == 0 ? vec3(0.55, 0.30, 0.16) : k == 1 ? vec3(0.38, 0.40, 0.24) : k == 2 ? vec3(0.33, 0.40, 0.47)
           : k == 3 ? vec3(0.68, 0.60, 0.45) : k == 4 ? vec3(0.45, 0.18, 0.17) : vec3(0.48, 0.48, 0.46);
    if (code >= 6 && fract(along / 0.4) > 0.5) c = vec3(0.82, 0.79, 0.70);
    return c;
}

// Where a window's folded shutters may stand along a wall run (#3052): x the first metre clear of the quoins at its start,
// y the last before those at its far end (0: the run's end is unknown, as on a plain wall). The quoins are the widest
// stone of town_dress's historic dress (3) and lowland_wall's and engadin_wall's houses, plus a hand's breadth.
vec2 shutter_clear(int reg, int dress, float run_len) {
    float run = known_run(reg, dress, run_len);
    float q = 0.0;
    if (reg == 0) {
#ifdef STYLE_REAL
        if (dress == 3) q = 0.55;
#else
        if (dress == 3) q = 0.92;
#endif
        if (run <= 4.0) q = 0.0;   // town_dress puts none on a run this short
    } else if (run > 2.0) {
        q = reg == 10 ? 0.55 : reg == 15 ? 0.62 : 0.60;
    }
    float margin = q > 0.0 ? 0.08 : 0.0;
    return vec2(q + margin, run > 0.0 ? run - q - margin : 0.0);
}

// --- a town block's dress (#2459) -------------------------------------------------------------
// BuildingMeshBuilder.Relief: 1 modern (nothing on the walls, a slab edge at the roof), 2 interwar (flat window
// surrounds, a plain string course over the ground floor), 3 historic (moulded surrounds under a keystone lintel, a
// broad string course, a rusticated ground floor, quoins at the run's ends). The tones are the wall's own, lighter
// (S22 colours the walls; a surround is the same render, raised). q = metres in the window cell, lo/hi its opening,
// u metres along the run, run_len the run's length, y_m metres above the floor, px metres a pixel spans.

// 4, 5: a housing estate's block (#2675, BuildingMeshBuilder.EstateDress): over the ground floor a balcony along each
// storey, its slab and concrete parapet standing estate_depth out of the wall; on a loggia block (5) a fin every two window
// columns from the wall out to the front. None of it has a triangle of its own: each pixel of the wall follows the eye's ray
// back out to the balconies' front plane (parallax), so seen along the facade from the pavement the parapets stand in front
// of the windows, the slab's soffit shows from below and a fin's side from beside; the sun (in the wall's frame) throws the
// slab's shadow down the wall behind and a fin's across it, and lights the parapet's coping. view_f: toward the eye, and
// sun_f: toward the sun, both (along, up, out) in the wall's frame. cell_x is the window column, storeys the wall's count.
const vec3 estate_concrete = vec3(0.58, 0.57, 0.53);
const float estate_slab = 0.16, estate_parapet = 1.05, estate_fin = 0.18;

vec3 estate_dress(vec3 col, int dress, vec2 q, float cell_y, float storey_h, float storeys, float cell_w, float u,
        float run_len, float px, vec3 view_f, vec3 sun_f) {
    if (run_len < 3.0 || storeys < 1.5) return col;
    float depth = dress == 5 ? 1.6 : 1.5;
    float k = fine_detail(0.05, px);
    float vz = max(view_f.z, 0.06);
    float rise = clamp(view_f.y / vz, -12.0, 12.0), slide = clamp(view_f.x / vz, -12.0, 12.0);
    // where the ray from the eye through this point of the wall crosses the front plane: the storey there, and the height
    // over its floor (from under its slab, -estate_slab, to under the next one)
    float yd = q.y + depth * rise;
    float shift = floor((yd + estate_slab) / storey_h);
    float fd = yd - shift * storey_h;
    float st = cell_y + shift;
    bool banded = st > 0.5 && st < storeys - 0.5;       // a storey with a balcony at its floor
    bool roofed = st + 1.0 < storeys - 0.5;             // and one over it (whose soffit and shadow it gets)
    float bay = 2.0 * cell_w;
    bool fins = dress == 5 && (banded || roofed && fd > estate_parapet);
    vec3 lit_c = estate_concrete;
    if (fins) {
        float ud = u + depth * slide;
        if (ud > 0.3 && ud < run_len - 0.3 && mod(ud, bay) < estate_fin)
            return lit_c * (sun_f.z > 0.0 ? 1.0 : 0.8);                          // a fin's front edge
        if (floor(ud / bay) != floor(u / bay) && u > 0.3 && u < run_len - 0.3) {
            // the ray crossed a fin between the front and the wall: its side, lit when it faces the sun
            float facing = sign(slide) * sun_f.x;
            return lit_c * (facing > 0.05 ? 0.95 : 0.62);
        }
    }
    if (banded && fd < estate_parapet) {
        // the front: the slab's edge, the parapet's face, its coping lit from above
        vec3 c = lit_c;
        if (fd < 0.0) c *= 0.9;
        else if (fd > estate_parapet - 0.06) c *= mix(1.0, 1.0 + 0.25 * clamp(sun_f.y, 0.0, 1.0), k);
        return c;
    }
    // past the front, the ray meets what lies behind it: the slab overhead from below, the balcony's floor from above, or
    // the wall at this very point (which is col)
    float f0 = fd - depth * rise;
    float soffit = storey_h - estate_slab;
    if (roofed && f0 > soffit) return lit_c * 0.6;                                   // the slab over it, from below
    if (banded && f0 < 0.0) return lit_c * (0.8 + 0.2 * clamp(sun_f.y, 0.0, 1.0));  // the balcony's floor, from above
    if (!(banded || roofed)) return col;
    // the wall behind the balcony: in the slab's shadow when the sun, seen from here, is behind the slab's edge; on a
    // loggia block in a fin's too; a loggia's back wall a shade darker for its depth
    float shade = dress == 5 ? 0.88 : 1.0;
    if (sun_f.z > 0.02) {
        float sz = max(sun_f.z, 0.02);
        float up = f0 + depth * clamp(sun_f.y / sz, 0.0, 40.0);
        if (roofed && up > soffit) shade *= 0.55;
        if (dress == 5) {
            float us = u + depth * clamp(sun_f.x / sz, -40.0, 40.0);
            if (floor(us / bay) != floor(u / bay)) shade *= 0.6;
        }
    }
    return col * shade;
}

vec3 town_dress(vec3 col, int dress, vec2 q, vec2 lo, vec2 hi, float cell_y, float storey_h, float u, float run_len,
        float y_m, bool windowed, bool opening, float px, float legible SURF_ARG) {
    // a moulding a shade lighter than its wall; on a pale wall (where lighter clips to white) a shade darker
    float lum = max(col.r, max(col.g, col.b));
    vec3 raised = mix(col * 1.15 + 0.06, col * 0.8, smoothstep(0.62, 0.82, lum));
#ifdef STYLE_REAL
    raised = rs.trim * mix(0.94, 1.05, real_noise(vec2(u, y_m) / vec2(0.9, 0.42)));   // stone, never the render's own colour: it vanished on a pale wall
#endif
    float k = legible;
    if (dress == 3) {
        // the quoins: long and short stones in turn up each end of the run, a sunk joint round each
        float course = 0.42;
#ifdef STYLE_REAL
        course = 0.32;   // the molasse's own courses (real_molasse)
#endif
        float ci = floor(y_m / course);
        float qw = mod(ci, 2.0) < 1.0 ? 0.92 : 0.58;
        float from_end = min(u, run_len - u);
#ifdef STYLE_REAL
        // stones of 30 and 55 cm; none where the wall only bends
        qw = (u < run_len - u ? rs_corner.z : rs_corner.w) > 0.5 ? 0.0 : mod(ci, 2.0) < 1.0 ? 0.55 : 0.32;
#endif
        if (run_len > 4.0 && from_end < qw && y_m > 0.0) {
            float joint = min(fract(y_m / course) * course, qw - from_end);
            col = mix(col, joint < 0.025 ? col * 0.78 : raised, k * fine_detail(0.05, px));
        }
        // the ground storey's rustication: sunk horizontal joints every course
        if (cell_y < 0.5 && !opening && fract(y_m / course) * course < 0.03 && from_end >= qw)
            col *= mix(1.0, 0.8, k * fine_detail(0.04, px));
    }
    if (dress >= 2) {
        // the string course over the ground floor, and the shadow it casts on the wall under it
        float sc = dress == 3 ? 0.30 : 0.18;
        if (cell_y > 0.5 && cell_y < 1.5 && q.y < sc) {
            float edge = q.y < 0.035 || q.y > sc - 0.03 ? 0.9 : 1.0; // its arrises
            col = mix(col, raised * edge, k * fine_detail(0.06, px));
        } else if (cell_y < 0.5 && q.y > storey_h - 0.09) {
            col *= mix(1.0, mix(0.85, 0.66, (q.y - storey_h + 0.09) / 0.09), k * fine_detail(0.05, px));
        }
    }
    if (dress >= 2 && windowed && !opening) {
        // the surround: jambs and head round the opening, a keystone in the historic head
        float w = dress == 3 ? 0.15 : 0.09;
        float head = dress == 3 ? 0.24 : w;
#ifdef STYLE_REAL
        if (dress == 3) { w = 0.11; head = 0.17; }
#endif
        float mid = (lo.x + hi.x) * 0.5;
        bool key = dress == 3 && abs(q.x - mid) < 0.11 + (q.y - hi.y) * 0.25 && q.y < hi.y + head + 0.07;
        bool jamb = q.x > lo.x - w && q.x < hi.x + w && q.y > lo.y && q.y < hi.y + head;
        if (jamb || key && q.y > hi.y) {
            // its outer arris a fine shadow line; the head's underside over the opening lighter, its top darker
            float dx = min(abs(q.x - (lo.x - w)), abs(q.x - (hi.x + w)));
            float dy = (key ? hi.y + head + 0.07 : hi.y + head) - q.y;
            float line = min(key ? 1.0 : dx, dy) < 0.022 ? 0.72 : 1.0;
            col = mix(col, raised * line * (key ? 1.04 : 1.0), k * fine_detail(0.05, px));
        }
    }
    return col;
}

// --- roof relief -------------------------------------------------------------------------
// BuildingMeshBuilder gives roofs a frame of their own in CUSTOM0.w (0 = none):
// 1, a pitched roof: CUSTOM0.xyz the unit up-slope vector, UV.x metres along the eave, UV2 =
//    (metres up from the eave, the eave-to-ridge length). Tile courses, a gutter, ridge caps.
// 2, a large flat roof with solar panels: CUSTOM0 = (its extent along the building's axis,
//    across it, the across direction's angle), UV.x / UV2.x metres along / across from its edge.
varying float roof_kind;
varying vec2 roof_uv;  // (along, up the slope) or (along, across)
// flat: one value per face. Interpolated it wobbled by a last bit from pixel to pixel, and the
// hash of it (which tiles, where the moss is) flipped whole tiles as the camera crept (#793)
varying flat float roof_len; // eave to ridge, metres

// Tile courses on a pitched roof: beaver tails (17 cm courses, half-offset, rounded ends) or
// pantiles (33 cm courses with a wave across). Each course's butt edge stands proud, faces down
// the slope and shades the course below; a gutter at the eave, capping along the ridge, a little
// moss. q = (along, up from the eave), px = metres a pixel spans.
vec3 roof_tiles(vec3 col, inout vec3 n, vec3 up, vec2 q, float ridge, float px SURF_ARG) {
    float kind = hash(vec2(round(ridge * 20.0) * 0.185, 1.3));   // to 5 cm: a stable seed
    // gone by a 6 cm pixel: its lips and shadow lines are 2-3 cm, and at full strength past that
    // they turned to moire that crawled as the camera moved (#793). Each edge is also smoothed
    // over one pixel (band(), w = a pixel in the pattern's own units).
    float shown = fine_detail(0.06, px);
    if (q.y < 0.14) {
        return mix(col, vec3(0.30, 0.29, 0.27), fine_detail(0.14, px)); // the gutter
    }
    if (q.y > ridge - 0.24) {
        float joint = fract(q.x / 0.42);
        float dark = 1.0 - band(0.08, joint, px / 0.42);
        return mix(col, col * mix(0.9, 0.62, dark), fine_detail(0.07, px)); // ridge caps
    }
#ifdef STYLE_REAL
    return real_roof(col, q, kind, rs);
#endif
    vec3 c;
    float lip = 0.0;   // how much of the pixel is a course's lip: its normal tilts by that much
    vec2 tile;
    if (kind < 0.55) {
        float k = floor(q.y / 0.17);
        float u = q.x / 0.18 + 0.5 * mod(k, 2.0);
        float fx = fract(u) * 2.0 - 1.0;
        float fy = fract(q.y / 0.17);
        float edge = 0.38 * (1.0 - sqrt(max(0.0, 1.0 - fx * fx)));
        tile = vec2(floor(u), k);
        float w = px / 0.17;
        float past = band(edge, fy, w);                  // out of the shadow of the course above
        float on_lip = past * (1.0 - band(edge + 0.12, fy, w));
        c = col * mix(mix(1.04, 0.9, fy), 1.12, on_lip);
        c = mix(col * 0.62, c, past);                    // the course beneath, in this one's shadow
        lip = on_lip;
    } else {
        float k = floor(q.y / 0.33);
        float fy = fract(q.y / 0.33);
        float wave = sin(q.x / 0.21 * 6.2832);
        vec3 along = normalize(vec3(-up.z, 0.0, up.x));
        n = normalize(n + along * wave * 0.35 * shown);
        tile = vec2(floor(q.x / 0.21), k);
        c = col * (1.0 + 0.1 * wave);
        float w = px / 0.33;
        float on_lip = 1.0 - band(0.07, fy, w);
        float under = band(0.9, fy, w);                  // under the next course's edge
        c *= mix(1.0, 1.1, on_lip) * mix(1.0, 0.7, under);
        lip = on_lip;
    }
    c *= 0.93 + 0.14 * hash(tile + kind * 17.0);
    // moss and lichen: patches, thicker toward the damp eave
    float moss = step(0.86, hash(floor(q / 0.9) + kind * 5.0)) * 0.35 + 0.25 * clamp(1.0 - q.y / 1.5, 0.0, 1.0);
    c = mix(c, vec3(0.24, 0.29, 0.14) * (0.8 + 0.4 * hash(tile)), moss * hash(tile + 3.3));
    // weighted, not on/off: a lip's steep normal flipped whole pixels' light as the camera crept (#793)
    n = normalize(mix(n, normalize(n - up * 1.2), shown * lip));
    return mix(col, c, shown);
}

// Solar panels in rows on a large flat roof: 1 x 1.7 m modules tilted toward the south, rows
// 2.7 m apart with each row's shadow behind it, a 1.2 m margin at the roof's edge. Each roof
// has its own age and cell type (black mono or blue poly); the older, the more of its modules
// are yellowed, dusty at the low edge, spotted by birds, cracked, or missing down to the rails.
// q = (along, across) from the roof's edge, ext its extent, ang the across direction's angle.
vec3 solar_field(vec3 col, inout vec3 n, inout float glass, vec2 q, vec2 ext, float ang, float px) {
    float m = 1.2;
    if (q.x < m || q.x > ext.x - m || q.y < m || q.y > ext.y - m) {
        return col;
    }
    vec3 across = vec3(cos(ang), 0.0, sin(ang));
    float sg = across.z >= 0.0 ? 1.0 : -1.0; // +z is south
    float cn = sg > 0.0 ? ext.y - m - q.y : q.y - m; // metres north of the southern margin
    float depth = 1.7;
    float row = floor(cn / 2.7);
    float r = cn - row * 2.7; // from the module's low (south) edge
    float sun_y = clamp(normalize(world_sun_dir).y, 0.05, 1.0);
    float shadow_len = clamp(0.45 * sqrt(1.0 - sun_y * sun_y) / sun_y, 0.15, 0.95);
    float near = fine_detail(0.6, px);
    vec3 avg = mix(col, vec3(0.08, 0.10, 0.16), 0.6);
    if (r > depth) {
        return mix(avg, r < depth + shadow_len ? col * 0.55 : col, near);
    }
    float mi = floor((q.x - m) / 1.02);
    vec2 cell = vec2(mi, row);
    vec2 mq = vec2(q.x - m - mi * 1.02, r);
    if (mq.x > 1.0) {
        return mix(avg, col * 0.4, near); // the gap between two modules
    }
    float roof = hash(vec2(ext.x * 3.1, ext.y * 1.7));
    float age = fract(roof * 7.3);
    float mh = hash(cell + roof * 13.0);
    if (mh < 0.035 * age) {
        // a missing module: the roof and the two rails it sat on
        return mix(avg, abs(mq.y - 0.4) < 0.04 || abs(mq.y - 1.3) < 0.04 ? vec3(0.6) : col * 0.6, near);
    }
    bool mono = roof < 0.5;
    vec3 p = mono ? vec3(0.025, 0.03, 0.045) : vec3(0.07, 0.12, 0.26);
    vec2 cq = mq / vec2(1.0 / 6.0, depth / 10.0);
    if (!mono) {
        p *= 0.85 + 0.3 * hash(floor(cq) + cell * 7.0); // the crystals of each cell
    }
    vec2 cf = fract(cq);
    if (cf.x < 0.05 || cf.y < 0.05) {
        p = mix(p, mono ? vec3(0.1) : vec3(0.33, 0.35, 0.37), fine_detail(0.03, px) * 0.7);
    }
    // ageing: yellowed encapsulant, dust where rain runs off the low edge, droppings, cracks
    p = mix(p, vec3(0.32, 0.30, 0.22), age * 0.3 * hash(cell + 2.0));
    p = mix(p, vec3(0.42, 0.38, 0.30), age * 0.6 * pow(1.0 - r / depth, 6.0));
    if (hash(floor(mq * 12.0) + cell) > 1.0 - 0.015 * age) {
        p = mix(p, vec3(0.85, 0.85, 0.8), fine_detail(0.08, px));
    }
    if (mh > 1.0 - 0.08 * age) {
        vec2 dd = mq - vec2(hash(cell + 4.0), hash(cell + 5.0) * depth);
        float spoke = abs(fract(atan(dd.y, dd.x) * 7.0 / 6.2832 + hash(cell + 6.0)) - 0.5);
        if (spoke < 0.03 && length(dd) < 0.5) {
            p = mix(p, vec3(0.7, 0.72, 0.75), fine_detail(0.03, px)); // a shattered pane
        }
    }
    if (mq.x < 0.025 || mq.x > 0.975 || mq.y < 0.03 || mq.y > depth - 0.03) {
        p = vec3(0.62, 0.64, 0.66) * (1.0 - 0.3 * age); // the aluminium frame
    }
    // tilted 20 degrees toward the south: the sun shades it as a panel, not as the roof
    n = normalize(mix(n, normalize(vec3(0.0, 0.94, 0.0) + across * sg * 0.34), near));
    glass = near;
    return mix(avg, p, near);
}

varying float garage_flag;  // UV2.y: -1 a footing (foundation masonry under a base, plaster in the
                            // realistic style), 0 plain (-0.05 to -0.45: a row house's plain wall, its shutter
                            // seed, #2711; 0.05 a semi-basement, #2423; 0.075 a dressed base, #2777, 0.078 one with a stone base), 1 neon sign, 1.3 a stairwell's glass (#3145),
                            // 2 garage wall (storey_count = eave m),
                            // 3 a wall run too short for a window (bands and plinth only),
                            // 4-23 a castle wall (storey_count = the run's height m; +1 a level head,
                            // +2 its foot on the ground, +4 x its variant; wall_frame.z the run's length)

// --- castles (#859) ---------------------------------------------------------------------
// A castle's wall, drawn after photos of Chillon: v is metres above its wall run's foot, h the
// run's height. Rubble courses of uneven stones, patches and rain streaks, a dark damp foot where
// the wall meets the ground or the lake, two-light Gothic windows and small square ones in rows on
// the upper floors, arrow slits below, and under a level wall head an arched corbel table.

// smooth value noise, for the weathering
float castle_noise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

// A two-light Gothic window, q from its bottom middle (across, up), w x h inside its frame:
// 0 wall, 1 the stone frame and mullion, 2 glass. Each light ends in a pointed (equilateral) head.
int gothic_window(vec2 q, float w, float h) {
    float fw = 0.13;
    if (abs(q.x) > w * 0.5 + fw || q.y < -fw || q.y > h + fw) return 0;
    if (q.y < 0.0 || abs(q.x) < 0.05 || abs(q.x) > w * 0.5) return 1;
    float a = (w * 0.5 - 0.05) * 0.5;               // half a light's width
    float lx = abs(q.x) - 0.05 - a;                  // from that light's middle
    float spring = h - 1.732 * a;                    // where its pointed head starts
    if (q.y < spring) return 2;
    vec2 d = vec2(lx, q.y - spring);
    return (length(d - vec2(a, 0.0)) < 2.0 * a && length(d + vec2(a, 0.0)) < 2.0 * a) ? 2 : 1;
}

// a dressed stone in linear albedo: a rendered castle's quoins, window surrounds and plinth
// (the plateau's grey-green molasse sandstone)
const vec3 castle_dressing = vec3(0.34, 0.35, 0.27);

// Openings, q from the wall run's start and foot. code: 0 wall, 1 the stone frame (and a window's
// mullion, transom or glazing bars), 2 glass, 3 a slit or an empty opening, 4 a shutter.

// a cross-mullioned (Kreuzstock) window, q from its bottom middle, w x h inside its frame
int cross_window(vec2 q, float w, float h) {
    float fw = 0.13;
    if (abs(q.x) > w * 0.5 + fw || q.y < -fw || q.y > h + fw) return 0;
    if (abs(q.x) > w * 0.5 || q.y < 0.0 || q.y > h) return 1;
    if (abs(q.x) < 0.045 || abs(q.y - h * 0.62) < 0.045) return 1;
    return 2;
}

// a stately home's sash window with painted shutters folded back: w x h, the panes in thirds
int manor_window(vec2 q, float w, float h) {
    float fw = 0.14;
    if (abs(q.x) > w + fw || q.y < -fw || q.y > h + fw) return 0;
    if (abs(q.x) > w * 0.5 + fw) return q.y >= 0.0 && q.y <= h ? 4 : 0; // the shutters, one each side
    if (abs(q.x) > w * 0.5 || q.y < 0.0 || q.y > h) return 1;
    if (abs(q.x) < 0.025 || abs(q.y - h / 3.0) < 0.025 || abs(q.y - h * 2.0 / 3.0) < 0.025) return 1;
    return 2;
}

// Variants (BuildingMeshBuilder.CastleRubble..CastleTimbered): 0 coursed rubble, Gothic windows and
// an arched corbel table; 1 whitewashed render, sandstone quoins, cross-mullioned windows; 2 a
// stately home: render, quoins, a cornice, symmetric rows of shuttered windows; 3 a ruin: mossy
// rubble, empty openings; 4 render under a half-timbered top storey (eastern Switzerland); 5 brick
// (Vufflens): stretcher bond, cross windows framed in pale stone, a deep machicolated corbel table.
vec3 castle_wall(vec3 col, vec2 q, float h, float len, bool level, bool foot, int variant, vec2 seed,
                 float paint_pick, float px, inout vec3 glow SURF_ARG) {
#ifdef STYLE_REAL
    if (variant == 5) col = real_brick(col, q, rs);
    else if (variant == 1 || variant == 2 || variant == 4) col = real_render(col, q, true, rs);
    else col = real_rubble(col, q, rs);
#endif
    bool rendered = variant == 1 || variant == 2 || variant == 4;
    bool brick = variant == 5;
#ifdef STYLE_REAL
    if (variant == 3) {
        float moss = smoothstep(0.45, 0.8, castle_noise(q * 0.45 + seed * 2.0));
        col = mix(col, col * vec3(0.55, 0.68, 0.42), 0.5 * moss);
    }
    if (rendered && len > 3.0 && min(q.x, len - q.x) < (fract(q.y) < 0.5 ? 0.95 : 0.55) || rendered && foot && q.y < 1.0) {
        col = real_ashlar(castle_dressing, q, rs);
    }
    rs.wall = col;
#else
    if (brick) {
        // stretcher bond: 0.30 x 0.085 m bricks, every course offset by half, light lime joints,
        // each brick its own firing (some dark, burnt); gone into an even red under a few pixels
        float row = floor(q.y / 0.085);
        float bx = q.x / 0.30 + 0.5 * mod(row, 2.0);
        vec2 ib = vec2(fract(bx) * 0.30, fract(q.y / 0.085) * 0.085);
        float joint = min(min(ib.x, 0.30 - ib.x), min(ib.y, 0.085 - ib.y));
        float fired = hash(vec2(floor(bx), row) + seed);
        col *= mix(1.0, (fired < 0.12 ? 0.62 : 0.86 + 0.26 * fired), fine_detail(0.085, px));
        col = mix(col, vec3(0.42, 0.38, 0.32), step(joint, 0.009) * fine_detail(0.02, px));
        col *= mix(0.88, 1.06, castle_noise(q * vec2(0.22, 0.3) + seed));
        float streak = castle_noise(vec2(q.x * 1.4, q.y * 0.07) + seed * 3.0);
        col *= 1.0 - 0.10 * smoothstep(0.55, 0.92, streak) * smoothstep(0.0, 6.0, q.y);
    } else if (rendered) {
        // lime render: soft patches, faint streaks; dressed stone at the corners and the plinth
        col *= mix(0.94, 1.04, castle_noise(q * vec2(0.3, 0.4) + seed));
        float streak = castle_noise(vec2(q.x * 1.4, q.y * 0.07) + seed * 3.0);
        col *= 1.0 - 0.07 * smoothstep(0.6, 0.92, streak) * smoothstep(0.0, 6.0, q.y);
        float course = floor(q.y / 0.5);
        float qw = mod(course, 2.0) < 1.0 ? 0.95 : 0.55; // long and short quoins in turn
        bool quoin = len > 3.0 && (q.x < qw || q.x > len - qw) && q.y < h - 0.2;
        bool plinth = foot && q.y < 1.0;
        if (quoin || plinth) {
            float jy = min(fract(q.y / 0.5), 1.0 - fract(q.y / 0.5)) * 0.5;
            float jx = min(abs(q.x - qw), abs(q.x - (len - qw)));
            col = castle_dressing * (1.0 + (hash(vec2(course, floor(q.x / 0.9)) + seed) - 0.5) * 0.12);
            col *= mix(1.0, 0.75, step(min(jy, jx), 0.025) * fine_detail(0.03, px));
        }
    } else {
        // rubble: 0.42 m courses, each its own stone length and offset, every stone its own tone
        float row = floor(q.y / 0.42);
        float slen = 0.55 + 0.8 * hash(vec2(row, 1.3) + seed);
        float sx = q.x / slen + hash(vec2(row, 5.1) + seed);
        vec2 in_stone = vec2(fract(sx) * slen, fract(q.y / 0.42) * 0.42);
        float joint = min(min(in_stone.x, slen - in_stone.x), min(in_stone.y, 0.42 - in_stone.y));
        col *= 1.0 + (hash(vec2(floor(sx), row) + seed) - 0.5) * 0.24 * fine_detail(0.4, px);
        col *= mix(1.0, 0.72, step(joint, 0.03) * fine_detail(0.03, px));
        // weathering: broad patches, then rain streaks running down from the head
        col *= mix(0.84, 1.08, castle_noise(q * vec2(0.22, 0.3) + seed));
        float streak = castle_noise(vec2(q.x * 1.4, q.y * 0.07) + seed * 3.0);
        col *= 1.0 - 0.14 * smoothstep(0.55, 0.92, streak) * smoothstep(0.0, 6.0, q.y);
        if (variant == 3) {
            // a ruin: moss and lichen in patches, darker toward its broken head
            float moss = smoothstep(0.45, 0.8, castle_noise(q * 0.45 + seed * 2.0));
            col = mix(col, col * vec3(0.55, 0.68, 0.42), 0.5 * moss);
            col *= mix(1.0, 0.82, smoothstep(h - 3.0, h, q.y));
        }
    }
#endif
    // the foot: damp and dark where it stands in the ground or the lake, green on stone
    if (foot) {
        // the run starts below the ground or the water line, so the band reaches well up
        float fh = 2.6 + 1.2 * castle_noise(vec2(q.x * 0.35, 0.5) + seed);
        float damp = 1.0 - smoothstep(fh - 0.7, fh, q.y);
        col = mix(col, col * (rendered ? vec3(0.62, 0.62, 0.58) : vec3(0.40, 0.45, 0.38)), damp);
    }

    // --- openings ------------------------------------------------------------------------
    int open = 0;
    bool lit = false;
    float rows_from = h;
    bool timbered = variant == 4 && level && h > 7.0;
    float band = timbered ? h - 3.0 : h; // the half-timbered storey's sill
    if (variant == 2) {
        // a stately home: storeys of 3.5 m, windows 2.9 m apart, symmetric about the wall's middle,
        // none too close to the quoins
        for (int k = 0; k < 4; k++) {
            float y0 = 1.1 + float(k) * 3.5;
            // a gable's storeys stop under its slopes, a level wall's under its cornice
            if (y0 + 1.8 > (level ? h - 0.8 : h * 0.7)) break;
            float cu = (q.x - len * 0.5) / 2.9 + 0.5;
            float cx = floor(cu) * 2.9 + len * 0.5; // this column's middle along the run
            if (cx < 1.4 || cx > len - 1.4) continue;
            int w = manor_window(vec2(q.x - cx, q.y - y0), 1.0, 1.8);
            if (w > 0) {
                open = w;
                lit = hash(vec2(floor(cu), float(k) + 7.7) + seed) > mix(0.93, 0.45, world_night * world_lamps);
            }
        }
    } else {
        if (h > 9.0) {
            // up to two rows of windows, 3.8 m apart, the top one 3.4 m under the head (or the band)
            for (int k = 0; k < 2; k++) {
                float y0 = band - 3.4 - float(k) * 3.8;
                if (y0 < max(4.0, h * 0.4)) break;
                rows_from = y0;
                float shift = (hash(vec2(float(k), 9.1) + seed) - 0.5) * 1.6;
                float cu = (q.x + shift) / 3.6;
                float r = hash(vec2(floor(cu), float(k) + 2.0) + seed);
                vec2 wq = vec2((fract(cu) - 0.5) * 3.6, q.y - y0);
                int w = 0;
                if (r < 0.42) {
                    w = variant == 0 || variant == 3 ? gothic_window(wq, 1.1, 1.7) : cross_window(wq, 1.0, 1.5);
                } else if (r < 0.62) {
                    // a small square window
                    w = abs(wq.x) < 0.27 && wq.y > 0.4 && wq.y < 1.1 ? 2
                      : abs(wq.x) < 0.38 && wq.y > 0.29 && wq.y < 1.21 ? 1 : 0;
                }
                if (w > 0) {
                    open = w;
                    lit = hash(vec2(floor(cu), float(k) + 7.7) + seed) > mix(0.93, 0.45, world_night * world_lamps);
                }
            }
        }
        if (open == 0 && h > 4.5 && q.y < band) {
            // arrow slits under the windows, their foot a third of the way up
            float cu = q.x / 5.2;
            float lu = (fract(cu) - 0.5) * 5.2;
            float r = hash(vec2(floor(cu), 0.0) + seed);
            float y0 = clamp(min(h * 0.33, rows_from - 3.0), 1.8, h - 2.4);
            if (r < 0.5) {
                bool slit = abs(lu) < 0.13 && q.y > y0 && q.y < y0 + 1.7;
                bool bar = r < 0.2 && abs(lu) < 0.4 && abs(q.y - (y0 + 0.95)) < 0.1;
                if (slit || bar) {
                    open = 3;
                } else if (abs(lu) < 0.24 && q.y > y0 - 0.1 && q.y < y0 + 1.8) {
                    col *= mix(1.0, 1.1, fine_detail(0.08, px)); // the splayed reveal
                }
            }
        }
    }

    // the half-timbered storey: posts every 1.3 m, sill and head rails, a St Andrew's cross under
    // some windows, small windows between the posts above the sill rail
    if (timbered && q.y > band) {
        float yb = q.y - band;
        float cu = q.x / 1.3;
        float pu = fract(cu) * 1.3;
        float r = hash(vec2(floor(cu), 3.3) + seed);
        bool beam = pu < 0.18 || yb < 0.2 || abs(yb - 1.0) < 0.08 || yb > 2.8;
        if (!beam && yb < 1.0) {
            vec2 d = vec2((pu - 0.18) / 1.12, (yb - 0.2) / 0.8); // the panel, 0..1 both ways
            beam = r < 0.5 && (abs(d.x - d.y) < 0.1 || abs(d.x + d.y - 1.0) < 0.1);
        }
        if (beam) {
            col = mix(col, vec3(0.075, 0.045, 0.025), fine_detail(0.12, px));
            open = 0;
        } else if (yb > 1.25 && yb < 2.45 && pu > 0.42 && pu < 1.06 && r > 0.35) {
            open = 2;
            lit = hash(vec2(floor(cu), 4.4) + seed) > mix(0.93, 0.45, world_night * world_lamps);
        }
    }

    if (open == 1) {
        // the frame: dressed stone round a rubble wall's glass, sandstone round a rendered one's
        // (brick windows are framed in pale molasse, as at Vufflens)
        col = rendered ? mix(col, castle_dressing * 1.1, fine_detail(0.1, px))
            : brick ? mix(col, vec3(0.45, 0.43, 0.37), fine_detail(0.1, px))
            : mix(col, col * 1.16, fine_detail(0.1, px));
    } else if (open == 4) {
        // shutters, one paint a castle (green, grey-blue, ox-blood: COLOR.a), slats across them
        float pick = paint_pick;
        vec3 paint = pick < 0.45 ? vec3(0.03, 0.10, 0.04) : pick < 0.75 ? vec3(0.09, 0.15, 0.19) : vec3(0.20, 0.03, 0.02);
        paint *= mix(1.0, 0.75, step(0.5, fract(q.y / 0.09)) * fine_detail(0.05, px));
        col = mix(col, paint, fine_detail(0.25, px));
    } else if (open >= 2) {
        float legible = fine_detail(open == 3 ? 0.26 : 0.5, px);
        vec3 dark = vec3(0.05, 0.05, 0.06);
        // a ruin's windows are holes: no glass, never lit
        if (open == 2 && variant != 3) {
            dark = lit ? window_lit : window_color * 0.8;
            if (lit) glow = window_lit * legible;
        }
        col = mix(col, dark, legible);
    }

    // under a level head: a rubble fortress's arched corbel table (corbels, round arches, the dark
    // machicolation behind them, the parapet proud above); a stately home's moulded cornice
    if (level && h > 6.0 && (variant == 0 || variant == 5)) {
        float fb = fine_detail(0.2, px);
        // Vufflens's machicolations are deeper: taller arches over longer corbels
        float bh = variant == 5 ? 1.3 : 0.8;
        float yb = q.y - (h - 0.45 - bh);
        if (yb > 0.0 && yb < bh) {
            float k = fract(q.x / 0.85) * 0.85;
            float a = 0.3, cx = 0.25 + a, spring = bh - a - 0.06;
            bool corbel = k < 0.25;
            bool hole = !corbel && (yb < spring || length(vec2(k - cx, yb - spring)) < a);
            col *= corbel ? mix(1.0, 1.08, fb) : hole ? mix(1.0, 0.32, fb) : mix(1.0, 1.02, fb);
        } else if (yb <= 0.0 && yb > -0.16) {
            col *= mix(1.0, 0.76, fb); // the corbels' shadow on the wall
        } else if (yb >= bh) {
            col *= mix(1.0, 1.05, fb);
        }
    } else if (level && variant == 2) {
        float fb = fine_detail(0.12, px);
        if (q.y > h - 0.45 && q.y < h - 0.12) {
            col = mix(col, castle_dressing * 1.25, fb);
        } else if (q.y > h - 0.6 && q.y <= h - 0.45) {
            col *= mix(1.0, 0.72, fb);
        }
    }
    return col;
}

// A tower's style (OntarioHouses.Tower, #2328): an office slab, a glass tower, an apartment tower, a glass condo. Its
// facade is drawn to the far stand-in and on it, never faded to a blank wall: a high-rise reads from across the city.
bool ont_tower(int s) {
    return s == 9 || s == 10 || s == 15 || s == 16;
}

#ifndef STANDALONE
// (a standalone headset or a phone keeps the plain flat windows: the full facade is too big for an Adreno's compiler)
// --- Ontario's facades (#2226, docs/notes/terrain/ontario-houses.md) ---------------------------
// OntarioHouses' style rides in the wall colour's alpha (style / 16; 1 = none, the Swiss facade above): Canadian
// modular brick or clapboard, sash, casement and picture windows in white trim and never a shutter; downtown's
// shopfronts, cornices, office ribbons, curtain walls; a strip mall's storefronts under its sign band.
const vec3 ont_trim = vec3(0.90, 0.90, 0.88);

bool ont_brick_style(int s) {
    return s == 1 || s == 2 || s == 4 || s == 6 || s == 7 || s == 8 || s == 13;
}

// A slab or apartment tower in brick rather than concrete (#2328): OntarioHouses' tower brick is warm, linear red 2.8
// times its blue and up, its precast 2.1 and under. A modern house (14) the same: its ranch brick 2.6 and up, its siding 2.3 and under.
bool ont_warm_brick(int s, vec3 col) {
    return (s == 9 || s == 14 || s == 15) && col.r > 2.45 * col.b;
}

// running bond of Canadian modular brick (0.20 x 0.067 m with its joint), each brick its own firing
vec3 ont_brick(vec3 col, vec2 m, float px SURF_ARG) {
#ifdef STYLE_REAL
    return real_brick(col, m, rs);
#endif
    float f = fine_detail(0.067, px);
    if (f <= 0.0) return col;
    float row = floor(m.y / 0.067);
    float bx = m.x / 0.20 + 0.5 * mod(row, 2.0);
    vec2 ib = vec2(fract(bx) * 0.20, fract(m.y / 0.067) * 0.067);
    float joint = min(min(ib.x, 0.20 - ib.x), min(ib.y, 0.067 - ib.y));
    col *= mix(1.0, 0.88 + 0.22 * hash(vec2(floor(bx), row)), f);
    return mix(col, vec3(0.60, 0.58, 0.54), step(joint, 0.007) * fine_detail(0.02, px) * f);
}

// clapboard siding: 0.18 m laps, a shadow line under each
vec3 ont_siding(vec3 col, vec2 m, float px SURF_ARG) {
#ifdef STYLE_REAL
    return real_siding(col, m, rs);
#endif
    float l = fract(m.y / 0.18);
    return col * mix(1.0, l < 0.13 ? 0.80 : mix(0.98, 1.03, l), fine_detail(0.18, px));
}

// glass at q in its opening [lo, hi]: lit warm, or dark with the sky's sheen toward its head
vec3 ont_glass(vec2 q, vec2 lo, vec2 hi, bool lit) {
#ifdef STYLE_REAL
    if (lit) return mix(window_color * 0.55, window_lit, world_night);
#endif
    if (lit) return window_lit;
#ifdef STYLE_REAL
    return window_color * 0.45;   // the sky in it is a real reflection
#endif
    float up = clamp((q.y - lo.y) / max(hi.y - lo.y, 0.01), 0.0, 1.0);
    return mix(window_color, vec3(0.50, 0.60, 0.70), 0.12 + 0.28 * up);
}

// The facade of an Ontario building: col is the wall's colour, f the facade varying (u metres along, v storeys), sh the
// storey height, count the window storeys, px metres a pixel spans. Writes how much is glass and what glows at night.
vec3 ontario_facade(int s, vec3 col, vec2 f, float sh, float count, float px, float busy, inout float glass, inout vec3 glow SURF_ARG) {
    vec2 m = vec2(f.x, f.y * sh);                 // metres along and up the wall
    float wall_top = count * sh / 0.78;           // BuildingMeshBuilder.Storeys: the window storeys fill 0.78 of the solid
    // a flat-roofed slab, tower or block has no roof in that top 0.22: its storeys go up to a parapet
    if (s == 9 || s == 10 || s == 13 || s == 15 || s == 16) count = max(count, floor((wall_top - 0.8) / sh));
    bool brick = ont_brick_style(s) || ont_warm_brick(s, col);
    if (brick) col = ont_brick(col, m, px SURF);
    else if (s == 3 || s == 5 || s == 14) col = ont_siding(col, m, px SURF);
#ifdef STYLE_REAL
    bool clad = s == 10 && rs_clad > 0.5;
    if (clad) col = real_cladding(m, sh, px, rs);
    else if (!brick && s != 3 && s != 5 && s != 14) col = real_concrete(col, m, rs);
    rs.wall = col;
#endif
    float cw = window_spacing;
    float k = floor(f.y);
    vec2 cell = vec2(floor(f.x / cw), k);
    vec2 q = vec2((fract(f.x / cw) - 0.5) * cw, fract(f.y) * sh); // metres from the cell's middle, up its storey
    float r = hash(cell + 3.3);
    float lit_from = night_lit_from(cell) - busy * 0.45;
    bool lit = hash(cell + nw_salt()) > lit_from;
    float fd = fine_detail(0.05, px);             // a bar, a moulding
    float legible = fine_detail(0.4, px);         // a whole window or shopfront: read until a pixel spans 0.4 m

    // --- the big boxes: metres up the wall, no storeys --------------------------------------------------------
    if (s == 11 || s == 12) {
        float unit = floor(f.x / 8.0);              // a strip mall's tenants, 8 m each
        vec3 sign = hash(vec2(unit, 1.7)) < 0.33 ? vec3(0.62, 0.10, 0.08) : hash(vec2(unit, 1.7)) < 0.66 ? vec3(0.10, 0.22, 0.45) : vec3(0.12, 0.35, 0.20);
        if (s == 11) {
            float uu = fract(f.x / 8.0) * 8.0;
            if (m.y > 3.0 && m.y < 4.1) {
#ifdef STYLE_REAL
                // a plain light box for each tenant on a pale metal band: no name is known, and blocks are no letters
                bool box = m.y > 3.2 && m.y < 3.9 && abs(uu - 4.0) < 2.4;
                col = box ? sign * 0.32 : vec3(0.42, 0.42, 0.40);
                if (box) glow += sign * 0.8;
                return col;
#endif
                col = sign;                          // the sign band, a word of light letters in each tenant's panel
                bool letter = m.y > 3.3 && m.y < 3.8 && abs(uu - 4.0) < 2.2 && fract(uu / 0.45) < 0.62;
                if (letter) { col = vec3(0.97, 0.95, 0.88); glow += col * 0.6; }
            } else if (m.y > 0.3 && m.y < 2.8 && uu > 0.35 && uu < 7.65) {
                bool frame = abs(uu - 4.0) < 0.05 || fract((uu - 0.35) / 1.82) < 0.03 || m.y > 2.72 || m.y < 0.38;
                col = frame ? vec3(0.55, 0.57, 0.60) : ont_glass(vec2(uu, m.y), vec2(0.35, 0.3), vec2(7.65, 2.8), hash(vec2(unit, 9.0) + nw_salt()) > lit_from);
                if (!frame) { glass = 1.0; if (hash(vec2(unit, 9.0) + nw_salt()) > lit_from) glow = window_lit; }
            } else if (m.y >= 2.8 && m.y <= 3.0) {
                col *= 0.75;                         // the canopy's shadow
            }
        } else {
            // a big box: ribbed metal panels, a sign band high up, a glazed entrance where the band's word is
            col *= mix(1.0, fract(f.x / 0.6) < 0.08 ? 0.86 : 1.0, fine_detail(0.06, px));
            float band0 = max(4.0, wall_top - 2.4);
            if (m.y > band0 && m.y < band0 + 1.4) col = mix(col, sign, 0.85);
            if (m.y < band0 && abs(fract(f.x / 60.0) * 60.0 - 30.0) < 4.0 && m.y < 3.2) {
                col = ont_glass(m, vec2(0.0), vec2(1.0, 3.2), lit);
                glass = 1.0;
                if (lit) glow = window_lit;
            }
        }
        return col;
    }

    // --- the cornice of a commercial row or a corner store, over its top storey -------------------------------
    if ((s == 7 || s == 8) && f.y >= count) {
        float t = wall_top - m.y;
        if (t < 0.32) col = mix(col, ont_trim * 0.95, fd);                       // the cornice's moulding
        else if (t < 0.42) col *= mix(1.0, 0.55, fd);                           // its shadow
        else if (t < 0.6) col = mix(col, (fract(f.x / 0.28) < 0.5 ? ont_trim : ont_trim * 0.6), fd); // dentils
        else if (t < 1.2) col *= mix(1.0, 1.12, fd);                            // the frieze
        return col;
    }
    if (f.y >= count - 0.22) return col;

    // --- a shopfront on the ground storey downtown --------------------------------------------------------------
    if ((s == 7 || s == 8) && k < 0.5) {
        bool pier = abs(q.x) > cw * 0.5 - 0.3;
        vec3 fascia = r < 0.33 ? vec3(0.10, 0.22, 0.16) : r < 0.66 ? vec3(0.34, 0.08, 0.08) : vec3(0.08, 0.08, 0.09);
        if (pier) return col;
#ifdef STYLE_REAL
        // a painted shop: the sign band a plain board in a moulding, the name being unknown
        fascia = r < 0.28 ? vec3(0.026, 0.052, 0.040) : r < 0.50 ? vec3(0.085, 0.020, 0.018) : r < 0.80 ? vec3(0.030, 0.031, 0.034) : vec3(0.150, 0.130, 0.095);
        if (q.y > sh - 0.75 && q.y < sh - 0.15) {
            float in_ = min(min(q.y - (sh - 0.75), sh - 0.15 - q.y), cw * 0.5 - 0.3 - abs(q.x));
            float line = in_ < 0.05 ? 1.5 : in_ < 0.075 ? 0.5 : 1.0;
            return mix(col, fascia * mix(1.0, line, fd), legible);
        }
#endif
        if (q.y > sh - 0.75 && q.y < sh - 0.15) {
            col = mix(col, fascia, legible);
            if (q.y > sh - 0.6 && q.y < sh - 0.3 && abs(q.x) < 0.9 && fract(q.x / 0.3) < 0.6) col = mix(col, vec3(0.92, 0.82, 0.48), fd);
            return col;
        }
        vec2 lo = vec2(-cw * 0.5 + 0.38, 0.5), hi = vec2(cw * 0.5 - 0.38, sh - 0.85);
        if (q.y < 0.5) return mix(col, fascia * 1.2, legible);                           // the stall riser
        if (q.y > hi.y || abs(q.x) > hi.x) return mix(col, fascia * 1.1, legible);        // the frame
        bool bar = abs(q.y - (hi.y - 0.45)) < 0.03 || abs(q.x) < 0.03;
#ifdef STYLE_REAL
        if (bar) {
            glass = 1.0 - fd;
            return mix(window_color * 0.45, fascia * 1.1, fd);
        }
#endif
        if (bar) return mix(col, fascia * 1.1, fd);
        glass = 1.0;
        bool shop_lit = lit || world_night * world_lamps > 0.5 && r > 0.3;
        if (shop_lit) glow = window_lit;
        return ont_glass(q, lo, hi, shop_lit);
    }

    // --- a glass condo (#2328): floor-to-ceiling glass, a white slab edge at each floor, glass balconies -----------
    if (s == 16) {
        float mull = fract(f.x / 1.5);
        float bay = floor(f.x / (2.0 * cw));
        bool balcony = k >= 1.0 && hash(vec2(bay, 4.1)) < 0.55;     // whole stacks of balconies up the tower
        if (q.y < 0.28) return mix(col, vec3(0.88, 0.89, 0.88), legible);        // the slab's white edge
        if (balcony && q.y < 1.35) {
            // the balcony's glass rail with its top bar, the glass wall behind it
            if (q.y > 1.27) return mix(col, vec3(0.80, 0.82, 0.83), fd);
            vec3 behind = ont_glass(q, vec2(0.0, 0.28), vec2(1.0, sh), false);
            return mix(col, mix(behind, vec3(0.70, 0.80, 0.82), 0.35), legible);
        }
        if ((mull < 0.03 || mull > 0.97) && fine_detail(0.04, px) > 0.0) return mix(col, vec3(0.34, 0.36, 0.38), fd);
        bool on = hash(vec2(floor(f.x / 1.5), k) + nw_salt()) > lit_from;
        vec3 g = mix(ont_glass(q, vec2(0.0, 0.28), vec2(1.0, sh), on), col * 1.2, on ? 0.0 : 0.35);
        glass = 1.0;
        if (on) glow = window_lit;
        return g;
    }

    // --- an office slab's ribbons, a glass tower's curtain wall ------------------------------------------------
    if (s == 9 || s == 10) {
        float mull = fract(f.x / 1.6);
        bool mullion = (mull < 0.035 || mull > 0.965) && fine_detail(0.04, px) > 0.0;
        float g0 = s == 10 ? 0.0 : (k < 0.5 ? 0.15 : 0.95), g1 = s == 10 ? sh : sh - (k < 0.5 ? 0.3 : 0.45);
#ifdef STYLE_REAL
        if (clad) {
            // ribbons of dark glass between the bright panels, a shop window's height at the street
            vec2 band = real_ribbon(sh, k);
            if (q.y < band.x || q.y > band.y) return col;
            if (mullion || q.y < band.x + 0.05 || q.y > band.y - 0.05) {
                glass = 1.0 - fd;   // a bar too thin to read goes back to glass, not to the panels' white
                return mix(window_color * 0.45, vec3(0.060, 0.064, 0.068), fd);
            }
            bool room = hash(vec2(floor(f.x / 1.6), k) + nw_salt()) > lit_from;
            glass = 1.0;
            if (room) glow = window_lit;
            return ont_glass(q, vec2(0.0, band.x), vec2(1.0, band.y), room);
        }
#endif
        if (q.y < g0 || q.y > g1) return s == 10 ? col : mix(col, col * 1.05, fd);
        bool spandrel = s == 10 && (q.y < 0.85 || q.y > sh - 0.12);
#ifdef STYLE_REAL
        if (mullion || (s == 10 && abs(q.y - 0.85) < 0.025)) {
            glass = 1.0 - fd;
            return mix(window_color * 0.45, vec3(0.075, 0.080, 0.085), fd);
        }
#endif
        if (mullion || (s == 10 && abs(q.y - 0.85) < 0.025)) return mix(col, vec3(0.30, 0.32, 0.34), fd);
        bool on = hash(vec2(floor(f.x / 1.6), k) + nw_salt()) > lit_from;
        vec3 g = ont_glass(q, vec2(0.0, g0), vec2(1.0, g1), on && !spandrel);
        if (s == 10) g = mix(g, col * 1.25, spandrel ? 0.75 : 0.35);
        glass = 1.0;
        if (on && !spandrel) glow = window_lit;
        return g;
    }

    // --- houses and blocks: one window to a cell ------------------------------------------------------------
    float hw = 0.48, y0 = 0.85, y1 = min(sh - 0.45, 2.45);
    int kind = 0; // 0 sash, 1 casement pair, 2 picture, 3 slider
    if (s == 5) { if (r < 0.35 && k < 0.5) { hw = 1.0; y0 = 0.9; y1 = 2.1; kind = 2; } else { hw = 0.55; y0 = 0.95; y1 = 2.05; kind = 1; } }
    else if (s == 6) { hw = 0.85; y0 = 1.0; y1 = 2.05; kind = 3; }
    else if (s == 14) { hw = 0.6; y0 = 0.8; y1 = 2.2; kind = 1; }
    else if (s == 15) { hw = 0.7; y0 = 0.9; y1 = min(sh - 0.4, 2.2); kind = 3; }
    else if (s == 7 || s == 8) { hw = 0.5; y0 = 0.75; y1 = sh - 0.55; }
    // a cell of a short wall run with no room for it keeps its wall (BlankWallFlag already took the runs too short)
    vec2 lo = vec2(-hw, y0), hi = vec2(hw, y1);
    float trim = (brick ? 0.05 : 0.1);
    bool in_trim = abs(q.x) < hw + trim && q.y > y0 - trim && q.y < y1 + trim;
    bool in_glass = abs(q.x) < hw - 0.06 && q.y > y0 + 0.06 && q.y < y1 - 0.06;

    // the balconies of an apartment tower: a slab edge at each floor, rails across every other bay
    if (s == 15 && k >= 1.0) {
        bool balcony = r < 0.5 && abs(q.x) < cw * 0.5 - 0.1;
        if (q.y < 0.16 && balcony) return mix(col, vec3(0.84, 0.83, 0.80), legible);
        if (balcony && q.y < 1.05) {
            bool picket = fract(q.x / 0.12) < 0.3 || q.y > 0.98;
            return mix(col, picket ? vec3(0.22, 0.24, 0.26) : col * 0.82, legible);
        }
    }
    if (in_glass) {
        // the sash's meeting rail, the casements' mullion, the slider's meeting stile; 2-over-2 muntins on a Victorian sash
        float mid = (y0 + y1) * 0.5;
        bool bar = (kind == 0 && abs(q.y - mid) < 0.035) || ((kind == 1 || kind == 3) && abs(q.x) < 0.03)
            || (kind == 0 && (s == 1 || s == 4 || s == 8) && abs(q.x) < 0.018);
        if (bar && fine_detail(0.03, px) > 0.0) return mix(col, ont_trim, fd);
        glass = legible;
        if (lit) glow = window_lit * legible;
        return mix(col, ont_glass(q, lo, hi, lit), legible);
    }
    if (in_trim) {
        // the frame, with a shadow along its head and one jamb inside the opening
        bool reveal = abs(q.x) < hw && q.y > y0 && q.y < y1 && (q.y > y1 - 0.06 || q.x < -hw + 0.06);
        return mix(col, reveal ? ont_trim * 0.7 : ont_trim, legible);
    }
    if (brick && abs(q.x) < hw + 0.12) {
        // over a brick window: a segmental arch of rubbed brick on a Victorian front, a soldier course on a later one
        bool arch = s == 1 || s == 2 || s == 4 || s == 7 || s == 8;
        float spring = y1 + trim;
        float crown = arch ? 0.1 * (1.0 - (q.x * q.x) / ((hw + 0.12) * (hw + 0.12))) : 0.0;
        if (q.y > spring && q.y < spring + 0.22 + crown) {
            vec3 v = arch ? mix(col * 1.18, vec3(0.86, 0.76, 0.56), 0.25) : col * 0.9;
            float joints = fract(q.x / 0.067) < 0.12 ? 0.85 : 1.0;
            return mix(col, v * joints, legible);
        }
        // the stone sill
        if (q.y < y0 - trim && q.y > y0 - trim - 0.09) return mix(col, vec3(0.80, 0.78, 0.72), legible);
        if (q.y < y0 - trim - 0.09 && q.y > y0 - trim - 0.16) return col * mix(1.0, 0.75, legible);
    }
    // a band of trim at each floor on a siding house: the skirt board at its foot
    if (!brick && m.y < 0.35) return mix(col, ont_trim * 0.8, legible);
    return col;
}
#endif

#ifndef STANDALONE
// A tower's facade from afar (#2328): what its storeys average to once a window is under a pixel. Each storey's glass
// band (its share of the storey and of the wall across) is box-filtered over the pixel, so the floors read as stripes
// while a storey spans a couple of pixels and as the facade's mean tone past that: glass and its night lights, the
// slab edges of a condo. Takes over from ontario_facade as `detail` (storeys a pixel spans) passes 0.6.
vec3 ont_tower_far(int s, vec3 col, vec2 f, float sh, float count, float detail, float busy, inout float glass, inout vec3 glow) {
    float wall_top = count * sh / 0.78;
#ifdef STYLE_REAL
    bool clad = s == 10 && rs_clad > 0.5;
    if (clad) col = real_clad;
#endif
    if (f.y >= max(count, floor((wall_top - 0.8) / sh)) - 0.05) return col;   // the parapet
    if (ont_warm_brick(s, col)) col = col * 0.92;                            // brick's joints, averaged
    // the glass band up a storey, as fractions of it, and its share along the wall
    vec2 b = s == 9 ? vec2(0.95, sh - 0.45) / sh : s == 15 ? vec2(0.9, min(sh - 0.4, 2.2)) / sh
        : s == 16 ? vec2(0.28 / sh, 1.0) : vec2(0.0, 1.0);
#ifdef STYLE_REAL
    if (clad) b = real_ribbon(sh, 1.0) / sh;
#endif
    float across = s == 15 ? 1.4 / window_spacing : s == 9 ? 0.93 : 0.97;
    float v = fract(f.y), w = max(detail, 1e-4);
    float cov = clamp((min(v + 0.5 * w, b.y) - max(v - 0.5 * w, b.x)) / w, 0.0, 1.0);
    cov = mix(cov, b.y - b.x, smoothstep(0.35, 1.0, w)) * across;
    vec3 g = mix(window_color, vec3(0.50, 0.60, 0.70), 0.3);
#ifdef STYLE_REAL
    g = window_color * 0.45;                                                  // as near by: the sky in it is a reflection
    if (!clad)
#endif
    if (s == 10) g = mix(g, col * 1.25, 0.45);                                // a curtain wall's tint and spandrels
    if (s == 16) {
        g = mix(g, col * 1.2, 0.3);
        // the white slab edges are the rest of the storey
        col = vec3(0.88, 0.89, 0.88);
    }
    float lit_share = clamp(1.0 - (night_lit_from(vec2(-1.0, max(floor(f.y), 1.0))) - busy * 0.45), 0.0, 1.0);
    glass = cov;
    glow = window_lit * lit_share * cov;
    return mix(col, mix(g, window_lit, lit_share * world_night * world_lamps), cov);
}
#endif

// --- regional facades and balconies (#2255, docs/notes/terrain/regional-facades.md) ----------------
// A mountain village's look rides in the wall colour's alpha as (255 - look) / 255 (RegionalLooks): 1 a honey timber
// chalet, 2 an old Valais chalet burnt dark, 3 a Ticino stone house; 0 none (255, every other Swiss wall). Ontario's
// codes (alpha x 16 < 15.5) never reach 248.
int regional_look(float a) {
    int b = int(a * 255.0 + 0.5);
    return b >= 248 && b < 255 ? 255 - b : 0;
}

// A chalet's log storeys (Blockbau): 19 cm logs, each its own tone, the joint's shadow under each, a little grain.
// col is the timber (the wall colour); u metres along the wall, y metres up it.
vec3 chalet_logs(vec3 col, float u, float y, float px SURF_ARG) {
#ifdef STYLE_REAL
    return real_logs(col, vec2(u, y), rs);
#endif
    float k = floor(y / 0.19);
    float f = fract(y / 0.19);
    vec3 c = col * (0.88 + 0.22 * hash(vec2(k, floor(u / 2.7 + hash(vec2(k, 1.7)) * 3.0))));
    float shown = fine_detail(0.03, px);
    c *= 1.0 - 0.05 * shown * sin(u * 23.0 + k * 5.1 + sin(u * 3.7) * 2.0);
    float joint = 1.0 - band(0.1, f, px / 0.19);                 // the dark seam at each log's foot
    c *= mix(1.0, 0.55, joint * fine_detail(0.02, px));
    c *= mix(1.0, 1.08, band(0.75, f, px / 0.19) * shown);       // its rounded top catches the light
    return c;
}

// Rubble gneiss (a Ticino house, an old Valais chalet's base): rough courses of irregular stones, pale mortar between.
vec3 rubble_stone(vec3 col, float u, float y, float px SURF_ARG) {
#ifdef STYLE_REAL
    return real_rubble(col, vec2(u, y), rs);
#endif
    float k = floor(y / 0.32);
    float f = fract(y / 0.32);
    float shift = hash(vec2(k, 3.1)) * 0.6;
    float len = 0.35 + 0.35 * hash(vec2(k, floor((u + shift) / 0.55)));
    float s = (u + shift) / len;
    vec2 stone = vec2(floor(s), k);
    float fx = fract(s);
    vec3 c = col * (0.8 + 0.35 * hash(stone)) * mix(vec3(1.0), vec3(1.05, 1.0, 0.92), hash(stone + 2.3));
    float w = px / 0.32;
    float mortar = max(1.0 - band(0.09 + 0.05 * hash(stone + 0.5), f, w), band(0.93, f, w));
    mortar = max(mortar, 1.0 - band(0.05, min(fx, 1.0 - fx) * len / 0.32, w));
    return mix(c, vec3(0.74, 0.72, 0.67), mortar * fine_detail(0.03, px));
}

// A barn's larch boards (#2283): upright boards 15-22 cm wide, each its own tone, a dark slit of air between them (a
// hay barn breathes), a few wider gaps. col the timber; u metres along the wall, y metres up it.
vec3 barn_boards(vec3 col, float u, float y, float px SURF_ARG) {
#ifdef STYLE_REAL
    return real_boards(col, vec2(u, y), rs);
#endif
    float k = floor(u / 0.18);
    float f = fract(u / 0.18);
    vec3 c = col * (0.82 + 0.3 * hash(vec2(k, 4.1)));
    c *= 1.0 - 0.06 * fine_detail(0.03, px) * sin(y * 17.0 + k * 3.3);
    float slit = 0.06 + 0.1 * step(0.86, hash(vec2(k, 8.3)));    // the air between this board and the next
    float gap = 1.0 - band(slit, 1.0 - f, px / 0.18);
    return mix(c, col * 0.12, gap * fine_detail(0.02, px));
}

// --- lowland and valley villages' houses (#2529, docs/notes/terrain/village-houses.md) ----------------------------------
// They ride in the wall dress channel (relief_dress 100 + the look, VillageHouses.Frame), not the alpha: 7 a Vaud and Geneva
// farmhouse, 8 a Bernese one, 9 a Valais valley stone house, 10 an old village house. On a farmhouse relief_len is where the
// barn is along the run in facade u: under 499 past it, 500 + s short of s, 499 nowhere, 999 the whole run.
// smooth value noise, 0..1, a cell a unit
float lowland_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

bool lowland_barn(float place, float u) {
    return place > 998.5 || (place < 498.5 ? place > 0.0 && u > place : place > 499.5 && u < place - 500.0);
}

// A farmhouse barn's big door by the dwelling, on a long wall (its barn place a split, not a whole run): x the door's
// shape across (0 outside, else 1), y its timber's u. A Vaud barn's door is arched in a stone surround, a Bernese one's square.
// A split on a half metre marks a wall with too little barn for the door (VillageHouses.Frame, #2569): none there, so it never
// runs past the wall's corner. storey_h: a Vaud or Bernese door's head stays within 0.4 m over the first floor (#2569).
vec2 lowland_door_h(int reg, float place, float u, float y, float storey_h) {
    if (place > 998.5 || (place > 498.5 && place < 499.5) || place <= 0.0) return vec2(0.0);
    if (abs(fract(place) - 0.5) < 0.25) return vec2(0.0);
    float s = place < 498.5 ? place : place - 500.0;
    float near_ = place < 498.5 ? u - s : s - u;   // metres into the barn from the split
    // an Engadin gate (#2533): a full round arch right by the house, its springing at 2.2 m
    float mid = reg == 16 ? 2.0 : 2.9, half_w = reg == 16 ? 1.5 : 1.8;
    float x = near_ - mid;
    float rim = reg == 16 ? 0.35 : 0.25;
    if (abs(x) > half_w + rim) return vec2(0.0);
    float arch = sqrt(max(half_w * half_w - x * x, 0.0));
    float head = reg == 16 ? 99.0 : storey_h + 0.4;   // the door's highest, m
    float top = reg == 7 ? min(2.6, head - 0.9 * half_w) + arch * 0.9 : reg == 16 ? 2.2 + arch : min(3.8, head);
    if (reg == 16) {
        float r = length(vec2(x, max(y - 2.2, 0.0)));
        if (y > 2.2 ? r > half_w + rim : abs(x) > half_w + rim) return vec2(0.0);
        bool inside = y > 2.2 ? r < half_w : abs(x) < half_w;
        return vec2(inside ? 1.0 : 0.5, inside ? near_ : (y > 2.2 ? atan(x, y - 2.2) * 3.0 : y * 2.0));
    }
    if (y > top + 0.25) return vec2(0.0);
    bool inside = abs(x) < half_w && y < top;
    return vec2(inside ? 1.0 : (reg == 7 ? 0.5 : 0.0), near_);
}

vec2 lowland_door(int reg, float place, float u, float y) {
    return lowland_door_h(reg, place, u, y, 99.0);
}

// sgraffito (#2533): the grey under-render scratched through the white lime, a pattern a unit across at p
vec3 sgraffito(vec3 col, float on, float px) {
    return mix(col, col * vec3(0.50, 0.51, 0.53), on * fine_detail(0.03, px));
}

// An Engadin house's wall (#2533): thick lime render over rubble, uneven, a sgraffito frieze over the ground storey and
// sgraffito quoins up a house's corners (place: the run's length); the barn's end of a house and barn (barn) its masonry
// piers round tall openings filled with boards, and the round-arched gate beside the house.
vec3 engadin_wall(int reg, vec3 col, bool barn, float place, float u, float y, float px, float storey_h SURF_ARG) {
    // the render: hand-laid over rubble, soft swells and a little grime low down
    float swell = lowland_noise(vec2(u, y) / 1.7) * 0.6 + lowland_noise(vec2(u, y) / 0.45 + 3.1) * 0.4;
    vec3 c = col * (0.95 + 0.07 * swell) * mix(0.86, 1.0, smoothstep(0.0, 0.9, y));
    if (y < 0.5) c = mix(c, vec3(0.62, 0.60, 0.56) * (0.9 + 0.1 * swell), 0.6);   // the footing, rougher and grey
    // the frieze over the ground storey: a running band of diamonds between two lines
    float fy = y - storey_h - 0.15;
    if (fy > 0.0 && fy < 0.34) {
        float line = step(fy, 0.04) + step(0.30, fy);
        float d = abs(fract(u / 0.52) - 0.5) * 0.52 + abs(fy - 0.17);
        float diamond = step(d, 0.11) * (1.0 - step(d, 0.07)) + step(d, 0.035);
        c = sgraffito(c, clamp(line + diamond, 0.0, 1.0), px);
    }
    if (reg == 15 && place > 2.0) {
        // the quoins: painted long and short blocks, each split by a diagonal, up both corners
        float course = floor(y / 0.42);
        float w = mod(course, 2.0) < 0.5 ? 0.62 : 0.38;
        float e = min(u, place - u);
        if (e < w && y > 0.5) {
            float fyq = fract(y / 0.42);
            float edge = step(fyq, 0.07) + step(w - 0.05, e);
            float diag = step(abs(fyq * 0.42 - e * 0.42 / w), 0.035);
            c = sgraffito(c, clamp(edge + diag * 0.7, 0.0, 1.0) + 0.25, px);
        }
    }
    if (reg == 16 && barn) {
        // the barn: masonry piers, tall openings filled with boards above the stable storey
        if (y > 3.6) {
            float cu = fract(u / 2.6) * 2.6;
            bool opening = cu > 0.6 && cu < 2.0 && fract((y - 3.6) / 3.2) * 3.2 < 2.4;
            if (opening) c = barn_boards(vec3(0.40, 0.31, 0.22), u, y, px SURF);
        }
    }
    vec2 door = lowland_door(reg, place, u, y);
    if (door.x > 0.75) {
        c = barn_boards(vec3(0.33, 0.24, 0.16), door.y, y, px SURF);   // the gate's larch leaves
    } else if (door.x > 0.25) {
        // the arch's sgraffito rim: voussoirs in grey and white
        c = sgraffito(c, step(0.5, fract(door.y)) * 0.8 + 0.2, px);
    }
    return c;
}

// A lowland village's wall: col the wall colour (render, timber or rubble), u metres along, y metres up, storey_h the storey.
vec3 lowland_wall(int reg, vec3 col, bool barn, float place, float u, float y, float px, float storey_h SURF_ARG) {
    if (reg == 9 || reg == 11) {
        // a Valais valley house: rubble under a lime wash, worn through in a few patches, most of all low on the wall and
        // at its corners. Dressed stone quoins up its corners (#2572; place: the run's length). ValaisTimber (11): larch
        // logs over its stone ground storey
        if (reg == 11 && y >= storey_h) return chalet_logs(vec3(0.40, 0.28, 0.18), u, y, px SURF);
        // col is the house's lime wash (off-white, sand, pale grey, warm: RegionalLooks.Wall), or, darker than
        // ValaisWashFrom (0.27), its bare rubble with only a few scraps of wash left (#2572)
        bool bare = dot(col, vec3(0.30, 0.59, 0.11)) < 0.27;
        vec3 rubble = bare ? col : vec3(0.31, 0.28, 0.24);
        vec3 stone = rubble_stone(rubble, u, y, px SURF);
        float wash = 0.65 * lowland_noise(vec2(u, y) / 2.4) + 0.35 * lowland_noise(vec2(u, y) / 0.8 + 7.3);
        // #2775: the wash has fallen off in a few patches with a hard, ragged edge (a soft halo read as a stain), the
        // edge one pixel wide and chipped, and a thin shade along it where the plaster's thickness stands over the stone
        wash += 0.05 * (lowland_noise(vec2(u, y) / 0.12 + 3.1) - 0.5);
        // #3445: a washed wall bare on about a twentieth of it, never a tenth: the damp foot (its lowest 1.2 m) and the
        // splashed corners (to 2.5 m) most, only small spots higher, no bare piece taller than a storey; a bare house
        // keeps scraps of wash on about a tenth, higher up (a twin of the noise measured 46 % bare at the old 0.66
        // threshold: it read as a ruin)
        float corner = place > 2.0 && place < 998.5 ? min(u, place - u) : 9.0;
        float damp = 0.40 * (1.0 - clamp(y / 1.2, 0.0, 1.0)) + 0.30 * (1.0 - min(corner / 1.5, 1.0)) * (1.0 - clamp(y / 2.5, 0.0, 1.0));
        wash += bare ? 0.05 * min(y, 4.0) : -damp;
        float edge = max(px * 0.6, 0.004);
        float from = bare ? 0.90 : 0.19;
        float cover = smoothstep(from - edge, from + edge, wash);
        vec3 plaster = mix(stone, bare ? vec3(0.55, 0.52, 0.46) : col, 0.85);
        plaster *= 1.0 - 0.22 * (1.0 - smoothstep(from + edge, from + edge + 0.012, wash));
        vec3 wall = mix(stone, plaster, cover);
#ifdef STYLE_REAL
        rs.tilt *= 1.0 - 0.75 * cover;   // the lime fills the joints
#endif
        float w = mod(floor(y / 0.35), 2.0) < 0.5 ? 0.60 : 0.36;
        if (place > 2.0 && place < 998.5 && (u < w || u > place - w)) {
            float bed = 1.0 - 0.2 * (1.0 - smoothstep(0.0, max(px, 0.02), min(fract(y / 0.35), 1.0 - fract(y / 0.35)) * 0.35 - 0.015));
            return vec3(0.40, 0.38, 0.34) * (0.92 + 0.08 * hash(vec2(floor(y / 0.35), u < w ? 1.0 : 2.0))) * bed;   // dressed grey stone
        }
        return wall;
    }
    if (reg == 10) {
        // an old village house: its render over a stone plinth, and dressed stone quoins up its corners, long and short
        // in turn course by course (place: the wall run's length, u at its far corner)
        vec3 stone = vec3(0.60, 0.59, 0.56) * (0.90 + 0.10 * hash(vec2(floor(u / 0.9), floor(y / 0.3) + 1.7)));   // grey, against the render
        float bed = 1.0 - 0.18 * (1.0 - smoothstep(0.0, max(px, 0.02), min(fract(y / 0.30), 1.0 - fract(y / 0.30)) * 0.30 - 0.015));
        if (y < 0.55) return stone * 0.88 * bed;
        float w = mod(floor(y / 0.30), 2.0) < 0.5 ? 0.55 : 0.32;
        bool quoin = place > 2.0 && (u < w || u > place - w);
        return quoin ? stone * bed : col;
    }
    if (reg == 15 || reg == 16) {
        return engadin_wall(reg, col, barn, place, u, y, px, storey_h SURF);
    }
    vec3 white = vec3(0.86, 0.84, 0.79);   // whitewashed masonry
    if (!barn) {
        // the dwelling: render (Vaud), or a Bernese house's timber storeys over its whitewashed ground storey
        if (reg == 8) {
            return y < storey_h ? white : chalet_logs(col, u, y, px SURF);
        }
        return col;
    }
    // the barn: a Vaud barn's masonry to the hay floor, a Bernese one's low stone footing; boards above; its big door
    vec3 wood = reg == 8 ? col * 0.92 : vec3(0.46, 0.37, 0.28);
    vec3 masonry = reg == 8 ? white : col * 0.95;
    vec3 c = y < (reg == 8 ? 1.0 : 2.8) ? masonry : barn_boards(wood, u, y, px SURF);
    vec2 door = lowland_door_h(reg, place, u, y, storey_h);
    if (door.x > 0.75) {
        c = barn_boards(reg == 8 ? col * 0.7 : vec3(0.30, 0.22, 0.15), door.y, y, px SURF);
    } else if (door.x > 0.25) {
        c = vec3(0.80, 0.78, 0.72);   // a Vaud door's limestone surround
    }
    return c;
}

// A granary's stilts (#2283): the dark gap under its log box, darkest at the back; the posts and their round stone
// slabs are geometry in front of it (BuildingMeshBuilder.AppendGranary). y metres up from the foot.
const float GRANARY_STILTS = 1.0;   // metres: the gap under the box, to the slabs' tops (Granaries.Stilts)
vec3 granary_stilts(float y) {
    return vec3(0.05, 0.045, 0.04) * (0.7 + 0.5 * y / GRANARY_STILTS);
}

// Stone slabs on a roof (Ticino's piode, Valais' gneiss plates): big irregular plates in 45 cm courses, ragged thick
// edges shading the course below, lichen. The inputs are roof_tiles'.
vec3 stone_slabs(vec3 col, inout vec3 n, vec3 up, vec2 q, float ridge, float px) {
    float shown = fine_detail(0.08, px);
    if (q.y > ridge - 0.3) {
        return col * mix(1.0, 0.82, shown);   // the ridge's overlapping plates
    }
    float k = floor(q.y / 0.45);
    float shift = hash(vec2(k, 9.7)) * 0.7;
    float len = 0.5 + 0.4 * hash(vec2(k, floor((q.x + shift) / 0.7)));
    vec2 slab = vec2(floor((q.x + shift) / len), k);
    float fy = fract(q.y / 0.45);
    float w = px / 0.45;
    float edge = 0.1 + 0.06 * hash(slab + floor(q.x / 0.12));
    float past = band(edge, fy, w);
    vec3 c = col * (0.82 + 0.3 * hash(slab));
    c = mix(col * 0.5, c, past);
    float lip = past * (1.0 - band(edge + 0.1, fy, w));
    float lichen = step(0.82, hash(floor(q / 0.6) + 1.7)) * hash(slab + 4.4);
    c = mix(c, vec3(0.62, 0.60, 0.38), lichen * 0.45);
    n = normalize(mix(n, normalize(n - up * 1.0), shown * lip));
    return mix(col, c, shown);
}

// A balcony's railing panel (BuildingMeshBuilder.RailingFlag): q = (metres along, metres up), its kind in UV2.x: 0 glass,
// 1 bars, 2 a parapet, 3 a chalet's cut boards, 4 wrought iron. False where the panel is open (the pixel is dropped);
// bars too fine for the pixel are dithered to their cover, boards a solid, darkened panel, so a far railing does not shimmer.
bool railing(int kind, vec2 q, float px, vec2 frag, inout vec3 col, inout float glass) {
    bool fine = px < 0.012;
    if (kind == 0) {
        // glass: a metal shoe at its foot, the sky in it brightening upward
        if (q.y < 0.04) {
            col = vec3(0.45);
            return true;
        }
        col = mix(col, col * 1.35, clamp(q.y, 0.0, 1.0));
        glass = 1.0;
        return true;
    }
    if (kind == 2) {
        // Eternit or painted concrete panels, a joint every 1.25 m
        float j = fract(q.x / 1.25);
        col *= mix(1.0, 0.7, (1.0 - band(0.01, j, px / 1.25)) * fine_detail(0.015, px));
        return true;
    }
    if (kind == 3) {
        // cut boards: 15 cm boards, a sawn waist between neighbours and a round hole near the top
        if (q.y < 0.08 || q.y > 0.94) {
            return true;
        }
        float b = q.x / 0.15;
        float f = abs(fract(b) - 0.5) * 0.15;
        float t = (q.y - 0.08) / 0.86;
        float waist = 0.045 * pow(sin(t * 3.14159), 2.0) + 0.004;
        float hole = length(vec2((fract(b + 0.5) - 0.5) * 0.15, q.y - 0.78)) - 0.028;
        col *= 0.9 + 0.2 * hash(vec2(floor(b), 2.0));
        bool open_ = f > 0.075 - waist || hole < 0.0;
        if (!fine) {
            col *= open_ ? 0.6 : 1.0;
            return true;
        }
        return !open_;
    }
    // bars (1) or wrought iron (4): a rail at the foot, uprights; wrought iron a rail and a band of rings
    if (q.y < 0.05) {
        return true;
    }
    float pitch = kind == 4 ? 0.11 : 0.12;
    float x = fract(q.x / pitch) * pitch;
    bool bar = x < 0.018;
    if (kind == 4) {
        bar = bar || abs(q.y - 0.34) < 0.015;
        float ring = abs(length(vec2(x - pitch * 0.5, mod(q.y - 0.12, 0.2) - 0.1)) - 0.04);
        bar = bar || (q.y > 0.1 && q.y < 0.32 && ring < 0.008);
    }
    if (!fine) {
        // too fine for the pixel: as much of the panel as the bars cover, screen-dithered, so the wall shows through
        // instead of a solid black panel (and a far railing still does not shimmer)
        return (kind == 4 ? 0.45 : 0.35) > bayer4(frag);
    }
    return bar;
}

// A flower box's plants (BuildingMeshBuilder.FlowerFlag): q = (metres along, metres over the box's lip, 0.24 at the
// top); the palette in UV2.x (0 red geraniums, 1 pink, 2 red and white, 3 purple petunias). Clumps along the box with a
// broken top edge (false where a pixel is above it: dropped), a band of dark leaves hanging over the lip, blooms above.
// Far off, the bed's average colour, solid.
bool blooms(inout vec3 col, vec2 q, float palette, float px) {
    // the clumps: a height along the box from two octaves of value noise, low between clumps
    float x = q.x / 0.45;
    float n0 = mix(hash(vec2(floor(x), palette)), hash(vec2(floor(x) + 1.0, palette)), smoothstep(0.0, 1.0, fract(x)));
    float x2 = q.x / 0.13;
    float n1 = mix(hash(vec2(floor(x2), 5.0)), hash(vec2(floor(x2) + 1.0, 5.0)), smoothstep(0.0, 1.0, fract(x2)));
    float top = 0.24 * clamp(0.25 + 0.85 * n0 + 0.2 * (n1 - 0.5), 0.15, 1.0);
    bool near = px < 0.03;
    if (near && q.y > top) {
        return false;
    }
    vec2 c = floor(q / 0.07);
    vec2 f = fract(q / 0.07) - 0.5;
    float h = hash(c + palette * 7.0);
    float r = 0.34 + 0.16 * hash(c + 3.1);
    vec3 bloom = palette < 0.5 ? vec3(0.86, 0.06, 0.06) : palette < 1.5 ? vec3(0.95, 0.38, 0.62)
               : palette < 2.5 ? (h < 0.8 ? vec3(0.88, 0.07, 0.07) : vec3(0.95)) : vec3(0.52, 0.16, 0.62);
    vec3 green = vec3(0.10, 0.22, 0.06) * (0.75 + 0.5 * hash(c + 9.0));
    // dark leaves hang over the lip; blooms above them, thicker toward the clump's crown
    float band = 1.0 - smoothstep(0.05, 0.09, q.y);
    float on = h > mix(0.18, 0.5, band) && length(f) < r ? 1.0 : 0.0;
    col = mix(green, bloom, mix(0.6 * (1.0 - band * 0.6), on, fine_detail(0.04, px)));
    return true;
}

void vertex() {
    PATTERN_VERTEX
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    facade_in = UV;
    wall_frame = vec4(CUSTOM0.xyz, CUSTOM3.x);
    roof_kind = CUSTOM0.w;
    // a dressed town wall's w is minus (its dress x 1000 + its run's length), #2459
    float rw = max(-CUSTOM0.w, 0.0);
    relief_dress = floor(rw / 1000.0 + 1e-4);
    relief_len = rw - relief_dress * 1000.0;
    // its blinds ride on the dress (TownBlocks.DressFrame: 8 x WindowBlinds.From added; a village look's 100 and up apart)
    blind_from = relief_dress > 7.5 && relief_dress < 99.5 ? floor(relief_dress / 8.0) : 0.0;
    relief_dress -= blind_from * 8.0;
    vec3 frame_dir = roof_kind > 1.5 ? vec3(cos(CUSTOM0.z), 0.0, sin(CUSTOM0.z))
        : roof_kind > 0.5 ? CUSTOM0.xyz : vec3(CUSTOM0.x, 0.0, CUSTOM0.y);
    wall_dir = (MODEL_MATRIX * vec4(frame_dir, 0.0)).xyz;
    roof_uv = vec2(UV.x, UV2.x);
    roof_len = UV2.y;
    // a roof's UV2 is its own frame, not a storey count or a garage flag
    garage_flag = roof_kind > 0.5 ? 0.0 : UV2.y;
    // a dressed base's count carries the ground's depth under the floor in its fraction, metres / 100 (StoreyFoot.Carry)
    // a plain wall's, a dressed base's or a semi-basement wall's count carries the ground's depth under the floor in its
    // fraction, (10 + metres) / 100 (StoreyFoot.Carry); a fraction of 0 says none
    bool carries = roof_kind < 0.5 && garage_flag > -0.01 && garage_flag < 0.08;
    float carry_f = fract(UV2.x);
    base_drop = carries && carry_f > 0.005 ? carry_f * 100.0 - 10.0 : -100.0;
    storey_count = roof_kind > 0.5 ? 0.0 : carries ? floor(UV2.x) : UV2.x;
#ifdef STYLE_REAL
    rs_house = roof_kind > 0.5 || garage_flag > 3.5 || storey_count < 0.5 ? 0.0
        : real_hash(vec2(floor(CUSTOM0.z * 200.0 + 0.5), floor(storey_count * 10.0 + 0.5)));
    bool rs_village = relief_dress > 106.5 && relief_dress < 107.5 || relief_dress > 109.5 && relief_dress < 110.5;   // RegionalLook.VaudFarm, OldVillage
    rs_plaster = roof_kind > 0.5 || garage_flag > 1.5 || COLOR.a < 0.999 ? vec3(-1.0) : real_plaster(COLOR.rgb, rs_house, rs_village, storey_count, relief_dress > 2.5 && relief_dress < 99.5);
    rs_clad = real_clad_tower(COLOR.rgb) ? 1.0 : 0.0;
    // the ends ride on the plain wall's flag (0) or the semi-basement's (0.05), in steps of 0.005
    float ends = garage_flag < 0.0 || garage_flag > 0.07 ? 0.0 : floor((garage_flag > 0.04 ? garage_flag - 0.05 : garage_flag) * 200.0 + 0.5);
    rs_corner = vec4(floor(pattern_xz(world_pos) * 2.0 + 0.5), mod(ends, 2.0), step(1.5, ends));
#endif
    POSITION = retro_snap(CURVED_CLIP(PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos));
}

void fragment() {
#ifndef NO_DISCARD
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD) || open_door_leaf(world_pos)) {
        discard;
    }
#endif
    vec3 n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    // faces are not consistently wound in the source TINs, so orient toward the viewer
    if (!FRONT_FACING) {
        n = -n;
    }

    vec3 col = COLOR.rgb;
    // --- a base carries the storeys down (#2777) ---------------------------------------------------------------------
    // Where the ground falls far under a slope building's floor, its own storeys go on down through the base, column by
    // column: whole storeys while 1.5 m of base is left under them (StoreyFoot.BaseMin) at the lower of the column's two
    // edges, so no window's corner comes within 0.8 m of the ground. A semi-basement wall (#2423) keeps its row of
    // semi-basement windows under the floor and carries them under it. Each carried storey is drawn as one of the
    // building's own: a chalet's or barn's masonry ground storey under that look, else an upper storey (its windows, its
    // estate bands); under them the base, its ledge at its top.
    vec2 facade = facade_in;
    // the ground's depth is a line along the wall: its slope in u, from derivatives taken outside any branch
    float carry_ux = dFdx(facade_in.x), carry_uy = dFdy(facade_in.x);
    float carry_slope = (dFdx(base_drop) * carry_ux + dFdy(base_drop) * carry_uy) / max(carry_ux * carry_ux + carry_uy * carry_uy, 1e-8);
    float carry_off = 0.0;   // metres of storeys carried down over the base (the base's openings measure from the floor)
    if (garage_flag > 0.025 && base_drop > -50.0 && facade.y < 0.0 && wall_frame.z > 0.5 && roof_kind < 0.5) {
        float h = wall_frame.z;
        float row0 = garage_flag < 0.07 ? 1.0 : 0.0;   // a semi-basement's row of windows stays
        // the ground's depth at the lower of the window column's edges
        float c0 = floor(facade.x / window_spacing) * window_spacing;
        float dmin = base_drop + min((c0 - facade.x) * carry_slope, (c0 + window_spacing - facade.x) * carry_slope);
        float carried = max(floor((dmin - row0 * h - 1.5) / h), 0.0);
        int look = regional_look(COLOR.a);
        // an estate's bands or loggias (#2675) go on down a carried storey; where they cannot (a regional look, too few
        // storeys for a banded one), no storey is carried: the plain base, never single windows under the bands (#3191)
        if (relief_dress > 3.5 && relief_dress < 5.5 && (look != 0 || storey_count < 2.5)) carried = 0.0;
        // storeys carried under a semi-basement row: the row is one of them, an ordinary storey in the wall's render with
        // its windows; stone and bars only in the base under them (#3191, bb1). Without them the row stays as it is
        if (carried > 0.0) { carried += row0; row0 = 0.0; }
        if (facade.y >= -row0) {
            // the floor's own row: a semi-basement's windows, as they are
        } else if (facade.y >= -row0 - carried) {
            float row = look == 1 || look == 2 || look == 5 || storey_count < 2.5 ? 0.0
                : 1.0 + mod(floor(-facade.y) + 1.0, max(storey_count - 2.0, 1.0));
            facade.y = row + fract(facade.y);
        } else if (carried > 0.0) {
            // the base under the carried storeys: metres under its own top, its ledge and a few openings
            float shift = carried + row0;
            facade.y += shift;
            carry_off = shift * h;
        }
    }
#ifdef STYLE_REAL
    // the surface's frame, metres (along, up): a pitched roof's own, a wall's facade, else the ground plan
    bool rs_roof = roof_kind > 0.5 && roof_kind < 1.5;
    bool rs_wall = roof_kind < 0.5 && abs(n.y) < 0.3;
    bool rs_grid = rs_wall && dot(wall_dir, wall_dir) > 0.25 && (facade.y >= 0.0 || storey_count > 0.5 && garage_flag > -0.5);
    float rs_seed = hash(floor(COLOR.rg * 96.0 + 0.5) + floor(COLOR.b * 96.0 + 0.5) * 0.37);   // the building's: its baked colour
    rs_seed = fract(rs_seed + rs_house);   // and its height: many houses share a colour
    if (rs_house > 0.0 && rs_grid) {
        // two houses painted alike years apart: a little darker, warmer or cooler
        if (rs_plaster.r < 0.0) col *= mix(0.86, 1.05, fract(rs_house * 37.0)) * mix(vec3(1.03, 1.0, 0.93), vec3(0.98, 1.0, 1.03), fract(rs_house * 83.0));
    }
    if (rs_plaster.r >= 0.0 && roof_kind < 0.5 && n.y < 0.3) col = rs_plaster * mix(0.95, 1.03, fract(rs_house * 37.0));
    if (roof_kind < 1.5 && n.y > 0.3) col = roof_kind < 0.5 && n.y > 0.97 && col.r > 2.6 * col.b ? vec3(0.150, 0.142, 0.128)   // no tiles lie flat: gravel
        : real_clay(col, pattern_xz(world_pos), world_pos.y);
    vec2 rs_plan = pattern_xz(world_pos);
    vec2 rs_p = rs_roof ? vec2(roof_uv.x, roof_uv.y) : rs_grid ? vec2(facade.x, garage_flag > 3.5 ? facade.y : facade.y * max(wall_frame.z, 2.0))
        : rs_wall ? vec2(rs_plan.x + rs_plan.y, world_pos.y) : rs_plan;
    RealSurf rs = real_surf(rs_p, floor(vec2(rs_seed, fract(rs_seed * 17.0)) * 40.0) * 0.67);
    vec3 rs_up = rs_roof ? normalize(wall_dir) : rs_wall ? normalize(vec3(0.0, 1.0, 0.0) - n * n.y) : vec3(0.0, 0.0, -1.0);
    vec3 rs_along = rs_roof ? normalize(vec3(-rs_up.z, 0.0, rs_up.x)) : rs_grid ? normalize(wall_dir)
        : rs_wall ? normalize(vec3(-n.z, 0.0, n.x)) : vec3(1.0, 0.0, 0.0);
    // its age: a historic front, a village house and one in five of the others are old
    float rs_old = relief_dress > 2.5 && relief_dress < 99.5 ? 1.0 : relief_dress > 99.5 ? 0.9 : relief_dress > 0.5 && relief_dress < 1.5 ? 0.1 : fract(rs_seed * 5.3) < 0.35 ? 0.8 : 0.35;
    if (!rs_wall && roof_kind < 0.5 && n.y < -0.3) col = real_render(col, rs_plan, false, rs);   // a balcony's or an eave's underside
    else if (!rs_wall && roof_kind < 0.5 && !real_drive(col, rs_plan, rs)) col = real_flat_roof(col, rs_plan, n.y > 0.9, rs_seed, rs);
#endif
    // how much of this pixel is glass (windows, solar panels): glossy in the lit styles
    float glass = 0.0;
#ifdef STYLE_REAL
    float rs_paint = 0.7;   // the roughness of what is painted over the wall
#endif
    float roof_px = max(fwidth(roof_uv.x), fwidth(roof_uv.y));
    if (roof_kind > 1.5) {
        col = solar_field(col, n, glass, roof_uv, wall_frame.xy, atan(wall_dir.z, wall_dir.x), roof_px);
    } else if (roof_kind > 0.5 && int(COLOR.a * 255.0 + 0.5) == 254) {
#ifdef STYLE_REAL
        // gneiss on some, dark slate on others, by the place as real_clay
        col = real_slab_roof(col * mix(vec3(1.0), vec3(0.42, 0.45, 0.51), smoothstep(0.42, 0.62, real_noise(rs_plan / 34.0 + 19.0))), roof_uv, rs);
#else
        col = stone_slabs(col, n, normalize(wall_dir), roof_uv, roof_len, roof_px); // RegionalLooks.StoneRoofAlpha (#2255)
#endif
    } else if (roof_kind > 0.5) {
        col = roof_tiles(col, n, normalize(wall_dir), roof_uv, roof_len, roof_px SURF);
    }
    // a running occasion's snow on the roofs (walls are vertical and stay clear)
    col = occasion_snow(col, n, 1.0);

    // --- windows -------------------------------------------------------------------
    // Storey height comes from the GWR floor count (baked into UV.y; 0 opts out, and
    // roof faces are always 0). The horizontal axis is derived from the wall's own
    // normal so the grid runs along each facade instead of along world axes.
    // Drop the pattern once a storey is thinner than a couple of pixels, otherwise it
    // aliases into confetti at the low internal render resolution.
    float detail = fwidth(facade_in.y);   // the wall's own storeys: no seam where a carried one starts (#2777)
    // stop a little below the wall plate so the eave never cuts a row in half
    float top = storey_count - 0.22;
    vec3 glow = vec3(0.0);
    bool garage_wall = garage_flag > 1.5 && garage_flag < 2.5;
    bool castle = garage_flag > 3.5 && roof_kind < 0.5;
    // an Ontario building's style (OntarioHouses): the wall colour's alpha x 32 (#2328); 1 (32) on every Swiss wall, and
    // a regional look's 248-254 / 255 (31-32) too, so 0
    int ont = castle || roof_kind > 0.5 ? 0 : int(floor(COLOR.a * 32.0 + 0.5));
    ont = ont >= 31 ? 0 : ont;
    // a mountain village's look (#2255): a chalet's masonry ground storey under log storeys, or rubble stone
    int reg = castle || garage_wall || roof_kind > 0.5 || ont > 0 || facade.y < 0.0 ? 0 : regional_look(COLOR.a);
    // a lowland village's look (#2529): from the wall dress channel, and where a farmhouse's barn is
    float barn_at = 0.0;
    if (!castle && !garage_wall && roof_kind < 0.5 && ont == 0 && facade.y >= 0.0 && relief_dress > 99.5) {
        reg = int(relief_dress + 0.5) - 100;
        barn_at = relief_len;
    }
    bool barn_part = (reg == 7 || reg == 8 || reg == 16) && lowland_barn(barn_at, facade.x);
    if (reg > 0) {
        float rpx = max(fwidth(facade.x), detail * max(wall_frame.z, 0.5));
        float y_m = facade.y * max(wall_frame.z, 0.5);
        // a chalet's ground storey; a barn's stable (its facade in metres: the first 2.4 m)
        bool base = reg < 3 ? facade.y < 1.0 && storey_count > 1.5 : reg == 5 && y_m < 2.4 && storey_count > 4.5;
#ifdef STANDALONE
        if (reg >= 15) {
            // an Engadin house (#2533): its render, the barn's boards and gate dark, flat
            col = reg == 16 && barn_part && (y_m > 3.6 || lowland_door(reg, barn_at, facade.x, y_m).x > 0.75) ? vec3(0.37, 0.28, 0.19) : col;
        } else if (reg >= 7) {
            // a lowland house (#2529): the barn's boards and the Bernese house's white ground storey, flat
            col = reg == 11 && y_m >= max(wall_frame.z, 0.5) ? vec3(0.40, 0.28, 0.18)
                : barn_part && y_m >= (reg == 8 ? 1.0 : 2.8) ? (reg == 8 ? col * 0.92 : vec3(0.46, 0.37, 0.28))
                : reg == 8 && (barn_part || y_m < max(wall_frame.z, 0.5)) ? vec3(0.86, 0.84, 0.79) : col;
        } else if (base) {
            col = vec3(0.70, 0.68, 0.62);
        } else if (reg == 4 && y_m < GRANARY_STILTS) {
            col = vec3(0.05);
        }
#else
        if (reg >= 7) {
            col = lowland_wall(reg, col, barn_part, barn_at, facade.x, y_m, rpx, max(wall_frame.z, 0.5) SURF);
        } else if (reg == 3 || reg == 6) {
            col = rubble_stone(col, facade.x, y_m, rpx SURF);
        } else if (reg == 4) {
            // a granary: its log box over the stilts' dark gap
            col = y_m < GRANARY_STILTS ? granary_stilts(y_m)
                : chalet_logs(col, facade.x, y_m, rpx SURF);
        } else if (reg == 5) {
            // a barn: its stable's rubble storey (the downhill side's), boards above
            col = base ? rubble_stone(vec3(0.62, 0.60, 0.56), facade.x, y_m, rpx SURF) : barn_boards(col, facade.x, y_m, rpx SURF);
        } else if (base && reg == 2) {
            // an old Valais chalet's stone base, whitewashed: the courses show faintly through the lime
            col = mix(rubble_stone(vec3(0.70, 0.68, 0.62), facade.x, y_m, rpx SURF), vec3(0.80, 0.78, 0.72), 0.65);
        } else if (base) {
            col = vec3(0.70, 0.68, 0.62); // whitewashed masonry
        } else {
#ifdef STYLE_REAL
            col = real_new_wood(col, rs_house, reg == 1 ? 0.30 : 0.22);
#endif
            col = chalet_logs(col, facade.x, y_m, rpx SURF);
        }
#endif
    }
#ifdef STYLE_REAL
    // a front door (BuildingFootprint.DoorLeafColorFor's two commonest leaves), each its own
    if (rs_wall && storey_count < 0.5 && (all(lessThan(abs(COLOR.rgb - vec3(0.0395, 0.0550, 0.0732)), vec3(0.0045)))
            || all(lessThan(abs(COLOR.rgb - vec3(0.1329, 0.0509, 0.0194)), vec3(0.0045))))) {
        col = real_door(real_hash(rs_corner.xy), rs_p, rs);
        rs.wall = col;
    } else if (rs_wall && !castle && garage_flag > -1.5 && (garage_flag < 0.5 || garage_flag > 1.5)) {
        // every wall that laid no material of its own (timber, rubble) is rendered, or a historic front's ashlar; an
        // Ontario building lays its brick or siding below
        if (ont == 0 && rs.rough < 0.0) {
            if (garage_flag < -0.5) col = real_concrete(col, rs_p, rs);
            else if (relief_dress > 2.5 && relief_dress < 99.5 && col.g > 0.83 * col.r
                    && (rs_seed < 0.25 || rs_seed < 0.60 && facade.y >= 0.0 && facade.y < 1.0)) {
                // one historic front in four is cut stone to the eave, one in three over its ground floor only
                float lime = dot(col, vec3(0.2126, 0.7152, 0.0722));
                col = real_molasse(mix(vec3(lime), col, 0.85) * (lime > 0.5 ? vec3(0.46, 0.44, 0.385) : vec3(0.72)), rs_p, rs);   // greyer than lime; under a white front too
                rs.trim = rs_seed < 0.25 ? vec3(0.335, 0.300, 0.232) : vec3(0.300, 0.272, 0.215);   // a little lighter than the wall
            } else {
                // corners and surrounds near the wall's own tone: a little darker than a pale wall, a little paler than a dark one
                rs.trim = dot(col, vec3(0.2126, 0.7152, 0.0722)) > 0.30 ? mix(col * 0.80, vec3(0.300, 0.272, 0.215), 0.35)
                    : mix(col * 1.25, vec3(0.400, 0.365, 0.290), 0.5);
                col = real_render(col, rs_p, rs_old > 0.6, rs);
            }
        }
        if (rs_grid && facade.y >= 0.0) col = real_weather(col, rs_p, storey_count * max(wall_frame.z, 2.0), rs_old, rs.shift);
        rs.wall = col;
    }
#endif
    if (castle && facade.y >= 0.0) {
        float cpx = max(fwidth(facade.x), detail);
        // the wall's seed, rounded: the interpolated tangent jitters in its last bits, and the hash
        // turns that into speckle
        vec2 seed = floor(wall_frame.xy * 17.0 + 0.5) + vec2(floor(storey_count + 0.5));
        // UV2.y - 4 = level head + 2 foot on the ground + 4 x the variant; CUSTOM0.z the run's length
        float bits = garage_flag - 4.0;
        float variant = floor(bits / 4.0 + 0.01);
        float rest = bits - variant * 4.0;
        col = castle_wall(col, facade, storey_count, wall_frame.z, mod(rest, 2.0) > 0.5, rest > 1.5, int(variant),
            seed, COLOR.a, cpx, glow SURF);
#ifndef STANDALONE
    } else if (ont > 0 && !garage_wall && facade.y >= 0.0 && (detail < 0.6 || ont_tower(ont))) {
        // an Ontario building (#2226): its own facade, no shutters; past the far stand-in's fade, the plain wall. A
        // tower's (#2328) is never faded by distance: its far stand-in carries the facade too, and once a window is
        // under a pixel its storeys' mean tone takes over (ont_tower_far)
        bool tower = ont_tower(ont);
        float opx = max(fwidth(facade.x), detail * max(wall_frame.z, 0.5));
        float near_ = tower ? 1.0 : 1.0 - smoothstep(0.5 * world_building_box_from, 0.7 * world_building_box_from,
            length(world_pos - CAMERA_POSITION_WORLD));
        float fade = near_ * clamp(1.0 - detail / 0.6, 0.0, 1.0);
        float busy = occupancy(world_pos);
        float og = 0.0;
        vec3 oglow = vec3(0.0);
        vec3 oc = col;
        if (fade > 0.0) {
            oc = ontario_facade(ont, col, facade, max(wall_frame.z, 0.5), storey_count,
                opx, busy, og, oglow SURF);
        }
        float fg = 0.0;
        vec3 fglow = vec3(0.0);
        vec3 far_ = col;
        if (tower && fade < 1.0) {
            far_ = ont_tower_far(ont, col, facade, max(wall_frame.z, 0.5), storey_count, detail, busy, fg, fglow);
        }
        col = mix(far_, oc, fade);
        glass = mix(fg, og, fade);
        glow = mix(fglow, oglow, fade);
#endif
    } else if (!garage_wall && facade.y >= 0.0 && facade.y < top && detail < 0.6) {
        float u = facade.x;
        float wall_v = fract(facade.y);
        float col_u = fract(u / window_spacing);
        // a chalet's and a stone house's windows are smaller (#2255)
        vec2 wlo = reg > 0 ? vec2(0.36, 0.36) : vec2(0.30, 0.32);
        vec2 whi = reg > 0 ? vec2(0.64, 0.72) : vec2(0.70, 0.76);
        if (reg == 8 && facade.y >= 1.0) {
            // a Bernese farmhouse's timber storeys: a band of windows, mullion to mullion (#2529)
            wlo = vec2(0.08, 0.40);
            whi = vec2(0.92, 0.72);
        } else if (reg == 15 || reg == 16) {
            // an Engadin house's openings (#2533): the splay's outer edge; the glass is much smaller, deep inside it
            float j = hash(vec2(floor(facade.x / window_spacing), floor(facade.y)) + 2.9) * 0.06 - 0.03;
            wlo = vec2(0.33 + j, 0.30);
            whi = vec2(0.67 + j, 0.74);
        } else if (reg == 9 || reg == 11) {
            // a Valais stone house's small openings, each a little off the grid
            float j = hash(vec2(floor(facade.x / window_spacing), floor(facade.y)) + 5.3) * 0.08 - 0.04;
            wlo = vec2(0.40 + j, 0.40);
            whi = vec2(0.60 + j, 0.66);
        }
        bool in_row = wall_v > wlo.y && wall_v < whi.y;
        bool in_col = col_u > wlo.x && col_u < whi.x;
        vec2 cell = vec2(floor(u / window_spacing), floor(facade.y));
        // fade the pattern out as it approaches the resolution limit
        float legible = clamp(1.0 - detail / 0.6, 0.0, 1.0);
        float storey_h = max(wall_frame.z, 0.5);
        float px = detail * storey_h; // metres a pixel spans on this wall

        // the wall's frame: along (u grows that way), out toward the viewer, and the sun in it
        vec3 along = normalize(vec3(wall_dir.x, 0.0, wall_dir.z));
        vec3 out_n = vec3(-along.z, 0.0, along.x);
        if (dot(out_n, n) < 0.0) {
            out_n = -out_n;
        }
        vec3 sun = normalize(world_sun_dir);
        vec3 sun_f = vec3(dot(sun, along), sun.y, dot(sun, out_n));
        // the opening in this window cell, metres (along, up the storey)
        vec2 lo = vec2(wlo.x * window_spacing, wlo.y * storey_h);
        vec2 hi = vec2(whi.x * window_spacing, whi.y * storey_h);
        vec2 q = vec2(col_u * window_spacing, wall_v * storey_h);
        // a hall venue's ground storey (BlindGroundFlag, #1250) has no windows; the storeys above keep theirs
        bool windowed = facade.y > 0.35 && garage_flag < 2.5 && !(garage_flag > 0.1 && garage_flag < 0.5 && facade.y < 1.0)
            && (reg < 4 || reg >= 7 && !barn_part); // a granary, barn or rustico has none (#2283), nor a farmhouse's barn (#2529)
        // a window only where its opening fits on the run (#3052): none cut by the run's end, none on the jog between two
        // houses' fronts (a sliver a few decimetres wide that showed a strip of window and shutter at the joint)
        float run_m = known_run(reg, int(relief_dress + 0.5), relief_len);
        windowed = windowed && (run_m <= 0.0 || cell.x * window_spacing + hi.x <= run_m && cell.x * window_spacing + lo.x >= 0.0);
        // no window the ground covers (#2777, StoreyFoot.OpeningStays; Saillon's uphill side, Lutry's sloping pavement): its
        // lower edge 0.8 m over the ground at both its corners, the ground's line the wall carries (a carried storey's true
        // height under the floor)
        if (windowed && base_drop > -50.0) {
            float wg = base_drop + min((cell.x * window_spacing + lo.x - u) * carry_slope, (cell.x * window_spacing + hi.x - u) * carry_slope);
            windowed = wg + (floor(facade_in.y) + wlo.y) * storey_h >= 0.8;
        }

        // shutters on some houses, not on blocks of flats or a church: one paint a house; a row house's own (#2711: its
        // seed in UV2.y, -0.05 to -0.45, BuildingMeshBuilder.RowHouseFlag), else the building's own, from its baked colour
        // as the realistic style's rs_seed (a 24 m cell's split a house: #3052, a window with its
        // shutter on one side only where the cell's edge ran between them)
        float house = garage_flag < -0.04 && garage_flag > -0.46 ? (-garage_flag - 0.05) / 0.4
#ifdef STYLE_REAL
            : fract(rs_seed * 29.0);   // one house, one paint, however long
#else
            : own_number(COLOR.rgb);
#endif
        bool shuttered = reg == 8 ? false   // a Bernese window band has none
            : reg == 15 || reg == 16 ? house < 0.3   // an Engadin window seldom has any
            : reg == 1 || reg == 2 || reg == 3 && house < 0.7 || (reg == 7 || reg == 10) && house < 0.85 || (reg == 9 || reg == 11) && house < 0.5
            || house < 0.55 && storey_h < 3.6 && storey_count < 5.5;
        vec3 paint = house < 0.2 ? vec3(0.17, 0.34, 0.21) : house < 0.32 ? vec3(0.46, 0.12, 0.10)
                   : house < 0.44 ? vec3(0.36, 0.24, 0.14) : vec3(0.36, 0.43, 0.47);
#ifdef STYLE_REAL
        paint = real_shutter_paint(fract(rs_seed * 71.0));
#endif
        float leaf_w = (hi.x - lo.x) * 0.5;
        float slats = fine_detail(0.075, px);
        // both leaves or none (#3052): folded back, each must stand on this run, clear of the quoins at its ends; a leaf
        // under a corner stone, or past the corner, showed one shutter squeezed against the quoins
        if (shuttered) {
            vec2 ends = shutter_clear(reg, int(relief_dress + 0.5), relief_len);
            float u0 = cell.x * window_spacing;
            shuttered = u0 + lo.x - leaf_w >= ends.x && (ends.y <= 0.0 || u0 + hi.x + leaf_w <= ends.y);
        }

        // past the preset's LodPolicy.BuildingBoxFromM (from a 125 m cell's middle, so from 0.7 of it for a building
        // in its corner) the building is its far stand-in, which has no windows: they fade into the wall before, and
        // the stand-in takes over unseen (#1112; every preset's distance since #1216)
        legible *= 1.0 - smoothstep(0.5 * world_building_box_from, 0.7 * world_building_box_from,
            length(world_pos - CAMERA_POSITION_WORLD));
#ifndef STANDALONE
        // its blind (#3253): on a plain wall of a house or block that has them, never with shutters nor on a church's tall
        // storey; from the first storey up over a town centre's shops (a headset's and a phone's flat windows have none, as
        // they have no shutters: their building shader is at the edge of a phone's compiler, adreno-building-shader)
        bool blinded = blind_from > 0.5 && reg == 0 && !shuttered && storey_h < 5.5 && cell.y >= blind_from - 1.0
            && windowed && in_row && in_col;
        bool roller = fract(house * 7.3) < 0.33;
        float sun_on = clamp(sun_f.z * 2.0, 0.0, 1.0) * smoothstep(0.1, 0.4, sun.y) * (1.0 - world_night);
        vec3 wall_col = col, wall_n = n;
#endif
#ifdef STANDALONE
        if (windowed && in_row && in_col) {
            // a standalone headset (#1112): the window as flat glass, lit or not by the same per-window
            // hash; the recess traced into the wall, the room behind, the shutters, the sills and the
            // string courses cost a Quest 2 most of a city's frame seen from above
            float r = hash(cell + nw_salt());
            float busy = occupancy(world_pos);
            bool lit = r > night_lit_from(cell) - busy * 0.45;
            vec3 win = lit ? window_lit : window_color;
            col = mix(col, win, legible);
            glass = legible;
            if (lit) glow = win * legible;
        }
#else
        if (windowed && in_row && in_col) {
            // stable per-window hash decides which ones are lit
            float r = hash(cell + nw_salt());
            // someone inside lights more of them
            float busy = occupancy(world_pos);
            // a few lit windows by day; at night by the hour and the building's use (#3284)
            bool lit = r > night_lit_from(cell) - busy * 0.45;
            // a shuttered house keeps a few of its dark windows shut
            bool closed = shuttered && !lit && busy == 0.0 && hash(cell + 6.6) < 0.15;
            vec3 win = lit ? window_lit : window_color;

            // into the recess: the glass, or a reveal in front of it
            vec3 ray = normalize(world_pos - CAMERA_POSITION_WORLD);
            vec3 d = vec3(dot(ray, along), ray.y, -dot(ray, out_n));
            int side;
            // an Engadin window (#2533): the splay, white render slanting in to a small glass set deep in the wall
            bool engadin = reg == 15 || reg == 16;
            float splay = engadin ? min(0.2, 0.3 * min(hi.x - lo.x, hi.y - lo.y)) : 0.0;
            float inset = min(min(q.x - lo.x, hi.x - q.x), min(q.y - lo.y, hi.y - q.y));
            // an old house's walls are thicker (#2529): its glass sits deeper
            float th = recess_trace(q, d, lo + splay, hi - splay, window_recess * (reg == 7 || reg == 9 || reg == 10 || reg == 11 ? 1.6 : engadin ? 2.4 : 1.0) * legible, side);
            if (engadin && inset < splay) {
                // the splay itself: which face of the funnel, lit by the sun on its slant
                float ex = min(q.x - lo.x, hi.x - q.x), ey = min(q.y - lo.y, hi.y - q.y);
                vec3 fn = ex < ey ? normalize(out_n + along * (q.x - lo.x < hi.x - q.x ? 1.0 : -1.0))
                    : normalize(out_n + vec3(0.0, q.y - lo.y < hi.y - q.y ? 1.0 : -1.0, 0.0));
                n = normalize(mix(n, fn, legible));
                col *= mix(1.0, 0.92 + 0.08 * inset / splay, legible);
                th = -1.0;
            }
            vec2 gq = q + d.xy * max(th, 0.0);
#ifdef STYLE_REAL
            const float in_shade = 0.75;   // the sun's own shadow falls on the wall too: under a balcony this one would be a second
#else
            const float in_shade = 0.55;
#endif
            float shade = mix(in_shade, 1.0, recess_sun(gq, d.z * max(th, 0.0), sun_f, lo + splay, hi - splay));

            if (th < 0.0) {
                // the splay, drawn above
            } else if (side == 0) {
                // close enough to see into: a room behind it (a church's tall storey gets coloured glass)
                if (closed) {
                    float lx = gq.x - lo.x;
                    win = shutter(vec2(mod(lx, leaf_w), gq.y - lo.y), leaf_w, hi.y - lo.y, paint, slats);
                } else if (legible > 0.05 && wall_frame.z > 0.0) {
                    if (storey_h > 5.5) {
                        win = stained_glass(gq, cell, lit);
                    } else {
                        win = room_behind(world_pos + ray * th, CAMERA_POSITION_WORLD, wall_dir.xz, window_spacing, storey_h,
                            gq.x / window_spacing, gq.y / storey_h, cell, lit, busy, TIME);
                    }
                }
#ifdef STYLE_REAL
                float sash = closed ? 0.0 : real_sash(gq - lo - splay, hi - lo - 2.0 * splay, px);
                if (sash > 0.0) {
                    // the casements' wood: white, or a village house's brown
                    vec3 wood = (reg > 0 && reg < 7 || reg == 11 || house > 0.85) ? vec3(0.12, 0.065, 0.035) : vec3(0.72, 0.71, 0.67);
                    win = mix(win, wood * shade, sash);
                    rs_paint = 0.45;
                }
                col = mix(col, win * (lit ? 1.0 : shade), legible);
                glass = closed ? 0.0 : legible * (1.0 - sash);
                if (lit) glow = win * legible * (1.0 - sash);
#else
                col = mix(col, win * (lit ? 1.0 : shade), legible);
                glass = closed ? 0.0 : legible;
                if (lit) glow = win * legible;
#endif
            } else {
                // a reveal: the wall turned into the opening, its own facing for the sun, darker
                // toward the glass; a lit room spills onto it at night
                vec3 rn = side == 1 ? -along * sign(d.x) : vec3(0.0, side == 2 ? -1.0 : 1.0, 0.0);
                n = normalize(mix(n, rn, legible));
                float ao = mix(1.0, 0.62, clamp(d.z * th / window_recess, 0.0, 1.0));
                col *= mix(1.0, ao * shade, legible);
                if (lit) glow = window_lit * 0.3 * legible;
            }
            // its blind, in front of the glass and the reveal (#3253)
            if (blinded) {
                float bl_y = blind_down(cell, house, sun_on, lit) * (hi.y - lo.y);
                if (!roller) bl_y = max(bl_y, min(0.1, 0.12 * (hi.y - lo.y)));   // the lamellae's packet under the head
                if (hi.y - q.y < bl_y) {
                    // in the reveal's shade, between its two guide rails, its bottom bar darker
                    float gap;
                    float yb = hi.y - q.y, rail = min(q.x - lo.x, hi.x - q.x);
                    vec3 tone = blind_tone(house);
                    vec3 slat = blind_slats(yb, tone, roller, px, gap) * mix(0.72, 0.86, smoothstep(0.0, 0.15, yb));
                    if (yb > bl_y - 0.05) slat = tone * 0.45;
                    if (rail < 0.045) { slat = vec3(0.22, 0.22, 0.23); gap = 0.0; }
                    col = mix(wall_col, slat, legible);
                    n = wall_n;
                    glass = 0.0;
                    glow = lit ? window_lit * gap * 0.5 * legible : vec3(0.0);
#ifdef STYLE_REAL
                    rs_paint = 0.45;   // painted metal
#endif
                }
            }
        } else if (windowed) {
            // --- around the opening: shutters folded back, the sill and its shadow ---------
            float sill_lo = lo.y - 0.07;
            bool beside = in_row && col_u > wlo.x - leaf_w / window_spacing && col_u < whi.x + leaf_w / window_spacing;
            float ring = max(max(lo.x - q.x, q.x - hi.x), max(lo.y - q.y, q.y - hi.y));
            if ((reg == 15 || reg == 16) && ring < 0.16 && !(shuttered && beside)) {
                // an Engadin window's sgraffito surround: a frame and, over it, a little pediment of scrolls
                float scroll = q.y > hi.y ? step(0.5, fract((q.x - lo.x) / 0.18 + q.y * 3.0)) * 0.6 : 0.0;
                col = mix(col, sgraffito(col, step(0.08, ring) * (1.0 - step(0.12, ring)) + scroll + 0.15, px), legible);
            } else if (shuttered && beside) {
                float lx = q.x < lo.x ? q.x - (lo.x - leaf_w) : q.x - hi.x;
                col = mix(col, shutter(vec2(lx, q.y - lo.y), leaf_w, hi.y - lo.y, paint, slats), legible);
#ifdef STYLE_REAL
                // the leaf stands 4 cm off the wall: dark along its edges, its slats turned to the sky, its paint chalked
                col *= mix(1.0, mix(0.55, 1.0, smoothstep(0.0, 0.035, min(min(lx, leaf_w - lx), min(q.y - lo.y, hi.y - q.y)))), legible * fine_detail(0.03, px));
                col = col * mix(0.8, 1.15, real_noise(vec2(u * 9.0, q.y * 1.3)));
                if (lx > 0.05 && lx < leaf_w - 0.05 && q.y > lo.y + 0.05 && q.y < hi.y - 0.05)
                    n = normalize(n + vec3(0.0, 0.7, 0.0) * slats * legible);
                rs_paint = 0.5;
#endif
            } else if (q.x > lo.x - 0.06 && q.x < hi.x + 0.06 && q.y < lo.y && q.y > sill_lo) {
                // the stone sill's front, standing out of the wall
                col = mix(col, mix(col, vec3(0.80, 0.78, 0.74), 0.55) * 1.08, fine_detail(0.07, px) * legible);
            } else if (q.x > lo.x - 0.06 && q.x < hi.x + 0.06 && q.y < sill_lo && q.y > sill_lo - 0.08) {
                // the sill's shadow on the wall below, deepest right under it
                float under = (sill_lo - q.y) / 0.08;
                col *= mix(1.0, mix(0.68, 1.0, under), fine_detail(0.05, px) * legible);
            }
#ifdef STYLE_REAL
            else if (q.y < sill_lo - 0.08 && q.x > lo.x - 0.12 && q.x < hi.x + 0.12) {
                // the rain runs off the sill's ends and leaves its dirt
                float end = min(abs(q.x - lo.x + 0.04), abs(q.x - hi.x - 0.04));
                float run = exp(-end / 0.05) * smoothstep(0.25, 0.8, real_noise(vec2(u * 11.0, cell.y * 7.0 + q.y * 1.5)));
                float below = (sill_lo - q.y) / 1.3;
                col *= 1.0 - mix(0.12, 0.30, rs_old) * clamp(1.0 - below, 0.0, 1.0) * (run + 0.25) * legible;
            }
#endif
        }

        // --- string courses and the plinth --------------------------------------------------
        float bands = legible * fine_detail(0.06, px);
        if (reg > 0) {
            // logs and rubble have no string courses
        } else if (storey_count > 1.5 && cell.y >= 1.0 && q.y < 0.14) {
            col *= mix(1.0, 1.08, bands); // the slab's edge, a band proud of the wall
        } else if (storey_count > 1.5 && cell.y + 1.0 < storey_count - 0.5 && q.y > storey_h - 0.05) {
            col *= mix(1.0, 0.8, bands); // the shadow line under it
        }
        float base_m = facade.y * storey_h;
#ifdef STYLE_REAL
        if (rs_paint != 0.5)   // the surround is behind a folded shutter
#endif
        if (relief_dress > 3.5 && relief_dress < 5.5 && reg == 0)
        {
            vec3 eye = normalize(CAMERA_POSITION_WORLD - world_pos);
            col = estate_dress(col, int(relief_dress + 0.5), q, cell.y, storey_h, storey_count, window_spacing, u, relief_len,
                px, vec3(dot(eye, along), eye.y, dot(eye, out_n)), sun_f);
        }
        else if (relief_dress > 0.5 && reg == 0)
            col = town_dress(col, int(relief_dress + 0.5), q, lo, hi, cell.y, storey_h, u, relief_len, base_m, windowed,
                windowed && in_row && in_col, px, legible SURF);
        if (base_m < plinth_height) {
            col *= mix(1.0, 0.82, bands); // a plinth of rougher, darker render
        } else if (base_m < plinth_height + 0.04) {
            col *= mix(1.0, 1.1, bands); // its chamfered top catches the light
        }
#endif
    }

    // --- the plinth under a lifted ground floor (#2423): stone, cellar vents, a sloped old town's semi-basement --------
    // a wall only: a roof that is not a pitched roof's frame (flat, or a TIN's odd facet) has v = -1 and the storey count
    // too; a town's footing under a lifted wall (BuildingMeshBuilder.AppendFacedFooting) goes on below -1
    // a dressed base (#2777: BuildingMeshBuilder.DressedFootFlag 0.075), an Ontario glass tower's too, in stone, render or concrete
    bool raised_foot = garage_flag > 0.07 && garage_flag < 0.1;
    if (facade.y < 0.0 && abs(n.y) < 0.3 && storey_count > 0.5 && roof_kind < 0.5 && !castle && !garage_wall
            && (ont == 0 || raised_foot && ont_tower(ont))
            && garage_flag > -0.5 && garage_flag < 3.5 && wall_frame.z > 0.0 && detail < 0.6) {
        float storey_h = max(wall_frame.z, 0.5);
        float legible = clamp(1.0 - detail / 0.6, 0.0, 1.0) * (1.0 - smoothstep(0.5 * world_building_box_from,
            0.7 * world_building_box_from, length(world_pos - CAMERA_POSITION_WORLD)));
        // stone under a look or a town's dress, and on a footing piece flagged so (DressedStoneFlag 0.078); render elsewhere
        int foot_mat = !raised_foot ? 0 : ont > 0 ? 2 : regional_look(COLOR.a) > 0 || relief_dress > 0.5 || garage_flag > 0.0765 ? 0 : 1;
        col = plinth_facade(col, facade.x, -facade.y * storey_h, storey_h, detail * storey_h, legible,
            garage_flag > 0.025 && garage_flag < 0.07 && carry_off == 0.0, garage_flag < 2.5,
            raised_foot || carry_off > 0.0, foot_mat, base_drop, carry_slope, carry_off, glass, glow SURF);
    }

    // --- festive lights (a running occasion's world_lights) ---------------------------
    // A string of bulbs along the eaves, just under the wall plate, on about 60% of the houses
    // that have a window grid. Drawn here rather than as geometry: every house in view gets them
    // for the cost of a few instructions, and they follow the facade frame the windows use.
    if (!garage_wall && !castle && world_lights > 0.0 && storey_count > 0.5 && detail < 0.6) {
        float house = fract(own_number(COLOR.rgb) * 17.0 + 0.31);   // apart from the shutters' choice
        float eave = storey_count - 0.05;
        if (house < 0.6 && facade.y > eave - 0.08 && facade.y < eave) {
            float f = fract(facade.x / 0.5);
            if (f > 0.35 && f < 0.65) {
                int k = int(mod(floor(facade.x / 0.5), 4.0));
                vec3 bulb = k == 0 ? vec3(1.0, 0.12, 0.08) : k == 1 ? vec3(0.10, 0.90, 0.20)
                          : k == 2 ? vec3(0.20, 0.40, 1.00) : vec3(1.00, 0.80, 0.30);
                float legible = clamp(1.0 - detail / 0.6, 0.0, 1.0);
                col = mix(col, bulb * 0.35, legible);
                glow = max(glow, bulb * legible * world_lights);
            }
        }
    }

    // --- a balcony's railing and a flower box's plants (#2255): UV = (metres along, -1 - metres up) ----------------
    if (garage_flag < -1.5 && roof_kind < 0.5) {
        vec2 rq = vec2(facade.x, -1.0 - facade.y);
        float rpx = max(fwidth(rq.x), fwidth(rq.y));
        if (garage_flag < -3.5) {
            // an awning's canvas (#3253): rq.y its share of the way out, storey_count its code and the balcony's fraction
            float code = floor(storey_count + 1e-3);
            float reach = awning_out(storey_count - code);
#ifndef NO_DISCARD
            if (rq.y > max(reach, 0.05)) {
                discard;
            }
#endif
            col = rq.y < 0.05 ? vec3(0.62, 0.62, 0.60) : awning_tone(int(code), rq.x);   // rolled in: its box
        } else if (garage_flag > -2.5) {
            bool solid = railing(int(storey_count + 0.5), rq, rpx, FRAGCOORD.xy, col, glass);
#ifndef NO_DISCARD
            if (!solid) {
                discard;
            }
#else
            col *= solid ? 1.0 : 0.6;
#endif
        } else {
            bool plant = blooms(col, rq, storey_count, rpx);
#ifndef NO_DISCARD
            if (!plant) {
                discard;
            }
#endif
        }
    }

    // --- garage: the sign's light face, and a painted stripe under the eave -------------
    // The face is a light box: plain paint by day, lit at night like a window. The stripe is
    // paint, shaded like the wall, 0.5 m tall so it still reads as a line a kilometre off.
    if (garage_flag > 1.2 && garage_flag < 1.5) {
        // an estate stairwell's glass (#3145, BuildingMeshBuilder.StairGlassFlag): lit from the stairs at night, as a window is
        glow = max(glow, window_lit * 0.8);
    } else if (garage_flag > 0.5 && garage_flag < 1.5) {
        col = garage_sign;
        glow = max(glow, garage_sign);
    } else if (garage_wall && facade.y > storey_count - 0.75 && facade.y < storey_count - 0.25) {
        col = garage_stripe;
    }

#ifndef STYLE_LIT
    float ndl = clamp(dot(n, normalize(world_sun_dir)), 0.0, 1.0);
    float light = retro_steps(ndl, light_levels) * 0.5 + 0.5;
    col *= light;
#endif

    // dissolve anything between the camera and its subject, using the same 4x4 Bayer pattern
    // the colour quantiser below uses, so the fade reads as part of the renderer
    float keep = sightline_keep(world_pos);
#ifndef NO_DISCARD
    if (keep < 1.0 && keep < bayer4(FRAGCOORD.xy)) {
        discard;
    }
#endif

#ifdef STYLE_REAL
    vec3 rs_ungraded = col;
#endif
#ifdef STYLE_LIT
    // valley mist of a running occasion; a no-op on an ordinary day
    col = style_grade(occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX)));
#ifdef STYLE_REAL
    float bare = roof_kind > 0.5 || !rs_wall ? 1.0 : real_bare(rs_ungraded, rs.wall);
    bare *= 1.0 - glass;
    if (rs.rough < 0.0) bare = 0.0;
    n = real_tilt(n, rs_along, rs_up, rs.tilt * bare);
    // each pane hangs a hair out of true and old glass is wavy: no two windows mirror the same piece of the street
    bool rs_tower = ont == 9 || ont == 10 || ont == 16;
    vec2 pane = floor(vec2(facade.x / (ont == 16 ? 1.5 : rs_tower ? 1.6 : 0.5 * window_spacing), facade.y));
    vec2 off = vec2(hash(pane + 0.3), hash(pane + 5.7)) - 0.5;
    off = off * 0.035 + (vec2(real_noise(rs_p * 2.3), real_noise(rs_p * 2.3 + 31.0)) - 0.5) * 0.02 * rs_old;
    // a tower's are flatter, and past a pixel a pane they are one mirror: no sparkle
    if (rs_tower) off *= 0.7 * (1.0 - smoothstep(0.4, 1.3, max(length(rs.dx), length(rs.dy))));
    if (glass > 0.0 && rs_wall) n = normalize(n + (rs_along * off.x + rs_up * off.y) * glass);
    // a pane that mirrors below the roofs across the street mirrors them, not the sky
    vec3 mirrored = reflect(normalize(world_pos - CAMERA_POSITION_WORLD), n);
    float sky_seen = rs_wall ? smoothstep(0.0, 0.3, mirrored.y + 0.12 * (real_noise(vec2(mirrored.x, mirrored.z) * 9.0) - 0.5)) : 1.0;
    col = real_albedo(col);
    // a lamp behind a pane by day is lost in the daylight
    ALBEDO = mix(col, col * mix(0.5, 1.0, world_night) + vec3(0.02, 0.019, 0.017) * (1.0 - sky_seen), glass);
    // a tower's glass is coated: it mirrors a fifth of the sky head on and all of it at a glance, in its own tint
    float coat = rs_tower && rs_wall ? glass * 0.85 : 0.0;
    vec3 tint = ont == 9 ? vec3(0.110, 0.122, 0.130) : COLOR.r > COLOR.b ? vec3(0.215, 0.180, 0.140) : vec3(0.165, 0.200, 0.215);
    ALBEDO = mix(ALBEDO, tint * mix(0.45, 1.0, sky_seen), coat);
    METALLIC = coat;
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    AO = mix(1.0, rs.ao, bare);
    AO_LIGHT_AFFECT = 0.35;
    ROUGHNESS = mix(mix(rs_paint, max(rs.rough, 0.05), bare), 0.04, glass);
    SPECULAR = mix(0.4, mix(0.35, 0.95, sky_seen), glass);
#else
    ALBEDO = col;
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = 1.0;
#endif
    // a lit window is its own light: at night it shines through the darkness around it
    EMISSION = col * door_light(world_pos, n) + glow * night_tone(vec2(floor(facade.x / window_spacing), floor(facade.y))) * world_night * world_lamps;
#else
    col *= world_tint + door_light(world_pos, n);
    // a lit window is its own light: at night it shines through the darkness around it
    col = max(col, glow * night_tone(vec2(floor(facade.x / window_spacing), floor(facade.y))) * world_night * world_lamps);
    // valley mist of a running occasion; a no-op on an ordinary day
    col = occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX));
    col = retro_posterize(col, FRAGCOORD.xy);

    float fog = smoothstep(fog_start, fog_end, length(VERTEX));
    ALBEDO = mix(col, world_sky, fog);
#endif
}
