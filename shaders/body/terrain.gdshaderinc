// Terrain body, shared by every style's terrain wrapper (ps1_terrain) and the far horizon's
// material. Each wrapper is shader_type, render_mode, its defines, then this include.

#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/retro.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"
#include "res://shaders/world_origin.gdshaderinc"
#include "res://shaders/body/piste_snow.gdshaderinc"
#include "res://shaders/common/globe_light.gdshaderinc"

// PS1-style terrain: clip-space vertex snapping, flat shading from screen derivatives,
// altitude/slope palette bands, quantized sun, Bayer-dithered posterization, distance fog.

uniform float light_levels = 5.0;
uniform float fog_start = 3500.0;
uniform float fog_end = 8000.0;
uniform vec3 fog_color : source_color = vec3(0.72, 0.78, 0.86);
uniform vec3 bay_color : source_color = vec3(0.82, 0.81, 0.76);
uniform float bay_width = 2.5;    // Swiss standard bay is 2.5 m x 5.0 m
uniform float bay_depth = 5.0;
uniform float vine_row_spacing = 2.0;  // typical Valais row spacing
uniform vec3 vine_color : source_color = vec3(0.22, 0.32, 0.15);
uniform float mow_stripe = 6.0;
// The far-horizon material only: one texel per km tile, 1 where a real streamed tile is on
// screen, so the 100 m lattice is dropped exactly there and nowhere else - never through a
// tunnel floor or a carved portal, and never leaving a hole where a tile has not arrived yet.
// Off by default, so tile materials never pay for it.
uniform bool use_cover = false;
uniform sampler2D detail_cover : filter_nearest, repeat_disable;
uniform vec2 cover_origin = vec2(0.0);   // world XZ of the texture's NW corner
uniform vec2 cover_extent = vec2(1.0);   // world metres the texture spans
// the texture's east and south in world XZ (#1430 H3: an anchor frame turns the world against the grid)
uniform vec4 cover_axes = vec4(1.0, 0.0, 0.0, 1.0);

// a world XZ point in the coverage texture's 0..1 square
vec2 cover_uv(vec2 xz) {
    vec2 d = xz - cover_origin;
    return vec2(dot(d, cover_axes.xy), dot(d, cover_axes.zw)) / cover_extent;
}

// The globe from high up (#1430 H4, World/Globe/Globe.cs): the generated fill (no real data under it)
// gives way to the globe from 50 km, every flat tile from 150 km (world_fill_hide, world_flat_hide,
// 0..1), dissolved by a dither; with NO_DISCARD (a standalone headset) a vertex past half sinks out of
// sight instead, as the horizon goes under the real tiles there. The real tiles' mask is one R8 texel
// a km tile, as cover_uv's.
global uniform float world_fill_hide;
global uniform float world_flat_hide;
global uniform sampler2D world_real_mask : filter_nearest, repeat_disable;
global uniform vec2 world_real_origin;
global uniform vec2 world_real_extent;
global uniform vec4 world_real_axes;
// the flat world's own edge, dissolved into the globe beneath while the globe is drawn (#1528: from above, the
// tiles' square stood out as a patch): its centre (world x, z), the tiles' half side (Chebyshev from the
// anchor's tile, as they load) and the horizon blocks' radius, metres; world_flat_edge_on 0..1 by height
global uniform vec4 world_flat_edge;
global uniform float world_flat_edge_on;
// which edge this material dissolves at: 0 none, 1 the tiles' square, 2 the horizon blocks' circle
uniform int flat_edge = 0;
// off for the earth world's leaves (#1634): they are the globe's own last level and never give way to it (the
// globe sets world_fill_hide to 1 there, and the real-tile mask is the flat world's)
uniform bool gives_way = true;
const float FLAT_EDGE_FADE = 4000.0;
// on for the earth world's globe tiles below 20 km (#1656): their vertices morph into the parent level's shape
uniform bool globe_morph = false;
#include "res://shaders/common/geomorph.gdshaderinc"

