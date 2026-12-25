shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
// The realistic styles' terrace walls, garden walls and steps (#2885, Terrain/RealMasonry): laid stone, its coping and concrete, and
// the earth behind a wall's top. The baked colour gives the hue, the packed sets (tools/realistic/materials.txt) the grain.
//
// UV metres along and up the face (along and across a top); UV2.x metres above the wall's foot, UV2.y what it is: 0 laid stone,
// 1 cast concrete and cut slabs, 2 earth with what grows on it.
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"

uniform sampler2D stone_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;   // colour, height
uniform sampler2D stone_nr : filter_linear_mipmap_anisotropic, repeat_enable;                 // normal x, y (OpenGL), roughness
uniform sampler2D slab_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slab_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D earth_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float stone_size = 2.2;      // metres a picture
uniform float slab_size = 2.6;
uniform float earth_size = 1.6;
uniform float moss = 1.0;

varying vec3 at_world;
varying vec3 face_n;

void vertex() {
    at_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    face_n = normalize(mat3(MODEL_MATRIX) * NORMAL);
    POSITION = CURVED_CLIP(PROJECTION_MATRIX * VIEW_MATRIX * vec4(at_world, 1.0), at_world);
}

float hash2(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float noise2(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash2(i), hash2(i + vec2(1.0, 0.0)), f.x), mix(hash2(i + vec2(0.0, 1.0)), hash2(i + vec2(1.0, 1.0)), f.x), f.y);
}

float lum(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }

void fragment() {
    if (portal_clipped(at_world, CAMERA_POSITION_WORLD)) {
        discard;
    }
    vec3 n = normalize(face_n);
    // which way the pictures run on this face, from how its own metres change over the screen
    vec3 px = dFdx(VERTEX), py = dFdy(VERTEX);
    vec2 ux = dFdx(UV), uy = dFdy(UV);
    float det = ux.x * uy.y - ux.y * uy.x;
    vec3 t = (px * uy.y - py * ux.y) * sign(det), b = (py * ux.x - px * uy.x) * sign(det);
    vec3 vn = style_view_normal(VIEW_MATRIX, n);
    if (dot(vn, VIEW) < 0.0) { vn = -vn; n = -n; }
    t = normalize(t - vn * dot(t, vn) + vec3(1e-6, 0.0, 0.0));
    b = normalize(b - vn * dot(b, vn) + vec3(0.0, 1e-6, 0.0));

    vec2 flip = vec2(1.0, -1.0);
    bool laid = UV2.y < 0.5, earth = UV2.y > 1.5;
    vec4 ah; vec3 nr; vec3 mean; float relief = 0.0; float chroma = 0.45;
    if (laid) {
        vec2 uv = UV * flip / stone_size;
        ah = texture(stone_ah, uv); nr = texture(stone_nr, uv).rgb; mean = textureLod(stone_ah, vec2(0.5), 12.0).rgb;
        relief = 1.1;
    } else if (earth) {
        vec2 uv = UV * flip / earth_size;
        ah = texture(earth_ah, uv); nr = vec3(0.5, 0.5, 0.95); mean = textureLod(earth_ah, vec2(0.5), 12.0).rgb;
    } else {
        vec2 uv = UV * flip / slab_size;
        ah = texture(slab_ah, uv); nr = texture(slab_nr, uv).rgb; mean = textureLod(slab_ah, vec2(0.5), 12.0).rgb;
        relief = 0.8;
    }
    vec3 g = ah.rgb / max(mean, vec3(0.02));
    g = clamp(mix(vec3(lum(g)), g, chroma), vec3(0.25), vec3(1.55));
    vec3 col = COLOR.rgb * g;
    float n1 = noise2(UV * 0.45 + 3.0), n2 = noise2(UV * 1.9), n3 = noise2(UV * 9.0);
    float rough = clamp(nr.z + 0.12, 0.6, 1.0);
    if (earth) {
        // weeds and grass, the soil between them: the ground's own vineyard colour from afar
        float grown = smoothstep(0.12, 0.62, n2 * 0.45 + n3 * 0.4 + n1 * 0.3);
        col = mix(vec3(0.088, 0.070, 0.043) * mix(vec3(lum(g)), g, 0.4), vec3(0.075, 0.115, 0.026) * mix(0.7, 1.35, n3) * mix(vec3(1.0), g, 0.4), grown);
        rough = 0.95;
    } else {
        // weather: broad stains, dark runs down the face, and moss where it stays damp: the foot, the joints and the north side
        col *= mix(0.80, 1.14, n1) * mix(0.94, 1.06, n2);
        float run = noise2(vec2(UV.x * 2.3, UV.y * 0.22 + 7.0));
        float upright = 1.0 - smoothstep(0.4, 0.8, abs(n.y));
        col *= mix(1.0, 0.72, smoothstep(0.55, 0.85, run) * upright);
        float damp = (1.0 - smoothstep(0.05, 0.75, UV2.x + (n2 - 0.5) * 0.5)) * upright * 1.1 + smoothstep(0.55, 0.80, n1 * 0.6 + n2 * 0.4) * 0.45;
        damp *= mix(1.0, 0.45, smoothstep(0.35, 0.7, ah.a));      // the joints first
        damp = clamp(damp * moss * mix(0.6, 1.3, n3), 0.0, 0.85);
        col = mix(col, vec3(0.058, 0.078, 0.024) * mix(0.7, 1.4, n3), damp);
        rough = mix(rough, 0.97, damp);
    }
    vec2 tilt = (nr.xy * 2.0 - 1.0) * relief;
    float cavity = laid ? mix(0.55, 1.0, smoothstep(0.1, 0.5, ah.a)) : 1.0;
    col = occasion_snow(col, n, 0.7);
    col = style_grade(occasion_mist(col, at_world, length(VERTEX)));
    ALBEDO = col;
    NORMAL = normalize(vn * sqrt(max(1.0 - dot(tilt, tilt), 0.05)) + t * tilt.x + b * tilt.y);
    ROUGHNESS = rough;
    SPECULAR = 0.3;
    AO = cavity * mix(0.7, 1.0, smoothstep(0.0, 0.5, UV2.x));
    AO_LIGHT_AFFECT = 0.4;
    EMISSION = col * door_light(at_world, n);
}
