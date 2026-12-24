// HumanMeshBuilder.Material as Godot generates it in Cartoon, for the vehicles that wore it until the realistic styles got a
// shader of their own (MaterialRole.VehiclePlain, #2733): the same pixels. No normal, no curve, as there.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_toon, specular_toon;

// uniforms, as Godot's: folded constants round differently at the Mobile renderer's half precision
uniform vec4 albedo : source_color = vec4(1.0);
uniform sampler2D texture_albedo : source_color, filter_linear_mipmap, repeat_enable, hint_default_white;
uniform float roughness = 0.9;
uniform float specular = 0.5;
uniform float metallic = 0.0;
uniform float rim = 0.35;
uniform float rim_tint = 0.6;

void fragment() {
    vec4 albedo_tex = texture(texture_albedo, UV);
    albedo_tex *= COLOR;
    ALBEDO = albedo.rgb * albedo_tex.rgb;
    METALLIC = metallic;
    SPECULAR = specular;
    ROUGHNESS = roughness;
    RIM = rim;
    RIM_TINT = rim_tint;
}