// how far a world XZ point has given way, 0..1
float flat_hide(vec2 xz) {
    if (!gives_way) {
        return 0.0;
    }
    float hide = world_flat_hide;
    if (flat_edge != 0 && world_flat_edge_on > 0.0) {
        vec2 d = abs(xz - world_flat_edge.xy);
        float r = flat_edge == 1 ? max(d.x, d.y) : length(d);
        float edge = flat_edge == 1 ? world_flat_edge.z : world_flat_edge.w;
        hide = max(hide, smoothstep(edge - FLAT_EDGE_FADE, edge, r) * world_flat_edge_on);
    }
    if (world_fill_hide > 0.0) {
        vec2 d = xz - world_real_origin;
        vec2 uv = vec2(dot(d, world_real_axes.xy), dot(d, world_real_axes.zw)) / world_real_extent;
        bool real = uv == clamp(uv, vec2(0.0), vec2(1.0)) && textureLod(world_real_mask, uv, 0.0).r > 0.5;
        if (!real) hide = max(hide, world_fill_hide);
    }
    return hide;
}

bool flat_hidden(vec2 xz, vec2 frag) {
    float hide = flat_hide(xz);
    return hide > 0.0 && hide >= fract(52.9829189 * fract(dot(frag, vec2(0.06711056, 0.00583715))));
}


#ifdef STYLE_REAL
// CC0 ground sets (assets/realistic/textures, Styles/StyleKit), picked by land cover
uniform sampler2D tex_grass : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tex_forest : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tex_gravel : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tex_rock : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tex_snow : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D nrm_grass : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D nrm_forest : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D nrm_gravel : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float tex_scale = 4.0;          // metres per repeat, near
uniform float tex_color_weight = 0.35;  // how much of the texture's own colour shows
// SWISSIMAGE (Terrain/PhotoLayer): one layer per tile near the camera, the tile's own layer in
// photo_slot (-1: none). Blended in with distance and with height over the ground, so walkers
// see the cover textures and pilots the real patchwork of fields.
uniform bool use_photos = false;
uniform sampler2DArray photos : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
instance uniform int photo_slot = -1;
uniform float photo_near = 120.0;
uniform float photo_far = 700.0;
uniform float photo_max = 0.9;
varying vec2 tile_uv;
#endif

varying vec3 world_pos;
// the tile's own frame (NW corner, x east, z south, y altitude): the ski slopes' map is in it
varying vec3 local_vertex;
// the mesh's normal, smoothed over a few metres (TerrainMeshBuilder.SmoothNormal), world space
varying vec3 smooth_n;
// The mesh's cell, metres (#1987): a flat tile's vertex spacing (ChunkNode.SetMesh, its stride), a globe patch's drawn
// cell (Globe.DrawnCellM), an earth leaf's lattice (~1.2 m, the default).
instance uniform float facet_m = 1.0;
// The vertex colour (cover, pattern code) and the smoothed normal, constant over a triangle (#1987). Under MSAA a pixel
// whose centre lies outside a triangle that covers one of its samples still shades that triangle at its centre, the
// varyings extrapolated past the triangle's corners: across a triangle smaller than a pixel by as many times as the
// centre lies away, so the vertices' few percent of colour jitter came out white, black or blue, and the pattern code a
// random pattern (vines, bays). That was the speckled band along the horizon at 2x MSAA, the same in every frame the
// eye stood still and shimmering as it moved. Where a triangle is smaller than a pixel these are what the pixel shows.
varying flat vec4 flat_colour;
varying flat vec3 flat_smooth_n;
#if defined(STANDALONE) && defined(STYLE_CARTOON)
#define VERTEX_FINISH
// a standalone headset (#1112): the ground's colour finished per vertex (rock, grade, paint), not per
// pixel; the paint's patches are 38 m wide and the vertices 4 m apart, and a Quest 2 has a few
// million pixels a frame to shade against a hundred thousand vertices
varying vec3 v_col;
varying flat vec3 v_col_flat;
#endif

