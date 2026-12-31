// A lift's cables (#3383, World/Ropeways/LiftCables): strips along the cable turned to the eye. Thinner than a pixel a
// cable breaks into dashes: here it is widened to a pixel and a bit, and fades by as much, so it stays whole and pales
// with distance. Shared by every style.
// NORMAL is the way along the cable, UV.x its side (-1 or 1), UV.y the cable's radius, m.
// Past world_lifts_near m the tile's baked cable (body/road, style 14) goes on.
shader_type spatial;
render_mode cull_disabled, shadows_disabled, depth_draw_never;
#include "res://shaders/common/curvature.gdshaderinc"

global uniform float world_lifts_near;
const float MIN_PIXELS = 1.3;
const vec3 STEEL = vec3(0.045, 0.047, 0.05);

varying vec3 world_pos;
varying float thin;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec4 view = CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos);
    vec3 along = normalize((MODELVIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
    vec3 across = cross(along, normalize(view.xyz));
    across = length(across) < 1e-3 ? vec3(1.0, 0.0, 0.0) : normalize(across);
    float metre = -PROJECTION_MATRIX[1][1] * VIEWPORT_SIZE.y * 0.5 / max(-view.z, 0.05);   // pixels a metre there
    float least = MIN_PIXELS * 0.5 / abs(metre);
    float half_width = max(UV.y, least);
    thin = UV.y / half_width;
    view.xyz += across * UV.x * half_width;
    NORMAL = normalize(-view.xyz);
    POSITION = PROJECTION_MATRIX * view;
}

void fragment() {
    if (distance(world_pos, CAMERA_POSITION_WORLD) > world_lifts_near) {
        discard;
    }
    ALBEDO = STEEL;
    ROUGHNESS = 0.6;
    ALPHA = clamp(thin * 1.6, 0.18, 1.0);
}
