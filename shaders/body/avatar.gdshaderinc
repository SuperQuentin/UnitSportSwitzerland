// The figures' material (HumanMeshBuilder.FigureMaterial, docs/notes/avatar/clothing.md): the
// body of its style wrappers (avatar, cartoon_avatar, real_avatar), each shader_type,
// render_mode, its defines, then this include. A plain surface is exactly what
// HumanMeshBuilder.Material gives in the same style: vertex colour as albedo, lit, no specular,
// roughness 1 (Cartoon: toon, rim; Realistic: GGX, 0.55), no normals of its own (MeshScratch
// writes none). Clothes may carry a finish in the vertex colour's ALPHA, 1 - id/255
// (Avatar.Garments.Fx; ids are Avatar.Finish):
//   1 rainbow, 2 disco ball, 3 galaxy, 4 holographic, 5 glitch, 6 lava, 7 neon,
//   8 tartan, 9 fishnet, 10 lace;
//   11 the procedural pixel face (#657, face.gdshaderinc): drawn at UV from the genome in UV2,
//      its clear pixels discarded so the head's skin behind shows through; the iris is the
//      vertex colour (the eye colour);
//   12 checker, 13 stripes, 14 studs (#394), 15 camo (#716: the army's TAZ 90);
//   17 PVC (#2555): shiny black vinyl: a low roughness, a rim of sky and a hard highlight on whichever facet faces the light;
//   16 a fursuit's fur (#2178): CUSTOM0.w carries the vertex's part (the region it was drawn for) and base-colour
//      slot (w = 2 + part + 32 * slot); the suit's base colours and up to 8 paint layers are in fur_paint, a tiny
//      float texture on the suit's own material variant (FursuitPaint), walked per pixel in rest space.
// Alpha 1 everywhere else, so every other mesh drawn with this is unchanged. Patterns are laid
// out where each point sits on the figure standing at rest (CUSTOM0, MeshScratch.Rest, #724), so
// they stay on the cloth while it runs, jumps or bends; a mesh without that channel (w = 0) falls
// back to its own space (origin at the feet).

#include "res://shaders/body/face.gdshaderinc"
#include "res://shaders/common/curvature.gdshaderinc"

varying vec3 v_pos;
varying flat int v_fx;
varying flat int v_fur;
#ifdef STYLE_REAL
#include "res://shaders/common/real_figure.gdshaderinc"
#include "res://shaders/common/real_person.gdshaderinc"
varying flat int v_kind;   // 0 cloth, 1 skin, 2 hair, 3 leather and rubber (soles, straps, black shoes)
varying flat int v_flat;

// Appearance.SkinTones and HairColours (the black and the grey are cloth's too, and left out)
const vec3 FIGURE_SKIN[12] = {
    vec3(0.9131, 0.7084, 0.5711), vec3(0.8469, 0.5711, 0.3916), vec3(0.7913, 0.5089, 0.3419), vec3(0.6038, 0.3185, 0.1620),
    vec3(0.5089, 0.2961, 0.1329), vec3(0.2961, 0.1329, 0.0630), vec3(0.1470, 0.0630, 0.0296), vec3(0.0742, 0.0331, 0.0176),
    vec3(0.2747, 0.6376, 0.1441), vec3(0.5029, 0.4910, 0.4452), vec3(0.4179, 0.2747, 0.7454), vec3(0.1070, 0.5776, 0.5029)
};
const vec3 FIGURE_HAIR[10] = {
    vec3(0.0423, 0.0176, 0.0080), vec3(0.1470, 0.0578, 0.0212), vec3(0.2542, 0.0423, 0.0116), vec3(0.5776, 0.0130, 0.0070),
    vec3(0.6867, 0.1714, 0.0232), vec3(0.6867, 0.4793, 0.1170), vec3(0.8070, 0.7605, 0.6240), vec3(0.0331, 0.4793, 0.5029),
    vec3(0.0137, 0.1590, 0.5210), vec3(0.8070, 0.1441, 0.3916)
};

int figure_kind(vec3 c) {
    for (int i = 0; i < 12; i++) if (real_is(c, FIGURE_SKIN[i])) return 1;
    for (int i = 0; i < 10; i++) if (real_is(c, FIGURE_HAIR[i])) return 2;
    return max(c.r, max(c.g, c.b)) < 0.012 ? 3 : 0;
}
#endif

