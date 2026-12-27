// The land round the camera for what the picture does not show (#2957, World/Globe/ShoreMap): a square of heights and colours in
// three rings, 8, 40 and 320 m a cell. rgb: the ground's own colour; a: how high it stands with its trees and houses, in the map's frame.
global uniform sampler2DArray world_shore_map : hint_default_transparent, filter_linear, repeat_disable;
global uniform mat4 world_shore_frame;       // world space to the map's
global uniform float world_shore_shown;      // 0: there is no map here

// The panorama taken there (#2957, World/Globe/ShorePanorama): four sides a row (-z, +x, +z, -x), two rows, the last one and the one before,
// lit and linear, a: 1 where land, a tree or a house stands. The map above says how far the land is, so it is looked up where the
// thing stands from the panorama's own place, and stays put while the camera moves on.
global uniform sampler2D world_shore_pano : hint_default_transparent, filter_linear, repeat_disable;
global uniform mat4 world_shore_pano_a;      // world space to the place each was taken from
global uniform mat4 world_shore_pano_b;
global uniform vec4 world_shore_pano_shown;  // x, y: their shares

const float PANO_LOW = -0.2, PANO_HIGH = 1.4;   // the sides' slopes, bottom and top
const vec2 PANO_CELL = vec2(320.0, 256.0);
const float SHORE_HALF = 512.0;              // the inner ring's reach; the others' are 5 and 40 times it
const int SHORE_STEPS = 24;
// The map's own lake may stand a little above the drawn one: a ray would meet it at its feet
const float SHORE_SILL = 2.5;

vec4 shore_ring(vec2 at, float ring) {
    float reach = SHORE_HALF * (ring < 0.5 ? 1.0 : ring < 1.5 ? 5.0 : 40.0);
    return textureLod(world_shore_map, vec3(at / reach * 0.5 + 0.5, ring), 0.0);
}

vec4 shore_at(vec2 at) {
    float far = max(abs(at.x), abs(at.y)) / SHORE_HALF;
    float ring = far < 0.95 ? 0.0 : far < 4.75 ? 1.0 : 2.0;
    vec4 c = shore_ring(at, ring);
    float over = ring < 0.5 ? smoothstep(0.7, 0.95, far) : ring < 1.5 ? smoothstep(3.6, 4.75, far) : 0.0;
    if (over > 0.0) {
        c = mix(c, shore_ring(at, ring + 1.0), over);
    }
    return c;
}

vec4 pano_side(vec3 d, float row) {
    bool wide = abs(d.x) > abs(d.z);
    float ahead = max(wide ? abs(d.x) : abs(d.z), 1e-3);
    float side = wide ? (d.x > 0.0 ? 1.0 : 3.0) : (d.z > 0.0 ? 2.0 : 0.0);
    float right = wide ? (d.x > 0.0 ? d.z : -d.z) : (d.z > 0.0 ? -d.x : d.x);
    vec2 uv = vec2(right / ahead * 0.5 + 0.5, (PANO_HIGH - d.y / ahead) / (PANO_HIGH - PANO_LOW));
    uv = clamp(uv, 0.5 / PANO_CELL, 1.0 - 0.5 / PANO_CELL);
    return textureLod(world_shore_pano, (vec2(side, row) + uv) / vec2(4.0, 2.0), 0.0);
}

// What stands at a place of the world, rgb times its share in a.
vec4 pano_at(vec3 place) {
    vec4 c = vec4(0.0);
    if (world_shore_pano_shown.x > 0.0) {
        c += pano_side((world_shore_pano_a * vec4(place, 1.0)).xyz, 0.0) * world_shore_pano_shown.x;
    }
    if (world_shore_pano_shown.y > 0.0) {
        c += pano_side((world_shore_pano_b * vec4(place, 1.0)).xyz, 1.0) * world_shore_pano_shown.y;
    }
    return c;
}

// The land met from a point of the water toward `way`, at the heights the waves there mirror (low to high, up over along).
// rgb: its colour, a: its share of them; `facing` is its slope's normal, world space; `drawn` what the panorama has of it, lit, times its share.
vec4 shore_land(vec3 world, vec2 way, float low, float high, out vec3 facing, out vec3 drawn) {
    drawn = vec3(0.0);
    facing = vec3(0.0, 1.0, 0.0);
    vec3 from = (world_shore_frame * vec4(world, 1.0)).xyz;
    vec3 along = normalize((world_shore_frame * vec4(way.x, 0.0, way.y, 0.0)).xyz);
    float t = 6.0;
    float middle = 0.5 * (low + high);
    float top = -1.0, was = -1.0, was_t = 0.0, met = 0.0, top_t = 0.0;
    for (int i = 0; i < SHORE_STEPS; i++) {
        vec3 p = from + along * t;
        if (max(abs(p.x), abs(p.z)) > SHORE_HALF * 40.0) {
            break;
        }
        float up = (shore_at(p.xz).a - p.y - SHORE_SILL) / t;
        if (up > top) {
            top = up;
            top_t = t;
        }
        if (met == 0.0 && up > middle) {
            met = mix(was_t, t, clamp((middle - was) / max(up - was, 1e-4), 0.0, 1.0));
        }
        was = up;
        was_t = t;
        t *= 1.42;
    }
    float share = smoothstep(low, high, top);
    float at = met > 0.0 ? met : max(top_t, 40.0);
    float pano = (world_shore_pano_shown.x + world_shore_pano_shown.y) * (1.0 - smoothstep(PANO_HIGH - 0.25, PANO_HIGH - 0.05, middle));
    // a house or a tree may stand above the map's skyline, not much more
    if (share <= 0.0 && (pano <= 0.0 || top <= 0.0 || low > top + 0.1 + 15.0 / at)) {
        return vec4(0.0);
    }
    float air = exp(-at / 30000.0);                               // the air in between: the low sky's own colour, which stays
    if (pano > 0.0) {
        vec4 c = vec4(0.0);
        for (int k = 0; k < 3; k++) {
            float slope = max(mix(low, high, 0.25 + 0.25 * float(k)), 0.0);
            c += pano_at(world + vec3(way.x, slope, way.y) * at);
        }
        c *= air / 3.0 * (pano / max(world_shore_pano_shown.x + world_shore_pano_shown.y, 1e-3));
        drawn = c.rgb;
        if (pano > 0.999) {
            return vec4(0.0, 0.0, 0.0, c.a);
        }
        share *= 1.0 - pano;
        if (share <= 0.0) {
            return vec4(0.0, 0.0, 0.0, c.a);
        }
        pano = c.a;
    }
    vec2 q = (from + along * at).xz;
    float e = max(at * 0.12, 8.0);
    vec4 c = shore_at(q);
    vec3 n = normalize(vec3(c.a - shore_at(q + vec2(e, 0.0)).a, e, c.a - shore_at(q + vec2(0.0, e)).a));
    facing = normalize((vec4(n, 0.0) * world_shore_frame).xyz);   // the frame only turns: its transpose turns back
    share *= air;
    return vec4(c.rgb * share / max(share + pano, 1e-4), share + pano);
}
