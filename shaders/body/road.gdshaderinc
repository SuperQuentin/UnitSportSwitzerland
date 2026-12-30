// Road body, shared by every style's road wrapper (ps1_road). Each wrapper is shader_type,
// render_mode, its defines, then this include.

#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/retro.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"
#include "res://shaders/world_origin.gdshaderinc"
#include "res://shaders/body/piste_snow.gdshaderinc"

// Roads share the terrain's PS1 treatment (vertex snap, dither, fog) and take their base
// colour from baked vertex colours, so one material covers every road class in a tile.
//
// Lane markings are NOT in swissTLM3D — Switzerland publishes no marking dataset — so
// they are inferred at build time from width class, surface and whether the carriageway
// is direction-separated, then drawn here from the baked facade coordinates:
//   uv  = (metres along the line, lateral position across it in [-1,1])
//   uv2 = (style id, unused)
// A v3 tile (network stage) carries its markings as paint geometry instead (#116): style 6, a
// second surface, colour from the vertex, uv = (along, lateral across the line in [-1,1]).
// Style 7: a prop in the road mesh that keeps its own colour, no asphalt over it (traffic-light
// poles and housings, #759). Style 8: the same, on a plate whose back face is black (a signal
// head's white plate: one face instead of two). Style 9: a motorway tube's surfaces and fittings (#2193), their own
// colour, no asphalt or snow over them. uv2.y, any style: light of the surface's own (a tube's lights on its walls,
// its carriageway, its lamps): such a surface takes no sun or sky, emission = colour x uv2.y, by day and night;
// 0 everywhere else.
// Ground detail (#2276, StreetGround): style 10 paving stones (squares, an old town's sidewalks), 11 setts (an old town's
// narrow streets), both on world axes; 12 a manhole cover, 13 a drain grate, each on its own small quad (uv -1..1 across
// it, StreetFittings), pulled toward the eye as paint is and gone once a few pixels small.

uniform float fog_start = 3500.0;
uniform float fog_end = 8000.0;
uniform vec3 fog_color : source_color = vec3(0.72, 0.78, 0.86);
uniform vec3 marking_color : source_color = vec3(0.88, 0.87, 0.82);
uniform vec3 sleeper_color : source_color = vec3(0.26, 0.21, 0.16);
uniform vec3 sett_color : source_color = vec3(0.50, 0.48, 0.45);
uniform vec3 paving_color : source_color = vec3(0.66, 0.63, 0.58);
uniform vec3 joint_color : source_color = vec3(0.30, 0.29, 0.28);
// Paint is pulled this fraction of its distance toward the camera, so it wins the depth test
// over the carriageway it lies on at any range, snapped vertices and all.
uniform float paint_depth_bias = 0.002;
// The whole road mesh (ribbons, sidewalks, rails) is pulled this fraction of its distance toward
// the eye: with roads at the ground (#119) the decimated terrain of the stride-2/4 rings lies in
// the road's plane beside it, and only a bias that grows with distance wins that depth test.
uniform float road_depth_bias = 0.0004;   // and far_lift_*: SignalLamps mirrors them for the lenses (#759)
// Past the rings whose terrain is blended under the roads (stride <= 4), roads are still drawn on
// coarse terrain that was never cut for them, and a road at the ground would sink into it. Past
// far_lift_start the whole road mesh is pulled this many metres per metre toward the eye, up to
// far_lift_max: it wins the depth test against the ground it lies on.
uniform float far_lift_start = 800.0;
uniform float far_lift_rate = 0.001;
uniform float far_lift_max = 2.0;

#ifdef STYLE_REAL
#include "res://shaders/body/road_real.gdshaderinc"
#endif

global uniform float world_lifts_near;
varying vec2 surf;   // along, lateral
varying float style;
varying float glow_in;   // uv2.y: the surface's own light (#2193)
varying vec3 world_pos;
// the tile's own frame, as the terrain's: where the ski slopes' map is (#887)
varying vec3 local_vertex;
// the ground's normal under what lies on it (#2674, RoadMeshBuilder.GroundNormals), in the world; zero where the
// mesh says to light the facet (its normal points down) or has no normals
varying vec3 ground_n;

