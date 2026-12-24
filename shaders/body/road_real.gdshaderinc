// The realistic styles' street materials (STYLE_REAL, included by body/road.gdshaderinc only): asphalt with its wear,
// kerbs and concrete, setts, slabs, ballast, dirt. Told apart by the style id and, where it is 0, by the baked colour
// (RoadMeshBuilder.ColorFor, RoadStreetBuilder): grey and dark is asphalt, grey and pale concrete, warm earth.
#include "res://shaders/common/real_surface.gdshaderinc"

uniform sampler2D asphalt_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dark_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_dark_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D setts_arc_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D setts_arc_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slabs_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slabs_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_nr : filter_linear_mipmap_anisotropic, repeat_enable;

// The gradient of a value over the ground, per metre, from how it and the plan change across the pixel: 0 where the
// pixel is too flat to tell.
float real_per_metre(vec2 px, vec2 py, vec2 dv) {
    float det = px.x * py.y - px.y * py.x;
    if (abs(det) < 1e-9) return 0.0;
    return length(vec2(dv.x * py.y - dv.y * px.y, dv.y * px.x - dv.x * py.x) / det);
}

// A carriageway: worn grey asphalt with darker, newer lengths, patches cut into one lane and sealed round, the tyres'
// two polished bands and the oil between them in each lane, dust along the gutters. p the plan in metres, surf (along,
// across -1..1), width the ribbon's in metres (0 unknown: a junction's cap).
vec3 real_asphalt(vec3 col, vec2 p, vec2 surf, float width, inout RealSurf s) {
    // baked darker and bluer than laid asphalt is once traffic has bared its stones
    col = mix(col * vec3(1.06, 1.0, 0.90), vec3(0.158, 0.144, 0.124), 0.6);
    float px = max(length(s.dx), length(s.dy));
    float newer = 0.0;
    float sealed = 0.0;
    if (width > 2.5) {
        float k = floor(surf.x / 17.0);
        float r = real_hash(vec2(k, floor(width * 4.0)));
        if (r < 0.34) {
            float len = 1.5 + 9.0 * fract(r * 37.0);
            float x = surf.x - k * 17.0 - 2.0;
            float side = fract(r * 91.0) < 0.5 ? -1.0 : 1.0;
            float y0 = 0.1 + 0.35 * fract(r * 53.0), y1 = y0 + 0.3 + 0.25 * fract(r * 71.0);
            float y = surf.y * side;
            float d = min(min(x, len - x), min(y - y0, y1 - y) * width * 0.5);
            newer = max(newer, smoothstep(-px, px, d));
            sealed = 1.0 - smoothstep(0.02, 0.03 + px, abs(d));
            sealed *= clamp(0.06 / max(px, 0.001), 0.0, 1.0);
        }
    }
    // cracked lengths here and there, never in a patch
    // a wide road is resurfaced long before a street is
    float cracked = smoothstep(0.56, 0.70, real_noise(p / 19.0)) * (1.0 - newer) * (1.0 - smoothstep(8.0, 10.0, width));
    vec3 c;
    if (cracked > 0.01) {
        vec3 old = real_lay(asphalt_dark_ah, asphalt_dark_nr, p, 3.7, col * 0.94, 0.3, 0.8, s);
        c = mix(real_lay(asphalt_ah, asphalt_nr, p, 2.3, col, 0.3, 0.8, s), old, cracked);
    } else {
        c = real_lay(asphalt_ah, asphalt_nr, p, 2.3, col, 0.3, 0.8, s) * mix(1.0, 0.62, newer);
    }
    c *= mix(0.86, 1.10, real_noise(p / 6.1) * 0.6 + real_noise(p / 1.3) * 0.4);
    c = mix(c, vec3(0.018), sealed * 0.85);
    s.rough = clamp(s.rough, 0.7, 1.0);
    if (width > 2.5) {
        float lanes = max(1.0, floor(width / 3.4 + 0.3));
        float m = (fract((surf.y * 0.5 + 0.5) * lanes) - 0.5) * width / lanes;   // metres from the lane's middle
        float tyre = exp(-pow((abs(m) - 0.78) / 0.24, 2.0));
        float oil = exp(-pow(m / 0.28, 2.0)) * real_noise(vec2(surf.x / 9.0, 3.0));
        float seen = clamp(0.5 / max(px, 0.001) - 0.5, 0.0, 1.0);
        c *= 1.0 - seen * (0.13 * tyre + 0.12 * oil);
        s.rough -= 0.12 * tyre * seen;
        s.tilt *= 1.0 - 0.4 * tyre * seen;
        float gutter = (1.0 - abs(surf.y)) * width * 0.5;   // metres from the edge
        float dust = exp(-gutter / 0.22) * smoothstep(0.3, 0.75, real_noise(vec2(surf.x / 1.7, surf.y * 3.0)));
        c = mix(c, vec3(0.16, 0.14, 0.11), dust * 0.45);
    }
    return c;
}

