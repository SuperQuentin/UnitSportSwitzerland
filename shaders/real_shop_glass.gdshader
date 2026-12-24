// shop_glass for the realistic styles (#2733): the same vertices and the same room, behind glass that mirrors the real
// sky and street (sky map, SSR) by day and clears at night when the room is lit.
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, cull_back;

#include "res://shaders/common/world.gdshaderinc"

uniform vec3 window_color : source_color = vec3(0.16, 0.19, 0.24);
uniform vec3 window_lit : source_color = vec3(0.95, 0.82, 0.52);
uniform vec2 room_depth = vec2(4.0, 7.0);
global uniform float world_shops_open;

float hash(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

#define ROOM_SHOP
#define ROOM_REAL_GLASS
#include "res://shaders/common/room_behind.gdshaderinc"

varying vec3 world_pos;
varying vec2 tangent;
varying vec2 front_origin;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec3 n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    // along the front, the way UV.x grows: up x out
    tangent = normalize(vec2(n.z, -n.x));
    front_origin = world_pos.xz - tangent * UV.x * UV2.x;
}

void fragment() {
    bool dark = world_night > 0.35;
    vec2 cell = floor(front_origin * 2.0);
    bool open = COLOR.a > 0.5 || world_shops_open > 0.5;
    // a closed shop: one front in three keeps its display lit, softer (the whole front shares a hash)
    bool display = !open && hash(floor(front_origin)) < 0.33;
    bool lit = dark && (open || display);
    vec3 c = room_behind(world_pos, CAMERA_POSITION_WORLD, tangent, UV2.x, UV2.y, UV.x, UV.y, cell, lit, 0.0, TIME);
    c = mix(c, c * COLOR.rgb, 0.6);
    // each pane hangs a hair off true, so the street breaks from one to the next
    float pane = floor(UV.x * max(round(UV2.x / 1.6), 1.0));
    vec3 n = normalize(vec3(-tangent.y, 0.0, tangent.x));
    if (dot(n, world_pos - CAMERA_POSITION_WORLD) > 0.0) {
        n = -n;
    }
    n = normalize(n + vec3(tangent.x, 0.0, tangent.y) * (hash(cell + pane) - 0.5) * 0.012 + vec3(0.0, (hash(cell - pane) - 0.5) * 0.01, 0.0));
    vec3 mirrored = reflect(normalize(world_pos - CAMERA_POSITION_WORLD), n);
    // below the roofs across the street it mirrors them, not the sky
    float sky_seen = smoothstep(0.0, 0.3, mirrored.y);
    ALBEDO = c * mix(0.7, 0.6, world_night) + vec3(0.02, 0.019, 0.017) * (1.0 - sky_seen);
    EMISSION = !dark ? vec3(0.0) : open ? c * 0.9 : display ? c * 0.45 : c * 0.02;
    NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
    ROUGHNESS = 0.04;
    SPECULAR = mix(0.35, 0.95, sky_seen);
}