void vertex() {
    if (globe_morph) VERTEX = globe_geomorph(VERTEX, CUSTOM0, MODELVIEW_MATRIX);
    PATTERN_VERTEX
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
#ifdef NO_DISCARD
    // a standalone headset (#1112): no discard anywhere in the terrain, which turned a Quest's early
    // depth rejection off for every draw after it. The horizon goes under the real tiles instead:
    // a lattice vertex whose four neighbouring tiles are all covered sinks out of sight
    if (use_cover) {
        float covered = 1.0;
        for (int i = 0; i < 4; i++) {
            vec2 probe = world_pos.xz + vec2(i < 2 ? -1.0 : 1.0, (i & 1) == 0 ? -1.0 : 1.0);
            vec2 uv = cover_uv(probe);
            covered *= (uv == clamp(uv, vec2(0.0), vec2(1.0)) && textureLod(detail_cover, uv, 0.0).r > 0.5) ? 1.0 : 0.0;
        }
        VERTEX.y -= covered * 400.0;
        world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    }
    // the flat world giving way to the globe: past half, out of sight under it
    if (flat_hide(world_pos.xz) > 0.5) {
        VERTEX.y -= 20000.0;
        world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    }
#endif
    local_vertex = VERTEX;
    smooth_n = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
    flat_colour = COLOR;
    flat_smooth_n = smooth_n;
#ifdef STYLE_REAL
    // a tile's mesh runs from its NW corner, x east and z south, 1000 m each: the photo's frame
    tile_uv = clamp(VERTEX.xz / 1000.0, vec2(0.0), vec2(1.0));
#endif
#ifdef VERTEX_FINISH
    {
        vec3 c = style_lake(COLOR.rgb, length((MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz));
        float vertex_rock = smoothstep(0.62, 0.38, normalize(smooth_n).y);
        c = mix(c, vec3(0.30, 0.28, 0.26), vertex_rock * 0.75);
        c = style_grade(c);
        c *= mix(0.9, 1.1, style_paint_noise(pattern_xz(world_pos) / 38.0) * 0.6 + 0.2);
        v_col = c;
        v_col_flat = c;
    }
#endif
    POSITION = retro_snap(CURVED_CLIP(PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos));
}


void fragment() {
#ifndef NO_DISCARD
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    if (use_cover) {
        vec2 uv = cover_uv(world_pos.xz);
        if (uv == clamp(uv, vec2(0.0), vec2(1.0)) && texture(detail_cover, uv).r > 0.5) {
            discard;
        }
    }
    if (flat_hidden(world_pos.xz, FRAGCOORD.xy)) {
        discard;
    }
#endif
    // how many cells a pixel spans along its longer footprint (#1987)
    float cells = max(length(dFdx(world_pos)), length(dFdy(world_pos))) / max(facet_m, 0.5);
    // past a quarter of a facet a pixel, the varyings that MSAA would extrapolate are read flat
    float sub_pixel = smoothstep(0.25, 0.5, cells);
    vec4 colour = mix(COLOR, flat_colour, sub_pixel);
    vec3 smooth_normal = mix(smooth_n, flat_smooth_n, sub_pixel);
    vec3 n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    if (n.y < 0.0) {
        n = -n;
    }
    // Steep ground is lit by the smoothed normal (#883): a cliff's 1-2 m facets tilt with the
    // height data's noise, and lit one by one they read as vertical stripes, not as a wall.
    // Gentle ground keeps its facets.
#ifndef STANDALONE
    vec3 sn = normalize(smooth_normal);
    n = normalize(mix(n, sn, smoothstep(0.8, 0.55, sn.y)));
#endif
    // a globe tile's skirt (UV2.x 1 on its dropped rim, World/Globe/Globe.cs Build, #2222): a crack guard, lit as the
    // ground it hangs from. Lit by its own vertical facet it read as rock, a dashed grey line where the near leaves'
    // edge dips under the globe's coarser one
    if (UV2.x > 0.0) {
        n = normalize(smooth_normal);
    }

#ifdef VERTEX_FINISH
    vec3 col = mix(v_col, v_col_flat, sub_pixel);
#elif defined(STYLE_CARTOON)
    vec3 col = style_lake(colour.rgb, length(VERTEX));
#else
    vec3 col = colour.rgb;
#endif

    // Surface patterns. COLOR.a carries a pattern code in quarter steps (CoverPalette /
    // SurfacePattern). All of them run on world axes rather than the feature's true
    // orientation, which TLM does not record — and which cannot be recovered from the
    // screen-space normal without turning to confetti. Each fades out before it aliases,
    // the same way the road markings do.
    int pattern = int(colour.a * 4.0 + 0.5);
#ifdef STANDALONE
    // a standalone headset (#1112): no surface patterns, a few pixels at its resolution
    pattern = 0;
#endif
    if (pattern > 0) {
        float detail = max(fwidth(world_pos.x), fwidth(world_pos.z));
        vec2 ground = pattern_xz(world_pos);

        if (pattern == 1) {                       // parking bays
            float legible = clamp(1.0 - detail / 0.6, 0.0, 1.0);
            if (legible > 0.0) {
                vec2 cell = vec2(ground.x / bay_width, ground.y / bay_depth);
                vec2 f = abs(fract(cell) - 0.5);
                // paint the bay divider lines, leaving the aisle ends open
                float line = max(step(0.46, f.x), step(0.47, f.y) * step(0.25, f.x));
                col = mix(col, bay_color, line * legible * 0.85);
            }
        } else if (pattern == 2) {                // vine rows
            float legible = clamp(1.0 - detail / 0.5, 0.0, 1.0);
            if (legible > 0.0) {
                float f = abs(fract(ground.x / vine_row_spacing) - 0.5);
                col = mix(col, vine_color, smoothstep(0.20, 0.42, f) * legible * 0.75);
            }
        } else if (pattern == 3) {                // mown stripes on turf
            float legible = clamp(1.0 - detail / 1.5, 0.0, 1.0);
            float band = step(0.5, fract(ground.y / mow_stripe));
            col *= mix(1.0, mix(0.92, 1.08, band), legible);
        }
    }

    // a running occasion's snow lies on whatever faces up; the rock test below still bares cliffs
#ifndef LITE_NO_OCCASION
    col = occasion_snow(col, n, 1.0);
#endif

    // steep faces read as bare rock whatever the mapped cover says
    float rockiness = smoothstep(0.62, 0.38, n.y);
#ifdef STYLE_REAL
    {
        // the cover family from the baked colour (CoverPalette): grey = rock, scree and paved;
        // dark green = forest floor; very bright = snow; anything else = grass. Farmland and
        // vineyards are only faintly green (0.02-0.04), so grey starts below that.
        vec3 srgb = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
        float green = srgb.g - max(srgb.r, srgb.b);
        float luma = dot(srgb, vec3(0.333));
        float w_snow = smoothstep(0.72, 0.80, luma);
        float w_grey = (1.0 - smoothstep(-0.01, 0.015, green)) * (1.0 - w_snow);
        float w_forest = smoothstep(0.08, 0.12, green) * (1.0 - smoothstep(0.26, 0.32, luma));
        float w_grass = max(0.0, 1.0 - w_grey - w_forest - w_snow);
        vec2 ground = pattern_xz(world_pos);
        vec2 uv = ground / tex_scale;
        // a second, coarser scale breaks the tiling as the ground recedes
        float near = 1.0 - smoothstep(60.0, 900.0, length(VERTEX));
        vec2 uv_far = ground / (tex_scale * 7.3);
        vec3 grass = mix(style_tinted(tex_grass, uv_far, col, tex_color_weight),
                         style_tinted(tex_grass, uv, col, tex_color_weight), near);
        vec3 forest = style_tinted(tex_forest, uv, col, tex_color_weight * 0.5);
        vec3 grey = style_tinted(tex_gravel, uv, col, 0.1) * 0.85;
        vec3 snow = style_tinted(tex_snow, uv, col, 0.6);
        col = grass * w_grass + forest * w_forest + grey * w_grey + snow * w_snow;
        // up close, the ground's relief from its normal maps
        if (near > 0.0) {
            vec3 nn = style_ground_normal(n, nrm_grass, uv, 0.6) * w_grass
                    + style_ground_normal(n, nrm_forest, uv, 0.6) * w_forest
                    + style_ground_normal(n, nrm_gravel, uv, 0.6) * (w_grey + w_snow);
            n = normalize(mix(n, nn, near * (1.0 - rockiness)));
        }
        // cliffs: rock, triplanar so it does not smear down the face
        if (rockiness > 0.01) {
            vec3 bw = pow(abs(n), vec3(4.0));
            bw /= bw.x + bw.y + bw.z;
            float rs = tex_scale * 2.0;
            vec3 rock = texture(tex_rock, vec2(ground.y, world_pos.y) / rs).rgb * bw.x
                      + texture(tex_rock, ground / rs).rgb * bw.y
                      + texture(tex_rock, vec2(ground.x, world_pos.y) / rs).rgb * bw.z;
            col = mix(col, rock * 0.9, rockiness);
        }
        if (use_photos && photo_slot >= 0) {
            // the photo carries its own sun and shade: kept out of cliffs, where the rock is
            // better, and lit on top like any albedo
            float over = CAMERA_POSITION_WORLD.y - world_pos.y;
            float t = max(smoothstep(photo_near, photo_far, length(VERTEX)), smoothstep(40.0, 250.0, over));
            vec3 photo = texture(photos, vec3(tile_uv, float(photo_slot))).rgb * 1.1;
            col = mix(col, photo, t * photo_max * (1.0 - rockiness * 0.7));
        }
    }
#else
#ifndef VERTEX_FINISH
    col = mix(col, vec3(0.30, 0.28, 0.26), rockiness * 0.75);
#endif
#endif

    // ski slopes (#887): their snow, by the hour's state, over whatever the cover was
#ifdef STYLE_REAL
    float rough = 0.92;
#else
    float rough = 1.0;
#endif
    col = piste_snow(col, local_vertex.xz, local_vertex.y, n, normalize(world_sun_dir), rough);

#ifdef STYLE_LIT
    // valley mist of a running occasion; a no-op on an ordinary day
#ifndef LITE_NO_OCCASION
    col = occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX));
