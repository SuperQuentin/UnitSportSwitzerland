// #2400: the fursuit eye's mirror, shared by the eye itself (face.gdshaderinc) and the small blurred picture of the landscape behind the
// phone (phone_eye_blur.gdshader). No samplers here: the blur's result is one of the eye's.

// x the world camera's focal length (1 / tan(fov / 2)), z the screen's aspect
global uniform vec4 phone_eye_fit;
global uniform mat4 phone_world_xf;
// the lens in the ideal frame V (cm; column 0), column 1's x: 1 = a phone is held, the landscape is blurred
global uniform mat4 phone_eye_dome;
// V's axes in the world (columns x, y, z; w of the last: +1 a figure's left eye, -1 the right one, the schematic mirrored)
global uniform mat4 phone_v_axes;

// the eye's curve, as the owner tuned it in the ray-traced schematic (test_output/eye_reflection/schematic.html). The eye is
// that schematic's 9.4 x 10.2 cm ellipse scaled onto the real eye, so the look is the same on any head: a point of it, qn (-1..1 across,
// -1..1 up, 1 at the rim), bends the normal by qn * half size (cm) * (1 / R + k / 100 * r^4), R = 108 cm, k = 16. The C# mouse
// mapping (FootPlayer.IdealReflect) is this same formula: change both together.
const float PHONE_EYE_R = 108.0;
const float PHONE_EYE_K = 0.16;
const vec2 PHONE_EYE_HALF = vec2(4.7, 5.1);
// the blurred picture is of the eye's own face, this much wider than its disk
const float PHONE_BLUR_SPAN = 1.05;

// the ray from the lens reflected at the eye's point qn, in V
vec3 phone_eye_reflect(vec2 qn) {
    vec2 q = qn * PHONE_EYE_HALF;
    float rq = min(dot(qn, qn), 1.0);
    vec3 nrm = normalize(vec3(q * (1.0 / PHONE_EYE_R + PHONE_EYE_K * rq * rq), 1.0));
    return reflect(normalize(vec3(q, 0.0) - phone_eye_dome[0].xyz), nrm);
}

// where a reflected ray meets the world camera's picture, by its direction; beyond the camera's field the colour at its edge, at the same
// height (sky above, ground below), faded in (edge) so no step shows
void phone_world_uv(vec3 refl, out vec2 uv, out vec2 euv, out float edge) {
    vec3 dw = phone_v_axes[0].xyz * refl.x + phone_v_axes[1].xyz * refl.y + phone_v_axes[2].xyz * refl.z;
    vec3 vw = (phone_world_xf * vec4(dw, 0.0)).xyz;
    float zw = max(-vw.z, 0.02);
    uv = vec2(0.5 + 0.5 * vw.x / zw * phone_eye_fit.x, 0.5 - 0.5 * vw.y / zw * phone_eye_fit.x);
    float wedge = max(max(abs(uv.x * 2.0 - 1.0), abs(uv.y * 2.0 - 1.0)), 1.0 - step(0.02, -vw.z));
    float lat = max(length(vw.xz), 1e-3);
    float kedge = sqrt(1.0 + 1.0 / (phone_eye_fit.x * phone_eye_fit.x));
    euv = vec2(0.5 + 0.49 * (vw.x >= 0.0 ? 1.0 : -1.0), clamp(0.5 - 0.5 * (vw.y / lat) * phone_eye_fit.x * kedge, 0.0, 1.0));
    uv = clamp(uv, 0.0, 1.0);
    edge = smoothstep(0.85, 1.0, wedge);
}