// A fursuit's paint (#2178, FursuitPaint): 8 x 4 RGBA floats. Row 0: each layer's colour (sRGB) and whether it is there;
// row 1: its region, pattern, size (0-15) and offset (0-7); row 2: x 1 when it covers both sides, 0 the figure's left only;
// row 3: the base colours main, secondary, accent, pads in texels 0-3 (alpha 1 = this texture holds a suit), then in texel 4
// the face (eye height, eye spacing, mask radius) and in texel 5 the tail (root x, y, z, length) of this suit.
// Unset (a plain figure's material): transparent, the vertex colours are used.
uniform sampler2D fur_paint : filter_nearest, repeat_disable, hint_default_transparent;

// A skinned figure's hem flutters here (#1202, HumanMeshBuilder.SkirtFlutter): the ripple and its
// phase, set on the figure while it moves through the air; CUSTOM1 is each hem point's offset it
// ripples along (xyz) and its index round the hem plus one (w), -1 the rest of the skirt, 0
// everywhere else. The skirt never drops under skirt_floor (the figure's, model space).
instance uniform vec2 skirt_flutter;
instance uniform float skirt_floor = -1000000.0;

// A figure seen through (#1336, the bowler's own body under the bowling camera): this share of its pixels left out in a
// 4x4 ordered pattern, so what is behind it shows between them; 0 a solid figure.
instance uniform float see_through = 0.0;

#ifdef FILM_BURN
// The Seven Gates film (shaders/film_paperburn.gdshader): eaten from the feet up like paper, a glowing edge before the hole.
uniform float burn = 0.0;          // 0 whole, 1 gone
uniform float burn_floor = 0.0;    // world height of the feet
uniform float burn_height = 1.9;   // metres from the feet to the top
#endif

