// Above-head pixel effects of a held face (#2168, phase B; docs/notes/avatar/head-fx.md): one quad per
// glyph, every one sharing this material. The CPU sets a quad's fx_slot once when the face changes and
// the node's place at the head; the rise, bob, orbit, twinkle and fade are all here, off TIME.
// The glyphs come from one small atlas (Avatar.Face.HeadFxNode.Atlas), sampled nearest: pixel-hard in
// every style. A fade is an ordered dither, not alpha blending: nothing to sort, nothing see-through.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, skip_vertex_transform, fog_disabled;

uniform sampler2D glyphs : source_color, filter_nearest;
uniform float glyph_count = 11.0;
// (glyph row, motion, phase 0..1, the motion's own number), set by HeadFxNode.Show
instance uniform vec4 fx_slot = vec4(0.0);
// 1 shown, down to 0 over the last half second once the face is let go (HeadFxNode.Step)
instance uniform float fx_life = 1.0;

varying float v_alpha;
varying flat float v_glyph;

vec2 rot(vec2 v, float a) {
    float c = cos(a), s = sin(a);
    return vec2(c * v.x - s * v.y, s * v.x + c * v.y);
}

void vertex() {
    int motion = int(round(fx_slot.y));
    float ph = fx_slot.z;
    float w = fx_slot.w;
    vec3 up = vec3(0.0, 1.0, 0.0);
    vec3 right = INV_VIEW_MATRIX[0].xyz;
    right = normalize(vec3(right.x, 0.0, right.z) + vec3(1e-4, 0.0, 0.0));
    vec3 off = up * 0.25;
    float size = 0.15;
    float angle = 0.0;
    float alpha = 1.0;
    float t = TIME;
    if (motion == 0) {
        // a "!" or a "?" beside the top of the head: a small bob, a "?" a tilt (w 1)
        off = up * (0.25 + sin(t * 3.0 + ph * 6.28) * 0.015) + right * 0.15;
        angle = w * sin(t * 2.2) * 0.25;
        size = 0.15;
    } else if (motion == 1) {
        // rising and fading: zzz, hearts, notes; w sways it sideways
        float u = fract(t * 0.45 + ph);
        off = up * (0.16 + u * 0.32) + right * (0.10 + u * 0.12 + w * 0.05 + sin(u * 6.28 + ph * 6.28) * 0.035);
        size = 0.10 + 0.05 * u;
        alpha = smoothstep(0.0, 0.15, u) * (1.0 - smoothstep(0.65, 1.0, u));
        angle = sin(u * 6.28 + ph * 3.0) * 0.2;
    } else if (motion == 2) {
        // steam puffs off both sides of the head (w the side), growing and fading
        float u = fract(t * 0.9 + ph);
        off = up * (0.12 + u * 0.18) + right * w * (0.15 + u * 0.08);
        size = 0.10 + 0.08 * u;
        alpha = 1.0 - smoothstep(0.45, 1.0, u);
    } else if (motion == 3) {
        // sparkles twinkling round the top of the head
        float a = ph * 6.28 + 0.6;
        off = up * (0.20 + 0.06 * sin(ph * 14.0)) + right * cos(a) * 0.22;
        float tw = abs(sin(t * 2.6 + ph * 6.28));
        size = 0.06 + 0.07 * tw;
    } else if (motion == 4) {
        // stars going round the head (in the world, not the screen: a ring seen from any side)
        float a = t * 2.4 + ph * 6.28;
        off = up * (0.13 + 0.02 * sin(a * 2.0)) + vec3(cos(a), 0.0, sin(a)) * 0.19;
        size = 0.09;
    } else if (motion == 5) {
        // snowflakes falling past the head (w across)
        float u = fract(t * 0.3 + ph);
        off = up * (0.42 - u * 0.40) + right * (w * 0.16 + sin(u * 9.0 + ph * 6.28) * 0.03);
        size = 0.08;
        alpha = smoothstep(0.0, 0.15, u) * (1.0 - smoothstep(0.75, 1.0, u));
        angle = u * 2.0;
    } else if (motion == 6) {
        // shock lines standing out round the top of the head (w the lean, rad), quivering
        float len = 1.0 + 0.15 * sin(t * 25.0 + ph * 6.28);
        off = up * 0.13 + (up * cos(w) + right * sin(w)) * 0.13;
        angle = -w;
        size = 0.11 * len;
    }
    vec3 centre = MODEL_MATRIX[3].xyz + off;
    vec2 v = rot(VERTEX.xy * size, angle);
    vec3 world = centre + right * v.x + INV_VIEW_MATRIX[1].xyz * v.y;
    VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
    NORMAL = vec3(0.0, 0.0, 1.0);
    v_alpha = alpha * fx_life;
    v_glyph = fx_slot.x;
}

// a 4x4 ordered dither for the fades
float bayer(vec2 p) {
    ivec2 i = ivec2(mod(p, 4.0));
    int m[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
    return (float(m[i.y * 4 + i.x]) + 0.5) / 16.0;
}

void fragment() {
    vec4 c = texture(glyphs, vec2((v_glyph + UV.x) / glyph_count, UV.y));
    if (c.a < 0.5 || v_alpha <= bayer(FRAGCOORD.xy)) {
        discard;
    }
    ALBEDO = c.rgb;
}
