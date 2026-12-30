// What stands in place in the world and is walked in, in the realistic styles (#3349): an airport terminal's sections, its
// lifts, cabins and jet bridges. Houses float 3 km under the terrain and keep real_interior.
//   diffuse      the room's own light from the table of Airports/Building/TerminalLights, in place of the sky's (IRRADIANCE)
//   reflections  the reflected ray against the same table: the ceiling's lamps, the windows (RADIANCE); Godot's own on top
//   the sun      Godot's, with its shadows, let in only where the ray toward it leaves through one of the table's windows:
//                floors between two levels cast no shadow, so an upper hall's sun would reach the one below
// Vertex alpha: < 0.2 glass drawn as the sky, 0.2 to 0.5 lights itself, as in body/interior.gdshaderinc. From 0.5 on that body
// treats all alike, so here it carries the surface: byte 130 + 4 x number (SURFACE_*). Any other value: guessed from the face.
shader_type spatial;
render_mode cull_disabled;
#define STYLE_LIT
#define STYLE_REAL

#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"

uniform sampler2D room_lights : filter_nearest;
uniform mat4 interior_frame = mat4(1.0);
uniform float floor_base = 0.0;
uniform float storey_height = 3.0;
uniform int floor_count = 0;
uniform float light_gain = 1.0;
uniform sampler2D tex_plaster : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

// the ceiling's lamps: neutral white, day and night; what they give a floor under them, and how bright one is to look at
uniform vec3 lamp_white = vec3(1.0, 0.95, 0.87);
uniform float lamp_light = 0.44;
uniform float lamp_seen = 10.0;
uniform float window_light = 0.62;
uniform float bounce = 0.30;
// the building's own floor before security and behind it (HallFloor): its colour, and how it is made (0 terrazzo, 1 granite, 2 carpet,
// 3 terrazzo of chips a third as large)
uniform vec4 floor_land = vec4(0.36, 0.35, 0.33, 1.0);
uniform vec4 seat_colour = vec4(0.030, 0.031, 0.034, 1.0);
uniform vec4 floor_air = vec4(0.33, 0.32, 0.30, 1.0);

const int STONE = 1, CARPET = 2, PAINT = 3, CEILING = 4, METAL = 5, FRAME = 6, RUBBER = 7, PLASTIC = 8, FABRIC = 9, WOOD = 10,
    TILE = 11, CONCRETE = 12, SCREEN = 13, FLOOR_LAND = 14, FLOOR_AIR = 15, JOINT_LAND = 16, JOINT_AIR = 17, VINYL = 18, WALL = 19, CLADDING = 20, SEAT = 21;
// the lamps' lattice, as InteriorMeshBuilder.TerminalSection lays them: metres apart, and one lamp's size
const float LAMP_PITCH = 5.0;
const vec2 LAMP = vec2(2.4, 0.24);

varying vec3 world_pos;
varying vec3 local_pos;
varying float sun_in;

float hash21(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float noise21(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x), mix(hash21(i + vec2(0.0, 1.0)), hash21(i + 1.0), f.x), f.y);
}

// Terrazzo: stone chips of one to three centimetres in a ground cement. x: the chip's own tone, 0..1; y: 1 in a chip, 0 between.
vec2 terrazzo(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    float near = 9.0, next = 9.0, tone = 0.5;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            vec2 g = vec2(float(x), float(y));
            vec2 at = g + vec2(hash21(i + g), hash21(i + g + 31.7)) - f;
            float d = dot(at, at) * (0.6 + 0.9 * hash21(i + g + 7.1));
            if (d < near) {
                next = near;
                near = d;
                tone = hash21(i + g + 57.3);
            } else {
                next = min(next, d);
            }
        }
    }
    return vec2(tone, smoothstep(0.02, 0.10, sqrt(next) - sqrt(near)));
}

// Terrazzo up close, one even tone from afar: broken stone up to 7 cm (Geneva's halls) in a darker cement. Over half large
// chips, most of them cream, small ones between.
vec3 chips(vec2 uv, float px) {
    float seen = 1.0 - smoothstep(0.014, 0.050, px);
    if (seen <= 0.0) {
        return vec3(1.0);
    }
    vec2 big = terrazzo(uv * 17.0), small = terrazzo(uv * 48.0 + 3.7);
    vec3 dark = vec3(0.78, 0.64, 0.50), pale = vec3(1.52, 1.54, 1.56);
    float t = big.x * 1.7;    // over 1: no chip in this cell
    float k = fract(t * 7.0);
    // (most cream, some rust, a few a cold grey)
    vec3 chip = k < 0.08 ? vec3(0.55, 0.58, 0.62) : mix(dark, pale, smoothstep(0.05, 0.45, k));
    vec3 grit = mix(dark, pale, small.x) * 0.5 + 0.5;
    vec3 stone = mix(mix(vec3(0.86, 0.81, 0.75), grit, small.y * step(0.45, fract(small.x * 5.0))), chip, big.y * step(t, 1.0) * 0.8);
    return mix(vec3(1.0), stone, seen);
}