void vertex() {
    PATTERN_VERTEX
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
#ifdef REAL_BESIDE
    real_beside = vec2(COLOR.a, world_pos.y);   // the ground beside an unpaved path (body/path_real)
#endif
    local_vertex = VERTEX;
    surf = UV;
    style = UV2.x;
    glow_in = UV2.y;
    ground_n = NORMAL.y > 0.2 ? (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz : vec3(0.0);
    // the Earth's drop first (#187), then the lift toward the eye from where it is drawn
    vec4 view = CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos);
    float dist = length(view.xyz);
    float lift = clamp((dist - far_lift_start) * far_lift_rate, 0.0, far_lift_max);
    view.xyz *= 1.0 - lift / max(dist, 1.0) - road_depth_bias;
    int vs = int(UV2.x + 0.5);
    if (vs == 6 || vs == 12 || vs == 13) {
        view.xyz *= 1.0 - paint_depth_bias;   // toward the eye: same pixel, nearer depth
    }
    POSITION = retro_snap(PROJECTION_MATRIX * view);
}

void fragment() {
#ifndef NO_DISCARD
    // a lift's baked cable and pylons (#3383): nearer, World/Ropeways/LiftWorks draws the real ones
    if (style > 13.5 && style < 14.5 && distance(world_pos, CAMERA_POSITION_WORLD) < world_lifts_near) {
        discard;
    }
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
#endif
    vec3 col = COLOR.rgb;
#ifdef STYLE_REAL
    // MSAA reads a varying outside a triangle seen edge on (a road a km off): any number, and an infinite one glows as a white disc
    col = clamp(col, vec3(0.0), vec3(1.0));
#endif
    int s = int(style + 0.5);
    if (s == 8 && !FRONT_FACING) {
        col = vec3(0.006, 0.006, 0.007);   // RAL 9017, linear: the plate's back
    }
#ifdef STYLE_REAL
    // the material by kind; props and a tube's surfaces (7, 8, 9) keep their own colour, paint (6) is worn over the
    // asphalt's grain
    vec3 rs_n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    rs_n = dot(rs_n, CAMERA_POSITION_WORLD - world_pos) < 0.0 ? -rs_n : rs_n;
    bool rs_up_face = abs(rs_n.y) > 0.5;
    vec2 rs_plan = pattern_xz(world_pos);
    vec2 rs_p = rs_up_face ? vec2(rs_plan.x, -rs_plan.y) : vec2(rs_plan.x + rs_plan.y, world_pos.y);
    RealSurf rs = real_surf(rs_p, vec2(0.0));
    float rs_rate = real_per_metre(rs.dx, rs.dy, vec2(dFdx(surf.y), dFdy(surf.y)));
    float rs_width = rs_rate > 0.02 ? 2.0 / rs_rate : 0.0;
    vec2 rs_x = pattern_turn(vec2(1.0, 0.0)), rs_z = pattern_turn(vec2(0.0, -1.0));
    vec3 rs_along = rs_up_face ? normalize((MODEL_MATRIX * vec4(rs_x.x, 0.0, rs_x.y, 0.0)).xyz) : normalize(vec3(-rs_n.z, 0.0, rs_n.x) + 1e-5);
    vec3 rs_up = rs_up_face ? normalize((MODEL_MATRIX * vec4(rs_z.x, 0.0, rs_z.y, 0.0)).xyz) : vec3(0.0, 1.0, 0.0);
    float rs_metal = 0.0;
    float rs_worn = 1.0;
    if (s == 6) {
        vec3 under = real_lay_even(T_ASPHALT, rs_p, 2.3, vec3(0.115, 0.113, 0.107), 0.12, 0.5, 1.0, 4.5, rs);
        rs_worn = real_paint(rs_p, surf.y, rs.ao);
        col = mix(under, col * (col.b < col.r * 0.5 ? vec3(0.72, 0.60, 0.95) : vec3(0.76, 0.75, 0.72)), rs_worn);
        rs.rough = mix(0.85, 0.55, rs_worn);
    } else if (s < 7 || s == 10 || s == 11) {
        col = real_street(s, col, rs_p, surf, rs_width, rs_up_face, rs);
        if (s > 0 && s < 4) rs_worn = real_paint(rs_p, 0.0, rs.ao);
    } else if (s == 12 || s == 13) {
        rs.rough = 0.45;
        rs_metal = 0.7;
    }
#endif
    float along = surf.x;
    float lat = surf.y;

    // Fade fine detail out before it drops below a pixel, otherwise it aliases badly at
    // the reduced internal render resolution.
    float detail = fwidth(lat);
    float legible = clamp(1.0 - detail / 0.5, 0.0, 1.0);

    if (s == 6) {
        // Paint: a line under ~1.5 px dissolves (ordered dither) into the road under it instead
        // of aliasing into broken dots. Triangle paint has a constant lat, so it always draws.
        // Anti-aliasing, not the PS1 finish: it keeps the dither in every style.
        float px = 2.0 / max(fwidth(lat), 1e-4);
#ifndef NO_DISCARD
        if (clamp(px - 0.5, 0.0, 1.0) < bayer4(FRAGCOORD.xy) + 0.5 / 16.0) {
            discard;
        }
#endif
    } else if (s == 10 || s == 11) {
        // paving stones (0.6 x 0.4 m slabs) or setts (0.2 m stones in courses), half a stone along each course,
        // each a shade of its own; the joints fade before they alias
        vec2 g = pattern_xz(world_pos);
        vec2 size = s == 10 ? vec2(0.6, 0.4) : vec2(0.2, 0.2);
        vec2 q = g / size;
        q.x += 0.5 * floor(q.y);
        vec2 cell = floor(q);
        vec2 f = fract(q);
        float jw = s == 10 ? 0.04 : 0.09;   // joint, of a stone
        vec2 fw = fwidth(q);
        float seen = clamp(1.0 - max(fw.x, fw.y) / 0.35, 0.0, 1.0);
        float joint = (1.0 - smoothstep(jw, jw + fw.x, min(f.x, 1.0 - f.x)) * smoothstep(jw, jw + fw.y, min(f.y, 1.0 - f.y)));
        float shade = fract(sin(dot(cell, vec2(12.9898, 78.233))) * 43758.5453);
        vec3 stone = (s == 10 ? paving_color : sett_color) * (0.9 + 0.2 * shade);
#ifndef STYLE_REAL
        col = mix(col, stone, 0.85);
        col = mix(col, joint_color, joint * seen * 0.7);
#endif
    } else if (s == 12 || s == 13) {
        // a cover (a round lid, a rim, a raised grid) or a grate (a frame round slots across the gutter); gone when small
        float px = 2.0 / max(max(fwidth(surf.x), fwidth(surf.y)), 1e-4);
#ifndef NO_DISCARD
        if (px < 6.0 || (s == 12 && length(surf) > 1.0)) {
            discard;
        }
#endif
        if (s == 12) {
            float r = length(surf);
            vec2 grid = fract(surf * 3.5);
            bool boss = r < 0.82 && min(grid.x, grid.y) > 0.55;
            col = r > 0.86 ? col * 1.25 : boss ? col * 1.35 : col;
        } else {
            bool frame = abs(surf.x) > 0.84 || abs(surf.y) > 0.78;
            bool slot = !frame && fract((surf.x + 1.0) * 3.5) > 0.4;
            col = frame ? col * 1.3 : slot ? col * 0.35 : col;
        }
    } else if (s == 4) {
        // sleepers across the ballast, roughly prototypical 0.65 m spacing
        if (fract(along / 0.65) < 0.45) {
            col = mix(col, sleeper_color, legible);
        }
    } else if (s > 0 && s < 4 && legible > 0.0) {
        float a = abs(lat);
        // Swiss centre dash cadence: about 6 m of line to 3 m of gap
        bool dash_on = fract(along / 9.0) < 0.66;
        bool paint = false;

        if (s == 1) {
            paint = a < 0.10 && dash_on;                 // dashed centre line
        } else if (s == 2) {
            paint = a > 0.80 && a < 0.93;                // edge lines only
        } else {
            paint = (a > 0.82 && a < 0.94)               // motorway edge lines
                 || (a < 0.08 && dash_on);               // plus a dashed lane divider
        }

        if (paint) {
#ifdef STYLE_REAL
            col = mix(col, marking_color * 0.72, legible * rs_worn);
#else
            col = mix(col, marking_color, legible);
#endif
        }
    }

    // Snow (a running occasion): carriageways are ploughed, so it lies only along the edges;
    // ballast holds it between the sleepers.
#ifndef LITE_NO_OCCASION
    col = occasion_snow_amount(col, s == 4 ? 0.65 : s == 6 ? 0.3 : smoothstep(0.7, 1.0, abs(lat)) * 0.85 + 0.08);
#endif

    // a road under a ski slope (#887) is the run in winter: the slope's snow over it, paint and
    // all; the signals' poles and heads (7, 8) stand out of it
    float rough = 1.0;
    if (s < 7) {
        col = piste_snow(col, local_vertex.xz, local_vertex.y, vec3(0.0, 1.0, 0.0), normalize(world_sun_dir), rough);
    }

#ifdef STYLE_LIT
    // the facet, toward the eye: carriageways face up, the walls and railings of the network
    // stage stand upright and are lit as such
    vec3 n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    if (dot(n, CAMERA_POSITION_WORLD - world_pos) < 0.0) {
        n = -n;
    }
    // what lies on the ground is lit by the ground under it (#2674): a junction's pieces, each triangulated its
    // own way, tilt a degree or two apart, and lit by their facets they showed as lobes of different greys
    if (dot(ground_n, ground_n) > 0.25) {
        n = normalize(ground_n);
    }
    // valley mist of a running occasion; a no-op on an ordinary day
#ifndef LITE_NO_OCCASION
    col = occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX));
