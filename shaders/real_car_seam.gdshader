// The shut lines of the realistic cars (#310): strips of MeshScratch.Seam, 5 mm wide, laid on the paint. Thinner than a
// pixel a line breaks into dashes: here it is widened to a pixel and a bit, and fades into the paint by as much, so it
// stays whole and pales with distance. Nothing is blended: the strip is painted the mix.
// COLOR is a plain shade of the paint under it, TANGENT the way out from the middle of the line, across it.
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, cull_back, depth_draw_opaque;
#include "res://shaders/common/curvature.gdshaderinc"
#include "res://shaders/common/real_lacquer.gdshaderinc"

const float HALF_WIDTH = 0.0025;   // MeshScratch.SeamWidth / 2
const float SHADE = 0.25;          // MeshScratch.SeamShade
const float MIN_PIXELS = 1.3;

varying float v_line;   // how much of the strip is the line, the rest is paint

void vertex() {
    vec3 middle = VERTEX - TANGENT * HALF_WIDTH;
    vec4 at = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(middle, 1.0);
    vec4 beside = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
    vec4 along = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(middle + cross(NORMAL, TANGENT) * HALF_WIDTH, 1.0);
    vec2 half_size = VIEWPORT_SIZE * 0.5;
    vec2 p = at.xy / at.w * half_size;
    vec2 a = along.xy / along.w * half_size - p;
    vec2 b = beside.xy / beside.w * half_size - p;
    float pixels = 2.0 * abs(a.x * b.y - a.y * b.x) / max(length(a), 1e-5);
    // half as dark again as its width alone: the gap shades its own edges
    v_line = clamp(pixels / MIN_PIXELS * 1.5, 0.0, 1.0);
    VERTEX = middle + TANGENT * HALF_WIDTH * clamp(MIN_PIXELS / max(pixels, 1e-4), 1.0, 24.0);
    vec4 view = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
    // a wider strip dips under a rounded panel: drawn that much nearer the eye
    view.xyz *= 0.9985;
    POSITION = PROJECTION_MATRIX * CURVED(view, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
    // the panel under it casts the shadow
    if (PROJECTION_MATRIX[3][3] == 1.0) {
        POSITION = vec4(0.0, 0.0, 0.0, 1.0);
    }
}

void fragment() {
    vec3 under = COLOR.rgb / SHADE;
    bool trim = max(under.r, max(under.g, under.b)) < 0.0092;   // as in body/vehicle_real
    vec3 paint = trim ? max(under, vec3(0.016, 0.0155, 0.015)) : lacquer_albedo(under, NORMAL, VIEW, INV_VIEW_MATRIX);
    ALBEDO = mix(paint, min(paint, vec3(0.014)) + paint * 0.05, v_line);
    ROUGHNESS = mix(trim ? 0.82 : LACQUER_ROUGHNESS, 0.9, v_line);
    METALLIC = trim ? 0.0 : LACQUER_METALLIC * (1.0 - v_line);
    SPECULAR = mix(trim ? 0.35 : 0.5, 0.2, v_line);
    CLEARCOAT = trim ? 0.0 : 1.0 - v_line;
    CLEARCOAT_ROUGHNESS = LACQUER_COAT_ROUGHNESS;
}
