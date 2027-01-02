shader_type spatial;
// Flat two-tone skin and cloth of the "Seven Gates" close-ups (FilmHand.cs): a fixed light, so every scene shades them alike.
render_mode unshaded, shadows_disabled, cull_back;

uniform vec4 color : source_color = vec4(1.0);
uniform vec4 shade : source_color = vec4(0.82, 0.68, 0.68, 1.0);

void fragment() {
    vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
    float l = dot(n, normalize(vec3(-0.45, 0.75, 0.5)));
    ALBEDO = color.rgb * mix(shade.rgb, vec3(1.0), smoothstep(0.08, 0.12, l));
}
