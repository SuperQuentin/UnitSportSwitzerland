shader_type spatial;
// What the slash breaks into (StrikeSlash.cs), on the unit arc.
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float since = 0.0;   // seconds since it broke
uniform float life = 0.8;
uniform float from_angle = 3.5;
uniform float to_angle = -0.4;
uniform float line_radius = 0.9;

varying float tone;

void vertex() {
    float i = float(INSTANCE_ID);
    float u = (i + hash1(i)) / 90.0;
    float ang = mix(from_angle, to_angle, u);
    vec3 out_dir = vec3(cos(ang), sin(ang), 0.0);
    vec3 tang = vec3(-sin(ang), cos(ang), 0.0);
    float k = since / life;
    float size = (0.02 + 0.06 * pow(hash1(i + 1.0), 2.0)) * max(1.0 - k * k, 0.0);
    vec3 fly = out_dir * (hash1(i + 2.0) - 0.35) * 0.5 + tang * (hash1(i + 3.0) - 0.5) * 0.3 + vec3(0.0, 0.0, (hash1(i + 4.0) - 0.5) * 0.25);
    vec3 centre = out_dir * line_radius + fly * (1.0 - exp(-since * 3.0)) - vec3(0.0, since * since * 0.22, 0.0);
    vec3 axis = normalize(vec3(hash1(i + 5.0) - 0.5, hash1(i + 6.0) - 0.5, hash1(i + 7.0)));
    vec3 v = VERTEX * size;
    // long along the line as it breaks, tumbling after
    v = mat3(tang, out_dir, vec3(0.0, 0.0, 1.0)) * (v * vec3(2.4, 0.6, 1.0));
    VERTEX = spin(axis, since * (3.0 + 6.0 * hash1(i + 8.0))) * v + centre;
    tone = hash1(i + 9.0);
}

void fragment() {
    ALBEDO = tone < 0.4 ? WHITE : (tone < 0.8 ? BLOOD * 1.2 : DARK);
}
