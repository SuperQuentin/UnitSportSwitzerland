// The land round the camera for what the picture does not show (#2957, World/Globe/ShoreMap): a square of heights and colours in
// three rings, 8, 40 and 320 m a cell. rgb: the ground's own colour; a: how high it stands with its trees and houses, in the map's frame.
global uniform sampler2DArray world_shore_map : hint_default_transparent, filter_linear, repeat_disable;
global uniform mat4 world_shore_frame;       // world space to the map's
global uniform float world_shore_shown;      // 0: there is no map here

const float SHORE_HALF = 512.0;              // the inner ring's reach; the others' are 5 and 40 times it
const int SHORE_STEPS = 24;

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

// The land met from a point of the water toward `way`, at the heights the waves there mirror (low to high, up over along).
// rgb: its colour, a: its share of them; `facing` is its slope's normal, world space.
vec4 shore_land(vec3 world, vec2 way, float low, float high, out vec3 facing) {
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
        float up = (shore_at(p.xz).a - p.y) / t;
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
    if (share <= 0.0) {
        return vec4(0.0);
    }
    float at = met > 0.0 ? met : top_t;
    vec2 q = (from + along * at).xz;
    float e = max(at * 0.12, 8.0);
    vec4 c = shore_at(q);
    vec3 n = normalize(vec3(c.a - shore_at(q + vec2(e, 0.0)).a, e, c.a - shore_at(q + vec2(0.0, e)).a));
    facing = normalize((vec4(n, 0.0) * world_shore_frame).xyz);   // the frame only turns: its transpose turns back
    return vec4(c.rgb, share * exp(-at / 30000.0));               // the air in between: the low sky's own colour, which stays
}
