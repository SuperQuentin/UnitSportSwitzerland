shader_type spatial;
// Handwriting appearing along the pen's way (LedgerPage.cs): UV.x is the length of pen travel at that point.
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

uniform float drawn = 0.0;
uniform vec3 ink : source_color = vec3(0.09, 0.12, 0.34);

void fragment() {
    if (UV.x > drawn) discard;
    ALBEDO = ink;
}
