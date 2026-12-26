shader_type spatial;
render_mode cull_disabled, skip_vertex_transform;
// Grass and flowers near the eye in the realistic styles (#2732, Terrain/GroundScatter): one instance a tuft, its blades
// bent by the wind here, shrunk to nothing at the layer's reach. UV: the height along the blade (0 at the root) and the
// blade's own chance; UV2.x: 1 on a flower's petals, 2 its heart. COLOR: the ground's cover colour (linear). INSTANCE_CUSTOM: the
// tuft's height, its own chance, its place from the cell's middle (x, z).
// Lit nearly as the ground it stands on, so a meadow has no edge where its blades end.
#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"
#include "res://shaders/common/real_land.gdshaderinc"

uniform float reach = 45.0;         // metres, where the last tuft has shrunk away
uniform float wind = 1.0;
// the cell's frame: its origin's pattern point (x, z) and the pattern x axis' angle in the mesh's frame
instance uniform vec4 cell_pattern = vec4(0.0);

varying vec3 tint;
varying float along;
varying float petal;
varying float merged;               // 0 by the feet .. 1 where a blade is thinner than a pixel and must be the ground it stands on
varying vec3 at_world;

void vertex() {
    vec3 root = MODEL_MATRIX[3].xyz;
    float own = INSTANCE_CUSTOM.y;
    float dist = distance(root, CAMERA_POSITION_WORLD);
    // each tuft goes at its own distance: the layer thins out instead of ending on a ring
    float gone = 1.0 - smoothstep(0.0, 0.22, 1.0 - dist / reach - own * 0.7);
    along = UV.x;
    merged = smoothstep(3.0, min(20.0, reach * 0.45), dist);
    petal = min(UV2.x, 1.0);
    vec3 p = VERTEX;
    p *= 1.0 - gone;   // to nothing: a tuft only flattened leaves its blades lying there
    vec3 w = (MODEL_MATRIX * vec4(p, 1.0)).xyz;
    // gusts travelling over the field, a flutter of each blade on them
    vec2 q = root.xz;
    float t = TIME;
    float gust = sin(q.x * 0.21 + q.y * 0.13 - t * 1.1) * 0.5 + sin(q.x * 0.07 - q.y * 0.17 - t * 0.7) * 0.5;
    float flutter = sin(t * (3.1 + UV.y * 2.0) + UV.y * 40.0 + q.x * 1.7) * 0.25;
    float bend = (0.35 + gust * 0.5 + flutter) * wind * along * along * INSTANCE_CUSTOM.x * 0.55;
    w.xz += vec2(0.83, 0.55) * bend;
    w.y -= abs(bend) * 0.25;
    at_world = w;
    VERTEX = (VIEW_MATRIX * vec4(w, 1.0)).xyz;

    vec3 up = normalize(MODEL_MATRIX[1].xyz);
    vec3 side = normalize(mat3(MODEL_MATRIX) * NORMAL);
    // the side one sees: leaning to a side of its own, a blade in full evening sun was black
    side *= dot(side, CAMERA_POSITION_WORLD - w) < 0.0 ? -1.0 : 1.0;
    NORMAL = normalize((VIEW_MATRIX * vec4(normalize(mix(up, side, (0.12 + petal * 0.4) * (1.0 - merged))), 0.0)).xyz);

    float c = cos(cell_pattern.z), s = sin(cell_pattern.z);
    vec2 l = INSTANCE_CUSTOM.zw;
    vec2 pat = cell_pattern.xy + vec2(l.x * c + l.y * s, -l.x * s + l.y * c);
    float n1 = rg_noise(pat, 5.0, 3.0), n2 = rg_noise(pat, 32.0, 4.0), n3 = rg_noise(pat, 160.0, 5.0);
    tint = rg_land_colour(COLOR.rgb, 1.0, 1.0, 0.0, rg_parcel(pat, normalize(MODEL_MATRIX[1].xyz).y, root.y), n1, n2, n3);
    tint = rg_alpine(rg_lowland(tint, root.y), root.y, n1, n2, n3);
    // a blade in five is last year's straw, and no two are of one green
    float straw = step(0.84, fract(UV.y * 7.31 + own));
    vec3 land = tint;
    tint = mix(tint, vec3(dot(tint, vec3(0.5, 0.6, 0.1))) * vec3(1.5, 1.25, 0.65), straw * 0.7 * (1.0 - petal));
    tint *= mix(0.8, 1.2, fract(UV.y * 13.7 + own * 3.0));
    tint = mix(tint, land, merged);
    if (petal > 0.5) {
        // kinds keep to their own patches: ox-eye daisies, buttercups, clover, harebells
        float kind = rg_noise(pat, 24.0, 21.0) * 0.75 + own * 0.25;
        tint = kind < 0.36 ? vec3(0.78, 0.78, 0.72) : kind < 0.56 ? vec3(0.80, 0.52, 0.02) : kind < 0.72 ? vec3(0.45, 0.13, 0.28) : vec3(0.20, 0.17, 0.52);
        if (UV2.x > 1.5) tint = kind < 0.36 ? vec3(0.75, 0.42, 0.02) : tint * 0.6;
    }
}

void fragment() {
    if (portal_clipped(at_world, CAMERA_POSITION_WORLD)) {
        discard;
    }
    // the normal is already the seen side's: the engine turns a back face's, sky and all, to the ground
    if (!FRONT_FACING) {
        NORMAL = -NORMAL;
    }
    // dark between the roots, where light does not reach, pale at the tips
    ALBEDO = tint * mix(mix(0.8, 1.35, along), 1.0, max(petal, merged));
    ROUGHNESS = 0.92;
    SPECULAR = 0.05;   // as the ground's: a low sun drew a wet streak over the meadow
    AO = mix(mix(0.7, 1.0, along), 1.0, merged);
    AO_LIGHT_AFFECT = 0.3;
    BACKLIGHT = tint * vec3(0.8, 0.85, 0.35) * mix(0.4, 1.0, along) * (1.0 - merged);
}
