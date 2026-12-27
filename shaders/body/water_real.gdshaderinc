// The realistic styles' water (#2792, docs/notes/styles/realistic-water.md): body/water.gdshaderinc includes it under
// STYLE_REAL, after its vertex(), and it is the whole fragment() and light() of real_water.
//
//   colour   what the water takes out and throws back per metre, by body: a clear stream, Lake Geneva, the Aare, a glacier lake
//   surface  waves.png (tools/realistic/water_waves.py) at four sizes on turned lattices, each running at its own speed;
//            what a pixel is too coarse to show becomes roughness instead of a flat mirror
//   sky      the sky one sees (sky_drawn) over Godot's own reflection of it, bent the way a rough surface leans to the eye; the shore by screen-space
//            reflections where ssr_steps > 0 (Realistic+)
//   sun      its own light(): glitter near, a broad path far
//   streams  a bed of its own, ripples along the current, white water where it is steep
//
// Vertex data (Terrain/WaterMeshBuilder): COLOR.a = 1 where there is none (a far lake, an old mesh).
//   COLOR.r  the body, 0 stream .. 0.2 a lowland river .. 1/3 lake .. 2/3 the Aare .. 1 glacier lake
//   a lake's or river's lattice:  UV2 the current in the mesh's x and z, m/s
//   a channel (UV.y = 0):         UV2 metres along and across, COLOR.g half its width / 8 m, COLOR.b its fall (rise over run)

#include "res://shaders/common/shore_map.gdshaderinc"
uniform sampler2D water_screen_texture : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform sampler2DArray waves_tex : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D tex_bed : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
// screen-space reflection steps: 0 on Realistic−, Realistic+ on Forward+ sets it (StyleKit)
uniform int ssr_steps = 0;
uniform float refraction = 0.06;
// the wind's waves over a calm sea's and a rough one's; the ripples too small to draw, as slope variance
uniform vec2 wind_slope = vec2(0.055, 0.12);
uniform float capillary = 0.0012;
// the crisp small ripples near by on a lake, as a share of the wind's waves; gone by 120 m
uniform float ripples = 0.5;
uniform float glitter = 1.0;
// the lanes of calm and ruffled water on a lake: the wind's share left in a calm one, and in a ruffled one
uniform vec2 lanes = vec2(0.20, 0.48);
uniform float lanes_far = 0.65;          // how much of their contrast is gone some kilometres out, where they were white streaks
// How far the water mirrors the sky one sees instead of the engine's light map, which the light lane keeps whiter and stronger (it
// stands for the ground's light too): by a high sun its foot is 4 times too bright in green, 8 in red. 0 is the light map alone.
uniform float sky_seen = 1.0;
// the low end of the heights a rough surface mirrors, as a share of the middle one
uniform float sky_span = 0.05;
// the seen sky's colour and its share, by the direction from the sun and the height (StyleKit.FillWaterSky)
uniform sampler2D sky_drawn : hint_default_transparent, repeat_disable, filter_linear;
uniform float foam_amount = 1.0;
uniform float night_dim = 0.6;            // how much of its own light a lake loses by night
// one metre of water: what it takes (red, green, blue), by body
uniform vec3 take_stream = vec3(0.42, 0.12, 0.10);
uniform vec3 take_lake = vec3(0.50, 0.19, 0.21);
uniform vec3 take_river = vec3(1.00, 0.50, 0.52);
uniform vec3 take_glacier = vec3(0.95, 0.42, 0.40);
// and the share of the light falling on it that deep water sends back
uniform vec3 back_stream = vec3(0.012, 0.022, 0.018);
uniform vec3 back_lake = vec3(0.046, 0.084, 0.060);
uniform vec3 back_river = vec3(0.085, 0.190, 0.165);
uniform vec3 back_glacier = vec3(0.060, 0.215, 0.215);

global uniform vec3 world_sky_sun;

varying vec3 lit_up;      // the still surface's normal, view space: what the water's own colour is lit by
varying float lit_var;    // the slope variance left for the sun's reflection
varying float lit_glint;
varying float lit_foam;
varying vec3 lit_land;      // the land mirrored from the map (shore_map), and which way it faces, view space
varying vec3 lit_land_n;
varying vec3 lit_bed;       // the sun's light the waves gather on the bed, as it comes up to the eye

const float WAVE_FRAMES = 32.0;

struct Slope {
    vec2 s;      // down-tile slopes, turned to pattern axes
    float var;   // what the pixel could not show, per axis
    float h;     // height, rms 1
};

Slope wave_at(vec2 uv, vec2 dir, float frame) {
    float f = floor(frame);
    vec4 a = texture(waves_tex, vec3(uv, mod(f, WAVE_FRAMES)));
    vec4 b = texture(waves_tex, vec3(uv, mod(f + 1.0, WAVE_FRAMES)));
    vec4 t = mix(a, b, frame - f);
    vec2 s = (t.xy - 0.50196) * 8.0;
    Slope o;
    o.var = max(t.z * 8.0 - dot(s, s), 0.0) * 0.5;
    o.s = vec2(s.x * dir.x - s.y * dir.y, s.x * dir.y + s.y * dir.x);
    o.h = (t.w - 0.50196) * 8.0;
    return o;
}

