# Pictures every tree of tools/trees from all round and three heights, for the impostors (#2734).
# Run by tools/trees/bake.sh with a window (a headless run draws nothing): writes raw_<tree>_<pass>.png,
# which pack.py makes the sheet of.
extends SceneTree
const S := 3                       # pictured this much larger, averaged down by pack.py
const W := 192
const H := 256
const NAMES := ["spruce", "larch", "arolla", "beech", "maple", "lime", "fruit", "shrub"]
const CARDS := ["spruce", "larch", "arolla", "beech", "maple", "lime", "shrub", "shrub"]   # an orchard tree bears the small leaves
const TIERS := [0.0872665, 0.6108652, 1.3089969]
const CODE := """
shader_type spatial;
render_mode unshaded, cull_disabled;
#include "%s"
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;
uniform int species; uniform int tree; uniform bool leaves; uniform bool shapes;
uniform vec3 right; uniform vec3 up; uniform vec3 toward; uniform vec4 cell; // centre and half size in clip space
varying vec3 n; varying vec3 tw; varying vec3 bw;
void vertex() {
	float e = asin(toward.y), wide = TREE_RADIUS[tree];
	vec2 span = vec2(wide, 0.5 * cos(e) + wide * sin(e)) * TREE_MARGIN;
	vec3 p = VERTEX * vec3(SPECIES_GIRTH[species], 1.0, SPECIES_GIRTH[species]) - vec3(0.0, 0.5, 0.0);
	n = NORMAL; tw = TANGENT; bw = BINORMAL;
	vec2 at = cell.xy + cell.zw * vec2(dot(p, right), dot(p, up)) / span;
	POSITION = vec4(at.x, -at.y, 0.5 + dot(p, toward) * 0.4, 1.0);
}
vec3 undo(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)); }
void fragment() {
	vec4 pic = texture(albedo_tex, UV); vec3 shape = texture(normal_tex, UV).rgb;
	// the same share of a card as body/tree_real.gdshaderinc keeps where its needles are finer than a pixel
	float h = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
	if (leaves && pic.a < 0.12 + 0.66 * h) { discard; }
	vec3 m = normalize(n); float sky = UV2.x * (leaves ? 1.0 : 0.4);   // a trunk stands in its crown's shadow
	if (leaves) {
		sky *= mix(0.55, 1.0, shape.b);
		vec2 relief = shape.xy * 2.0 - 1.0;
		m = normalize(m + (tw * relief.x + bw * relief.y) * 0.45);
	}
	vec3 v = vec3(dot(m, right), dot(m, up), dot(m, toward));
	if (v.z < 0.05) { v = normalize(vec3(v.xy, 0.05)); }
	ALBEDO = shapes ? undo(vec3(v.xy * 0.5 + 0.5, sky)) : pic.rgb * (leaves ? vec3(mix(0.74, 1.26, UV2.y)) : SPECIES_BARK[species]);
}
"""

func picture(path: String) -> Texture2D:
	var i := Image.load_from_file(path); i.generate_mipmaps(); return ImageTexture.create_from_image(i)

func meshes(n: Node) -> Array:
	var out := [n] if n is ImporterMeshInstance3D or n is MeshInstance3D else []
	for c in n.get_children(): out += meshes(c)
	return out

func _initialize() -> void: run.call_deferred()

func run() -> void:
	var a := OS.get_cmdline_user_args(); var root_dir := a[0]; var out := a[1]; var only := a.slice(2)
	var dir := root_dir + "/assets/realistic/trees/"; var shader := Shader.new()
	var inc := ShaderInclude.new(); inc.code = FileAccess.get_file_as_string(root_dir + "/shaders/body/tree_species.gdshaderinc")
	shader.code = CODE.replace("#include \"%s\"", inc.code)
	for sp in NAMES.size():
		if only.size() > 0 and not NAMES[sp] in only: continue
		var card := [picture(dir + "cards_%s.webp" % CARDS[sp]), picture(dir + "cards_%s_n.webp" % CARDS[sp])]
		var wood := "pine" if sp < 3 else "oak"
		var bark := [picture(dir + "bark_%s_color.jpg" % wood), picture(dir + "bark_%s_normal.jpg" % wood)]
		for v in 2:
			var doc := GLTFDocument.new(); var st := GLTFState.new()
			doc.append_from_file(dir + "%s_%d.glb" % [NAMES[sp], v + 1], st)
			var scene := doc.generate_scene(st); var got = meshes(scene)[0]
			var mesh: ArrayMesh = got.mesh.get_mesh() if got is ImporterMeshInstance3D else got.mesh
			for shapes in [false, true]:
				var vp := SubViewport.new(); vp.size = Vector2i(8 * W * S, 3 * H * S); vp.transparent_bg = true; vp.own_world_3d = true
				vp.render_target_update_mode = SubViewport.UPDATE_ALWAYS
				var cam := Camera3D.new(); cam.position = Vector3(0, 0, 5); vp.add_child(cam); root.add_child(vp); cam.make_current()
				for t in 3: for c in 8:
					var az := c / 8.0 * TAU; var e: float = TIERS[t]
					var toward := Vector3(sin(az) * cos(e), sin(e), cos(az) * cos(e)); var right := Vector3(cos(az), 0, -sin(az))
					var mi := MeshInstance3D.new(); mi.mesh = mesh; mi.custom_aabb = AABB(Vector3(-9, -9, -9), Vector3(18, 18, 18))
					for s in 2:
						var m := ShaderMaterial.new(); m.shader = shader
						var leaf := s == 1
						m.set_shader_parameter("albedo_tex", card[0] if leaf else bark[0]); m.set_shader_parameter("normal_tex", card[1] if leaf else bark[1])
						var values := {"species": sp, "tree": sp * 2 + v, "leaves": leaf, "shapes": shapes, "right": right, "up": toward.cross(right), "toward": toward,
							"cell": Vector4((c + 0.5) / 4.0 - 1.0, 1.0 - (t + 0.5) / 1.5, 1.0 / 8.0, 1.0 / 3.0)}
						for k in values: m.set_shader_parameter(k, values[k])
						mi.set_surface_override_material(s, m)
					vp.add_child(mi)
				for f in 4: await process_frame
				await RenderingServer.frame_post_draw
				var img := vp.get_texture().get_image()
				img.save_png("%s/raw_%d_%d.png" % [out, sp * 2 + v, int(shapes)])
				vp.queue_free(); await process_frame
			scene.free()
			print("[bake] ", NAMES[sp], " ", v + 1)
	print("RESULT PASS"); quit(0)
