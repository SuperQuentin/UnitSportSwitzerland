using Godot;
using UnitSport.Avatar;

namespace UnitSport.Items;

/// <summary>
/// The Fass 90 as held (#2489, docs/notes/items/fass-90.md): the army's rifle and the precision rifle, in a colour, with real
/// sizes (998 mm and about 1.13 m), the origin at the centre of the pistol grip and the barrel along +Z like every
/// <see cref="MeshScratch"/> mesh (<c>Build</c> turns it to −Z). Drawn in millimetres of the reference photo's frame (z forward from the
/// grip, y up) and put on the grip by <see cref="Lift"/>. Every opening (the stock's triangle, the handguard's vents, the ejection port,
/// the sight rings) is a real gap between solids, never a dark box on a face; nothing stands coplanar with the face it sits on.
/// </summary>
public static class Fass90Mesh
{
    private const float K = 0.001f;

    /// <summary>The photo frame's y of the grip's centre, taken off so the origin is the hand.</summary>
    private const float Lift = 14f;

    /// <summary>Height of the sight line above the grip origin, m: the rear aperture and the front ring are both centred on it.</summary>
    public const float SightHeight = (120f + Lift) * K;

    /// <summary>The mesh is held with the aperture this far behind the grip origin and the front sight ring this far ahead, m.</summary>
    public const float RearSightZ = 0.024f, FrontSightZ = 0.557f;

    public static void Append(MeshScratch s, FassVariant v) => new Pen(s, v).Draw();

    private sealed class Pen(MeshScratch s, FassVariant v)
    {
        private readonly bool _p = v.Precision;

        private static Color C(string hex) => new(hex);

        private static Vector3 P(float x, float y, float z) => new(x * K, (y + Lift) * K, z * K);