// The tile laid on the ground: `n` whole tiles over 9.6 km along x and z (so it is turned, and the floating origin cannot
// move it), running with the wind at its size's own speed, a whole number of times in the 1200 s clock.
Slope wave_layer(vec2 p, vec2 n) {
    float len = 9600.0 / length(n);
    float runs = floor(1200.0 / (2.0 * sqrt(0.64048 * len)) + 0.5);
    vec2 uv = vec2(dot(p, n), dot(p, vec2(-n.y, n.x))) / 9600.0;
    return wave_at(uv, normalize(n), fract(water_time * runs / 1200.0) * WAVE_FRAMES);
}

vec3 by_body(float b, vec3 s, vec3 l, vec3 r, vec3 g) {
    b *= 3.0;
    return b < 1.0 ? mix(s, l, b) : b < 2.0 ? mix(l, r, b - 1.0) : mix(r, g, b - 2.0);
}

// Long lanes some 300 m wide, 0..1: value noise on a slanted lattice that comes round every 9.6 km (its vectors are multiples of 8).
float lane_noise(vec2 q) {
    vec2 i = floor(q), f = q - i;
    f *= f * (3.0 - 2.0 * f);
    return mix(mix(wd_hash(mod(i, 8.0)), wd_hash(mod(i + vec2(1.0, 0.0), 8.0)), f.x),
               mix(wd_hash(mod(i + vec2(0.0, 1.0), 8.0)), wd_hash(mod(i + vec2(1.0, 1.0), 8.0)), f.x), f.y);
}

// The scene at a screen point, view space; the sky far away.
vec3 scene_at(vec2 uv, mat4 inv_proj) {
    vec4 v = inv_proj * vec4(uv * 2.0 - 1.0, max(textureLod(water_depth_texture, uv, 0.0).r, 1e-9), 1.0);
    return v.xyz / v.w;
}

float scene_z(vec2 uv, mat4 inv_proj) {
    return scene_at(uv, inv_proj).z;
}

// A direction in the mesh's frame on the pattern's axes: pattern_turn the other way.
vec2 pattern_turn_back(vec2 v) {
    return pattern_frame.x < 0.5 ? v : pattern_turn_by(v, -(pattern_on_b(pattern_ab, pattern_frame) ? pattern_frame.z : pattern_frame.y));
}

