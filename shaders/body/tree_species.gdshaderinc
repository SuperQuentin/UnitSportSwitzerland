// Written by tools/trees/trees.py: the realistic trees in the order of Terrain/TreeKinds.
// spruce, larch, arolla, beech, maple, lime, fruit, shrub
const float SPECIES_GIRTH[8] = float[](0.260, 0.260, 0.260, 0.260, 0.400, 0.380, 0.340, 0.420);
// light through a leaf, how much one tree differs from the next, the bark's colour over its picture
const float SPECIES_THROUGH[8] = float[](0.450, 1.150, 0.400, 1.000, 0.950, 1.050, 0.950, 0.950);
const float SPECIES_VARY[8] = float[](0.550, 0.600, 0.450, 0.500, 0.600, 0.450, 0.700, 0.800);
const vec3 SPECIES_BARK[8] = vec3[](vec3(0.80, 0.72, 0.66), vec3(1.05, 0.82, 0.68), vec3(0.85, 0.80, 0.76), vec3(1.25, 1.28, 1.25), vec3(1.05, 1.00, 0.92), vec3(0.85, 0.82, 0.78), vec3(0.80, 0.74, 0.68), vec3(0.90, 0.85, 0.78));
// each shape's reach from its trunk over its height, two a species
const float TREE_RADIUS[16] = float[](0.1489, 0.1344, 0.1998, 0.1510, 0.1836, 0.2079, 0.2927, 0.3165, 0.4205, 0.5081, 0.3433, 0.3723, 0.3808, 0.4119, 0.4464, 0.4085);
// the impostor sheet: trees across and down, pictures round a tree, the air left round each (tools/trees/bake)
const ivec2 TREE_SHEET = ivec2(4, 4);
const int TREE_AZIMUTHS = 8;
const float TREE_MARGIN = 1.05;