void vertex() {
    v_pos = CUSTOM0.w > 0.5 ? CUSTOM0.xyz : VERTEX;
    v_fx = int(round((1.0 - COLOR.a) * 255.0));
    v_face = UV2;
#ifdef STYLE_REAL
    v_kind = figure_kind(COLOR.rgb);
    v_flat = real_flat(NORMAL) ? 1 : 0;
    // a realistic person's (#309): what this vertex is, and the face's moves
    v_real = CUSTOM1.w < -9.5 ? int(0.5 - CUSTOM1.w) : 0;
    v_mark = CUSTOM1.xyz;
    if (v_real == RP_FACE || v_real == RP_BROW) VERTEX = rp_moved(VERTEX, NORMAL, TANGENT, CUSTOM1, UV2);
#endif
    v_fur = CUSTOM0.w > 1.5 ? int(round(CUSTOM0.w)) - 2 : -1;
    if (CUSTOM1.w > 0.5 && skirt_flutter.x > 0.0) {
        // two waves of different speed round the hem, so it never pulses as one (MeshScratch.Skirt)
        float k = CUSTOM1.w - 1.0;
        float ph = skirt_flutter.y;
        float wave = sin(ph + k * 2.4) * 0.7 + sin(ph * 1.7 + k * 1.1) * 0.3;
        float lift = cos(ph * 1.3 + k * 1.9);
        VERTEX += CUSTOM1.xyz * (skirt_flutter.x * wave) - vec3(0.0, length(CUSTOM1.xyz) * skirt_flutter.x * 0.6 * lift, 0.0);
    }
#ifdef STYLE_REAL
    if (CUSTOM1.w != 0.0 && v_real == 0) VERTEX.y = max(VERTEX.y, skirt_floor);
#else
    if (CUSTOM1.w != 0.0) VERTEX.y = max(VERTEX.y, skirt_floor);
#endif
    // on the curved Earth like the ground under it (#187): an airliner 30 km off is 60 m lower
    POSITION = PROJECTION_MATRIX * CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

float hash13(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

float noise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(hash13(i), hash13(i + vec3(1, 0, 0)), f.x),
                   mix(hash13(i + vec3(0, 1, 0)), hash13(i + vec3(1, 1, 0)), f.x), f.y),
               mix(mix(hash13(i + vec3(0, 0, 1)), hash13(i + vec3(1, 0, 1)), f.x),
                   mix(hash13(i + vec3(0, 1, 1)), hash13(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

vec3 hsv(float h, float s, float v) {
    vec3 k = clamp(abs(mod(h * 6.0 + vec3(0.0, 4.0, 2.0), 6.0) - 3.0) - 1.0, 0.0, 1.0);
    return v * mix(vec3(1.0), k, s);
}

// round a figure's limbs and body: around the vertical axis, so patterns wrap a tube
float around(vec3 p) {
    return atan(p.x, p.z) * 0.16 + (p.x + p.z) * 0.5;
}


// ---- fursuit paint (#2178) ----

vec3 fur_lin(vec3 c) {
    return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
}

float hash11(float x) {
    return fract(sin(x * 127.1) * 43758.5453);
}

// does a layer of region r cover a fur vertex of part t at rest position p (metres, the figure standing, its face to -Z)
bool fur_covers(int r, int t, vec3 p, vec4 face) {
    if (r == 0) {
        return true;
    }
    if (r == 1) {   // head: skull, muzzle, cheek fluff, ears, tufts
        return t == 1 || t == 2 || t == 3 || t == 5 || t == 6 || t == 7 || t == 19;
    }
    if (r == 2) {
        return t == 2;
    }
    if (r == 3) {   // cheeks: the fluff and the skull low at its sides
        return t == 3 || (t == 1 && p.y < face.x - 0.05 && abs(p.x) > face.y * 0.9);
    }
    if (r == 4) {   // the eye patch: a mask around the eyes on the skull and the muzzle's root
        return t == 1 || t == 2;
    }
    if (r == 5) {
        return t == 5;
    }
    if (r == 6) {
        return t == 6;
    }
    if (r == 7) {
        return t == 7;
    }
    if (r == 8) {   // neck and chest: the front of the trunk above the waist
        return t == 18 && p.z < 0.02 && p.y > 1.2;
    }
    if (r == 9) {   // belly
        return t == 18 && p.z < 0.0 && p.y < 1.25 && p.y > 0.9;
    }
    if (r == 10) {   // back
        return t == 18 && p.z > 0.0;
    }
    if (r == 11) {
        return t == 11;
    }
    if (r == 12) {
        return t == 12 || t == 15;
    }
    if (r == 13) {
        return t == 13;
    }
    if (r == 14) {
        return t == 14;
    }
    if (r == 15) {
        return t == 15;
    }
    if (r == 16) {
        return t == 16 || t == 17;
    }
    if (r == 17) {
        return t == 17;
    }
    if (r == 18) {   // the top of the head: the skull above the eyes
        return t == 1 && p.y > face.x + 0.03;
    }
    return false;
}

// where along a thing the stripes run: round the body, up the limbs, down the tail
float fur_u(int t, vec3 p, vec4 tail) {
    if (t == 16 || t == 17) {
        return length(p - tail.xyz) * 2.0;
    }
    if (t == 11 || t == 12 || t == 13 || t == 14 || t == 15 || t == 5 || t == 6 || t == 19) {
        return p.y;
    }
    return atan(p.x, p.z) * 0.15 + p.y * 0.12;
}

// the point's place on a plane facing the way its surface does, for shapes that are drawn flat (hearts, stars)
vec2 fur_plane(vec3 p, vec3 n) {
    vec3 a = abs(n);
    if (a.z >= a.x && a.z >= a.y) {
        return vec2(p.x * sign(-n.z), p.y);
    }
    if (a.x >= a.y) {
        return vec2(p.z * sign(n.x), p.y);
    }
    return vec2(p.x, p.z * sign(n.y));
}

// a heart (iq's), its point down at the origin: negative inside
float fur_heart(vec2 p) {
    p.x = abs(p.x);
    if (p.y + p.x > 1.0) {
        return length(p - vec2(0.25, 0.75)) - 0.35355339;
    }
    float d1 = dot(p - vec2(0.0, 1.0), p - vec2(0.0, 1.0));
    vec2 m = p - 0.5 * max(p.x + p.y, 0.0);
    return sqrt(min(d1, dot(m, m))) * sign(p.x - p.y);
}

// a five-pointed star, one point up, radius about 0.45: negative inside
float fur_star(vec2 q) {
    float an = 0.62831853;
    float a = mod(atan(q.x, q.y) + an, 2.0 * an) - an;
    float r = length(q);
    vec2 p = r * vec2(cos(a), abs(sin(a)));
    vec2 o = vec2(0.45, 0.0);
    vec2 i = 0.19 * vec2(cos(an), sin(an));
    vec2 e = i - o;
    return dot(p - o, normalize(vec2(e.y, -e.x)));
}

// the coverage (0-1) of pattern k of size 0-15 and offset 0-7 at rest position p, part t, flat normal n
float fur_pattern(int k, int t, vec3 p, vec3 n, float size, float off, vec4 face, vec4 tail) {
    float sz = (size + 1.0) / 16.0;
    float o = off / 7.0;
    if (k == 0) {
        return 1.0;
    }
    if (k == 1 || k == 8) {   // stripes, tabby: wobbling lines
        float period = k == 8 ? 0.12 + 0.2 * sz : 0.06 + 0.14 * sz;
        float u = fur_u(t, p, tail) / period + o;
        if (k == 8) {
            u += noise3(p * 9.0) * 0.5 + sin(p.y * 14.0) * 0.08;
        }
        float f = abs(fract(u) - 0.5) * 2.0;
        float w = k == 8 ? 0.22 : 0.32;
        return 1.0 - smoothstep(w, w + (k == 8 ? 0.3 : 0.12), f);
    }
    if (k == 2 || k == 3 || k == 9) {   // spots, rosettes, speckles
        float cell = k == 9 ? 0.016 + 0.02 * sz : 0.035 + 0.12 * sz;
        vec3 g = p / cell + vec3(o * 3.0);
        vec3 c = floor(g);
        vec3 f = fract(g);
        vec3 centre = vec3(hash13(c), hash13(c + 17.0), hash13(c + 41.0)) * 0.4 + 0.3;
        float d = length(f - centre);
        float on = step(k == 9 ? 0.45 : 0.1, hash13(c + 5.0));
        if (k == 2) {
            return on * (1.0 - smoothstep(0.2, 0.26, d));
        }
        if (k == 3) {
            return on * (smoothstep(0.1, 0.14, d) - smoothstep(0.27, 0.31, d));
        }
        return on * (1.0 - smoothstep(0.14, 0.2, d));
    }
    if (k == 4) {   // gradient: from the feet up, along the tail from its root
        float u = (t == 16 || t == 17) ? length(p - tail.xyz) / max(tail.w, 0.1) : p.y / 2.0;
        float c = mix(0.15, 0.85, o);
        float w = 0.08 + 0.4 * sz;
        return smoothstep(c - w, c + w, u);
    }
    if (k == 5) {   // tips: socks and gloves from the extremity, ear and tail tips
        if (t == 17 || t == 6 || t == 12) {
            return 1.0;
        }
        float h = 0.05 + 0.5 * sz;
        if (t == 15 || t == 14) {
            return 1.0 - smoothstep(0.1 + h, 0.14 + h, p.y);
        }
        if (t == 11) {
            return 1.0 - smoothstep(0.78 + h, 0.82 + h, p.y);
        }
        return 0.0;
    }
    if (k == 6) {   // patch: a few big soft blotches
        float n1 = noise3(p * (2.0 + 6.0 * (1.0 - sz)) + vec3(o * 9.0));
        return smoothstep(0.52, 0.58, n1);
    }
    if (k == 7) {   // mask: a band round the eyes, joined over the nose
        if (p.z > -0.03) {
            return 0.0;
        }
        float r = 0.03 + 0.05 * sz;
        float d = length(vec2(max(abs(p.x) - face.y, 0.0), (p.y - face.x) * 1.3));
        return 1.0 - smoothstep(r, r + 0.012, d);
    }
    if (k == 10 || k == 11) {   // hearts, stars: drawn flat, in a grid
        vec2 q = fur_plane(p, n) / (0.05 + 0.12 * sz) + vec2(o * 3.0);
        vec2 c = floor(q);
        vec2 f = fract(q) - 0.5;
        float on = step(0.35, hash13(vec3(c, 3.0)));
        float d = k == 10 ? fur_heart(vec2(f.x, f.y + 0.5) * 1.25) : fur_star(f * 1.0);
        return on * (1.0 - smoothstep(0.0, 0.04, d));
    }
    return 0.0;
}

// a fursuit's fur: its base colour from the suit's texture, then each paint layer over it in order
vec3 fur_colour(vec3 base, int tag, vec3 p, vec3 n) {
    int slot = tag / 32;
    int t = tag - slot * 32;
    if (texelFetch(fur_paint, ivec2(0, 3), 0).a < 0.5) {
        return base;
    }
    vec4 face = texelFetch(fur_paint, ivec2(4, 3), 0);
    vec4 tail = texelFetch(fur_paint, ivec2(5, 3), 0);
    vec3 col = fur_lin(texelFetch(fur_paint, ivec2(slot, 3), 0).rgb);
    // the tail's rest root and length (author space), turned to the mesh's like every rest position
    tail.xz = -tail.xz;
    for (int i = 0; i < 8; i++) {
        vec4 c = texelFetch(fur_paint, ivec2(i, 0), 0);
        if (c.a < 0.5) {
            continue;
        }
        vec4 d = texelFetch(fur_paint, ivec2(i, 1), 0);
        int region = int(d.x + 0.5);
        if (!fur_covers(region, t, p, face)) {
            continue;
        }
        float both = texelFetch(fur_paint, ivec2(i, 2), 0).x;
        if (both < 0.5 && p.x < -0.01) {
            continue;
        }
        vec3 q = vec3(both > 0.5 ? abs(p.x) : p.x, p.y, p.z);
        float m = fur_pattern(int(d.y + 0.5), t, q, n, d.z, d.w, face, tail);
        // the eye patch is the mask pattern, whichever the layer says
        if (region == 4) {
            m = fur_pattern(7, t, q, n, d.z, d.w, face, tail);
            if (t != 1 && t != 2) { m = 0.0; }
        }
        col = mix(col, fur_lin(c.rgb), m);
    }
    return col;
}

void fragment() {
    if (see_through > 0.0) {
        ivec2 q = ivec2(FRAGCOORD.xy) % 4;
        int bayer[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
        if ((float(bayer[q.y * 4 + q.x]) + 0.5) / 16.0 < see_through) discard;
    }
    if ((CAMERA_VISIBLE_LAYERS & 50331648u) != 0u) {
        // #2400: the two eye cameras (bit 24 the near layer, bit 25 the world) see through the own head (muzzle, ears and all: the phone is
        // held where they would hide it); the world camera, at the eye, leaves out the whole own body
        vec3 w = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
        if (distance(w, phone_eye_head.xyz) < phone_eye_head.w
            || (CAMERA_VISIBLE_LAYERS & 33554432u) != 0u && distance(w, phone_world_hide.xyz) < phone_world_hide.w) {
            discard;
        }
    }
    vec3 base = COLOR.rgb;
    ALBEDO = base;
#if !defined(STYLE_CARTOON) && !defined(STYLE_REAL)
    // PS1 (#2501): the figures' meshes carry no normals, so no lamp (a concert's key light, a headlight) ever reached them and they showed
    // only the ambient: black on a night stage. A flat face's own normal, from the derivatives of its view-space position.
    vec3 face_n = cross(dFdy(VERTEX), dFdx(VERTEX));
    if (dot(face_n, face_n) > 1e-20) {
        NORMAL = normalize(face_n);
    }
#endif
#if defined(STYLE_CARTOON)
    // StyleKit.Figure's Cartoon shading, as on the plain figures: toon light and a rim
    ROUGHNESS = 0.9;
    RIM = 0.35;
    RIM_TINT = 0.6;
#elif defined(STYLE_REAL)
    if (v_real > 0) {
        RpSurface person = rp_surface(v_real, v_mark, base, VERTEX, NORMAL, UV, v_face, v_pos);
        if (person.gone) discard;
        base = person.albedo;
        ALBEDO = base;
        NORMAL = person.normal;
        ROUGHNESS = person.rough;
        SPECULAR = person.spec;
        BACKLIGHT = person.light;
        RIM = person.rim;
        RIM_TINT = 0.8;
    } else {
    // Realistic's (#2733): cloth, skin, hair and leather by their colours, each facet lit by its own normal
    vec3 real_n = real_facet(VERTEX, NORMAL, v_flat == 1);
    NORMAL = real_n;
    if (v_kind == 1) {
        ROUGHNESS = 0.48;
        SPECULAR = 0.4;
        // light gets a little way through and comes out red
        BACKLIGHT = base * vec3(0.16, 0.05, 0.03);
    } else if (v_kind == 2) {
        ROUGHNESS = 0.42;
        SPECULAR = 0.45;
    } else if (v_kind == 3) {
        ROUGHNESS = 0.6;
        SPECULAR = 0.4;
    } else {
        // the threads: seen from a few metres, gone at three pixels a thread, before they could flicker; a pale fuzz where the cloth turns away
        vec3 q = v_pos * 420.0;
        float seen = clamp(1.6 - length(fwidth(q)) * 5.0, 0.0, 1.0);
        ALBEDO = base * (1.0 + seen * 0.22 * (sin(around(v_pos) * 2600.0) * sin(q.y * 6.2) * 0.5));
        ROUGHNESS = 0.93;
        SPECULAR = 0.2;
        RIM = 0.18;
        RIM_TINT = 0.8;
    }
    }
#else
    ROUGHNESS = 1.0;
#endif
    if (v_fx == 0) {
        // the plain figure
    } else if (v_fx == 11) {
        vec4 face = face_px(UV, v_face, base, TIME);
        // #2400: the eye camera's own picture (cull bit 24, FootPlayer.EyeCamBit) shows no reflection: it would look at itself
        bool eye_pass = (CAMERA_VISIBLE_LAYERS & 50331648u) != 0u;
        vec4 phone = face_phone.x > 0.0 && !eye_pass
            ? face_phone_px(UV, v_face, normalize((INV_VIEW_MATRIX * vec4(VERTEX, 0.0)).xyz), INV_VIEW_MATRIX[3].xyz, TIME) : vec4(0.0);
        // a reflection that is only coming up shows on the drawn eye, not on the skin round it; under 0, a lid that is over the eye
        if (phone.a < 0.0 || face.a < 0.5 && phone.a <= 0.5 * (1.0 - clamp(face_phone.x, 0.0, 1.0))) {
            discard;
        }
        // the held reflection (#2400) over a smooth dark iris, not the face's pixel grid (its iris and shine are hard-edged diamonds at this size)
        vec3 under = face_phone.z < 0.5 && phone.a > 0.0 ? mix(face.rgb, vec3(0.012, 0.010, 0.025), clamp(face_phone.x, 0.0, 1.0)) : face.rgb;
        ALBEDO = under * (1.0 - phone.a);
        EMISSION = phone.rgb;
    } else if (v_fx == 16) {
        // a fursuit's fur: the suit's own colours and paint layers, from its texture
        vec3 fn = normalize(cross(dFdx(v_pos), dFdy(v_pos)));
        ALBEDO = v_fur >= 0 ? fur_colour(base, v_fur, v_pos, fn) : base;
    } else if (v_fx == 17) {
        // PVC: the figures' meshes carry no normals, so the sheen comes from each facet's own: a glossy surface (GGX and toon
        // specular pick the low roughness up), a pale rim where it turns away, and a hard highlight where it faces a window light
        vec3 pn = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
        if (dot(pn, VIEW) < 0.0) {
            pn = -pn;
        }
        ROUGHNESS = 0.12;
        SPECULAR = 1.0;
        float rim = pow(1.0 - clamp(dot(pn, VIEW), 0.0, 1.0), 3.0);
        float glint = pow(max(dot(pn, normalize(vec3(-0.35, 0.55, 0.75))), 0.0), 18.0);
        ALBEDO = base;
        EMISSION = vec3(0.10, 0.11, 0.14) * rim * 1.5 + vec3(0.62, 0.64, 0.70) * glint;
    } else if (v_fx >= 12 && v_fx <= 15) {
        vec3 p = v_pos;
        if (v_fx == 12) {
            // checker: squares the size of a hand's width, the colour and near black
            float c = mod(floor(around(p) * 30.0) + floor(p.y * 30.0), 2.0);
            ALBEDO = c < 0.5 ? base : base * 0.18;
        } else if (v_fx == 13) {
            // stripes round the body: a dark band in every three
            ALBEDO = fract(p.y * 16.0) < 0.36 ? base * 0.2 : base;
        } else if (v_fx == 15) {
            // camo (TAZ 90): blotches of four tones in the body's own space, hard-edged like the
            // printed cloth. The colour is the light green; the rest are laid out from it.
            float big = noise3(p * 9.0);
            float mid = noise3(p * 15.0 + vec3(7.3, 1.9, 4.1));
            float fleck = noise3(p * 26.0 + vec3(2.7, 8.8, 5.5));
            vec3 camo = base;
            if (big < 0.45) {
                camo = base * vec3(0.55, 0.62, 0.48);
            }
            if (mid > 0.60) {
                camo = vec3(0.13, 0.062, 0.022);   // brown (these are linear albedo, like the vertex colour)
            }
            if (fleck > 0.71) {
                camo = vec3(0.008, 0.009, 0.007);
            }
            ALBEDO = camo;
        } else {
            // studs: bright metal dots in a grid on the dark cloth
            vec2 g = fract(vec2(around(p) * 22.0, p.y * 22.0)) - 0.5;
            if (length(g) < 0.2) {
                ALBEDO = vec3(0.82, 0.82, 0.86);
                ROUGHNESS = 0.3;
            }
        }
    } else {
        // a facet's own normal (view space), for the effects that change with the angle
        vec3 fn = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
        float facing = abs(dot(fn, VIEW));
        float t = TIME;
        vec3 p = v_pos;
        if (v_fx == 1) {
            // rainbow: hue bands climbing the figure
            vec3 c = hsv(fract(p.y * 1.6 - t * 0.45 + around(p) * 0.6), 0.85, 1.0);
            ALBEDO = c;
            EMISSION = c * 0.35;
        } else if (v_fx == 2) {
            // disco ball: little mirror tiles, each its own grey, flashing as the light swings round
            vec3 cell = floor(p * 26.0);
            vec3 f = fract(p * 26.0);
            float grout = step(0.12, min(min(f.x, f.y), f.z) + 0.06);
            float h = hash13(cell);
            float mirror = mix(0.45, 0.95, h);
            float sweep = pow(max(0.0, sin(t * 2.2 + h * 37.0 + p.y * 3.0)), 24.0);
            float sparkle = step(0.985, hash13(cell + floor(t * 7.0)));
            vec3 tint = hsv(fract(h * 3.0 + t * 0.2), 0.35, 1.0);
            ALBEDO = vec3(mirror) * mix(0.35, 1.0, grout);
            EMISSION = (tint * sweep * 2.2 + vec3(sparkle) * 3.0) * grout + vec3(mirror) * 0.12 * facing;
        } else if (v_fx == 3) {
            // galaxy: a nebula drifting through deep violet, stars that twinkle
            float n = noise3(p * 4.0 + vec3(0.0, t * 0.08, 0.0));
            float n2 = noise3(p * 9.0 - vec3(t * 0.05, 0.0, 0.0));
            vec3 deep = mix(vec3(0.03, 0.02, 0.10), vec3(0.20, 0.05, 0.38), n);
            deep = mix(deep, vec3(0.05, 0.30, 0.55), smoothstep(0.62, 0.9, n2) * 0.6);
            vec3 cell = floor(p * 55.0);
            float star = step(0.975, hash13(cell));
            float twinkle = 0.5 + 0.5 * sin(t * 4.0 + hash13(cell + 7.0) * 30.0);
            ALBEDO = deep;
            EMISSION = deep * 0.6 + vec3(star * twinkle * 2.5);
        } else if (v_fx == 4 || v_fx == 5) {
            // holographic: the hue follows the angle you see it at
            vec3 c = mix(vec3(0.85), hsv(fract(facing * 1.4 + p.y * 0.9 + t * 0.12), 0.55, 1.0), 0.85);
            ALBEDO = c;
            EMISSION = c * 0.25;
            if (v_fx == 5) {
                // glitch: now and then a band of the body jumps to the wrong colours
                float step_t = floor(t * 9.0);
                float band = floor(p.y * 22.0);
                if (hash13(vec3(band, step_t, 3.0)) > 0.86) {
                    vec3 bad = hash13(vec3(band, step_t, 9.0)) > 0.5 ? vec3(0.1, 1.0, 0.9) : vec3(1.0, 0.1, 0.7);
                    ALBEDO = bad;
                    EMISSION = bad * 1.4;
                }
                if (hash13(vec3(floor(p * 40.0).xy, step_t)) > 0.97) {
                    ALBEDO = vec3(0.0);
                    EMISSION = vec3(0.0);
                }
            }
        } else if (v_fx == 6) {
            // lava: black crust, glowing cracks that breathe
            float n = noise3(p * 7.0 + vec3(0.0, -t * 0.15, 0.0));
            float crack = 1.0 - smoothstep(0.0, 0.08, abs(n - 0.5));
            float pulse = 0.65 + 0.35 * sin(t * 2.0 + p.y * 4.0);
            vec3 glow = mix(vec3(1.0, 0.25, 0.02), vec3(1.0, 0.75, 0.15), crack);
            ALBEDO = mix(base * 0.6, glow, crack);
            EMISSION = glow * crack * pulse * 2.2;
        } else if (v_fx == 7) {
            // neon: the colour itself glows and pulses, shifting toward its opposite
            float pulse = 0.55 + 0.45 * sin(t * 4.0 + p.y * 6.0);
            vec3 c = mix(base, base.gbr, 0.5 + 0.5 * sin(t * 0.7));
            ALBEDO = c * 0.4;
            EMISSION = c * (1.2 + 1.6 * pulse);
        } else if (v_fx == 8) {
            // tartan: two dark bands crossing, a thin light line through each
            float u = fract(around(p) * 9.0);
            float v = fract(p.y * 9.0);
            float dark = (u < 0.34 ? 0.55 : 1.0) * (v < 0.34 ? 0.55 : 1.0);
            float line = (abs(u - 0.67) < 0.04 || abs(v - 0.67) < 0.04) ? 1.0 : 0.0;
            ALBEDO = mix(base * dark, vec3(0.08), (u < 0.34 && v < 0.34) ? 0.5 : 0.0);
            ALBEDO = mix(ALBEDO, vec3(0.85, 0.80, 0.70), line * 0.6);
        } else if (v_fx == 9) {
            // fishnet: a diamond mesh, the skin under it showing through the holes
            float a = fract((p.y + around(p) * 0.5) * 55.0);
            float b = fract((p.y - around(p) * 0.5) * 55.0);
            if (a > 0.22 && b > 0.22) {
                discard;
            }
        } else if (v_fx == 10) {
            // lace: rings of holes, flowers more or less
            vec3 q = p * vec3(70.0, 70.0, 70.0);
            vec2 g = fract(vec2(around(p) * 70.0, q.y)) - 0.5;
            float r = length(g);
            if (r < 0.28 || (r > 0.36 && r < 0.42 && hash13(floor(vec3(around(p) * 70.0, q.y, 1.0))) > 0.5)) {
                discard;
            }
        }
    }
#ifdef FILM_BURN
    if (burn > 0.0) {
        float h = ((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).y - burn_floor) / burn_height;
        float ragged = (hash13(floor(v_pos * 55.0)) - 0.5) * 0.05
            + 0.07 * sin(v_pos.x * 31.0 + v_pos.z * 17.0) * sin(v_pos.z * 27.0 - v_pos.x * 13.0 + v_pos.y * 9.0);
        float d = h + ragged - (burn * 1.35 - 0.15);
        if (d < 0.0) discard;
        float edge = 1.0 - smoothstep(0.02, 0.09, d);
        float charred = 1.0 - smoothstep(0.08, 0.17, d);
        ALBEDO = mix(ALBEDO, vec3(0.02, 0.008, 0.004), charred);
        EMISSION = mix(EMISSION, mix(vec3(1.6, 0.12, 0.01), vec3(4.0, 1.5, 0.15), 1.0 - smoothstep(0.0, 0.035, d)), edge);
        if (!FRONT_FACING) { ALBEDO = vec3(0.02); EMISSION = vec3(0.35, 0.05, 0.0); }
    }
#endif
}