// a line of a width at every step of x, as wide as a pixel at least and that much fainter
float line_every(float x, float pitch, float width, float px) {
    float w = max(width, px * 1.2);
    float off = abs(x - floor(x / pitch + 0.5) * pitch);
    return (1.0 - smoothstep(w * 0.4, w * 0.7, off)) * width / w * (1.0 - smoothstep(0.15, 0.4, px / pitch));
}

// how much of [-half, half] a blur of width w around x covers, with no edge where it begins or ends
float covered(float x, float half_size, float w) {
    w *= 1.6;
    return smoothstep(-w, w, x + half_size) - smoothstep(-w, w, x - half_size);
}

// The table once: the light on p facing n, what a ray r blurred by `rough` sees, and whether the sun comes in here.
void room(vec3 p, vec3 n, vec3 r, float rough, out vec3 diffuse, out vec3 mirrored, out float sunlit) {
    vec3 sky = mix(world_tint, world_sky * 1.3, 0.35);
    vec3 lamps = lamp_white * lamp_light;
    // light off the floor and the walls: what no lamp or window faces is not black
    diffuse = lamps * bounce + world_tint * 0.05;
    // what a ray meets that finds no lamp and no window: the lit floor below, the walls, the dark ceiling above
    mirrored = lamps * mix(vec3(0.62, 0.57, 0.50), vec3(0.42), smoothstep(-0.15 - rough, 0.05 + rough, r.y)) * mix(1.0, 0.45, smoothstep(0.15, 0.7, r.y));
    sunlit = 0.0;
    if (floor_count <= 0) {
        diffuse += lamps;
        return;
    }
    vec4 range = texelFetch(room_lights, ivec2(0, 0), 0);
    int first = int(range.x + 0.5), count = int(range.y + 0.5);
    vec3 sun = normalize(mat3(interior_frame) * world_sun_dir);
    bool indoors = false;
    float glazing = 0.0, pane = 0.0;
    for (int i = 0; i < 256; i++) {
        if (i >= count) {
            break;
        }
        int x = (first + i) * 4;
        vec4 rect = texelFetch(room_lights, ivec2(x + 2, 1), 0);
        if (p.x < rect.x || p.x > rect.z || p.z < rect.y || p.z > rect.w) {
            continue;
        }
        vec4 ys = texelFetch(room_lights, ivec2(x + 3, 1), 0);
        if (p.y < ys.x || p.y > ys.y) {
            continue;
        }
        vec4 c = texelFetch(room_lights, ivec2(x, 1), 0);
        vec4 a = texelFetch(room_lights, ivec2(x + 1, 1), 0);
        vec3 to = c.xyz - p;
        if (c.w > 3.5) {
            // a room standing in the hall: the hall's windows stay out
            vec2 q = vec2(dot(-to.xz, vec2(a.x, -a.y)), dot(-to.xz, vec2(a.y, a.x)));
            indoors = indoors || (abs(q.x) < a.z && abs(q.y) < a.w);
            continue;
        }
        if (c.w > 1.5 && c.w < 2.5) {
            // the ceiling's rows of lamps: one even light on what looks up
            diffuse += lamps * (0.56 + 0.44 * n.y);
            float up = a.y - p.y;
            if (a.y > 0.0 && up > 0.05 && r.y > 0.02) {
                // where the ray meets the ceiling, blurred by the roughness and the way there
                float t = up / r.y;
                vec2 at = p.xz + r.xz * t;
                vec2 off = at - floor(at / LAMP_PITCH + 0.5) * LAMP_PITCH;
                float w = max(rough * rough * t, 0.04);
                // drawn out along the way one looks, as on any polished floor
                vec2 way = abs(r.xz) / max(length(r.xz), 1e-3);
                float longer = w / max(r.y, 0.12);
                vec2 blur = vec2(mix(w * 0.6, longer, way.x), mix(w * 0.6, longer, way.y));
                float even = LAMP.x * LAMP.y / (LAMP_PITCH * LAMP_PITCH);
                float lamp = covered(off.x, LAMP.x * 0.5, blur.x) * covered(off.y, LAMP.y * 0.5, blur.y);
                // (wider than the lattice: many lamps in one blur)
                lamp = mix(lamp, even, smoothstep(LAMP_PITCH * 0.3, LAMP_PITCH * 0.6, min(blur.x, blur.y)));
                lamp = max(lamp, even * smoothstep(LAMP_PITCH * 0.3, LAMP_PITCH * 0.6, max(blur.x, blur.y)));
                mirrored += lamp_white * lamp_seen * lamp * (1.0 - smoothstep(60.0, 110.0, t))
                    * smoothstep(0.0, rough * 0.9, r.y);
            }
            continue;
        }
        float d = max(length(to), 0.05);
        if (c.w < 2.5 && c.w > 0.5) {
            continue;    // a lamp of a house's room: no terminal has one
        }
        vec3 inward = vec3(a.x, 0.0, a.y);
        vec3 side = vec3(-a.y, 0.0, a.x);
        // seen in the floor from far beyond its daylight's reach
        float into = -dot(r, inward);
        if (!indoors && into > 0.01) {
            float t = dot(-to, inward) / into;
            if (t > 0.0) {
                vec3 hit = p + r * t - c.xyz;
                float w = max(rough * rough * 1.4 * t, 0.02);
                pane += covered(dot(hit, side), a.z, w) * covered(hit.y, a.w, w);
            }
        }
        if (indoors || d > ys.z) {
            continue;
        }
        vec3 dir = to / d;
        float area = 4.0 * a.z * a.w;
        glazing += min(area / (4.0 + 0.6 * d * d), 0.8) * clamp(dot(n, dir) * 0.6 + 0.4, 0.0, 1.0) * (1.0 - smoothstep(0.3, 1.0, d / ys.z));
        float s_out = -dot(sun, inward);
        if (s_out > 0.05) {
            float t = dot(-to, inward) / s_out;
            vec3 rel = p + sun * t - c.xyz;
            if (t > 0.0 && abs(dot(rel, side)) < a.z && abs(rel.y) < a.w) {
                sunlit = 1.0;
            }
        }
    }
    // a wall of glass is many windows: together they never pass one's daylight
    diffuse += sky * window_light * (1.0 - exp(-glazing));
    mirrored = mix(mirrored, world_sky * 1.6, clamp(pane, 0.0, 1.0));
}

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    local_pos = VERTEX;
}

