// The lit styles' finish, for the role bodies (docs/notes/styles/role-bodies.md). A wrapper
// defines them before including its body:
//   STYLE_LIT      Godot lights the surface: the body writes ALBEDO, NORMAL and EMISSION instead
//                  of lighting itself from world_sun_dir and world_tint
//   STYLE_CARTOON  (with STYLE_LIT) a cel light(): one soft terminator, sun shadows as the same
//                  band, a faint rim; colours lifted toward pastel (style_grade)
//   STYLE_REAL     (with STYLE_LIT) Godot's PBR light; CC0 textures tinted by the vertex colours
//                  (style_tinted), normal maps (style_ground_normal)
// Without STYLE_LIT a body keeps its unshaded PS1 path, and its retro finish follows `retro`.
#ifndef COMMON_STYLE
#define COMMON_STYLE

// A world-space facet normal as the view-space NORMAL a lit fragment writes.
vec3 style_view_normal(mat4 view, vec3 n_world) {
    return normalize((view * vec4(n_world, 0.0)).xyz);
}

// A flat face's world-space normal (unit, wound as cross(dFdy, dFdx) of the world position),
// from the derivatives of the view-space position (VERTEX) and the inverse view matrix (#768).
// Not from the world position: x and z reach 3 km before the floating origin shifts and y (the
// altitude) never does, where a float steps in a fraction of a millimetre against a few
// millimetres between pixels: the derivative across a face along a big axis is noise, the normal
// tilts per pixel quad, and faces the sun grazes flicker across the cel terminator. View space
// is centred on the camera, so it stays exact; a rotation keeps the cross product's sense.
vec3 facet_normal(vec3 view_pos, mat4 inv_view) {
    vec3 c = cross(dFdy(view_pos), dFdx(view_pos));
    return length(c) > 1e-20 ? normalize((inv_view * vec4(c, 0.0)).xyz) : vec3(0.0, 1.0, 0.0);
}

// A lake from afar (#1430), linear (every style can call it; Cartoon's ground and the globe do): the water's deepest band (body/water.gdshaderinc, toon_abyss, sRGB
// 0.07, 0.25, 0.48), what most of a lake is seen from above, and what its far fade turns to. The ground draws lakes in the
// land cover's slate (Terrain/CoverPalette's water, kept by the other styles): style_lake finds it by
// its hue (bluer than red, darker than a pool or a glacier) past `from` metres and paints this blue
// instead, so the loaded water and the lakes beyond it meet in one colour. Up close the ground under
// the water is a lake bed, seen through the shallows, and stays as it was.
const vec3 STYLE_LAKE = vec3(0.006, 0.051, 0.196);

vec3 style_lake(vec3 col, float dist) {
    vec3 srgb = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    float w = smoothstep(0.06, 0.18, srgb.b - srgb.r) * (1.0 - smoothstep(0.40, 0.45, dot(srgb, vec3(0.333))));
    return mix(col, STYLE_LAKE, w * smoothstep(500.0, 1000.0, dist));
}

#ifdef STYLE_CARTOON
uniform float toon_edge = 0.08;   // width of the light/shade terminator, in N.L
uniform float toon_rim = 0.22;    // rim strength on the lit side
#ifdef STYLE_SHADE_NEUTRAL
// Buildings (the cartoon_building wrappers, #2460): the cool ambient lights a wall in shade, and its blue
// drowned a pale render: every old-town street, mostly in shade, read the same blue-grey whatever its paint.
// By day this much of the ambient's hue is taken out on buildings, its brightness kept, so the shade stays
// as dark and the facade keeps its colour. The ground, trees and figures keep the full blue.
global uniform vec3 world_ambient;   // the environment's ambient light, linear, times its energy (Styles/StyleKit)
uniform float toon_shade_neutral = 0.6;
#endif

