shader_type spatial;
// The shadow of the goat-skulled giant on a wall (GiantShadow.cs): drawn from distances, soft edged, dark red.
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;

uniform float rise = 1.0;
uniform float aspect = 1.0;
uniform float t = 0.0;

float disc(vec2 p, vec2 c, float r) { return length(p - c) - r; }

// a limb from a to b, its radius going from ra to rb
float bone(vec2 p, vec2 a, vec2 b, float ra, float rb) {
    vec2 ab = b - a;
    float h = clamp(dot(p - a, ab) / dot(ab, ab), 0.0, 1.0);
    return length(p - a - ab * h) - mix(ra, rb, h);
}

// a horn along a curve a, b, c, thinning to its point
float horn(vec2 p, vec2 a, vec2 b, vec2 c, float r) {
    float d = 10.0;
    vec2 last = a;
    for (int i = 1; i <= 14; i++) {
        float k = float(i) / 14.0;
        vec2 next = mix(mix(a, b, k), mix(b, c, k), k);
        // rings on the horn
        float thick = r * (1.0 - k) * (1.0 + 0.12 * step(0.5, fract(k * 7.0))) + 0.006;
        d = min(d, bone(p, last, next, thick + r / 14.0 * 0.6, thick));
        last = next;
    }
    return d;
}

void fragment() {
    // x across, y up, the plane's height 2 units
    vec2 p = vec2((UV.x - 0.5) * 2.0 * aspect, (1.0 - UV.y) * 2.0);
    // fitted to a narrow plane as well as a wide one
    float fit = min(aspect / 0.95, 1.0);
    p /= fit;
    p.y += (1.0 - rise) * 2.3 / fit;
    p.x += sin(t * 1.3) * 0.02;
    vec2 m = vec2(abs(p.x), p.y);

    // the hunched shoulders and the arms reaching up beside them
    float d = bone(m, vec2(0.0, 0.62), vec2(0.5, 0.45), 0.24, 0.25);
    d = min(d, bone(p, vec2(0.0, -0.4), vec2(0.0, 0.7), 0.52, 0.36));
    d = min(d, bone(m, vec2(0.55, 0.45), vec2(0.82, 0.05), 0.2, 0.13));
    d = min(d, bone(m, vec2(0.82, 0.05), vec2(0.78, 0.7), 0.12, 0.085));
    for (int i = 0; i < 3; i++) {
        float a = 0.55 + float(i) * 0.45;
        vec2 hand = vec2(0.78, 0.74);
        vec2 knuckle = hand + vec2(cos(a), sin(a)) * 0.13;
        d = min(d, bone(m, hand, knuckle, 0.06, 0.035));
        d = min(d, bone(m, knuckle, knuckle + vec2(-0.02, 0.13), 0.035, 0.004));
    }
    // the neck, the skull's brow and its long muzzle
    d = min(d, bone(p, vec2(0.0, 0.7), vec2(0.0, 1.05), 0.17, 0.15));
    d = min(d, bone(m, vec2(0.0, 1.27), vec2(0.13, 1.3), 0.17, 0.11));
    d = min(d, bone(p, vec2(0.0, 1.25), vec2(0.0, 0.84), 0.19, 0.07));
    // ears and the two horns sweeping out and back
    d = min(d, bone(m, vec2(0.18, 1.2), vec2(0.45, 1.07), 0.055, 0.008));
    d = min(d, horn(m, vec2(0.09, 1.36), vec2(0.36, 2.2), vec2(0.9, 1.52), 0.14));
    // ragged fur
    d += 0.012 * sin(p.x * 61.0) * sin(p.y * 47.0 + t * 2.0) * step(p.y, 0.9);

    d *= fit;
    float cover = 1.0 - smoothstep(-0.012, 0.035, d);
    // the eye sockets let the dawn through, and burn
    float eye = bone(m, vec2(0.07, 1.2), vec2(0.14, 1.26), 0.022, 0.032) * fit;
    float lit = 1.0 - smoothstep(0.0, 0.015, eye);
    vec3 dark = vec3(0.014, 0.0008, 0.0012);
    ALBEDO = mix(dark, vec3(1.0, 0.05, 0.03), lit);
    ALPHA = max(cover * 0.82, lit);
}