void fragment() {
    vec3 c = cross(dFdy(VERTEX), dFdx(VERTEX));
    vec3 nv = length(c) > 1e-12 ? normalize(c) : vec3(0.0, 0.0, 1.0);
    // seen from inside, whichever way a face was wound
    nv = dot(nv, VERTEX) > 0.0 ? -nv : nv;
    NORMAL = nv;
    sun_in = 0.0;
    if (COLOR.a < 0.5) {
        ALBEDO = vec3(0.0);
        ROUGHNESS = 1.0;
        SPECULAR = 0.0;
        IRRADIANCE = vec4(0.0, 0.0, 0.0, 1.0);
        RADIANCE = vec4(0.0, 0.0, 0.0, 1.0);
        // a lamp or a lit board is brighter than the white wall beside it; glass is the sky outside
        EMISSION = COLOR.a >= 0.2 ? COLOR.rgb * 1.7 : min(world_sky * 1.3 + vec3(0.012, 0.016, 0.045) * world_night, vec3(1.0));
    } else {
        mat3 to_room = mat3(interior_frame) * mat3(INV_VIEW_MATRIX);
        vec3 n = normalize(to_room * nv);
        vec3 r = normalize(to_room * reflect(-VIEW, nv));
        vec3 p = (interior_frame * vec4(world_pos, 1.0)).xyz;
        vec3 col = COLOR.rgb;
        float code = (COLOR.a * 255.0 - 130.0) / 4.0;
        int what = int(floor(code + 0.5));
        if (what < 1 || what > 21 || abs(code - float(what)) > 0.13) {
            // no number: a floor (warm or blue ones are carpet), a ceiling, or paint
            what = n.y > 0.7 ? (max(col.r, col.b) > min(col.r, col.b) * 1.35 ? CARPET : STONE) : n.y < -0.7 ? CEILING : PAINT;
            // a bar's black walls: the darkest paint still gives back some of the light
            float tone = dot(col, vec3(0.2126, 0.7152, 0.0722));
            col += max(0.09 - tone, 0.0) * mix(vec3(1.0), col / max(tone, 0.004), 0.5);
        }
        vec3 ln = normalize(transpose(mat3(MODEL_MATRIX)) * (mat3(INV_VIEW_MATRIX) * nv));
        vec2 uv = abs(ln.y) > 0.7 ? local_pos.xz : vec2(abs(ln.x) > abs(ln.z) ? local_pos.z : local_pos.x, local_pos.y);
        float rough = 0.6, metal = 0.0, shine = 0.5;
        float px = length(fwidth(uv));
        if (what == STONE) {
            col *= chips(uv, px);
            col *= 0.80 * vec3(1.0, 0.89, 0.76) * (0.97 + 0.06 * noise21(uv * 0.5));
            // (only wide, faint changes: finer ones tear the edges of what it mirrors)
            rough = 0.16 + 0.05 * noise21(uv * 0.35);
        } else if (what >= FLOOR_LAND && what <= JOINT_AIR) {
            vec4 made = what == FLOOR_LAND || what == JOINT_LAND ? floor_land : floor_air;
            // (a flight of stairs is of the same stone: its risers darker)
            col = made.rgb * (abs(ln.y) > 0.7 ? 1.0 : 0.72);
            if (made.a < 0.5 || made.a > 2.5) {
                float fine = made.a > 2.5 ? 3.0 : 1.0;
                col *= chips(uv * fine, px * fine) * (what >= JOINT_LAND ? 0.74 : 1.0) * (0.97 + 0.06 * noise21(uv * 0.5));
                rough = 0.16 + 0.05 * noise21(uv * 0.35);
            } else if (made.a < 1.5) {
                // granite slabs of 90 x 60 cm, no two of one tone, a grain of two millimetres, a hair of a joint
                vec2 slab = floor(uv / vec2(0.9, 0.6) + 0.5);
                float grain = (hash21(floor(uv * 420.0)) - 0.5) * (1.0 - smoothstep(0.0015, 0.006, px));
                col *= (0.95 + 0.10 * hash21(slab)) * (1.0 + 0.5 * grain);
                col *= 1.0 - 0.45 * max(line_every(uv.x + 0.45, 0.9, 0.004, px), line_every(uv.y + 0.3, 0.6, 0.004, px));
                rough = 0.13 + 0.05 * noise21(uv * 0.35);
            } else {
                // carpet tiles of half a metre laid in long stripes, some of another shade
                vec2 tile = floor(uv / 0.5);
                float pile = (hash21(floor(uv * vec2(240.0, 90.0))) - 0.5) * (1.0 - smoothstep(0.002, 0.010, px));
                float stripe = noise21(vec2(uv.x * 38.0, floor(uv.y / 0.5) * 7.0)) - 0.5;
                col *= (1.0 + 0.5 * pile + 0.5 * stripe * (1.0 - smoothstep(0.008, 0.03, px))) * (hash21(tile) > 0.93 ? 1.35 : 1.0);
                rough = 0.95; shine = 0.2;
            }
        } else if (what == WALL) {
            // painted panels of 1.5 m by 3, a dark gap between them, and a steel skirting at the floor
            vec2 way = normalize(vec2(-ln.z, ln.x) + vec2(1e-5, 0.0));
            float along = dot(local_pos.xz, way), up = local_pos.y - floor_base;
            float wall_px = max(length(vec2(dFdx(along), dFdy(along))), 1e-5), up_px = max(length(vec2(dFdx(up), dFdy(up))), 1e-5);
            float gap = max(line_every(along, 1.5, 0.012, wall_px), up > 1.0 ? line_every(up, 3.0, 0.012, up_px) : 0.0);
            col *= 0.82 * (0.985 + 0.03 * hash21(vec2(floor(along / 1.5 + 0.5), floor(up / 3.0 + 0.5)))) * (1.0 - 0.6 * gap);
            rough = 0.5;
            float foot = 1.0 - smoothstep(0.12 - up_px, 0.12 + up_px, up);
            col = mix(col, vec3(0.30, 0.31, 0.32), foot);
            rough = mix(rough, 0.34, foot);
            metal = 0.85 * foot;
        } else if (what == CLADDING) {
            // a shop's front as they are built: lacquered panels of 1.2 m in a muted, darker shade of the plan's colour
            vec2 way = normalize(vec2(-ln.z, ln.x) + vec2(1e-5, 0.0));
            float along = dot(local_pos.xz, way);
            float gap = abs(ln.y) > 0.7 ? 0.0 : line_every(along, 1.2, 0.008, max(length(vec2(dFdx(along), dFdy(along))), 1e-5));
            col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, 0.65) * 0.95 * (1.0 - 0.6 * gap);
            rough = 0.36;
        } else if (what == VINYL) {
            col *= 0.80 * (0.98 + 0.04 * noise21(uv * 0.8)) * (1.0 + 0.12 * (hash21(floor(uv * 160.0)) - 0.5) * (1.0 - smoothstep(0.003, 0.012, px)));
            rough = 0.34;
        } else if (what == CARPET || what == FABRIC) {
            float pile = (hash21(floor(uv * (what == CARPET ? 220.0 : 500.0))) - 0.5) * (1.0 - smoothstep(0.002, 0.008, px));
            col *= 1.0 + 0.35 * pile + 0.06 * (noise21(uv * 3.0) - 0.5);
            rough = 0.95; shine = 0.2;
        } else if (what == SEAT) {
            // leather, creased a little and worn unevenly
            col = seat_colour.rgb * (0.92 + 0.16 * noise21(uv * 7.0));
            rough = 0.42 + 0.12 * noise21(uv * 23.0) * (1.0 - smoothstep(0.004, 0.02, px));
        } else if (what == METAL) {
            // (the brushing is finer than a pixel from two metres on)
            rough = 0.36 + 0.1 * (noise21(uv * vec2(2.0, 260.0)) - 0.5) * (1.0 - smoothstep(0.001, 0.003, px)); metal = 0.9;
        } else if (what == FRAME) {
            rough = 0.42;
        } else if (what == RUBBER) {
            rough = 0.75;
        } else if (what == PLASTIC) {
            rough = 0.38;
        } else if (what == WOOD) {
            col *= 0.9 + 0.2 * noise21(uv * vec2(3.0, 40.0)); rough = 0.45;
        } else if (what == TILE) {
            rough = 0.2;
        } else if (what == CONCRETE) {
            col *= 0.90 * (0.97 + 0.04 * noise21(uv * 0.6) + 0.05 * (noise21(uv * 9.0) - 0.5) * (1.0 - smoothstep(0.01, 0.05, px)));
            rough = 0.62;
        } else if (what == SCREEN) {
            rough = 0.12;
        } else if (what == CEILING) {
            // metal slats with a dark gap between, as over most halls: darker than the floor they hang over
            float slat = abs(fract(uv.y / 0.15) - 0.5) * 2.0;
            float gap = smoothstep(0.70, 0.78, slat);
            col *= 0.68 * mix(1.0 - 0.7 * gap, 0.84, smoothstep(0.02, 0.09, px));
            rough = 0.5; metal = 0.25;
        } else {
            // smooth paint: only a breath of the plaster under it
            col *= 0.82 * mix(vec3(1.0), style_tinted(tex_plaster, uv / 3.0, vec3(1.0), 0.0), 0.18);
            rough = 0.55;
        }
        vec3 diffuse, mirrored;
        float sunlit;
        room(p, n, r, rough, diffuse, mirrored, sunlit);
        sun_in = sunlit;
        ALBEDO = col;
        ROUGHNESS = rough;
        METALLIC = metal;
        SPECULAR = shine;
        IRRADIANCE = vec4(diffuse * light_gain, 1.0);
        RADIANCE = vec4(mirrored * light_gain, 1.0);
    }
}