#endif
    col = style_grade(col);
#ifdef STYLE_REAL
    if (!(all(greaterThanEqual(col, vec3(0.0))) && all(lessThanEqual(col, vec3(4.0))))) col = vec3(0.1);
#endif
    ALBEDO = col;
#ifdef STYLE_REAL
    // snow lies over the grain (rough leaves 1 under a slope's)
    if (rs.rough > 0.0 && rough > 0.99) n = real_tilt(n, rs_along, rs_up, rs.tilt);
    if (!(dot(n, n) > 0.5 && dot(n, n) < 1.5)) n = vec3(0.0, 1.0, 0.0);   // (no facet to speak of, seen edge on)
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    AO = rs.rough > 0.0 ? rs.ao : 1.0;
    AO_LIGHT_AFFECT = 0.35;
    METALLIC = rs_metal;
    SPECULAR = s == 4 ? 0.2 : 0.5;   // loose stone shades itself: no sky mirrored at a low angle, it went violet far off
    ROUGHNESS = min(rough, rs.rough > 0.0 ? rs.rough : 0.6);
#else
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = rough;
#endif
#ifndef LITE_NO_EMISSION
    float glow = clamp(glow_in, 0.0, 4.0);
    if (glow > 0.0) {
        // a tube lit by its own lights (#2193): no sun or sky reaches it (the styles draw no shadows that
        // would keep them out), only its glow, a little stronger on facets facing up or down so a
        // vault's facets read
        ALBEDO = col * 0.04;
        EMISSION = col * (door_light(world_pos, vec3(0.0, 1.0, 0.0)) + glow * (0.82 + 0.18 * abs(n.y)));
    } else {
        EMISSION = col * door_light(world_pos, vec3(0.0, 1.0, 0.0));
    }
