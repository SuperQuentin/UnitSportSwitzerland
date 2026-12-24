// HumanMeshBuilder.Material as Godot generates it in Cartoon, for the vehicles that wore it until the realistic styles got a
// shader of their own (MaterialRole.VehiclePlain, #2733): the same pixels. No normal, no curve, as there.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_toon, specular_toon;

void fragment() {
    ALBEDO = COLOR.rgb;
    ROUGHNESS = 0.9;
    RIM = 0.35;
    RIM_TINT = 0.6;
}