// Breath-of-the-Wild-like: flat facets kept, one soft-edged terminator, the shade side left to
// the cool, bluish ambient (Styles/StyleKit drives it), sun shadows read as the same band.
void light() {
    float ndl = dot(NORMAL, LIGHT);
    // A face nearly edge-on to the sun self-shadows in stripes (acne), which the hard band
    // turns into hatching: near the terminator, N.L alone shades it. Only the sun: a lamp's
    // ATTENUATION is its range and cone too, and ground far beyond a lamp's reach sees it edge-on,
    // so skipping it there lit the whole district with a concert's stage lights (#885).
    // With the sun low (#2336) the ground itself is nearly edge-on: that fade took every shadow off it below ~6°, and
    // golden hour lost its long shadows. Below 20° the fade narrows toward the terminator (the same at 20° and above).
    float fade_from = 0.1, fade_to = 0.35;
#ifdef COMMON_WORLD
    float high = smoothstep(0.10, 0.34, world_sun_dir.y);   // the sun 6° .. 20° up
    fade_from = mix(0.015, 0.1, high);
    fade_to = mix(0.05, 0.35, high);
#endif
    float shadow = LIGHT_IS_DIRECTIONAL
        ? mix(1.0, smoothstep(0.3, 0.6, ATTENUATION), smoothstep(fade_from, fade_to, ndl))
        : ATTENUATION;
    float lit = smoothstep(0.0, toon_edge, ndl) * shadow;
    DIFFUSE_LIGHT += lit * LIGHT_COLOR / PI;
    float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
    SPECULAR_LIGHT += smoothstep(0.45, 0.55, rim) * lit * toon_rim * LIGHT_COLOR / PI * ALBEDO;
#ifdef STYLE_SHADE_NEUTRAL
    // once a pixel, with the sun's pass: the ambient is added outside light(), so the difference
    // between its grey and itself shifts it; the night keeps its blue
    if (LIGHT_IS_DIRECTIONAL) {
        float grey = dot(world_ambient, vec3(0.2126, 0.7152, 0.0722));
        float day = 1.0;
#ifdef COMMON_WORLD
        day = 1.0 - world_night;
#endif
        DIFFUSE_LIGHT += (vec3(grey) - world_ambient) * toon_shade_neutral * day;
    }
#endif
}

// Toward pastel: greens lean yellow (BotW's meadows are olive-gold, not emerald), a touch more
// light and a touch less saturation everywhere.
vec3 style_grade(vec3 col) {
    float green = max(col.g - max(col.r, col.b), 0.0);
    col.r += green * 0.45;
    col.b -= green * 0.15;
    float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
    col = mix(vec3(l), col, 0.92);
    return pow(max(col, vec3(0.0)), vec3(0.92)) * 0.95;
}

// Low-frequency value noise, 0..1: the painted variation BotW has on every large surface.
#ifdef STANDALONE
// a standalone headset (#1112): an arithmetic hash, no sin() (the special-function unit is a
// Quest's slow path, and this ran eight times a pixel on the ground)
float style_paint_hash(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}
#else
float style_paint_hash(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}
#endif

float style_paint_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = style_paint_hash(i);
    float b = style_paint_hash(i + vec2(1.0, 0.0));
    float c = style_paint_hash(i + vec2(0.0, 1.0));
    float d = style_paint_hash(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
#else
vec3 style_grade(vec3 col) {
    return col;
}
#endif

#ifdef STYLE_REAL
// A detail texture tinted by the baked vertex colour: the texture brings the grain, the vertex
// colour keeps the land cover readable (and matches every other style's palette). The texture's
// own average is its last mip, so the texture divided by it averages to 1. `weight` lets that
// much of the texture's own colour through.
vec3 style_tinted(sampler2D tex, vec2 uv, vec3 vcol, float weight) {
    vec3 t = texture(tex, uv).rgb;
    vec3 mean = textureLod(tex, vec2(0.5), 12.0).rgb;
    return mix(vcol * t / max(mean, vec3(0.02)), t, weight);
}

// A world-space normal tilted by a normal map projected from above (uv = world xz / scale):
// the map's x along world x, its green (OpenGL, up the image) along world -z.
vec3 style_ground_normal(vec3 n, sampler2D nmap, vec2 uv, float strength) {
    vec3 t = texture(nmap, uv).xyz * 2.0 - 1.0;
    return normalize(n + vec3(t.x, 0.0, -t.y) * strength);
}
#endif
#endif
