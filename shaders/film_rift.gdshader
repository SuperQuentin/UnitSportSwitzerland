shader_type spatial;
// The Gate (GateRift.cs): a torn wound in the sky drawn on one quad, in units of the oval's half sizes.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform vec2 opening = vec2(1.0, 1.0);   // the oval's width and height, 0..1 (over 1 in the overshoot)
uniform float cracks = 1.0;
uniform float cut = 0.0;                 // seconds since the cut, negative or 0 before
uniform float cut_on = 0.0;
uniform vec2 extent = vec2(2.0, 1.6);

varying vec2 pos;

void vertex() {
    pos = VERTEX.xy;
}

float jag(float a, float n, float seed) {
    float x = fract(a / 6.2831853) * n;
    float i = floor(x);
    // mod(n, n) may come out as n, and the outline would break at angle 0
    float next = i + 1.5 > n ? 0.0 : mod(i + 1.0, n);
    return mix(hash1(mod(i, n) + seed), hash1(next + seed), fract(x));
}

vec4 over(vec4 top, vec4 under) {
    float a = top.a + under.a * (1.0 - top.a);
    return vec4((top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / max(a, 1e-4), a);
}

vec4 wound(vec2 p) {
    vec2 q = p / max(opening, vec2(0.001));
    float a = atan(q.y, q.x);
    float edge = 1.0 + (jag(a, 23.0, 3.0) - 0.5) * 0.30 + (jag(a, 61.0, 17.0) - 0.5) * 0.16 + (jag(a + t * 0.2, 131.0, 41.0) - 0.5) * 0.06;
    float d = length(q) / edge;
    float shown = step(0.001, opening.y);
    float px = length(p);
    // red glow round it
    float glow = exp(-max(d - 1.0, 0.0) * 3.2) * 0.75 * min(opening.x * 2.0, 1.0) * shown;
    glow *= 1.0 - smoothstep(0.75, 1.0, length(p / extent));
    vec4 col = vec4(BLOOD, glow * (0.85 + 0.15 * sin(t * 3.0)));

    // cracks reaching out into the sky: jagged rays, thick enough to read from far
    for (int i = 0; i < 11; i++) {
        float fi = float(i);
        float ang = fi / 11.0 * 6.2831853 + (hash1(fi) - 0.5) * 0.45;
        float len = (0.30 + 0.55 * hash1(fi + 20.0)) * cracks;
        vec2 base = vec2(cos(ang), sin(ang)) * opening;
        vec2 dir = normalize(vec2(cos(ang), sin(ang)) * vec2(opening.y, opening.x));
        float along = dot(p - base * 0.95, dir);
        if (along < 0.0 || along > len) continue;
        float zig = (vnoise(vec2(along * 11.0, fi * 7.0)) - 0.5) * 0.22 + (vnoise(vec2(along * 31.0, fi)) - 0.5) * 0.06;
        float side = abs(dot(p - base * 0.95, vec2(-dir.y, dir.x)) - zig * smoothstep(0.0, 0.1, along));
        float w = 0.038 * (1.0 - along / len);
        if (side < w * 0.38) col = vec4(WHITE, 1.0);
        else if (side < w) col = vec4(BLOOD, 1.0);
        else if (side < w * 1.7) col = over(vec4(DARK, 0.85), col);
    }

    if (shown > 0.0 && d < 1.13) {
        float r = 1.0 - d;
        // inward swirl: the angle winds with depth and time, the bands move to the heart
        float sw = a + r * 4.2 - t * 0.35;
        float warp = (vnoise(vec2(cos(sw) * 3.0 + 7.0, sin(sw) * 3.0 + d * 2.0)) - 0.5) * 0.34
            + (jag(sw, 29.0, 9.0) - 0.5) * 0.07;
        float depth = d + warp * smoothstep(0.25, 0.6, d);
        float band = fract(depth * 3.6 + t * 0.22);
        vec3 c = band < 0.34 ? BLOOD : (band < 0.55 ? BLOOD * 0.22 : DARK);
        float arm = step(0.80, fract(sw / 6.2831853 * 5.0 + warp));
        if (arm > 0.0 && d > 0.45) c = mix(c, BLOOD * 1.25, 0.8);
        if (depth < 0.56) c = mix(DARK, c, smoothstep(0.30, 0.56, depth) * 0.6);
        if (depth < 0.34) c = vec3(0.0);
        // torn white-hot rim, pale inside it, red then black outside
        float flick = (jag(a * 1.0 - t * 0.4, 47.0, 77.0) - 0.5) * 0.09;
        if (d > 0.90 + flick) c = PLATE;
        if (d > 0.935 + flick * 0.5) c = WHITE * 1.15;
        if (d > 1.02) c = BLOOD * 1.2;
        if (d > 1.075) c = DARK;
        float inside = 1.0 - smoothstep(1.13 - fwidth(d), 1.13, d);
        col = over(vec4(c, inside), col);
    }
    return col;
}

void fragment() {
    vec4 col;
    if (cut_on < 0.5) {
        col = wound(pos);
    } else {
        // the two halves of the diagonal slash slide apart and burn like paper
        vec2 tang = normalize(vec2(0.86, 0.52));
        vec2 nrm = vec2(-tang.y, tang.x);
        float s = 1.0 - exp(-cut * 2.2);
        vec2 off = nrm * (0.13 * s + 0.03 * cut) + tang * (0.20 * s + 0.05 * cut);
        vec2 p = pos - off;
        bool hit = dot(p, nrm) > 0.0;
        if (!hit) {
            p = pos + off;
            hit = dot(p, nrm) < 0.0;
        }
        col = vec4(0.0);
        if (hit) {
            col = wound(p);
            float n = vnoise(p * 3.1) * 0.62 + vnoise(p * 9.0) * 0.26 + vnoise(p * 23.0) * 0.12;
            float burn = clamp((cut - 0.35) / 2.3, 0.0, 1.0) * 1.12 - 0.08;
            float left = n - burn;
            if (cut > 0.35) {
                if (left < 0.0) col.a = 0.0;
                else if (left < 0.025) col = vec4(WHITE * 1.1, min(col.a * 3.0, 1.0));
                else if (left < 0.065) col = vec4(BLOOD * 1.4, min(col.a * 3.0, 1.0));
                else if (left < 0.13) col.rgb = mix(col.rgb, DARK, 0.85);
            }
            float lip = abs(dot(p, nrm));
            if (lip < 0.022 && col.a > 0.8) col = vec4(WHITE * 1.15, 1.0);
        }
        // the blade's line itself
        float line = abs(dot(pos, nrm));
        float along = abs(dot(pos, tang));
        float w = 0.05 * exp(-cut * 6.0) * (1.0 - along / 1.9);
        if (line < w * 3.0 && along < 1.9) col = over(vec4(line < w ? WHITE * 1.2 : BLOOD, 1.0), col);
    }
    if (col.a < 0.004) discard;
    ALBEDO = col.rgb;
    ALPHA = col.a;
}
