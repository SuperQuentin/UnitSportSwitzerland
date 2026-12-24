// The realistic styles' packed material sets (tools/realistic/materials.txt), as every STYLE_REAL body samples them:
//   <set>_ah  sRGB colour, height in alpha       <set>_nr  normal x, normal y (OpenGL), roughness
// A set is laid in metres on a surface's own frame (along, up): the body fills a RealSurf once per pixel, the material
// functions write what they found into it, and the body tilts the normal at the end (docs/notes/styles/realistic.md).
#ifndef COMMON_REAL_SURFACE
#define COMMON_REAL_SURFACE

struct RealSurf {
    vec2 dx;      // how (along, up), metres, moves a pixel to the right and
    vec2 dy;      // a pixel down: taken outside every branch, where a derivative is defined
    vec2 shift;   // this building's own piece of the pictures, metres
    vec2 tilt;    // the normal's x and y in the frame (along, up)
    float rough;  // -1 until a set is laid
    float ao;     // how open to the sky the grain is, 1 on top
    vec3 wall;    // the bare material's colour: what is painted over it later is told by the difference
};

RealSurf real_surf(vec2 p, vec2 shift) {
    return RealSurf(dFdx(p), dFdy(p), shift, vec2(0.0), -1.0, 1.0, vec3(-1.0));
}

// Lays a set at p (metres along and up), `size` metres a picture. The baked colour gives the hue and the picture its
// grain (its mean is its last mip); `chroma` is how much of the picture's own change of hue comes through.
vec3 real_lay(sampler2D ah, sampler2D nr, vec2 p, float size, vec3 col, float chroma, float relief, inout RealSurf s) {
    vec2 k = vec2(1.0, -1.0) / size;   // up the surface is up the picture
    vec2 uv = (p + s.shift) * k;
    vec4 a = textureGrad(ah, uv, s.dx * k, s.dy * k);
    vec3 b = textureGrad(nr, uv, s.dx * k, s.dy * k).xyz;
    vec3 mean = max(textureLod(ah, vec2(0.5), 12.0).rgb, vec3(0.01));
    // most of what a picture shows at an eighth of its size is a stain that would come back every `size` metres: divided out
    vec3 broad = textureLod(ah, uv, max(log2(float(textureSize(ah, 0).x)) - 3.5, 0.0)).rgb;
    vec3 g = a.rgb / mix(mean, max(broad, mean * 0.35), 0.75);
    g = mix(vec3(dot(g, vec3(0.2126, 0.7152, 0.0722))), g, chroma);
    g = clamp(g, vec3(0.22), vec3(2.0));
    s.tilt = (b.xy * 2.0 - 1.0) * relief;
    s.rough = b.z;
    s.ao = mix(0.5, 1.0, smoothstep(0.0, 0.45, a.a));
    return col * g;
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
