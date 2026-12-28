shader_type spatial;
// The wall of light (LightWall.cs): white gold, a lattice of Swiss crosses, flares where it is hit. UV is in metres.
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled, depth_draw_never;

#include "res://shaders/film_common.gdshaderinc"

uniform vec2 size = vec2(8.0, 6.0);
uniform float t = 0.0;
uniform float rise = 1.0;
uniform vec4 hits[40];
uniform int hit_count = 0;

const vec3 GOLD = vec3(1.0, 0.66, 0.05);
const vec3 PALE = vec3(1.0, 0.95, 0.68);

void fragment() {
    vec2 p = UV;
    float top = size.y * rise;
    // a ragged crest that runs
    top *= 0.94 + 0.06 * vnoise(vec2(p.x * 1.6, t * 5.0));
    if (p.y > top) discard;
    float cell = max(size.y / 4.0, 1.0);
    vec2 g = vec2(p.x + cell * 0.5, p.y) / cell;
    vec2 f = fract(g) - 0.5;
    float grid = step(0.465, max(abs(f.x), abs(f.y)));
    float cross_ = max(step(abs(f.x), 0.065) * step(abs(f.y), 0.21), step(abs(f.y), 0.065) * step(abs(f.x), 0.21));
    float flow = vnoise(vec2(p.x * 0.9, p.y * 0.35 - t * 3.0));
    vec3 c = mix(GOLD, PALE, smoothstep(0.45, 0.75, flow));
    float a = 0.46 + 0.22 * smoothstep(0.45, 0.75, flow) + 0.35 * exp(-p.y * 1.4);
    float line = max(grid, cross_);
    c = mix(c, WHITE, line);
    a = mix(a, 0.85, line);
    float crest = 1.0 - smoothstep(0.0, 0.22, top - p.y);
    float side = 1.0 - smoothstep(0.0, 0.16, size.x * 0.5 - abs(p.x));
    c = mix(c, WHITE, max(crest, side));
    a = max(a, max(crest, side));
    for (int i = 0; i < hit_count; i++) {
        float age = hits[i].z;
        vec2 d = p - hits[i].xy;
        float r = length(d);
        float star = 1.0 + 0.45 * abs(sin(atan(d.y, d.x) * 4.0 + hits[i].w * 2.0));
        float core = step(r, 0.75 * star * (1.0 - age));
        float ring = step(abs(r - 0.3 - 1.6 * age), 0.11 * (1.0 - age));
        float red = step(r, 1.05 * star * (1.0 - age));
        c = mix(c, vec3(1.0, 0.12, 0.02), red);
        c = mix(c, WHITE, max(core, ring));
        a = max(a, max(max(core, ring), red * 0.95));
    }
    ALBEDO = c;
    ALPHA = a;
}
