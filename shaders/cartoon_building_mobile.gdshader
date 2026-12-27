shader_type spatial;
// cartoon_building on a phone (#2159, Styles/StyleKit): the standalone headset's build (no discard, the lighter finish:
// flat windows, no traced recess, room or shutters). The full build's Mobile ubershader does not link on an Adreno
// 630's stock driver ("PSEUDOIMUL32 must not be seen here", too big for its compiler), nor does it with STANDALONE
// alone (the discard's portal and open-door loops kept): Godot's error about it, printed on a worker thread while a
// garbage collection stopped the world, hung the game for good.
#define NO_DISCARD
#define STANDALONE
#define STYLE_LIT
#define STYLE_CARTOON
#define STYLE_SHADE_NEUTRAL
#include "res://shaders/body/building.gdshaderinc"
