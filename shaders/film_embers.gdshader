shader_type spatial;
// Burning paper off the horde (Horde.cs): each scrap rises from its own start (custom x) and is gone 1.4 s later.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;

varying vec3 tint;

void vertex() {
    float age = t - INSTANCE_CUSTOM.x;
    float life = 0.8 + 0.6 * INSTANCE_CUSTOM.y;
    float alive = step(0.0, age) * step(age, life);
    vec3 axis = normalize(vec3(INSTANCE_CUSTOM.y - 0.5, INSTANCE_CUSTOM.z - 0.5, INSTANCE_CUSTOM.w - 0.5) + 0.001);
    VERTEX = spin(axis, age * 9.0 + INSTANCE_CUSTOM.w * 6.0) * VERTEX * alive * (1.0 - 0.6 * age / life);
    VERTEX += vec3((INSTANCE_CUSTOM.z - 0.5) * 2.2 * age, (1.2 + 2.0 * INSTANCE_CUSTOM.w) * age, (INSTANCE_CUSTOM.y - 0.2) * 1.4 * age);
    float heat = 1.0 - age / life;
    tint = heat > 0.65 ? vec3(1.0, 0.75, 0.25) : (heat > 0.3 ? vec3(1.0, 0.16, 0.02) : DARK);
}

void fragment() {
    ALBEDO = tint;
}