void light() {
    // (the game's night shading, from the moon, is a thousand times the real one: under the lamps nothing is left of it)
    float in_here = LIGHT_IS_DIRECTIONAL ? sun_in * (1.0 - 0.96 * world_night) : 1.0;
    float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
    vec3 got = LIGHT_COLOR * ATTENUATION * ndl * in_here;
    DIFFUSE_LIGHT += got / PI * (1.0 - METALLIC);
    // GGX, for the glint of a sunlit floor
    vec3 h = normalize(LIGHT + VIEW);
    float a = max(ROUGHNESS * ROUGHNESS, 0.01), a2 = a * a;
    float ndh = clamp(dot(NORMAL, h), 0.0, 1.0), ndv = max(dot(NORMAL, VIEW), 1e-3);
    float den = ndh * ndh * (a2 - 1.0) + 1.0;
    float k = a * 0.5;
    float vis = 0.25 / ((ndl * (1.0 - k) + k) * (ndv * (1.0 - k) + k));
    float fres = pow(1.0 - clamp(dot(h, VIEW), 0.0, 1.0), 5.0);
    vec3 f0 = mix(vec3(0.04), ALBEDO, METALLIC);
    SPECULAR_LIGHT += got * SPECULAR_AMOUNT * (a2 / (PI * den * den)) * vis * mix(f0, vec3(1.0), fres);
}