// How much of a painted marking is left, 0..1: traffic wears it to the stones and nibbles its edges. lat across it.
float real_paint(vec2 p, float lat, float height) {
    // where it goes is broad, how it goes is grain by grain: off the tops of the stones first
    float broad = smoothstep(0.35, 0.85, real_noise(p / 1.1) * 0.7 + real_noise(p / 0.23) * 0.3 + 0.18 * smoothstep(0.7, 1.0, abs(lat)));
    float grain = real_noise(p / 0.021) * 0.55 + real_noise(p / 0.055) * 0.25 + height * 0.2;
    return 1.0 - 0.08 * broad - 0.80 * smoothstep(1.02, 1.22, broad * 0.75 + grain);
}

// The road mesh's material under what the body draws over it. up: the face looks up; n its normal.
vec3 real_street(int s_, vec3 col, vec2 p, vec2 surf, float width, bool up, inout RealSurf s) {
    float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
    bool warm = col.r > 1.35 * col.b;
    if (s_ == 4) return real_lay(gravel_ah, gravel_nr, p, 1.7, col, 0.6, 1.0, s);
    if (s_ == 10) return real_lay(slabs_ah, slabs_nr, p, 1.9, vec3(0.25, 0.236, 0.21), 0.8, 0.9, s) * mix(0.85, 1.08, real_noise(p / 3.7));
    if (s_ == 11) return real_lay(setts_arc_ah, setts_arc_nr, p, 2.5, vec3(0.185, 0.178, 0.165), 0.8, 1.0, s) * mix(0.82, 1.10, real_noise(p / 4.3));
    if (!up) {
        return warm ? real_lay(rubble_ah, rubble_nr, p, 2.6, col, 0.8, 1.0, s)
            : real_lay(concrete_ah, concrete_nr, p, 3.6, col * 0.9, 0.3, 1.0, s) * mix(0.75, 1.05, real_noise(p / vec2(0.5, 3.0)));
    }
    if (col.g > 1.15 * max(col.r, col.b)) return real_lay(dirt_ah, dirt_nr, p, 1.6, col, 0.3, 0.8, s);   // a verge
    if (warm) return real_lay(dirt_ah, dirt_nr, p, 2.4, col, 0.6, 1.0, s) * mix(0.82, 1.12, real_noise(p / 2.9));
    if (l < 0.155) return real_asphalt(col, p, surf, width, s);
    if (l < 0.235) {
        // a sidewalk's finer asphalt
        return real_lay(asphalt_ah, asphalt_nr, p, 1.7, col * vec3(0.98, 0.91, 0.80), 0.3, 0.6, s) * mix(0.84, 1.08, real_noise(p / 2.7) * 0.6 + real_noise(p / 0.6) * 0.4);
    }
    return real_lay(concrete_ah, concrete_nr, p, 2.9, col * vec3(0.66, 0.64, 0.60), 0.3, 1.0, s) * mix(0.82, 1.06, real_noise(p / 0.9));
}
