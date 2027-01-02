// Shared by the film_*.gdshader effects of "Seven Gates": hashes, noise and the palette (linear).
const vec3 BLOOD = vec3(0.644, 0.0086, 0.0123);   // d2161d
const vec3 DARK = vec3(0.0080, 0.0027, 0.0033);   // 16090b
const vec3 PLATE = vec3(0.905, 0.651, 0.603);     // f4d3cc
const vec3 WHITE = vec3(1.0, 0.97, 0.95);

float hash1(float n) { return fract(sin(n * 127.1 + 311.7) * 43758.5453); }
float hash2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vnoise(vec2 p) {
    // the cell in whole numbers: in floats the compiler folds the +1 into the hash's own sum, and one bit off the same
    // corner hashes to another value seen from the next cell, a break in the picture
    ivec2 i = ivec2(floor(p));
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash2(vec2(i)), hash2(vec2(i + ivec2(1, 0))), f.x), mix(hash2(vec2(i + ivec2(0, 1))), hash2(vec2(i + ivec2(1, 1))), f.x), f.y);
}

mat3 spin(vec3 axis, float a) {
    float s = sin(a), c = cos(a), o = 1.0 - c;
    return mat3(
        vec3(o * axis.x * axis.x + c, o * axis.x * axis.y + axis.z * s, o * axis.z * axis.x - axis.y * s),
        vec3(o * axis.x * axis.y - axis.z * s, o * axis.y * axis.y + c, o * axis.y * axis.z + axis.x * s),
        vec3(o * axis.z * axis.x + axis.y * s, o * axis.y * axis.z - axis.x * s, o * axis.z * axis.z + c));
}