void fragment() {
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    vec2 ground = pattern_xz(world_pos);
    float dist = length(VERTEX);
    vec3 drawn = CURVED_FRAGMENT(vec4(VERTEX, 1.0), world_pos).xyz;
    vec3 eye = (INV_VIEW_MATRIX * vec4(normalize(VERTEX), 0.0)).xyz;   // from the camera, world space
    vec3 mist_at = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    float sea = clamp((water_amp_a.x + water_amp_a.y + water_amp_a.z + water_amp_a.w) / 1.1, 0.0, 1.0);
    bool told = water_data.a < 0.5;
    bool channel = water_size < 0.01;
    float body = told ? water_data.r : channel ? 0.0 : 0.3333;

    // --- how deep ---
    vec3 behind = scene_at(SCREEN_UV, INV_PROJECTION_MATRIX);
    float through = max(0.0, drawn.z - behind.z);
    vec3 bed = UNCURVED_FRAGMENT((INV_VIEW_MATRIX * vec4(behind, 1.0)).xyz);
    // the sky behind, or past the water's bulge the far shore above it (body/water.gdshaderinc): deep
    float depth = behind.z < -4e5 || (dist > 400.0 && bed.y > world_pos.y) ? 1000.0 : world_pos.y - bed.y;
    // the film the shore is wet with stands this high over the still water; the waves come and go in it
    float lap = 0.0;
    float over = depth;          // how far the drawn surface still stands over the ground: 0 where it meets the beach
    if (water_film > 0.0) {
        lap = 0.007 * sin(water_time * 1.0472 + dot(ground, vec2(0.0419, 0.0733)) * 6.0) * (0.6 + 2.0 * sea);
        depth += lap - water_film;
    }

    // --- the surface ---
    vec3 up = normalize(mix(wave_normal, vec3(0.0, 1.0, 0.0), smoothstep(400.0, 1500.0, dist)));
    vec2 slope = vec2(0.0);
    float var = capillary;
    float crest = 0.0;          // fine height, for foam
    float white = 0.0;          // white water
    float fall = 0.0;
    float edge = 1.0;           // 0 at a channel's bank
    vec2 bed_uv = vec2(0.0);
    vec3 bank_n = vec3(0.0, 1.0, 0.0);
    if (channel) {
        vec3 fn = facet_normal(VERTEX, INV_VIEW_MATRIX);
        fn *= sign(fn.y + 1e-6);
        bank_n = fn;
        up = fn;
        vec2 q;
        float half_w = 1.0;
        vec2 along;
        if (told) {
            q = water_flow;
            half_w = max(water_data.g * 8.0, 0.2);
            fall = water_data.b;
            // which way the metres along run, in the mesh's plane: from their own gradient
            vec2 gx = dFdx(world_pos.xz), gy = dFdy(world_pos.xz);
            float det = gx.x * gy.y - gx.y * gy.x;
            along = vec2(dFdx(q.x) * gy.y - dFdy(q.x) * gx.y, dFdy(q.x) * gx.x - dFdx(q.x) * gy.x) / (abs(det) < 1e-12 ? 1e-12 : det);
            along = normalize(along + vec2(1e-6, 0.0));
            // a bank is never a ruled line
            float ragged = (texture(waves_tex, vec3(q.x / 7.0, 0.37, 3.0)).a - 0.5) * 1.4 + (texture(waves_tex, vec3(q.x / 1.7, 0.71, 9.0)).a - 0.5) * 0.7;
            float off = abs(q.y) / half_w;
            edge = clamp((1.0 - off + ragged * 0.35 - 0.1) * 2.2, 0.0, 1.0);
        } else {
            fall = length(fn.xz) / max(fn.y, 0.1);
            along = fall > 1e-3 ? normalize(fn.xz) : vec2(1.0, 0.0);
            q = vec2(dot(world_pos.xz, along), dot(world_pos.xz, vec2(-along.y, along.x)));
        }
        bed_uv = q;
        float speed = clamp(0.5 + 4.5 * sqrt(max(fall, 0.0)), 0.5, 3.0);
        // carried by the current: two phases, each starting over while the other shows
        float cyc = water_time * 0.5;
        float p1 = fract(cyc), p2 = fract(cyc + 0.5);
        float w2 = abs(p1 - 0.5) * 2.0;
        Slope sum;
        sum.s = vec2(0.0); sum.var = 0.0; sum.h = 0.0;
        for (int i = 0; i < 2; i++) {
            float ph = i == 0 ? p1 : p2, w = i == 0 ? 1.0 - w2 : w2, seed = float(i) * 0.37 + floor(cyc + float(i) * 0.5) * 0.173;
            vec2 m = vec2(q.x - speed * ph * 2.0, q.y);
            Slope a = wave_at(m * vec2(0.55, 1.0) / 1.3 + seed, along, fract(water_time * 0.4) * WAVE_FRAMES);
            Slope b = wave_at(m * vec2(0.4, 1.0) / 3.7 + seed * 2.0, along, fract(water_time * 0.25) * WAVE_FRAMES);
            sum.s += (a.s + b.s) * w;
            sum.var += (a.var + b.var) * w;
            sum.h += (a.h * 0.6 + b.h * 0.8) * w;
        }
        // the water stands in waves over its stones
        Slope still = wave_at(q * vec2(0.8, 1.0) / 2.3, along, water_time * 1.5);
        float rough = 0.09 + 0.28 * smoothstep(0.0, 0.25, fall);
        slope = (sum.s * 0.8 + still.s * 0.7) * rough;
        var += (sum.var * 0.64 + still.var * 0.5) * rough * rough;
        crest = sum.h;
        float churn = still.h * 0.55 + sum.h * 0.5;
        white = smoothstep(0.2, 1.7, churn + mix(-2.4, 0.5, smoothstep(0.03, 0.45, fall))) * smoothstep(0.015, 0.06, fall);
        // torn and threaded, never paint
        float torn = wave_at(vec2(q.x - speed * water_time * 0.5, q.y * 2.2) / vec2(1.1, 1.3), along, water_time * 9.0).h;
        white *= mix(smoothstep(-0.9, 1.0, torn + white * 0.8), 1.0, smoothstep(30.0, 90.0, dist) * 0.6);
        depth = mix(0.04, clamp(half_w * 0.18, 0.06, 0.5), edge) * (1.0 + 0.3 * still.h);
    } else {
        // where the wind touches down and where it does not: long patches, the streaks a lake shows from above
        float gust = textureLod(waves_tex, vec3(dot(ground, vec2(5.0, 14.0)) / 9600.0, dot(ground, vec2(-6.0, 2.0)) / 9600.0, 4.0), 0.0).a
            + textureLod(waves_tex, vec3(dot(ground, vec2(-19.0, 31.0)) / 9600.0, dot(ground, vec2(-13.0, -8.0)) / 9600.0, 17.0), 0.0).a - 1.0;
        float even = lanes_far * smoothstep(1000.0, 5000.0, dist);
        gust *= 1.0 - even;
        float wind = mix(wind_slope.x, wind_slope.y, sea) * clamp(1.0 + gust * 1.9, 0.45, 1.6);
        // the broad lanes, ragged at their edges; a rough lake has none
        vec2 g = ground / 9600.0;
        float lane = lane_noise(vec2(dot(g, vec2(16.0, 24.0)) + gust * 0.35, dot(g, vec2(-8.0, 8.0)))) * 0.6
            + lane_noise(vec2(dot(g, vec2(24.0, 56.0)) + gust * 0.5, dot(g, vec2(-16.0, 8.0))) + 3.0) * 0.4;
        float ruffled = mix(lanes.x, lanes.y, mix(smoothstep(0.38, 0.68, lane), 0.45, even));
        ruffled = mix(1.0, ruffled, smoothstep(100.0, 700.0, dist));   // near by, one stands in the ripples and sees the green under them
        ruffled = mix(ruffled, 1.0, max(sea, told ? smoothstep(0.0, 0.05, length(water_flow)) : 0.0));   // nor has a river
        wind *= ruffled;
        var *= min(ruffled * ruffled, 1.0);
        // in the lee of the shore and over the shallows the long waves die first
        float open = smoothstep(0.0, 1.5, depth);
        vec2 flow = told ? water_flow : vec2(0.0);
        float run = length(flow);
        Slope a, b, c, d;
        c = wave_layer(ground, vec2(289.0, 226.0));      // 26 m
        d = wave_layer(ground, vec2(101.0, 14.0));       // 94 m
        // the long waves push the small tiles about, so their rows never line up into a lattice
        // (their broad shape only: the fine one would shear the ripples into marble)
        vec2 far_uv = vec2(dot(ground, vec2(83.0, 37.0)), dot(ground, vec2(-37.0, 83.0))) / 9600.0;
        vec2 pushed = ground + (textureLod(waves_tex, vec3(far_uv, 11.0), 3.5).xy - 0.50196) * 8.0 * 3.0;
        if (run > 0.05) {
            // a river: the ripples ride the current, in two phases as a stream's
            wind *= 0.32;
            float cyc = water_time * 0.25;
            float p1 = fract(cyc), w2 = abs(p1 - 0.5) * 2.0;
            vec2 dir = flow / run;
            vec2 q = vec2(dot(world_pos.xz, dir), dot(world_pos.xz, vec2(-dir.y, dir.x)));
            vec2 g1 = ground - pattern_turn_back(flow) * p1 * 4.0, g2 = ground - pattern_turn_back(flow) * fract(cyc + 0.5) * 4.0 + vec2(3.7, 9.1);
            Slope a1 = wave_layer(g1, vec2(4290.0, 1561.0)), a2 = wave_layer(g2, vec2(4290.0, 1561.0));
            Slope b1 = wave_layer(g1, vec2(1271.0, -330.0)), b2 = wave_layer(g2, vec2(1271.0, -330.0));
            a.s = mix(a1.s, a2.s, w2); a.var = mix(a1.var, a2.var, w2); a.h = mix(a1.h, a2.h, w2);
            b.s = mix(b1.s, b2.s, w2); b.var = mix(b1.var, b2.var, w2); b.h = mix(b1.h, b2.h, w2);
            // boils and seams the bed sends up, standing where they are
            float swirl = smoothstep(0.3, 2.5, run);
            a.s *= 1.0 + swirl; a.var *= (1.0 + swirl) * (1.0 + swirl);
            b.s *= 1.0 + swirl * 0.8; b.var *= (1.0 + swirl * 0.8) * (1.0 + swirl * 0.8);
            c.s *= 0.4; c.var *= 0.16; d.s *= 0.1; d.var *= 0.01;
            fall = max(run - 2.2, 0.0) * 0.1;
            white = smoothstep(0.9, 2.2, b.h + a.h * 0.5 + fall * 6.0 - 1.0) * smoothstep(0.0, 0.12, fall);
        } else {
            a = wave_layer(pushed, vec2(4290.0, 1561.0));    // 2.1 m
            b = wave_layer(pushed, vec2(1271.0, -330.0));    // 7.3 m
        }
        vec4 w = wind * vec4(1.0, 1.0, 0.85 * mix(0.4, 1.0, open), 0.5 * open);
        slope = a.s * w.x + b.s * w.y + c.s * w.z + d.s * w.w;
        var += dot(vec4(a.var, b.var, c.var, d.var), w * w);
        float near_by = run > 0.05 ? 0.0 : wind * ripples * (1.0 - smoothstep(30.0, 120.0, dist));
        if (near_by > 0.0) {
            Slope e = wave_layer(pushed, vec2(14250.0, -6320.0));    // 0.6 m
            slope += e.s * near_by;
            var += e.var * near_by * near_by;
        }
        // the physical waves flattened with distance are still there
        crest = a.h * 0.7 + b.h * 0.7;
        slope = pattern_turn(slope);
    }
    vec3 n = normalize(up - vec3(slope.x, 0.0, slope.y) * (channel ? bank_n.y : 1.0));
    float sigma = sqrt(var);

    // (a channel's ribbon is wound face down, and lies on its bed: nobody is under it)
    if (!FRONT_FACING && !channel) {
        // from below: the world in Snell's window, outside it the water's own light mirrored
        vec3 take = by_body(body, take_stream, take_lake, take_river, take_glacier);
        vec3 out_dir = refract(eye, -n, 1.333);
        float cos_w = clamp(dot(eye, n), 0.0, 1.0);
        float window = smoothstep(0.655, 0.70, cos_w);
        vec2 uv = clamp(SCREEN_UV + n.xz * 0.12, vec2(0.002), vec2(0.998));
        NORMAL = style_view_normal(VIEW_MATRIX, vec3(0.0, 1.0, 0.0));
        lit_up = NORMAL; lit_var = 0.05; lit_glint = 0.0; lit_foam = 0.0; lit_bed = vec3(0.0);
        EMISSION = textureLod(water_screen_texture, uv, 1.0).rgb * window * (1.0 - 0.4 * pow(1.0 - cos_w, 2.0)) * exp(-take * 0.3);
        ALBEDO = by_body(body, back_stream, back_lake, back_river, back_glacier) * mix(2.2, 0.5, window) * (1.0 + 0.35 * clamp(dot(slope, eye.xz) * 6.0, -1.0, 1.0));
        ROUGHNESS = 1.0;
        SPECULAR = 0.0;
        ALPHA = 1.0;
    } else {
    // seen flat, a rough surface shows the slopes that lean to the eye
    vec2 away = eye.xz / max(length(eye.xz), 1e-4);
    float graze = max(-eye.y, 0.02);
    float cos_mean = clamp(dot(n, -eye), 0.0, 1.0);   // the rough surface's own mirror share below already counts its leaning waves
    n = normalize(n - vec3(away.x, 0.0, away.y) * min(var / graze, 0.9 * sigma));
    // no ray of it goes down into the water
    vec3 r = reflect(eye, n);
    r.y = max(abs(r.y), 0.015);
    r = normalize(r);
    n = normalize(r - eye);
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    float cos_v = clamp(dot(n, -eye), 0.0, 1.0);
    float fresnel = 0.02 + 0.98 * pow(1.0 - cos_mean, 5.0 * exp(-2.69 * sigma)) / (1.0 + 22.7 * pow(sigma, 1.5));

    // --- what comes up through it ---
    vec3 take = by_body(body, take_stream, take_lake, take_river, take_glacier);
    vec3 back = by_body(body, back_stream, back_lake, back_river, back_glacier);
    vec3 seen = vec3(0.0);
    vec3 bottom = vec3(0.0);     // a channel's bed, lit here
    vec3 caustic = vec3(0.0);
    float path;
    float wet = 0.0;
    if (channel) {
        seen = textureLod(water_screen_texture, SCREEN_UV, 0.0).rgb;
        vec2 at = (bed_uv + slope * depth * 0.5 + eye.xz * depth * 0.4) / 1.6;
        bottom = texture(tex_bed, at).rgb * mix(0.55, 0.9, texture(waves_tex, vec3(bed_uv / 5.3, 21.0)).a) * vec3(0.34, 0.32, 0.26);
        path = depth * (1.0 + 1.0 / max(cos_v, 0.35));
    } else {
        vec2 bend = -(VIEW_MATRIX * vec4(slope.x, 0.0, slope.y, 0.0)).xy * refraction * clamp(through, 0.0, 3.0) / max(1.0, dist * 0.12);
        vec2 ruv = clamp(SCREEN_UV + bend, vec2(0.001), vec2(0.999));
        float rthrough = drawn.z - scene_z(ruv, INV_PROJECTION_MATRIX);
        if (rthrough < 0.0) {
            ruv = SCREEN_UV;
            rthrough = through;
        }
        seen = textureLod(water_screen_texture, ruv, 0.0).rgb;
        // stones under water are as dark as wet ones
        seen *= mix(1.0, 0.6, smoothstep(0.0, 0.006, depth));
        // down to the bed with the light and back up to the eye
        path = max(depth, 0.0) + min(rthrough * dist / max(-drawn.z, 0.01), 400.0);
        wet = 1.0 - smoothstep(-0.004, 0.006, depth);
        // the light the waves gather on the bed
        if (depth > 0.0 && depth < 6.0 && dist < 80.0) {
            vec2 on = pattern_xz(bed) ;
            float l1 = texture(waves_tex, vec3(on / 1.7 + water_time * 0.011, floor(mod(water_time * 6.0, 32.0)))).a;
            float l2 = texture(waves_tex, vec3(vec2(on.y, -on.x) / 2.3 - water_time * 0.013, floor(mod(water_time * 5.0, 32.0)))).a;
            float net = pow(1.0 - min(abs(l1 - l2) * 5.0, 1.0), 3.0) * smoothstep(0.3, 0.75, l1 + l2 - 0.5);
            net *= smoothstep(0.03, 0.3, depth) * exp(-depth * 0.5) * (1.0 - smoothstep(30.0, 80.0, dist));
            // light(): only where the sun gets through, clouds and shade included
            caustic = seen / max(max(seen.r, max(seen.g, seen.b)), 1e-4) * net * 0.4;
        }
    }
    vec3 trans = exp(-take * path);
    lit_bed = caustic * trans;

    // --- foam ---
    float foam = white;
    if (!channel) {
        // thin, broken, where the last centimetres run out; on crests about to break
        float lace = smoothstep(0.1, 0.9, crest + 0.4);
        // a hand's width on a calm day, by the metres to the waterline and not the depth: a flat beach would be white all over
        vec3 lie = cross(dFdx(bed), dFdy(bed));
        float ashore = depth / clamp(length(lie.xz) / max(abs(lie.y), 1e-6), 0.01, 0.6);
        foam = max(foam, lace * smoothstep(0.12 + 2.0 * sea, 0.02, ashore) * (1.0 - wet) * (0.15 + 0.85 * sea) * (1.0 - smoothstep(60.0, 200.0, dist)));
        float amp = wave_height_here();
        foam = max(foam, smoothstep(0.55, 1.0, wave_lift / max(amp, 0.05) + crest * 0.22) * smoothstep(0.35, 0.8, amp) * smoothstep(0.2, 1.2, crest + 0.5));
    }
    foam = clamp(foam * foam_amount, 0.0, 1.0);

    // one throw of the dice per pixel-sized patch of water, a few times a second: which wave it happens to show
    float px = max(dist * length(fwidth(SCREEN_UV)) * 0.8, 0.02);
    float cell = exp2(ceil(log2(px)));
    vec2 id = mod(floor(ground / cell), 4096.0);
    float roll = wd_hash(id + floor(water_time * 7.0) * 3.17);

    // --- what it reflects ---
    float mirror = 1.0;           // the share of the sky's reflection left to Godot
    vec3 reflected = vec3(0.0);
    vec4 land = vec4(0.0);        // what the map of the land says where the picture has no answer (#2957)
    vec3 land_n = vec3(0.0, 1.0, 0.0), land_drawn = vec3(0.0);
    float shine = 1.0 - max(wet * 0.75, foam * 0.85);
    if (ssr_steps > 0 && dist < 6000.0) {
        // The ray leaves a calmer surface than the drawn one and finds the shore; what stands at the heights the wave itself mirrors is
        // then read off the picture beside it. A ray by each wave's own slope hits or misses: bright dashes all over the water
        float soft = channel ? 0.0 : smoothstep(3.0, 14.0, dist);
        float many = smoothstep(40.0, 180.0, dist);
        vec3 rs = reflect(eye, normalize(mix(n, normalize(mix(up, n, 0.2)), soft)));
        rs.y = max(abs(rs.y), 0.01);
        rs = normalize(rs);
        // half its own height, half the middle one of a breeze: by its own alone a low shore was thin bright streaks
        float middle = mix(r.y, rs.y + 0.09, 0.5);
        float unseen = 0.0;       // how far the picture has no answer: 1 where the ray left it
        vec2 last = vec2(0.5);
        vec3 rv = (VIEW_MATRIX * vec4(rs, 0.0)).xyz;
        float t = max(0.4, dist * 0.02), before = 0.0;
        for (int i = 0; i < ssr_steps; i++) {
            // short steps for a jetty or a post close by, then longer ones: 24 reach a lake's other shore some 4 km off, not 470 m
            float stride = i < 10 ? 1.32 : 1.55;
            vec3 p = drawn + rv * t;
            vec4 c = PROJECTION_MATRIX * vec4(p, 1.0);
            if (c.w <= 0.0) {
                unseen = 1.0;
                break;
            }
            vec2 uv = c.xy / c.w * 0.5 + 0.5;
            // Off the picture's side: water mirrors nearly straight up and down, so what is missing there is close to what stands at the
            // edge. Given up, or faded out toward it, the sky and the northern lights shone through the hills down both sides
            if (uv.x < -0.25 || uv.x > 1.25 || uv.y < 0.0 || uv.y > 1.0) {
                unseen = 1.0;
                break;
            }
            last = uv;
            float aside = max(max(-uv.x, uv.x - 1.0), 0.0) * 4.0;   // 1 a quarter of the picture out: the guess is given up by then
            uv.x = clamp(uv.x, 0.001, 0.999);
            float sz = scene_z(uv, INV_PROJECTION_MATRIX);
            if (p.z < sz && p.z > sz - max(2.0, (t - before) * 2.0)) {
                // between the last step and this one
                float lo = before, hi = t;
                for (int j = 0; j < 6; j++) {
                    float mid = (lo + hi) * 0.5;
                    vec3 q = drawn + rv * mid;
                    vec4 qc = PROJECTION_MATRIX * vec4(q, 1.0);
                    vec2 quv = qc.xy / qc.w * 0.5 + 0.5;
                    float out_x = max(max(-quv.x, quv.x - 1.0), 0.0) * 4.0;
                    quv.x = clamp(quv.x, 0.001, 0.999);
                    if (q.z < scene_z(quv, INV_PROJECTION_MATRIX)) { hi = mid; uv = quv; aside = out_x; } else { lo = mid; }
                }
                // what lies under the water is no reflection: a bed, and far out the level ground a lake is drawn over (past its bulge too)
                vec3 hit_at = UNCURVED_FRAGMENT((INV_VIEW_MATRIX * vec4(scene_at(uv, INV_PROJECTION_MATRIX), 1.0)).xyz);
                float off_m = distance(hit_at.xz, world_pos.xz);
                if (hit_at.y + (pattern_frame.x < 0.5 ? 0.0 : off_m * (off_m + 2.0 * dist) / 12742000.0) < world_pos.y + 0.02 + 0.0015 * max(dist - 400.0, 0.0)) {
                    before = t;
                    t *= stride;
                    continue;
                }
                float rim = min(uv.y, 1.0 - uv.y);
                // land far behind is all haze, and only some rays reach it: the sky's own reflection stands for it
                float shown = smoothstep(0.0, 0.08, rim) * (1.0 - smoothstep(0.0, 1.0, aside));
                unseen = 1.0 - shown;
                last = vec2(0.5);
                float hit = shown * mix(1.0, 0.8, many) * (1.0 - smoothstep(1200.0, 4000.0, dist)) * (1.0 - smoothstep(3000.0, 8000.0, off_m));
                // rougher water, a softer picture
                float blur = max(clamp(sigma * 28.0, 0.0, 4.0), 3.0 * soft * smoothstep(40.0, 300.0, off_m));
                vec4 shore = vec4(textureLod(water_screen_texture, uv, blur).rgb, 1.0);
                if (soft > 0.0) {
                    vec4 stands = vec4(0.0);
                    float above = 0.0;
                    for (int k = 0; k < 4; k++) {
                        // the waves in the pixel, from the calmest to the steepest
                        vec3 high = normalize(vec3(rs.x, mix(rs.y, middle, 0.25 + 0.5 * float(k)), rs.z));
                        vec4 hc = PROJECTION_MATRIX * vec4(drawn + (VIEW_MATRIX * vec4(high, 0.0)).xyz * hi, 1.0);
                        vec2 huv = hc.xy / max(hc.w, 0.01) * 0.5 + 0.5;
                        huv.x = clamp(huv.x, 0.001, 0.999);
                        // above the picture: as much land as there is at its edge would be a guess, so the map's (#2957), else the sky
                        if (huv.y > 0.0 && huv.y < 1.0 && scene_z(huv, INV_PROJECTION_MATRIX) > -30000.0) {
                            stands += vec4(textureLod(water_screen_texture, huv, blur).rgb, 1.0);
                        }
                        above += huv.y > 0.0 && huv.y < 1.0 ? 0.0 : 0.25;
                    }
                    stands *= 0.25;
                    shore = mix(shore, stands, soft);
                    unseen = 1.0 - shown * (1.0 - above * soft);
                }
                reflected = shore.rgb * hit;
                mirror = 1.0 - hit * shore.a;
                break;
            }
            before = t;
            t *= stride;
        }
        if (world_shore_shown > 0.0 && !channel) {
            // a ray that ended on the sky near the picture's edge: the map takes over before the edge, not at it
            vec2 rim_xy = min(last, 1.0 - last);
            unseen = max(unseen, 1.0 - smoothstep(-0.25, 0.0, rim_xy.x) * smoothstep(0.0, 0.08, rim_xy.y)) * world_shore_shown
                * (1.0 - smoothstep(3000.0, 6000.0, dist));
            if (unseen > 0.004) {
                float flat_r = max(length(rs.xz), 0.02);
                float low = mix(rs.y, mix(rs.y, middle, 0.25), soft) / flat_r, high = mix(rs.y, mix(rs.y, middle, 1.75), soft) / flat_r;
                float wide = 0.05 + sigma + abs(high - low) * 0.5, mid = 0.5 * (low + high);
                land = shore_land(world_pos, normalize(rs.xz + vec2(1e-5, 0.0)), mid - wide, mid + wide, land_n, land_drawn);
                land.a *= unseen;
                reflected += land_drawn * unseen;
                mirror = max(mirror - land.a, 0.0);            // shares of the same waves: they add up
            }
        }
    }
    if (channel) {
        // between banks and trees most of a stream's sky is hidden: what stands round it instead
        float open_sky = smoothstep(0.15, 0.75, r.y) * mirror;
        reflected += textureLod(water_screen_texture, SCREEN_UV, 6.0).rgb * (mirror - open_sky) * 0.6;
        mirror = open_sky;
    }

    lit_up = style_view_normal(VIEW_MATRIX, channel ? bank_n : vec3(0.0, 1.0, 0.0));
    lit_var = var + 0.00003;
    lit_foam = foam;
    // glitter: too far to draw each wave's flash, some pixels have one and most do not
    lit_glint = mix(1.0, min(-log(max(roll, 0.0015)), 6.0), 0.75 * smoothstep(4.0, 40.0, dist) * (1.0 - smoothstep(1500.0, 5000.0, dist))) * glitter * shine;

    vec3 colour = back * (1.0 - trans);
    vec3 rises = seen * trans;
    if (channel) {
        colour += bottom * trans;
        rises = vec3(0.0);
        // the wet stones of the bank, then the bank itself
        float bank = smoothstep(0.0, 0.35, edge);
        colour *= bank;
        rises = seen * mix(0.62, 1.0, 1.0 - smoothstep(0.0, 0.15, edge)) * (1.0 - bank);
        shine *= bank;
        foam *= bank;
        lit_foam = foam;
    }
    // the stones the last wave left wet: darker, a little shiny, drying upward
    float dry = max(smoothstep(-0.003, -0.018, depth + crest * 0.003), 1.0 - smoothstep(0.0, 0.018, over));
    rises = mix(rises, seen * mix(0.6, 1.0, dry), wet);
    if (!channel) {
        shine *= 1.0 - wet * dry;
        lit_glint *= 1.0 - wet;
        colour *= 1.0 - wet;
    }
    // By night nobody sees a lake's colour: under a bluish light the green-blue of an alpine one was the strongest colour in the
    // picture, its bed lit up under a black sky (#2957). It greys and dims as the last light goes, like the land round it.
    float night = smoothstep(0.02, -0.12, world_sky_sun.y);
    if (night > 0.0) {
        vec3 grey = vec3(0.25, 0.6, 0.15);
        colour = mix(colour, vec3(dot(colour, grey)), 0.75 * night) * (1.0 - night_dim * night);
        rises = mix(rises, vec3(dot(rises, grey)), 0.75 * night) * (1.0 - night_dim * night);
        lit_bed *= 1.0 - 0.9 * night;                         // the moon draws no bright net on a bed
    }
    EMISSION = (rises * (1.0 - fresnel) + reflected * fresnel * shine) * (1.0 - foam);
    // the land from the map is lit where it stands, by the same sun and sky (light())
    lit_land = land.rgb * land.a * fresnel * shine * (1.0 - foam);
    lit_land_n = style_view_normal(VIEW_MATRIX, land_n);
    ALBEDO = occasion_mist(mix(colour * (1.0 - fresnel) + lit_land, vec3(0.78, 0.80, 0.80), foam), mist_at, dist);
    // A rough surface mirrors a span of heights, not one: the low part is where a clear day's pale horizon comes in, and what makes
    // calm lanes pale. The last 4 degrees only far out by a high sun: they are yellow under a low one, and near by a shore hides them.
    float foot = mix(0.07, 0.006, smoothstep(0.25, 0.6, world_sky_sun.y) * smoothstep(200.0, 1500.0, dist));
    vec2 sun_flat = world_sky_sun.xz / max(length(world_sky_sun.xz), 1e-5);
    float round_sun = 0.5 - 0.5 * dot(r.xz / max(length(r.xz), 1e-5), sun_flat);
    // where the pixel shows its waves it mirrors one height; averaged there too, the ripples had no contrast
    float span = smoothstep(0.008, 0.05, sigma);
    vec4 sky = mix(textureLod(sky_drawn, vec2(round_sun, sqrt(max(r.y * mix(1.0, 1.4, span), foot))), 0.0),
        textureLod(sky_drawn, vec2(round_sun, sqrt(max(r.y * mix(1.0, sky_span, span), foot))), 0.0), 0.5);
    // The seen sky goes in by the share worked out above: Godot's own for a rough surface seen flat is some 0.6 of it, and far water
    // was much darker than the sky over it. The rest of the light map (clouds, a low sun's glow) stays Godot's, and is
    // weighed up by the same measure: the table's colour is bluer than the sky by just what the map adds
    float f = mirror * shine;
    float rough = clamp(sqrt(sqrt(2.0 * var)), 0.02, 0.6);
    float own = sky.a * sky_seen;
    EMISSION += channel ? vec3(0.0) : sky.rgb * own * fresnel * f * (1.0 - foam);
    // the northern lights (#2945): neither the table nor the light map has them; drawn out by the waves too small to see
    if (world_aurora > 0.0 && !channel) EMISSION += aurora_mirrored(r, 0.02 + 2.0 * sigma) * fresnel * f * (1.0 - foam);
    vec4 fit = vec4(1.0, 0.0425, 1.04, -0.04) + rough * vec4(-1.0, -0.0275, -0.572, 0.022);   // Karis: the share Godot gives it
    float at = min(fit.x * fit.x, exp2(-9.28 * cos_v)) * fit.x + fit.y;
    float godots = 0.02 * f * (fit.z - 1.04 * at) + 1.04 * at + fit.w;
    RADIANCE = channel ? vec4(sky.rgb, own) : vec4(0.0, 0.0, 0.0, 1.0 - min((1.0 - own) * fresnel * f / max(godots, 0.01), 1.0));
    lit_bed *= (1.0 - fresnel) * (1.0 - foam) * (1.0 - wet);
    SPECULAR = 0.354 * sqrt(max(f, 0.0));
    ROUGHNESS = rough;
    ALPHA = 1.0;
    }
}

