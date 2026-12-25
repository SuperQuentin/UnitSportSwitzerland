shader_type spatial;
render_mode cull_disabled;
// The realistic styles' vines and hedges (#2885): leaf cards and old wood from one atlas (tools/trees/plants.py), as instances of a
// row's module (Terrain/Vineyard/NearVines) or baked into a tile's mesh (Terrain/Village/RealHedges). Lit like the trees
// (body/tree_real.gdshaderinc): normals bent to the row, light through the leaves, the sky each spot sees traced beforehand.
//
// UV2.x how much sky the spot sees; UV2.y its card's own number, 0..1 for leaves, from 2 on for wood and wire.
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"

global uniform vec3 world_cam_pos;
uniform sampler2D plant_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D plant_nrm : filter_linear_mipmap_anisotropic, repeat_enable;   // x, y, openness

// a module's level: it comes in over lod_in and goes out over lod_out (metres from the camera), the next one taking its pixels
uniform vec2 lod_in = vec2(-2.0, -1.0);
uniform vec2 lod_out = vec2(100000.0, 100001.0);
uniform float sink = 0.0;            // the last level: how much of its height it loses while it goes out, into the ground's own rows
uniform float row_apart = 0.0;       // metres between rows: the next row's shade, worked out; 0: none (a hedge)
uniform vec2 shadow_in = vec2(-2.0, -1.0);   // lod_in for its shadow: a coarse level casts for a finer one
uniform float leaf_through = 0.75;
uniform float leaf_scatter = 0.10;
uniform float leaf_glow = 0.25;
uniform float leaf_gain = 0.74;
uniform float leaf_relief = 1.25;     // how far each leaf turns from the row's own shape
uniform float leaf_contrast = 1.7;    // the leaves' own light and dark
uniform float sky_floor = 0.42;

varying vec3 at_world;
varying vec3 row_n;
varying vec3 card_t;
varying vec3 card_b;
varying vec3 spot;           // metres, moving with the module: what the leaves are cut by
varying float sky;
varying float sun_left;
varying flat float tone;
varying flat vec2 level_in_out;