#else
    // a headset's lite road has no emission: a tube stays lit by the scene, as bright as its glow says
    ALBEDO = glow_in > 0.0 ? col * clamp(glow_in, 0.6, 1.4) : col;
#endif
#else
    // under a slope the road is lit as the terrain's snow round it is (terrain.gdshaderinc), or it
    // shows as a brighter ribbon through the run
    float covered = s < 7 ? piste_cover(local_vertex.xz) : 0.0;
    if (covered > 0.0) {
        vec3 fn = facet_normal(VERTEX, INV_VIEW_MATRIX);
        fn = fn.y < 0.0 ? -fn : fn;
        float light = retro_steps(clamp(dot(fn, normalize(world_sun_dir)), 0.0, 1.0), 5.0) * 0.55 + 0.45;
        col *= mix(1.0, light, covered);
    }
    // a tube (#2193) is lit by its glow alone, not by the daylight tint
    col *= (glow_in > 0.0 ? vec3(glow_in) : world_tint) + door_light(world_pos, vec3(0.0, 1.0, 0.0));
    // valley mist of a running occasion; a no-op on an ordinary day
    col = occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX));
    col = retro_posterize(col, FRAGCOORD.xy);

    float fog = smoothstep(fog_start, fog_end, length(VERTEX));
    ALBEDO = mix(col, world_sky, fog);
#endif
}