// The sun (and lamps): the water's own colour lit as level ground, the reflection by the slopes left in the pixel.
void light() {
    vec3 sun = LIGHT_COLOR * ATTENUATION;
    float level = max(dot(lit_up, LIGHT), 0.0);
    // the light bends to the vertical on its way in
    float into = level * (1.0 - 0.6 * pow(1.0 - level, 5.0));
    DIFFUSE_LIGHT += sun * into / PI;
    SPECULAR_LIGHT += sun * (max(dot(lit_land_n, LIGHT), 0.0) - into) * lit_land / PI;
    SPECULAR_LIGHT += sun * level * lit_bed / PI;
    float ndl = dot(NORMAL, LIGHT);
    if (ndl > 0.0 && lit_glint > 0.0) {
        vec3 h = normalize(LIGHT + VIEW);
        float ndh = clamp(dot(NORMAL, h), 0.0, 1.0);
        float ndv = max(dot(NORMAL, VIEW), 0.02);
        float a2 = clamp(2.0 * lit_var, 0.00008, 0.6);
        // Beckmann: a wind sea's slopes have no long tail
        float c2 = max(ndh * ndh, 1e-4);
        float dd = exp((c2 - 1.0) / (c2 * a2)) / (PI * a2 * c2 * c2);
        float gl = ndl + sqrt(a2 + (1.0 - a2) * ndl * ndl);
        float gv = ndv + sqrt(a2 + (1.0 - a2) * ndv * ndv);
        float f = 0.02 + 0.98 * pow(1.0 - clamp(dot(VIEW, h), 0.0, 1.0), 5.0);
        SPECULAR_LIGHT += sun * min(dd / (gl * gv) * f * ndl * lit_glint, 60.0);
    }
}
