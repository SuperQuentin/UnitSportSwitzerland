# Builds the realistic styles' texture pack (#3299, docs/notes/styles/realistic-pack.md), from an imported project:
#   godot --headless --path . -s tools/realistic_pack.gd -- <out.zip>
# The sets' .import files and their s3tc textures, at their res:// paths, so mounting the zip gives a desktop export
# what it left out. Run by tools/release.sh.
extends SceneTree

const DIR := "res://assets/realistic/materials"

func _init() -> void:
	var zip := ZIPPacker.new()
	var out: String = OS.get_cmdline_user_args()[0]
	if zip.open(out) != OK:
		_fail("cannot write " + out)
		return
	var sets := 0
	for name in DirAccess.get_files_at(DIR):
		if not name.ends_with(".import"):
			continue
		var remap := ConfigFile.new()
		if remap.load(DIR + "/" + name) != OK:
			_fail("cannot read " + name)
			return
		for path in [DIR + "/" + name, remap.get_value("remap", "path.s3tc", "")]:
			var bytes := FileAccess.get_file_as_bytes(path)
			if bytes.is_empty():
				_fail("no s3tc texture for " + name + " (import the project first)")
				return
			zip.start_file(path.trim_prefix("res://"))
			zip.write_file(bytes)
			zip.close_file()
		sets += 1
	zip.close()
	print("[pack] ", sets, " textures in ", out)
	quit(0 if sets > 0 else 1)

func _fail(why: String) -> void:
	push_error("[pack] " + why)
	quit(1)
