shader_type spatial;
// cartoon_building on a phone (#2159, Styles/StyleKit): the standalone headset's lighter finish (flat windows, no
// traced recess, room or shutters), keeping its discard. The full build's Mobile ubershader does not link on an
// Adreno 630's stock driver ("PSEUDOIMUL32 must not be seen here", too big for its compiler), and Godot's error about
// it, printed on a worker thread while a garbage collection stopped the world, hung the game for good.
#define STANDALONE
#define STYLE_LIT
#define STYLE_CARTOON
#include "res://shaders/body/building.gdshaderinc"
