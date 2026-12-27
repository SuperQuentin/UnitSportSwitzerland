// The realistic styles' trees (#2734): meshes grown by tools/trees (bark, leaf cards), and far away
// impostors pictured from those same meshes. Included by body/tree.gdshaderinc, whose uniforms,
// near fade and handover distances it uses; no other style reads this file.
//
// COLOR.a of an instance (Terrain/TreeKinds, packed with its transform) says which tree it is:
// species * 2 + shape + the turn about its trunk as a fraction of a full one.
//
// Near and far are lit by the same light() from the same data: a normal bent to the crown (not
// the card's own), how much sky the spot sees (traced when the tree was grown), and a leaf colour.

#include "res://shaders/body/tree_species.gdshaderinc"

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_tex : filter_linear_mipmap_anisotropic, repeat_enable;   // leaves: x, y, openness; bark: a normal map
uniform int species = 0;
uniform bool leaves = false;
uniform sampler2D impostor_colour : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D impostor_shape : filter_linear_mipmap, repeat_disable;          // normal x, y in the picture; blue: sky

uniform float leaf_through = 2.2;    // light through the leaves
uniform float leaf_scatter = 0.13;   // the sun's light that wanders through a crown to its shaded side
uniform float leaf_glow = 0.40;      // the share of it that gets past the leaves in front
uniform float leaf_gain = 1.0;       // the leaves' own colour
uniform float leaf_pale = 0.16;      // the pictures of single leaves are greener than a crown in a photo
uniform float leaf_vary = 1.0;       // how much one tree differs from the next
uniform float sky_floor = 0.50;      // what still reaches the innermost leaves
uniform int tree_level = 0;          // which of a tree's meshes this is: 0 the only one, 1 the full one up to mid_near, 2 the middle one from there on
uniform float mid_near = 28.0;
uniform float mid_fade = 5.0;
uniform float shade_near = 26.0;     // a shadow is cast twig by twig (tree_level 1) up to here, then more coarsely (2); real metres, zoomed or not
uniform vec2 far_shade = vec2(0.75, 0.10);   // how much of the sun an impostor's inner leaves lose: among other trees, and a conifer alone. A 3D tree's shadow map does it

varying flat vec3 tree_tint;
varying flat float tree_turn;
varying float sky_seen;
varying float spray_tone;     // one spray of leaves is not the next

// One tree is not the next: brighter or darker, yellower or bluer, by its turn (stable wherever it is drawn).
vec3 tree_varied(float code, int kind) {
    float a = fract(fract(code) * 7.31), b = fract(fract(code) * 23.17);
    float amount = SPECIES_VARY[kind] * leaf_vary;
    float bright = exp2((a - 0.5) * 1.1 * amount);
    float warm = (b - 0.5) * amount;
    vec3 tint = bright * vec3(1.0 + 0.42 * warm, 1.0 + 0.10 * warm, 1.0 - 0.45 * warm) * SPECIES_LEAF[kind] * leaf_gain;
    // in a mountain forest one conifer in 128 is dying, its needles a dull grey-brown (Terrain.Format.TreeKinds.DyingTurn)
    return kind < 3 && int(code) % 2 == 1 && abs(fract(code) * 64.0 - 37.0) < 0.5 ? vec3(1.20, 0.62, 0.85) : tint;
}

// How wide a tree is for its height: its model's own proportions, a little slimmer or fuller by its turn. The instance's
// radius is the other styles' (Terrain/ChunkNode.Pack goes by kind, not by species).
// Crowns are not round either: x and z differ (world axes, as near and far both have them), and one tree is taller than the next.
// A conifer that stands alone (Pack gives a surveyed single tree a broadleaf's girth: `packed`, its radius over its height) had
// light from all sides: its boughs are longer than those of a tree in a forest.
vec3 tree_size(float code, int kind, float packed) {
    float a = fract(fract(code) * 13.7), b = fract(fract(code) * 5.93), c = fract(fract(code) * 17.3);
    float amount = SPECIES_SHAPE[kind];
    float girth = exp2((a - 0.45) * 0.75 * amount), oval = exp2((b - 0.5) * 0.45 * amount), tall = exp2((c - 0.5) * 0.45 * amount);
    girth *= kind < 3 && packed > 0.33 ? (kind == 0 ? 1.95 : kind == 1 ? 1.75 : 1.45) : 1.0;
    return vec3(girth * oval, 1.0, girth / oval) * tall;
}

