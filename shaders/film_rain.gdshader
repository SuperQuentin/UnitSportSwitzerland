shader_type spatial;
// Rain (Rain.cs): an instance is one streak turned to the eye, or one splash ring on the ground.
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform float t = 0.0;
uniform float frozen = 0.0;
uniform float height = 8.0;
uniform bool splash = false;

varying vec2 at;
varying float life;

void vertex() {
    vec3 place = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    at = UV * 2.0 - 1.0;
    if (splash) {
        life = fract(t * (2.2 + INSTANCE_CUSTOM.y) + INSTANCE_CUSTOM.x);
        VERTEX *= 0.08 + 0.3 * life;
        VERTEX.y += 0.03;
    } else {
        float speed = 9.0 + 3.0 * INSTANCE_CUSTOM.y;
        float y = height * fract(INSTANCE_CUSTOM.x - t * speed / height);
        float len = mix(0.45 + 0.35 * INSTANCE_CUSTOM.z, 0.085, frozen);
        float wide = mix(0.022, 0.06, frozen);
        vec3 eye = CAMERA_POSITION_WORLD - place;
        // a drop at the lens would fill the picture
        float clear = smoothstep(1.5, 3.2, distance(CAMERA_POSITION_WORLD, place + vec3(0.0, y, 0.0)));
        vec3 side = normalize(cross(vec3(0.0, 1.0, 0.0), eye));
        vec3 local = (inverse(MODEL_MATRIX) * vec4(side, 0.0)).xyz;
        vec2 quad = VERTEX.xy;
        VERTEX = local * quad.x * wide * clear + vec3(0.0, quad.y * len * clear + y, 0.0);
        life = 0.0;
    }
}

void fragment() {
    float a;
    if (splash) {
        float r = length(at);
        a = step(0.7, r) * step(r, 1.0) * (1.0 - life) * 0.8;
    } else {
        // a streak thins upward; a hanging drop is round with a tip
        float line = 1.0 - smoothstep(0.5, 1.0, abs(at.x));
        float y = -at.y;
        float round_ = abs(at.x) - (y > 0.0 ? sqrt(max(1.0 - y * y, 0.0)) : 1.0 + y * 0.95);
        a = mix(line * (0.25 + 0.6 * UV.y), step(round_, 0.0) * 0.95, frozen);
    }
    ALBEDO = mix(vec3(0.62, 0.72, 0.85), vec3(1.0), frozen * step(length(at - vec2(-0.3, 0.3)), 0.35));
    ALPHA = a;
}