        /// <summary>A box by its z and y spans, its width and its sideways centre.</summary>
        private void Box(float z0, float z1, float y0, float y1, float w, Color c, float x = 0f) =>
            s.Box(P(x, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(w * K, (y1 - y0) * K, (z1 - z0) * K), c);

        /// <summary>A box along the line from (z0, y0) to (z1, y1), <paramref name="thick"/> across it in the same plane.</summary>
        private void Bar(float z0, float y0, float z1, float y1, float thick, float w, Color c, float x = 0f)
        {
            float dz = z1 - z0, dy = y1 - y0, len = MathF.Sqrt(dz * dz + dy * dy);
            s.Box(P(x, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(w * K, thick * K, len * K), c, new Basis(Vector3.Right, MathF.Atan2(-dy, dz)));
        }

        /// <summary>A convex outline in the z-y plane, thickened to <paramref name="w"/> sideways.</summary>
        private void Prism(Color c, float w, params (float z, float y)[] pts)
        {
            var a = new Vector3[pts.Length];
            var b = new Vector3[pts.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                a[i] = P(-w * 0.5f, pts[i].y, pts[i].z);
                b[i] = P(w * 0.5f, pts[i].y, pts[i].z);
            }
            s.Loft(new[] { a, b }, Enumerable.Repeat(c, pts.Length).ToArray(), c);
        }

        private void TubeZ(float z0, float z1, float y, float r0, float r1, Color c, int sides = 8, float x = 0f) =>
            s.Tube(P(x, y, z0), P(x, y, z1), r0 * K, r1 * K, c, sides);

        private void TubeX(float x0, float x1, float z, float y, float r, Color c, int sides = 8) =>
            s.Tube(P(x0, y, z), P(x1, y, z), r * K, c, sides);

        private void RingZ(float z, float y, float inner, float outer, float thick, Color c, int segments = 14) =>
            s.Ring(P(0, y, z), Vector3.Back, inner * K, outer * K, thick * K, c, segments);

        public void Draw()
        {
            var furniture = C(v.Furniture);
            var ribs = furniture.Lerp(new Color(0, 0, 0), furniture.Luminance > 0.6f ? 0.55f : 0.30f);   // grooves stay readable on the pale colours
            var receiver = C(v.Receiver);
            var metal = C("2b2d31");
            var steel = C("757a82");
            var dark = C("101113");
            var pad = C("17171a");

            Stock(furniture, pad);
            Receiver(receiver, steel, dark, metal);
            Grip(furniture, ribs, steel);
            Magazine();
            Handguard(furniture, ribs, dark);
            Muzzle(steel, metal);
            Bipod(metal, steel, pad);
            if (_p) Scope(metal, steel);
            else RearSight(steel);
        }

        // ---- the triangular skeleton stock: three solids round a real triangular opening, the butt pad on the back ----
        private void Stock(Color f, Color pad)
        {
            float butt = _p ? -281f : -271f, back = butt + 12f;   // the pad's rear face, then the stock's
            float Top(float z) => 73f + (z - butt) * (25f / (-22f - butt));   // the comb rises from 73 at the butt to 98 at the neck
            const float w = 36f, hole = 50.5f;   // the opening's top edge
            // top bar, the rear upright, and the strut with the neck: the opening is what the three leave between them
            Prism(f, w, (back, Top(back)), (-22f, 98f), (-22f, hole), (back, hole));
            Prism(f, w, (back, hole), (back + 24f, hole), (back + 34f, -12f), (back, -57f));
            Prism(f, w, (back + 34f, -12f), (-137f, hole), (-22f, hole), (-22f, 33f), (back, -57f));
            Box(butt, back, -61f, Top(back) + 3f, 40f, pad);   // the rubber butt pad
            Box(-26f, -8f, 28f, 104f, 42f, f);                 // the collar where the stock meets the receiver
            if (!_p) return;
            // the precision rifle's stock adjusts: a raised cheek rest on the comb, two dials at the butt
            float z0 = back + 6f, z1 = -40f;
            Prism(f, 30f, (z0, Top(z0) - 3f), (z1, Top(z1) - 3f), (z1, Top(z1) + 28f), (z0, Top(z0) + 22f));
            foreach (float sg in new[] { -1f, 1f })
                foreach (float y in new[] { 28f, -28f })
                    TubeX(sg * 18f, sg * 25f, back + 12f, y, 7f, C("2b2d31"), 10);
        }

        // ---- the receiver: a dark core in a steel shell, the ejection port a real gap on the right, the charging handle on the left ----
        private void Receiver(Color r, Color steel, Color dark, Color metal)
        {
            // the dark core sits 9 mm or more inside every outer face of the shell: a face nearer than 8 mm and facing the same way fights (docs/notes/general/zfight.md)
            Box(3f, 201f, 43f, 97f, 22f, dark);
            Box(-8f, 212f, 34f, 88f, 40f, r);
            Box(-8f, 56f, 88f, 97f, 5f, r, -17.5f);    // the right wall stops where the port begins
            Box(-8f, 212f, 88f, 97f, 5f, r, 17.5f);
            Box(-8f, 212f, 97f, 106f, 34f, r);          // the cover
            foreach (float sg in new[] { -1f, 1f })
                Bar(14f, 58f, 40f, 50f, 5f, 3f, steel, sg * 21.5f);   // the selector
            Box(186f, 194f, 88f, 106f, 6f, steel, 23f);              // the charging handle: a stalk and a knob on the left
            TubeX(26f, 36f, 190f, 106f, 5f, steel);
        }

        private void Grip(Color f, Color ribs, Color steel)
        {
            Prism(f, 34f, (42f, 36f), (-12f, 36f), (-40f, -61f), (13f, -61f));
            foreach (float y in new[] { -18f, -30f, -42f, -54f })
            {
                float z = 13f + (y + 61f) * (29f / 97f);   // the front edge
                Box(z - 3f, z + 3.5f, y - 1.5f, y + 1.5f, 37f, ribs);
            }
            Box(30f, 106f, -3f, 0.5f, 5f, steel);    // trigger guard
            Box(102f, 106f, -3f, 36f, 5f, steel);
            Bar(66f, 34f, 60f, 6f, 4f, 4f, steel);    // trigger
        }

        // ---- the 20-round magazine, smoky brown with the rounds showing, leaning forward, two studs a side ----
        private void Magazine()
        {
            var body = C("4a3f37"); var light = C("5e5148"); var dark = C("26201c");
            (float z, float y) top = (152.3f, 44f), bottom = (171f, -71f);
            // three slabs side by side, the middle one the lighter strip of rounds seen through the wall: flush, so no raised face lies over another (zfight.md)
            float th = MathF.Atan2(-(bottom.y - top.y), bottom.z - top.z);
            foreach (var (o, t, c) in new[] { (-24.25f, 34.5f, body), (0f, 14f, light), (24.25f, 34.5f, body) })
                Bar(top.z + o * MathF.Sin(th), top.y + o * MathF.Cos(th), bottom.z + o * MathF.Sin(th), bottom.y + o * MathF.Cos(th), t, 23f, c);
            // the base plate goes on from where the slabs end, 9 mm of it: a bottom face nearer than 8 mm to theirs would fight
            float ml = MathF.Sqrt((bottom.z - top.z) * (bottom.z - top.z) + (bottom.y - top.y) * (bottom.y - top.y)), ux = (bottom.z - top.z) / ml, uy = (bottom.y - top.y) / ml;
            Bar(bottom.z, bottom.y, bottom.z + 9f * ux, bottom.y + 9f * uy, 88f, 29f, dark);   // the base plate
            foreach (float t in new[] { 0.3f, 0.62f })
            {
                float z = top.z + (bottom.z - top.z) * t, y = top.y + (bottom.y - top.y) * t;
                foreach (float sg in new[] { -1f, 1f }) TubeX(sg * 10.5f, sg * 15.5f, z + 22f, y, 4f, dark);
            }
        }

        // ---- the handguard: vent slots as real gaps in the wall, the waffle of ribs, a steel front block ----
        private void Handguard(Color f, Color ribs, Color dark)
        {
            // the dark core is 9 mm or more inside every outer face (a same-facing face nearer than 8 mm fights), and the slots sit where it shows
            Box(220f, 530f, 66f, 102f, 28f, dark);
            Box(212f, 545f, 107.5f, 111f, 40f, f);
            Box(212f, 545f, 57f, 60.5f, 40f, f);
            var cuts = new List<float>();
            foreach (float c in new[] { 361f, 396f, 431f, 466f, 501f }) { cuts.Add(c - 11f); cuts.Add(c + 11f); }
            foreach (float sg in new[] { -1f, 1f })
            {
                float x = sg * 21.5f;
                Box(212f, 545f, 58f, 82f, 3f, f, x);
                Box(212f, 545f, 94f, 111f, 3f, f, x);
                float from = 212f;
                for (int i = 0; i <= cuts.Count; i += 2)
                {
                    float to = i < cuts.Count ? cuts[i] : 545f;
                    Box(from, to, 82f, 94f, 3f, f, x);
                    if (i < cuts.Count) from = cuts[i + 1];
                }
                // the ribs stay under 1 cm2 each, the size a fight is counted from
                for (int i = 0; i < 12; i++)
                    Box(232f + i * 17.5f - 1.7f, 232f + i * 17.5f + 1.7f, 61f, 80f, 3f, ribs, sg * 24.5f);
            }
        }

        private void Muzzle(Color steel, Color metal)
        {
            var mid = C("4a4e56");
            if (_p)
            {
                // heavy barrel, bare: a clamp behind a crown, no flash hider, no front sight
                Box(544f, 556f, 64f, 92f, 26f, mid);
                TubeZ(530f, 838f, 78f, 10f, 10f, metal, 12);
                TubeZ(838f, 849f, 78f, 11.5f, 11.5f, metal, 12);
                TubeZ(700f, 706f, 78f, 12.5f, 12.5f, steel, 12);
                return;
            }
            Box(544f, 567f, 62f, 106f, 30f, mid);               // the front block
            Box(552f, 562f, 48f, 62f, 10f, steel);               // the lug under it (the bipod's)
            TubeZ(530f, 672f, 78f, 6.5f, 6.5f, metal, 8);
            TubeZ(622f, 634f, 78f, 9.5f, 9.5f, metal, 8);
            // the stepped muzzle device
            foreach (var (a, b, r) in new[] { (672f, 686f, 8.5f), (686f, 698f, 10.5f), (698f, 702f, 8f), (702f, 714f, 10.5f), (714f, 718f, 8f), (718f, 727f, 10.5f) })
                TubeZ(a, b, 78f, r, r, metal, 8);
            // the hooded front sight: a column from the block, the ring that is the hood, the post inside it
            Box(552f, 562f, 106f, 112f, 12f, mid);
            RingZ(FrontSightZ * 1000f, 120f, 9f, 15f, 5f, mid);
            Box(554.5f, 559.5f, 108f, 121f, 2f, steel);
        }

        // ---- the diopter: a drum with the aperture, a base and two guards ----
        private void RearSight(Color steel)
        {
            Box(6f, 50f, 106f, 112f, 42f, steel);
            foreach (float sg in new[] { -1f, 1f }) Box(12f, 46f, 112f, 134f, 3f, steel, sg * 19.5f);
            RingZ(RearSightZ * 1000f, 120f, 5f, 11f, 14f, steel, 16);
        }

        // ---- the bipod folded under the handguard: two legs side by side, a bracket on the front ----
        private void Bipod(Color metal, Color steel, Color rubber)
        {
            if (_p)
            {
                // the heavy one: thicker legs, rubber feet, a long bracket and a brace
                foreach (float sg in new[] { -1f, 1f })
                {
                    TubeZ(232f, 480f, 49f, 5.2f, 5.2f, metal, 8, sg * 11f);
                    TubeZ(226f, 250f, 49f, 6.4f, 6.4f, rubber, 8, sg * 11f);
                }
                Box(470f, 544f, 40f, 56.5f, 36f, C("4a4e56"));
                Box(330f, 350f, 42f, 56.5f, 30f, C("4a4e56"));
                return;
            }
            foreach (float sg in new[] { -1f, 1f })
            {
                TubeZ(232f, 500f, 51f, 3.8f, 3.8f, metal, 8, sg * 9f);
                TubeZ(226f, 238f, 51f, 4.6f, 4.6f, rubber, 8, sg * 9f);
            }
            Box(498f, 544f, 44f, 56.5f, 30f, C("4a4e56"));
        }

        // ---- the telescopic sight on its rail: eyepiece, tube, objective bell, turrets, two rings ----
        private void Scope(Color metal, Color steel)
        {
            const float axis = 137f;
            var glass = C("4f7fae");
            Box(10f, 190f, 106f, 112f, 22f, metal);   // the mount rail
            foreach (float z in new[] { 70f, 170f })
            {
                Box(z - 7f, z + 7f, 110f, 117f, 16f, metal);
                RingZ(z, axis, 16.5f, 22.5f, 14f, steel, 16);
            }
            TubeZ(-14f, 14f, axis, 21.5f, 21.5f, metal, 14);
            TubeZ(14f, 40f, axis, 21.5f, 17.5f, metal, 14);
            TubeZ(40f, 230f, axis, 17.5f, 17.5f, metal, 14);
            TubeZ(230f, 262f, axis, 17.5f, 26f, metal, 14);
            TubeZ(262f, 302f, axis, 26f, 26f, metal, 14);
            TubeZ(302f, 311f, axis, 23f, 23f, glass, 14);   // 9 mm proud: a same-facing face nearer than 8 mm to the bell's cap would fight
            TubeZ(-23f, -14f, axis, 18f, 18f, glass, 14);
            s.Tube(P(0, axis + 16f, 130f), P(0, axis + 26f, 130f), 8f * K, metal, 10);   // elevation turret
            s.Tube(P(0, axis + 26f, 130f), P(0, axis + 30f, 130f), 9.5f * K, steel, 10);
            TubeX(-16f, -26f, 130f, axis, 8f, metal, 10);                                  // windage turret, right
            TubeX(-26f, -30f, 130f, axis, 9.5f, steel, 10);
            TubeX(16f, 25f, 200f, axis, 7f, metal, 10);                                    // parallax knob, left
        }
    }
}
