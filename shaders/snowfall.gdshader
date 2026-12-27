shader_type spatial;
render_mode unshaded, cull_disabled, skip_vertex_transform;

// Falling snow for a running occasion (src/Occasions/OccasionPrecip). One mesh of a few thousand
// quads; each quad's four corners share their flake's home position (VERTEX, 0..box on every
// axis), its corner (UV, -1..1) and a per-flake hash (UV2.x). The vertex shader drops and drifts
// every flake with TIME and wraps it into a box centred on the camera — in WORLD space, so the
// flakes stay put as the camera moves through them rather than travelling with it. No CPU work
// per frame at all.
// Interiors live 3 km under the terrain (InteriorManager.InteriorBaseY), and the door portal cameras
// share this mesh with the screen's camera, so the snow cannot be hidden by node: a camera down
// there (indoors, or a portal camera looking in) draws no flake, every camera up here draws them all.

#include "res://shaders/world_origin.gdshaderinc"

global uniform vec3 world_tint;
global uniform vec3 world_sky;

uniform float box = 60.0;          // m; divides OriginShifter.PatternPeriodM, or flakes jump at a shift
uniform float fall = 1.3;          // m/s
uniform vec2 wind = vec2(0.35, 0.15);
uniform float density = 1.0;       // 0..1: the share of flakes drawn. OccasionPrecip thins it in the valleys
                                   // and takes it to 0 above the cloud layer (SnowCeiling, #1637), by the
                                   // camera's altitude through the world's frame: world Y is not the altitude
                                   // in the earth frame or in space
uniform float fog_start = 3500.0;
uniform float fog_end = 8000.0;
uniform float indoors_below = -2000.0; // camera heights under this are inside a building
// a terminal standing in place (#2579): no flake falls under its roof, whichever side the camera is on
uniform sampler2D roof_distance : filter_linear, repeat_disable, hint_default_white; // m from its walls, below 0 inside
uniform mat4 roof_frame;               // world into the terminal's frame, x and z to 0..1 over the texture
uniform float roof_height = 0.0;       // m over its floor; 0: none near

varying float keep;

void vertex() {
    PATTERN_NONE
    vec3 cam = INV_VIEW_MATRIX[3].xyz;
    vec3 home = VERTEX;
    float h = UV2.x;
    vec3 drift = vec3(
        wind.x * TIME + sin(TIME * (0.6 + h) + home.y) * 0.7,
        -fall * (0.8 + 0.4 * h) * TIME,
        wind.y * TIME + cos(TIME * (0.5 + h) + home.x) * 0.7);
    // wrapped in pattern space (pattern_xz), fixed to the ground: in raw world space every flake
    // would land somewhere else when the floating origin moves (#185)
    vec3 pattern = vec3(world_origin_offset.x, 0.0, world_origin_offset.y);
    vec3 corner = cam + pattern - vec3(box * 0.5);
    vec3 world = corner + mod(home + drift - corner, vec3(box)) - pattern;

    keep = step(h, density);
    vec3 view = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
    // a flake is a couple of pixels wherever it is: grow it with distance
    float size = 0.035 + 0.0035 * length(view);
    view.xy += UV * size;
    VERTEX = view;
    bool under_roof = false;
    if (roof_height > 0.0) {
        vec3 q = (roof_frame * vec4(world, 1.0)).xyz;
        under_roof = q.y < roof_height && q.x > 0.0 && q.x < 1.0 && q.z > 0.0 && q.z < 1.0 && textureLod(roof_distance, q.xz, 0.0).r < 0.0;
    }
    if (cam.y < indoors_below || under_roof) {
        keep = 0.0;
        VERTEX = vec3(0.0); // every corner on one point: a degenerate quad, nothing rasterised
    }
}

void fragment() {
    if (keep < 0.5) {
        discard;
    }
    vec3 col = vec3(0.90, 0.93, 1.0) * mix(world_tint, vec3(1.0), 0.35);
    float fog = smoothstep(fog_start, fog_end, length(VERTEX));
    ALBEDO = mix(col, world_sky, fog);
}