float hash3(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

void vertex() {
    // the instance stretches x to its module and leans it along the row: directions go by its columns, each a unit long
    vec3 cx = normalize(MODEL_MATRIX[0].xyz), cy = normalize(MODEL_MATRIX[1].xyz), cz = normalize(MODEL_MATRIX[2].xyz);
    float wide = length(MODEL_MATRIX[0].xyz);
    row_n = normalize(cx * NORMAL.x + cy * NORMAL.y + cz * NORMAL.z);
    card_t = cx * TANGENT.x + cy * TANGENT.y + cz * TANGENT.z;
    card_b = cx * BINORMAL.x + cy * BINORMAL.y + cz * BINORMAL.z;
    vec3 middle = (MODEL_MATRIX * vec4(row_apart > 0.0 ? 0.5 : 0.0, 0.0, 0.0, 1.0)).xyz;
    float far = distance(middle, world_cam_pos);
    level_in_out = row_apart > 0.0 ? vec2(IN_SHADOW_PASS ? smoothstep(shadow_in.x, shadow_in.y, far) : smoothstep(lod_in.x, lod_in.y, far), smoothstep(lod_out.x, lod_out.y, far)) : vec2(1.0, 0.0);
    VERTEX.y *= 1.0 - sink * level_in_out.y;
    if (level_in_out.x <= 0.0 || level_in_out.y >= 1.0) {
        VERTEX = vec3(0.0);
    }
    tone = UV2.y;
    if (IN_SHADOW_PASS && shadow_in.x != lod_in.x) {
        VERTEX.z *= 0.65;   // it stands in for a finer level: inside that one's leaves, not over them
    }
    sky = UV2.x;
    spot = vec3(VERTEX.x * wide, VERTEX.y, VERTEX.z);
    // the next row toward the sun: how high its ray passes there, against that row's uneven top
    sun_left = 1.0;
    if (row_apart > 0.0) {
        float across = abs(dot(world_sun_dir, cz)), up = max(world_sun_dir.y, 0.0);
        float passes = VERTEX.y + (row_apart - 0.25) * up / max(across, 0.05);
        sun_left = mix(0.12, 1.0, smoothstep(0.85, 1.50, passes));
    }
    at_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    POSITION = CURVED_CLIP(PROJECTION_MATRIX * VIEW_MATRIX * vec4(at_world, 1.0), at_world);
}

varying float lit_leaf;
varying float lit_sun;
varying vec3 lit_through;
varying vec3 lit_scatter;

void fragment() {
    float threshold = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
    bool wood = tone > 1.5;
    vec4 pic = texture(plant_tex, UV, -0.5);
    vec3 shape = texture(plant_nrm, UV).rgb;
    vec3 facing = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
    if (!wood) {
        // finer than a pixel, a leaf is its mipmap's share: cut per spot, as the trees' are (hashed alpha testing), so a row keeps
        // its body from afar
        vec2 dx = dFdx(UV) * 2048.0, dy = dFdy(UV) * 2048.0;
        float level = max(0.0, 0.5 * log2(max(dot(dx, dx), dot(dy, dy))));
        float wide = max(length(dFdx(spot)), length(dFdy(spot)));
        float fine = exp2(floor(log2(1.0 / max(wide, 1e-6))));
        float cut = mix(0.45, 0.12 + 0.66 * hash3(floor(spot * fine)), smoothstep(0.5, 2.5, level));
        if (IN_SHADOW_PASS ? pic.a < 0.4 : pic.a < cut) {
            discard;
        }
        // a card seen along its edge is a smear of leaves: it gives way to the others, a leaf's size at a time
        if (!IN_SHADOW_PASS && abs(dot(facing, VIEW)) < 0.10 + 0.22 * hash3(floor(spot * 16.0)) && row_apart > 0.0 && lod_in.x < 0.0) {
            discard;
        }
        // a card in the lens is cut away whole, each at a distance of its own
        if (!IN_SHADOW_PASS && -VERTEX.z < 0.45 + 0.65 * tone && PROJECTION_MATRIX[3][3] < 0.5) {
            discard;
        }
    }
    if (threshold >= level_in_out.x || threshold < level_in_out.y || portal_clipped(at_world, CAMERA_POSITION_WORLD)) {
        discard;
    }
    float leaf = wood ? 0.0 : 1.0;
    vec3 n = normalize(row_n);
    vec2 relief = (shape.xy * 2.0 - 1.0) * (FRONT_FACING ? 1.0 : -1.0);
    n = normalize(n + (normalize(card_t) * relief.x + normalize(card_b) * relief.y) * (wood ? 0.5 : leaf_relief));
    vec3 col = pic.rgb;
    float open = sky * mix(0.30, 1.0, smoothstep(0.15, 0.95, shape.b));
    if (wood) {
        col *= mix(0.7, 1.15, tone - 2.0);
    } else {
        // about the atlas' own green, more so than the pictures of single leaves have it
        float own = dot(col, vec3(0.2126, 0.7152, 0.0722)) / (UV.y > 0.656 ? 0.066 : 0.090);   // the hedge's part of the atlas is darker
        col *= clamp(pow(max(own, 0.02), leaf_contrast - 1.0), 0.25, 1.9);
        col *= COLOR.rgb * mix(0.80, 1.20, tone) * leaf_gain;
        // the season's last leaves, up in the light, are paler and yellower
        col *= mix(vec3(0.90, 0.92, 0.95), vec3(1.16, 1.08, 0.94), smoothstep(0.5, 1.0, sky));
        // deep among leaves the light is green, not black
        col *= mix(vec3(1.0), vec3(1.15, 1.25, 1.0), 1.0 - open);
    }
    col = occasion_snow_amount(col, smoothstep(0.25, 0.75, n.y) * 0.75);
    col = style_grade(occasion_mist(col, at_world, length(VERTEX)));
    ALBEDO = col;
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = wood ? 0.85 : 0.6;
    SPECULAR = wood ? 0.25 : 0.1;
    AO = mix(sky_floor, 1.0, open);
    AO_LIGHT_AFFECT = 0.0;
    lit_leaf = leaf;
    lit_sun = sun_left * mix(0.35, 1.0, smoothstep(0.1, 0.55, open));
    lit_through = vec3(1.50, 1.55, 0.70) * leaf_through * leaf * mix(0.35, 1.0, open);
    lit_scatter = mix(vec3(0.4), vec3(1.10, 1.25, 0.65), leaf) * mix(0.35, 1.0, open);
    EMISSION = col * door_light(at_world, n);
}

void light() {
    float ndl = dot(NORMAL, LIGHT);
    // the shadow map's word, or the next row's shade where the map ends or there is none
    float shade = LIGHT_IS_DIRECTIONAL ? min(ATTENUATION, lit_sun) : ATTENUATION;
    float wrap = 0.30 * lit_leaf;
    float front = max((ndl + wrap) / ((1.0 + wrap) * (1.0 + wrap)), 0.0);
    float glow = lit_leaf * (0.45 * max(0.5 - 0.5 * ndl, 0.0) + 0.75 * pow(max(dot(VIEW, -LIGHT), 0.0), 5.0));
    float passed = shade;
    vec3 scattered = vec3(0.0);
    if (LIGHT_IS_DIRECTIONAL) {
        passed = mix(shade, 1.0, leaf_glow * lit_leaf);
        scattered = lit_scatter * leaf_scatter;
    }
    DIFFUSE_LIGHT += (vec3(front) * shade + lit_through * glow * passed + scattered) * LIGHT_COLOR / PI;
    vec3 h = normalize(LIGHT + VIEW);
    float spec = pow(max(dot(NORMAL, h), 0.0), 22.0) * 3.0 * 0.007 * max(ndl, 0.0);
    SPECULAR_LIGHT += spec * shade * LIGHT_COLOR / PI * mix(0.3, 1.0, lit_leaf);
}
