shader_type spatial;
// The Seven Gates film: a dressed figure burning away like paper (FilmFigure.BurnsAt). The cartoon figure's own shader,
// with the burn of the include switched on; both faces drawn, so the inside of a hole glows.
render_mode diffuse_toon, specular_toon, cull_disabled, depth_draw_opaque;
#define STYLE_CARTOON
#define FILM_BURN
#include "res://shaders/body/avatar.gdshaderinc"
