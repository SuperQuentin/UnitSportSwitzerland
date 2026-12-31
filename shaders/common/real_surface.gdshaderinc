// The realistic styles' packed material sets (tools/realistic/materials.txt), as every STYLE_REAL body samples them:
// Packed as
//   <set>_ah  sRGB colour, height in alpha       <set>_nr  normal x, normal y (OpenGL), roughness
// A set is laid in metres on a surface's own frame (along, up): the body fills a RealSurf once per pixel, the material
// functions write what they found into it, and the body tilts the normal at the end (docs/notes/styles/realistic.md).
#ifndef COMMON_REAL_SURFACE
#define COMMON_REAL_SURFACE

// Every set of the towns in two arrays, a layer a set (Styles/RealTowns.Layers, the same order): a street and a house cost
// two samplers each, not two a material, which a phone's GPU may not have.
uniform sampler2DArray town_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray town_nr : filter_linear_mipmap_anisotropic, repeat_enable;
const float T_ASPHALT = 0.0;
const float T_ASPHALT_DARK = 1.0;
const float T_CONCRETE = 2.0;
const float T_SETTS_ARC = 3.0;
const float T_SLABS = 4.0;
const float T_GRAVEL = 5.0;
const float T_DIRT = 6.0;
const float T_RUBBLE = 7.0;
const float T_RENDER = 8.0;
const float T_RENDER_OLD = 9.0;
const float T_ASHLAR = 10.0;
const float T_STONE_PALE = 11.0;
const float T_LOGS = 12.0;
const float T_BOARDS = 13.0;
const float T_BRICK = 14.0;
const float T_SIDING = 15.0;
const float T_TILES_FLAT = 16.0;
const float T_TILES_ROMAN = 17.0;
const float T_SLATES = 18.0;
const float T_SHINGLES = 19.0;
const float T_BITUMEN = 20.0;

struct RealSurf {
    vec2 dx;      // how (along, up), metres, moves a pixel to the right and
    vec2 dy;      // a pixel down: taken outside every branch, where a derivative is defined
    vec2 shift;   // this building's own piece of the pictures, metres
    vec2 tilt;    // the normal's x and y in the frame (along, up)
    float rough;  // -1 until a set is laid
    float ao;     // how open to the sky the grain is, 1 on top
    vec3 trim;    // the dressed stone of a town house's corners and windows
    vec3 wall;    // the bare material's colour: what is painted over it later is told by the difference
};

RealSurf real_surf(vec2 p, vec2 shift) {
    return RealSurf(dFdx(p), dFdy(p), shift, vec2(0.0), -1.0, 1.0, vec3(0.5), vec3(-1.0));
}

// Lays a set at p (metres along and up), `size` metres a picture. The baked colour gives the hue and the picture its
// grain (its mean is its last mip); `chroma` is how much of the picture's own change of hue comes through.
// `even` is how much of the picture's own stains is taken out, `fine` the size they start at, in halvings of the picture.
vec3 real_lay_even(float layer, vec2 p, float size, vec3 col, float chroma, float relief, float even, float fine, inout RealSurf s) {
    vec2 k = vec2(1.0, -1.0) / size;   // up the surface is up the picture
    vec2 uv = (p + s.shift) * k;
    vec4 a = textureGrad(town_ah, vec3(uv, layer), s.dx * k, s.dy * k);
    vec3 b = textureGrad(town_nr, vec3(uv, layer), s.dx * k, s.dy * k).xyz;
    vec4 whole = textureLod(town_ah, vec3(0.5, 0.5, layer), 12.0);
    vec3 mean = max(whole.rgb, vec3(0.01));
    // most of what a picture shows at an eighth of its size is a stain that would come back every `size` metres: divided out
    // (never sharper than a pixel: far off that divided a picture long faded to its mean by noise)
    float texels = float(textureSize(town_ah, 0).x);
    float pixel = log2(max(max(length(s.dx * k), length(s.dy * k)) * texels, 1.0));
    vec4 wide = textureLod(town_ah, vec3(uv, layer), max(max(log2(texels) - fine, 0.0), pixel));
    vec3 broad = wide.rgb;
    vec3 g = a.rgb / mix(mean, max(broad, mean * 0.35), even);
    g = mix(vec3(dot(g, vec3(0.2126, 0.7152, 0.0722))), g, chroma);
    g = clamp(g, vec3(0.22), vec3(2.0));
    s.tilt = (b.xy * 2.0 - 1.0) * relief;
    s.rough = b.z;
    s.ao = mix(0.5, 1.0, smoothstep(0.0, 0.45, a.a - (wide.a - whole.a) * even));   // its broad hollows too
    return col * g;
}

vec3 real_lay(float layer, vec2 p, float size, vec3 col, float chroma, float relief, inout RealSurf s) {
    return real_lay_even(layer, p, size, col, chroma, relief, 0.75, 3.5, s);
}

// The surface's normal n (world, unit) tilted by the set's, t along and b up it (world, unit).
vec3 real_tilt(vec3 n, vec3 t, vec3 b, vec2 tilt) {
    return normalize(n * sqrt(max(1.0 - dot(tilt, tilt), 0.05)) + t * tilt.x + b * tilt.y);
}

// smooth value noise, 0..1, a cell a unit; no sin(), steady on big coordinates
float real_hash(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float real_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(real_hash(i), real_hash(i + vec2(1.0, 0.0)), f.x),
        mix(real_hash(i + vec2(0.0, 1.0)), real_hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
#endif
