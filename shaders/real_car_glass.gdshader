// The glass of the realistic cars (#310), in one pass: what is behind it dimmed, what it mirrors added whole. Outside it
// is a tinted pane that shows the sky and the street and the cabin only dimly, less still at an angle; from the seat it
// is all but clear. COLOR.a under 0.2 is a lamp's cover: clear.
shader_type spatial;
render_mode blend_premul_alpha, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx, shadows_disabled;
#include "res://shaders/common/curvature.gdshaderinc"

uniform float from_seat = 0.0;

void vertex() {
    POSITION = PROJECTION_MATRIX * CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
    vec3 f = cross(dFdy(VERTEX), dFdx(VERTEX));
    vec3 n = dot(f, f) > 1e-20 ? normalize(f) : NORMAL;
    // a bent pane has normals of its own, a flat one none
    if (dot(NORMAL, NORMAL) > 0.5 && dot(NORMAL, n) > 0.5) {
        n = NORMAL;
    }
    NORMAL = n;
    float glancing = pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), 3.0);
    bool window = COLOR.a > 0.2;
    float outside = window ? mix(min(COLOR.a + 0.38, 0.85), 0.97, glancing) : COLOR.a;
    float dim = mix(outside, COLOR.a * 0.35, from_seat);
    ALPHA = dim;
    ALBEDO = COLOR.rgb * (window ? 0.14 : 0.6) * dim;
    ROUGHNESS = 0.04;
    SPECULAR = mix(0.7, 0.4, from_seat);
}