#endif
#if !defined(LITE_NO_PAINT) && !defined(VERTEX_FINISH)
    col = style_grade(col);
#endif
#if defined(STYLE_CARTOON) && !defined(LITE_NO_PAINT) && !defined(VERTEX_FINISH)
    // big painted patches of lighter and darker ground
    vec2 paint_xz = pattern_xz(world_pos);
#ifdef STANDALONE
    // (only the big patches: the 9 m ones are a few pixels on a headset's display)
    col *= mix(0.9, 1.1, style_paint_noise(paint_xz / 38.0) * 0.6 + 0.2);
#else
    col *= mix(0.9, 1.1, style_paint_noise(paint_xz / 38.0) * 0.6 + style_paint_noise(paint_xz / 9.0) * 0.4);
#endif
#endif
#ifndef LITE_NO_EMISSION
    vec3 glow = col * door_light(world_pos, n);
    // the earth world's globe from 15 km (#1802, common/globe_light): the style's light gives way to the
    // true sun's, so the ground meets globe.gdshader at 20 km as it draws itself; 0 everywhere else
    // (a LITE variant, a standalone headset's, keeps the style's light: it writes no emission)
    if (world_globe_band > 0.0) {
        glow = mix(glow, globe_lit(col, n), world_globe_band);
        col *= 1.0 - world_globe_band;
    }
    EMISSION = glow;
#endif
    ALBEDO = col;
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = rough;
#else
    float ndl = clamp(dot(n, normalize(world_sun_dir)), 0.0, 1.0);
    // cliffs get a harder light ramp so faceting reads as rock rather than soft ground
    float levels = mix(light_levels, 3.0, rockiness);
    float light = retro_steps(ndl, levels) * mix(0.55, 0.75, rockiness) + mix(0.45, 0.25, rockiness);
    col *= light;

    col *= world_tint + door_light(world_pos, n);
    // valley mist of a running occasion; a no-op on an ordinary day
    col = occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX));
    col = retro_posterize(col, FRAGCOORD.xy);

    float fog = smoothstep(fog_start, fog_end, length(VERTEX));
    ALBEDO = mix(col, world_sky, fog);
#endif
}