vec3 turned(vec3 v, float turn) {
    float s = sin(turn), c = cos(turn);
    return vec3(c * v.x + s * v.z, v.y, c * v.z - s * v.x);
}

// Which level of its mipmaps a picture of this size is read from.
float level_of(vec2 uv, vec2 size) {
    vec2 dx = dFdx(uv) * size, dy = dFdy(uv) * size;
    return max(0.0, 0.5 * log2(max(dot(dx, dx), dot(dy, dy))));
}

float hash3(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

// Where needles are finer than a pixel, a mipmap holds their share of it, and a fixed cut makes that all or
// nothing: solid paddles near, bald crowns far. There the cut is drawn per spot of the tree instead (hashed
// alpha testing, Wyman and McGuire 2017): p is a place that moves with the leaf, in metres, so nothing crawls.
float leaf_cut(vec3 p, float level) {
    float wide = max(length(dFdx(p)), length(dFdy(p)));
    float fine = exp2(floor(log2(1.0 / max(wide, 1e-6))));
    float h = hash3(floor(p * fine));
    return mix(0.40, 0.10 + 0.72 * h, smoothstep(0.0, 1.8, level));
}

// The trunk inside its crown is dim and grey-brown: sunlit through the gaps it was a red line up a spruce.
float bark_open(float sky) {
    return smoothstep(0.08, 0.45, sky);
}

vec3 bark_calm(vec3 col, float open) {
    return mix(dot(col, vec3(0.2126, 0.7152, 0.0722)) * vec3(1.02, 0.97, 0.80), col, 0.12 + 0.28 * open);
}

#ifdef TREE_BILLBOARD
varying flat vec3 bb_origin;
varying flat vec3 bb_scale;    // world metres of one unit of the pictures' space: height 1, real proportions
varying flat vec4 bb_frame;    // column a, column b, share of b, tier (whole) with its share of the next (fraction)
// its cell in the sheet, its reach over its height, the light its leaves let through. Not the tree's number: an integer
// remainder in the fragment shader leaves Mobile on D3D12 without a pipeline (0x8007000e), and no far tree is drawn
varying flat vec4 bb_sheet;
varying flat float bb_shade;

// The pictures: TREE_AZIMUTHS turns by three heights of the eye.
const float TIER[3] = float[](0.0872665, 0.6108652, 1.3089969);   // 5, 35 and 75 degrees
#else
varying vec3 crown_n;          // world space, before any card's own relief
varying vec3 leaf_spot;        // metres from the trunk's foot, turning with the tree
#endif

#ifdef TREE_SHADE
// What casts the 3D trees' shadows (trees.py's "_shade" meshes): plain triangles, no picture and nothing discarded, so that the
// sun's shadow maps take a forest without reading a texel. A tree casts while it is 3D; at the change to its impostor the shadow goes.
void vertex() {
    vec3 size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    VERTEX.xz *= SPECIES_GIRTH[species] * size.y / size.x;
    VERTEX = turned(VERTEX, fract(COLOR.a) * TAU) * tree_size(COLOR.a, species, size.x / size.y);
    float away = distance(MODEL_MATRIX[3].xyz, world_cam_pos);   // the zoom does not move shade_near (NearTrees.Gather)
    if (tree_lod && ((away <= shade_near) != (tree_level == 1) || away > (tree_near + 0.5 * tree_fade) * world_lod_scale)) {
        VERTEX = vec3(0.0);
    }
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    POSITION = CURVED_CLIP(PROJECTION_MATRIX * VIEW_MATRIX * vec4(world_pos, 1.0), world_pos);
}
#else
void vertex() {
    float code = COLOR.a;
    tree_turn = fract(code) * TAU;
#ifdef TREE_BILLBOARD
    vec3 origin = MODEL_MATRIX[3].xyz;
    int tree = int(floor(code));
    int kind = tree / 2;
    bb_scale = tree_size(code, kind, length(MODEL_MATRIX[0].xyz) / length(MODEL_MATRIX[1].xyz)) * length(MODEL_MATRIX[1].xyz);
    float h = bb_scale.y;
    lod_keep = smoothstep(tree_near, tree_near + tree_fade, distance(origin, world_cam_pos) / world_lod_scale);
    bb_origin = origin;
    bb_shade = kind < 3 && length(MODEL_MATRIX[0].xyz) > 0.33 * length(MODEL_MATRIX[1].xyz) ? far_shade.y : far_shade.x;   // as tree_size tells one
    bb_sheet = vec4(float(tree % TREE_SHEET.x), float(tree / TREE_SHEET.x), TREE_RADIUS[tree], SPECIES_THROUGH[kind]);
    tree_tint = tree_varied(code, kind);
    vec3 eye = turned((CAMERA_POSITION_WORLD - origin) / bb_scale - vec3(0.0, 0.5, 0.0), -tree_turn);
    float az = atan(eye.x, eye.z) / TAU * float(TREE_AZIMUTHS);
    float el = asin(clamp(eye.y / max(length(eye), 1e-4), -1.0, 1.0));
    // mostly one picture; two only while the eye crosses from one's share to the next's
    bb_frame = vec4(mod(floor(az), float(TREE_AZIMUTHS)), mod(floor(az) + 1.0, float(TREE_AZIMUTHS)), smoothstep(0.45, 0.55, fract(az)),
        el < TIER[1] ? 0.999 * smoothstep(0.45, 0.55, (el - TIER[0]) / (TIER[1] - TIER[0]))
                     : 1.0 + 0.999 * smoothstep(0.45, 0.55, (el - TIER[1]) / (TIER[2] - TIER[1])));
    vec3 centre = origin + vec3(0.0, h * 0.5, 0.0);
    vec3 fwd = normalize(centre - CAMERA_POSITION_WORLD);
    vec3 right = cross(fwd, vec3(0.0, 1.0, 0.0));
    right = dot(right, right) > 1e-6 ? normalize(right) : vec3(1.0, 0.0, 0.0);
    vec3 up = cross(right, fwd);
    float sin_e = abs(fwd.y), cos_e = sqrt(max(1.0 - sin_e * sin_e, 0.0));
    float wide = TREE_RADIUS[tree] * max(bb_scale.x, bb_scale.z);
    vec2 half_size = vec2(wide, h * 0.5 * cos_e + wide * sin_e) * 1.08;
    vec3 wp = centre + right * (UV.x * 2.0 - 1.0) * half_size.x + up * (UV.y * 2.0 - 1.0) * half_size.y;
    if (lod_keep <= 0.0) {
        wp = origin;   // collapsed: the 3D tree stands here
    }
    VERTEX = wp;
    NORMAL = -fwd;
    world_pos = wp;
    sky_seen = 1.0;
    spray_tone = 1.0;
#else
    lod_keep = 1.0;
    // the unit mesh scaled by the instance: its normals are already those of the real proportions,
    // so the scale Godot multiplies them by is taken out first
    vec3 size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    VERTEX.xz *= SPECIES_GIRTH[species] * size.y / size.x;
    leaf_spot = VERTEX * size;
    VERTEX = turned(VERTEX, tree_turn) * tree_size(code, species, size.x / size.y);
    crown_n = normalize(mat3(MODEL_MATRIX) * (turned(NORMAL, tree_turn) / size));
    NORMAL = turned(NORMAL, tree_turn) / size;
    TANGENT = turned(TANGENT, tree_turn) / size;
    BINORMAL = turned(BINORMAL, tree_turn) / size;
    if (tree_lod) {
        float away = distance(MODEL_MATRIX[3].xyz, world_cam_pos) / world_lod_scale;
        lod_keep = 1.0 - smoothstep(tree_near, tree_near + tree_fade, away);
        // the full mesh changes to the middle one spray by spray, by the number of each, whole: no dots
        float full = 1.0 - smoothstep(mid_near, mid_near + mid_fade, away);
        if (lod_keep <= 0.0 || (tree_level == 1 && UV2.y >= full) || (tree_level == 2 && UV2.y < full)) {
            VERTEX = vec3(0.0);   // collapsed: the impostor, or the tree's other mesh, stands here
        }
    }
    tree_tint = leaves ? tree_varied(code, species) : SPECIES_BARK[species];
    sky_seen = UV2.x;
    spray_tone = mix(0.74, 1.26, UV2.y);
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    // near music (#734): the crown sways, the trunk's foot stays put, as in the other styles
    vec3 base = MODEL_MATRIX[3].xyz;
    float mr = music_reach(base);
    if (mr > 0.0) {
        float tall = max(size.y, 0.5);
        float up = clamp((world_pos.y - base.y) / tall, 0.0, 1.0);
        vec3 away = normalize(vec3(base.x - world_music.x, 0.0, base.z - world_music.z) + vec3(1e-4, 0.0, 0.0));
        vec3 side = vec3(-away.z, 0.0, away.x);
        float swing = sin(6.2831853 * world_music_beat.w) * (0.3 + 0.7 * world_music_beat.y);
        world_pos += (side * swing * 0.05 + away * world_music_beat.x * 0.035) * tall * mr * up * up;
    }
#endif
    view_pos = (VIEW_MATRIX * vec4(world_pos, 1.0)).xyz;
    POSITION = retro_snap(CURVED_CLIP(PROJECTION_MATRIX * VIEW_MATRIX * vec4(world_pos, 1.0), world_pos));
}

// what fragment() tells light(): 0 bark .. 1 leaf, the colour light has after passing a leaf, the sun an inner leaf keeps
varying vec3 lit_through;
varying float lit_leaf;
varying float lit_sun;
varying vec3 lit_scatter;

void fragment() {
    // interleaved gradient noise (Jimenez 2014): bayer4's grid of dots showed over a whole forest seen from above
    float threshold = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
#ifdef TREE_BILLBOARD
    // which picture: a second and third threshold, so neighbouring pixels do not all switch together
    float t2 = fract(threshold * 5.0 + 0.37), t3 = fract(threshold * 3.0 + 0.71);
    float column = t2 < bb_frame.z ? bb_frame.y : bb_frame.x;
    int tier = int(floor(bb_frame.w)) + (t3 < fract(bb_frame.w) ? 1 : 0);
    float a = column / float(TREE_AZIMUTHS) * TAU, e = TIER[tier];
    vec3 toward = vec3(sin(a) * cos(e), sin(e), cos(a) * cos(e));
    vec3 right = vec3(cos(a), 0.0, -sin(a));
    vec3 up = cross(toward, right);
    // this pixel's ray against the picture's plane through the middle of the tree
    vec3 ray = normalize(world_pos - CAMERA_POSITION_WORLD);
    vec3 o = turned((CAMERA_POSITION_WORLD - bb_origin) / bb_scale, -tree_turn) - vec3(0.0, 0.5, 0.0);
    vec3 d = turned(ray / bb_scale, -tree_turn);
    float t = -dot(o, toward) / dot(d, toward);
    vec3 p = o + d * t;
    float wide = bb_sheet.z;
    float through = bb_sheet.w;
    vec2 span = vec2(wide, 0.5 * cos(e) + wide * sin(e)) * TREE_MARGIN;
    vec2 at = vec2(dot(p, right), -dot(p, up)) / span * 0.5 + 0.5;
    bool off = t <= 0.0 || at != clamp(at, vec2(0.0), vec2(1.0));
    vec2 uv = (bb_sheet.xy + (vec2(column, float(tier)) + at) / vec2(float(TREE_AZIMUTHS), 3.0)) / vec2(TREE_SHEET);
    // neighbouring pixels read different pictures, so the size on screen comes from the place in the picture; and
    // nothing is discarded before the last read, or a neighbour's derivatives are lost
    vec2 per = 1.0 / (vec2(float(TREE_AZIMUTHS), 3.0) * vec2(TREE_SHEET));
    float metre = max(length(dFdx(world_pos)), length(dFdy(world_pos))) / bb_scale.y;   // one pixel, in tree heights
    float level = max(0.0, log2(max(metre / (2.0 * span.y) * per.y * float(textureSize(impostor_colour, 0).y), 1e-6)));
    vec4 pic = textureLod(impostor_colour, uv, max(level - 0.5, 0.0));
    vec3 shape = textureLod(impostor_shape, uv, level).rgb;
    // the impostor takes exactly the pixels the 3D tree gives up (body/tree.gdshaderinc); across a quad a 1 is interpolated
    // to a hair less, which cost every sixteenth pixel
    if (off || (lod_keep < 0.999 && lod_keep <= 1.0 - threshold) || pic.a < leaf_cut(vec3(at * span, float(tier) + column) * bb_scale.y, level + 1.5)) {
        discard;
    }
    vec2 nxy = shape.xy * 2.0 - 1.0;
    vec3 n = normalize(right * nxy.x + up * nxy.y + toward * sqrt(max(1.0 - dot(nxy, nxy), 0.0)));
    n = turned(n, tree_turn);
    vec3 wpos = CAMERA_POSITION_WORLD + ray * dot((bb_origin + turned(p + vec3(0.0, 0.5, 0.0), tree_turn) * bb_scale) - CAMERA_POSITION_WORLD, ray);
    // every leaf in the pictures is greener than red and every trunk redder than green
    float bark = smoothstep(-0.1, 0.1, (pic.r - pic.g) / max(max(pic.r, pic.g), 1e-3));
    float leaf = 1.0 - bark;
    float sky = shape.b;
    float sun = mix(1.0, smoothstep(0.1, 0.8, sky), bb_shade);
    sky = min(sky / mix(1.0, 0.4, bark), 1.0);   // the bake dims a trunk's sky to 0.4 of it
    float open = bark_open(sky);
    sun *= mix(1.0, mix(0.5, 1.0, open), bark);
    vec3 col = mix(pic.rgb * tree_tint, bark_calm(pic.rgb, open), bark);
#else
    float through = SPECIES_THROUGH[species];
    vec2 uv = UV;
    vec4 pic = texture(albedo_tex, uv, leaves ? -0.6 : 0.0);
    vec3 shape = texture(normal_tex, uv).rgb;
    vec3 n = normalize(crown_n);
    vec3 wpos = world_pos;
    vec3 col = pic.rgb * tree_tint;
    float sky = sky_seen;
    float leaf = 0.0;
    float open = bark_open(sky);
    float sun = leaves ? 1.0 : mix(0.5, 1.0, open);
    if (leaves) {
        // a card seen on edge is a line, not a leaf
        vec3 face = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
        float edge = PROJECTION_MATRIX[3][3] > 0.5 ? 1.0 : abs(dot(face, normalize(VERTEX)));
        vec3 spot = leaf_spot;
        // a shadow needs no needle by needle cut (a tree alone in the model viewer; in the world TREE_SHADE casts it)
        if (IN_SHADOW_PASS ? pic.a < 0.35 : pic.a < leaf_cut(spot, level_of(uv, vec2(textureSize(albedo_tex, 0)))) || edge < 0.04 + 0.14 * hash3(floor(spot * 60.0))) {
            discard;
        }
        leaf = 1.0;
        col *= spray_tone;
        sky *= mix(0.55, 1.0, shape.b);
        // the twigs' own relief on the crown's shape
        vec2 relief = (shape.xy * 2.0 - 1.0) * (FRONT_FACING ? 1.0 : -1.0);
        vec3 tw = normalize((INV_VIEW_MATRIX * vec4(TANGENT, 0.0)).xyz), bw = normalize((INV_VIEW_MATRIX * vec4(BINORMAL, 0.0)).xyz);
        n = normalize(n + (tw * relief.x + bw * relief.y) * 0.65);
    } else {
        col = bark_calm(col, open);
    }
#endif
    if (portal_clipped(wpos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    float keep = sightline_keep(wpos);
#ifndef TREE_BILLBOARD
    // a spray in the way of the camera is cut clean at a distance of its own, not dotted away; a trunk stands,
    // unless it hides the player
    float cut = leaves ? 0.02 + 0.96 * (spray_tone - 0.74) / 0.52 : threshold;
    keep = leaves ? min(keep, near_keep(view_pos)) : keep;
    if (keep < cut || lod_keep < threshold) {
        discard;
    }
#else
    if (keep < threshold) {
        discard;
    }
#endif
    col = mix(col, vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), leaf_pale * leaf);
    // snow settles on what looks up (a running occasion's world_snow)
    col = occasion_snow_amount(col, smoothstep(0.25, 0.75, n.y) * 0.8);
    col = style_grade(occasion_mist(col, (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, length(VERTEX)));
    ALBEDO = col;
#ifndef TREE_BILLBOARD
    if (leaf > 0.5) {
        NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
    } else {
        NORMAL_MAP = shape;
    }
#else
    NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
#endif
    ROUGHNESS = leaf > 0.5 ? 0.62 : 0.95;
    SPECULAR = 0.1;   // the sheen is in light(): a crown's bent normals would mirror the whole sky
    // leaves pass the light on to each other: deep in a crown it is dim and green, not black
    AO = mix(sky_floor, 1.0, sky);
    ALBEDO *= mix(vec3(1.0), vec3(1.25, 1.35, 1.0), leaf * (1.0 - sky));
    AO_LIGHT_AFFECT = 0.0;
    lit_leaf = leaf;
    lit_sun = sun;
    // through a leaf the light comes out yellower and more saturated
    lit_through = vec3(1.55, 1.60, 0.75) * through * leaf_through * leaf * mix(0.35, 1.0, sky);
    lit_scatter = mix(vec3(0.55, 0.52, 0.42) * lit_sun, vec3(1.15, 1.25, 0.70) * mix(0.45, 1.0, sky), leaf);
    EMISSION = col * door_light(wpos, n);
}

void light() {
    float ndl = dot(NORMAL, LIGHT);
    float shade = ATTENUATION * lit_sun;
#ifdef TREE_BILLBOARD
    // the side away from the sun stands in the crown's own shadow, which a 3D tree has from the shadow map
    shade *= mix(1.0, smoothstep(-0.35, 0.45, ndl), bb_shade);
#endif
    // a mass of leaves has no hard terminator: the light wraps a little round it
    float wrap = 0.30 * lit_leaf;
    float front = max((ndl + wrap) / ((1.0 + wrap) * (1.0 + wrap)), 0.0);
    // and shines through where the eye looks toward the lamp
    float glow = lit_leaf * (0.45 * max(0.5 - 0.5 * ndl, 0.0) + 0.75 * pow(max(dot(VIEW, -LIGHT), 0.0), 5.0));
    // a shadow map calls every leaf behind another dark, though each lets part of the light on: some of it comes straight
    // through, and what is scattered from leaf to leaf (and up from the ground) lights the shaded side, its trunk too
    float passed = shade;
    vec3 scattered = vec3(0.0);
    if (LIGHT_IS_DIRECTIONAL) {
        passed = mix(shade, 1.0, leaf_glow * lit_leaf);
        scattered = lit_scatter * leaf_scatter;
    }
    DIFFUSE_LIGHT += (vec3(front) * shade + lit_through * glow * passed + scattered) * LIGHT_COLOR / PI;
    // needles and leaves are waxed: a soft, broad sheen
    vec3 h = normalize(LIGHT + VIEW);
    float gloss = mix(8.0, 26.0, lit_leaf);
    float spec = pow(max(dot(NORMAL, h), 0.0), gloss) * (gloss + 2.0) / 8.0 * 0.006 * max(ndl, 0.0);
    SPECULAR_LIGHT += spec * shade * LIGHT_COLOR / PI * mix(0.3, 1.0, lit_leaf);
}
#endif
