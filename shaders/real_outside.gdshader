// The outside of an airport terminal and of its jet bridges in the realistic styles (#3533, Airports/Building/OutsideLook): metal
// panels with their joints, dark panes that mirror the sky, painted trim. By night the lit ground before it, which gives no light
// of its own in the engine, lights it from below, and rooms nobody has built yet are lit from inside.
shader_type spatial;
render_mode cull_back;

#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/real_figure.gdshaderinc"

// 1 on the panes of the building's own halls, which are all lit; 0: storeys nobody gets to, some of them dark
uniform float halls = 0.0;
// what the lit apron or forecourt throws back at a wall's foot, warm as its lamps
uniform vec3 ground_light = vec3(0.78, 0.62, 0.45);
uniform vec3 room_light = vec3(0.42, 0.39, 0.34);

// InteriorMeshBuilder's ShellPanel, ShellRoof and BlindTint, linear as the mesh has them
const vec3 PANEL = vec3(0.2738, 0.3070, 0.3303), ROOF = vec3(0.2140, 0.2234, 0.2330), PANE = vec3(0.0331, 0.0732, 0.1128);

varying vec3 local_pos;

float hash21(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float noise21(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x), mix(hash21(i + vec2(0.0, 1.0)), hash21(i + 1.0), f.x), f.y);
}

// a line every `pitch`, faded away before it could flicker (as real_terminal's)
float line_every(float x, float pitch, float width, float px) {
    float w = max(width, px * 1.2);
    float off = abs(x - floor(x / pitch + 0.5) * pitch);
    return (1.0 - smoothstep(w * 0.4, w * 0.7, off)) * width / w * (1.0 - smoothstep(0.15, 0.4, px / pitch));
}

void vertex() {
    local_pos = VERTEX;
}

void fragment() {
    vec3 nv = real_facet(VERTEX, NORMAL, true);
    vec3 n = normalize(transpose(mat3(VIEW_MATRIX) * mat3(MODEL_MATRIX)) * nv);
    vec2 way = normalize(vec2(-n.z, n.x) + vec2(1e-5, 0.0));
    float along = dot(local_pos.xz, way), up = local_pos.y;
    float along_px = max(length(vec2(dFdx(along), dFdy(along))), 1e-5), up_px = max(length(vec2(dFdx(up), dFdy(up))), 1e-5);
    bool wall = abs(n.y) < 0.7;
    vec3 col = COLOR.rgb;
    float rough = 0.5, shine = 0.5;
    // how much of the lit ground a face sees: a wall's foot most, an underside all of it, a roof nothing
    float sees = n.y > 0.7 ? 0.0 : n.y < -0.7 ? 1.25 : 0.38 + 0.62 * exp(-max(up, 0.0) / 5.0);
    vec3 own = vec3(0.0);
    if (real_is(col, PANE)) {
        // a room is two bays of 3 m wide, a storey 3.6 m; an empty one has the corridor's light
        vec2 room = vec2(floor(along / 6.0), floor(up / 3.6));
        float lit = halls > 0.5 ? 1.0 : mix(0.16, 0.6 + 0.3 * hash21(room + 17.0), step(0.40, hash21(room)));
        own = room_light * lit * world_night * (0.75 + 0.25 * noise21(vec2(along, up) * 0.6));
        col = vec3(0.018, 0.022, 0.024);
        rough = 0.07;
        shine = 0.8;
        sees *= 0.3;
    } else if (real_is(col, PANEL) && wall) {
        // cassettes of 3 m by 1.5, no two of quite one tone or quite in one plane
        vec2 cell = floor(vec2(along / 3.0, up / 1.5) + 0.5);
        float seen = 1.0 - smoothstep(0.15, 0.4, max(along_px / 3.0, up_px / 1.5));
        float gap = max(line_every(along, 3.0, 0.022, along_px), line_every(up, 1.5, 0.022, up_px));
        col *= (1.0 + seen * 0.07 * (hash21(cell) - 0.5)) * (0.96 + 0.08 * noise21(vec2(along * 0.11, up * 0.3)));
        // rain leaves its streaks under the parapet, the ground its dirt at the foot
        col *= 1.0 - 0.07 * noise21(vec2(along * 2.3, up * 0.12)) - 0.16 * exp(-max(up, 0.0) / 0.5);
        col *= 1.0 - 0.65 * gap;
        rough = 0.40 + 0.08 * hash21(cell + 5.0);
        nv = normalize(nv + mat3(VIEW_MATRIX) * mat3(MODEL_MATRIX) * vec3(way.x, 0.0, way.y) * 0.012 * seen * (hash21(cell + 9.0) - 0.5));
    } else if (real_is(col, ROOF)) {
        // gravel and felt: a darker grey than the walls, hardly any stain
        col *= 0.70 * (0.94 + 0.07 * noise21(local_pos.xz * 0.13) + 0.05 * noise21(local_pos.xz * 1.1));
        rough = 0.92;
        shine = 0.25;
    } else if (max(col.r, max(col.g, col.b)) < 0.03) {
        // rubber, hoods, tyres
        rough = 0.8;
        shine = 0.3;
    }
    NORMAL = nv;
    ALBEDO = col;
    ROUGHNESS = rough;
    SPECULAR = shine;
    EMISSION = own + col * ground_light * sees * world_night;
}
