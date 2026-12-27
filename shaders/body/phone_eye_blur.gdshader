shader_type canvas_item;
render_mode unshaded, blend_disabled;
// #2400: the landscape a fursuit's eye mirrors behind the held phone, blurred like a photo with a shallow depth of field: a small picture of the
// eye's own face, each texel the world camera's picture averaged over a disk of the EYE, so the blur is the same width everywhere on it (blurred
// in the camera's picture instead, the rim's squeezed landscape stays in rings). FootPlayer.PhoneEyes draws it, face_phone_px shows it.
#include "res://shaders/body/phone_eye.gdshaderinc"

uniform sampler2D world_tex : filter_linear, repeat_disable;
// one sigma, in the eye's half width
uniform float sigma = 0.07;

void fragment() {
    vec2 at = (UV * 2.0 - 1.0) * PHONE_BLUR_SPAN;
    vec3 sum = vec3(0.0);
    for (int i = 0; i < 64; i++) {
        // equal shares of a gaussian on a golden spiral
        float t = float(i) * 2.39996;
        vec2 qn = at + vec2(cos(t), sin(t)) * sigma * sqrt(-2.0 * log(1.0 - (float(i) + 0.5) / 65.0));
        qn *= min(1.0, 0.99 / max(length(qn), 1e-3));
        vec2 uv;
        vec2 euv;
        float edge;
        phone_world_uv(phone_eye_reflect(qn), uv, euv, edge);
        // the sun's glare would be a blob: no brighter than this
        sum += min(mix(textureLod(world_tex, uv, 0.0).rgb, textureLod(world_tex, euv, 0.0).rgb, edge), vec3(4.0));
    }
    COLOR = vec4(sum / 64.0, 1.0);
}
