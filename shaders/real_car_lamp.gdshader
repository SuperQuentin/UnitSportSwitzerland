// The lamps of the realistic cars (#310): a coloured glass over a moulded reflector. The cells lie some way in and move
// under the glass as the eye goes past, which is what gives a lamp its depth; past a few metres they fade into their mean.
// COLOR is the lens (red, amber, clear); alpha under 0.9 is a part that does not light with the lamp.
shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, cull_back, depth_draw_opaque;
#include "res://shaders/common/curvature.gdshaderinc"

uniform vec3 glow : source_color = vec3(1.0);
uniform float energy = 0.0;

const float CELL = 0.016, DEEP = 0.014;

varying vec3 v_at;
varying vec3 v_out;
varying vec3 v_eye;   // toward the eye, in the car's space

void vertex() {
    v_at = VERTEX;
    v_out = NORMAL;
    v_eye = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz - VERTEX;
    POSITION = PROJECTION_MATRIX * CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
    vec3 o = normalize(v_out);
    vec3 e = normalize(v_eye);
    vec3 in_glass = refract(-e, o, 0.67);
    vec3 at = v_at + in_glass * (DEEP / max(-dot(in_glass, o), 0.35));
    // laid out across the car on its ends, along it where the lamp wraps round the corner
    vec2 cell = vec2(abs(o.z) > 0.55 ? at.x : at.z, at.y) / CELL;
    float fade = 1.0 - smoothstep(0.35, 0.9, max(fwidth(cell.x), fwidth(cell.y)));
    vec2 c = (fract(cell) - 0.5) * 2.0;
    // each cell a small pyramid: one side of it catches the light, the joints are dark
    float facet = abs(c.x) > abs(c.y) ? (c.x > 0.0 ? 0.75 : 1.15) : (c.y > 0.0 ? 1.7 : 0.4);
    float joint = smoothstep(1.0, 0.82, max(abs(c.x), abs(c.y)));
    float shade = mix(0.85, facet * mix(0.45, 1.0, joint), fade);
    // a clear lens over a bulb is nearly plain
    if (COLOR.b > 0.4) {
        shade = mix(0.9, shade, 0.3);
    }
    // looked at from the side there is more glass and less reflector behind it
    shade *= mix(0.45, 1.0, clamp(dot(o, e), 0.0, 1.0));

    ALBEDO = COLOR.rgb * 0.36 * shade;
    ROUGHNESS = 0.06;
    SPECULAR = 0.55;
    if (COLOR.a > 0.9) {
        EMISSION = glow * energy * (0.2 + 0.6 * shade);
    }
}
