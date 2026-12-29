using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;
using static UnitSport.Airports.Airfield.PropBuilder;

namespace UnitSport.Airports.Airfield;

/// <summary>The airfield's furniture (#2607): signs, light fittings, floodlight masts, the windsock, a tower's shaft and cab, fire stations.</summary>
public static class AirfieldModels
{
    private static readonly Color Steel = Paint(0.62f, 0.64f, 0.66f), Dark = Paint(0.12f, 0.13f, 0.14f), Orange = Paint(0.93f, 0.42f, 0.08f),
        White = Paint(0.92f, 0.92f, 0.90f), Concrete = Paint(0.76f, 0.75f, 0.72f), Glass = Paint(0.13f, 0.22f, 0.27f), RoofGrey = Paint(0.36f, 0.38f, 0.40f),
        Door = Paint(0.74f, 0.12f, 0.10f), Brick = Paint(0.72f, 0.62f, 0.52f);

    /// <summary>The furniture's material: its lamps steady at night.</summary>
    public static ShaderMaterial Material()
    {
        var m = StyleKit.Material(MaterialRole.Prop);
        m.SetShaderParameter("flicker", 0f);
        m.SetShaderParameter("glow_base", 2.2f);
        return m;
    }

    // ---- signs ----

    private const float SignFoot = 0.35f, SignDeep = 0.22f;

    /// <summary>A panel's width: its text, a third of its height of margin either side.</summary>
    private static float PanelWidth(SignPanel p, float height)
    {
        float letter = height * 0.58f * 0.55f;
        return (float)PaintFont.WidthOfText(p.Text, letter, letter * 0.4f) + height * 0.5f;
    }

    /// <summary>A sign on its legs, its face toward <c>-Z</c>: the reader comes the other way.</summary>
    public static void Sign(PropBuilder b, IReadOnlyList<SignPanel> panels, float height)
    {
        float total = panels.Sum(p => PanelWidth(p, height)), left = total / 2;   // from the reader's left, which is +x
        float middle = SignFoot + height / 2;
        b.Box(new(0, middle, SignDeep / 2), new(total + 0.08f, height + 0.08f, SignDeep), Dark, floor: true);
        int legs = Math.Max(2, (int)(total / 1.4f) + 1);
        for (int i = 0; i < legs; i++) b.Box(new(-total / 2 + 0.25f + (total - 0.5f) * i / (legs - 1), SignFoot / 2, SignDeep / 2), new(0.07f, SignFoot, 0.07f), Orange);
        foreach (var p in panels)
        {
            float w = PanelWidth(p, height);
            // lit from inside: a part of a lamp, so the colour holds by day
            var (ground, text) = p.Look switch
            {
                SignLook.Mandatory => (Paint(0.80f, 0.07f, 0.06f, 0.35f), Paint(0.97f, 0.97f, 0.97f, 0.4f)),
                SignLook.Location => (Paint(0.05f, 0.05f, 0.05f), Paint(1f, 0.80f, 0.05f, 0.4f)),
                _ => (Paint(1f, 0.78f, 0.04f, 0.35f), Paint(0.04f, 0.04f, 0.04f)),
            };
            void Face(float inset, float z, Color c) =>
                b.Quad(new(left - inset, SignFoot + inset, z), new(left - w + inset, SignFoot + inset, z), new(left - w + inset, SignFoot + height - inset, z), new(left - inset, SignFoot + height - inset, z), c);
            Face(0.02f, -0.012f, ground);
            if (p.Look == SignLook.Location)
            {
                // its yellow line round
                float o = 0.06f, t = 0.05f;
                foreach (var (x0, x1, y0, y1) in new[] { (o, w - o, o, o + t), (o, w - o, height - o - t, height - o), (o, o + t, o + t, height - o - t), (w - o - t, w - o, o + t, height - o - t) })
                    b.Quad(new(left - x0, SignFoot + y0, -0.024f), new(left - x1, SignFoot + y0, -0.024f), new(left - x1, SignFoot + y1, -0.024f), new(left - x0, SignFoot + y1, -0.024f), text);
            }
            b.Text(p.Text, new(left - w / 2, SignFoot + height * 0.21f, -0.024f), height * 0.58f, height * 0.085f, text);
            left -= w;
        }
    }

    // ---- lights' fittings ----

    /// <summary>An elevated light: a stalk and its lens.</summary>
    public static void EdgeLight(PropBuilder b, float up, Color lens)
    {
        b.Drum(Vector3.Zero, 0.04f, 0.12f, 0.12f, Dark, 6);
        b.Drum(new(0, 0.04f, 0), up - 0.1f, 0.03f, 0.03f, Orange, 5, lid: false);
        b.Drum(new(0, up - 0.06f, 0), 0.14f, 0.08f, 0.05f, lens, 6);
    }

    /// <summary>A PAPI unit: a low box on legs, its lamps toward <c>-Z</c>.</summary>
    public static void PapiUnit(PropBuilder b)
    {
        foreach (float x in (float[])[-0.45f, 0.45f]) b.Box(new(x, 0.21f, 0.1f), new(0.06f, 0.42f, 0.7f), Dark);
        b.Box(new(0, 0.5f, 0.1f), new(1.15f, 0.32f, 1.1f), Orange, floor: true);
        foreach (float x in (float[])[-0.36f, 0, 0.36f]) b.Box(new(x, 0.5f, -0.46f), new(0.24f, 0.18f, 0.08f), Dark);
    }

    // ---- floodlights ----

    public const float LampsDown = 0.6f;

    /// <summary>An apron's mast, its lamps toward <c>-Z</c>.</summary>
    public static void Mast(PropBuilder b, float height)
    {
        b.Drum(Vector3.Zero, 0.6f, 0.55f, 0.55f, Concrete, 8);
        b.Drum(new(0, 0.6f, 0), height - 0.6f, 0.24f, 0.13f, Steel, 6, lid: false);
        MastHead(b, height);
    }

    /// <summary>The same lamps on a post on a roof (#3366), from the building's foot.</summary>
    public static void RoofFlood(PropBuilder b, float roof, float height)
    {
        b.Drum(new(0, roof - 0.4f, 0), height - roof + 0.4f, 0.16f, 0.11f, Steel, 6, lid: false);
        MastHead(b, height);
    }

    private static void MastHead(PropBuilder b, float height)
    {
        b.Box(new(0, height, 0), new(3.4f, 0.14f, 0.14f), Steel, floor: true);
        b.Box(new(0, height - 0.75f, 0), new(3.4f, 0.14f, 0.14f), Steel, floor: true);
        var at = b.Place;
        for (int i = 0; i < 8; i++)
        {
            // eight lamps in two rows, tipped down at the stands
            b.Place = at * new Transform3D(new Basis(Vector3.Right, -LampsDown), new(-1.35f + 0.9f * (i % 4), height - (i < 4 ? 0 : 0.75f), -0.32f));
            b.Box(Vector3.Zero, new(0.62f, 0.44f, 0.24f), Dark, floor: true);
            b.Quad(new(0.27f, -0.18f, -0.135f), new(-0.27f, -0.18f, -0.135f), new(-0.27f, 0.18f, -0.135f), new(0.27f, 0.18f, -0.135f), Paint(1f, 0.96f, 0.86f, 1f));
        }
        b.Place = at;
    }

    // ---- the windsock ----

    public const float SockMast = 6.2f, SockLength = 3.6f;

    public static void WindsockMast(PropBuilder b)
    {
        b.Drum(Vector3.Zero, 0.25f, 0.3f, 0.3f, Concrete, 8);
        for (int i = 0; i < 6; i++) b.Drum(new(0, 0.25f + i, 0), 1f, 0.07f, 0.07f, i % 2 == 0 ? Orange : White, 6, lid: i == 5);
        b.Box(new(0, SockMast + 0.45f, 0), new(0.12f, 0.12f, 0.12f), Paint(1f, 0.1f, 0.08f, 1f), floor: true);
    }

    /// <summary>The cloth: a cone of five bands, orange and white, open at both ends; the shader hangs and shakes it (UV.x along it).</summary>
    public static ArrayMesh WindsockCloth()
    {
        const int rings = 16, sides = 10;
        var (v, c, uv, idx) = (new List<Vector3>(), new List<Color>(), new List<Vector2>(), new List<int>());
        for (int band = 0; band < 5; band++)
        {
            var colour = (band % 2 == 0 ? Orange : White).SrgbToLinear();
            int start = v.Count, n = rings / 5 + 1;
            for (int r = 0; r <= n; r++)
            {
                float t = (band + (float)r / n) / 5, radius = Mathf.Lerp(0.45f, 0.22f, t);
                for (int s = 0; s <= sides; s++)
                {
                    float a = Mathf.Tau * s / sides;
                    v.Add(new(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, -t * SockLength));
                    c.Add(colour);
                    uv.Add(new(t, (float)s / sides));
                }
            }
            for (int r = 0; r < n; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = start + r * (sides + 1) + s, d = a + sides + 1;
                    idx.AddRange([a, d, a + 1, a + 1, d, d + 1]);
                }
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = c.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.CustomAabb = new Aabb(new(-SockLength, -SockLength, -SockLength), Vector3.One * 2 * SockLength);
        return mesh;
    }

    public static ShaderMaterial WindsockMaterial(float speed)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/windsock.gdshader") };
        m.SetShaderParameter("wind", speed);
        return m;
    }

    public static Node3D Windsock(float speed, Material props)
    {
        var b = new PropBuilder();
        WindsockMast(b);
        var node = new Node3D();
        node.AddChild(new MeshInstance3D { Name = "Mast", Mesh = ChunkNode.ToPropMesh(b.Data(), props), VisibilityRangeEnd = 2500 });
        node.AddChild(new MeshInstance3D { Name = "Sock", Mesh = WindsockCloth(), MaterialOverride = WindsockMaterial(speed), Position = new(0, SockMast, 0), VisibilityRangeEnd = 2500 });
        return ZoomRanges.TrackTree(node);
    }

    // ---- the tower ----

    /// <summary>A shaft from <see cref="TowerPlan.Foot"/> and the cab: a gallery, eight panes leaning out, a roof with its aerials.</summary>
    public static void Tower(PropBuilder b, TowerPlan t)
    {
        const int sides = 8;
        float floor = (float)t.CabFloor, radius = (float)t.CabRadius, eaves = floor + 3.4f;
        if (t.Shaft > 0)
        {
            float foot = (float)t.Foot - 0.3f, shaft = (float)t.Shaft;
            b.Drum(new(0, foot, 0), floor - 1.6f - foot, shaft, shaft, Concrete, sides, lid: false);
            b.Drum(new(0, floor - 1.6f, 0), 1.6f, shaft, radius + 0.7f, Concrete, sides, lid: false);
            // windows up the stairs
            for (float y = foot + 3.5f; y < floor - 3.5f; y += 3.6f)
                b.Box(new(0, y, -shaft * Mathf.Cos(Mathf.Pi / sides) - 0.02f), new(0.9f, 1.3f, 0.08f), Glass);
        }
        b.Drum(new(0, floor, 0), 0.25f, radius + 0.9f, radius + 0.9f, White, sides, floor: true);
        b.Drum(new(0, floor + 0.25f, 0), 0.75f, radius, radius + 0.05f, White, sides, lid: false);
        // (the glass: TowerGlass)
        for (int i = 0; i < sides; i++)
        {
            // the frames between the panes
            float a = Mathf.Tau * i / sides;
            Vector3 out0 = new(Mathf.Sin(a), 0, -Mathf.Cos(a)), across = new(Mathf.Cos(a), 0, Mathf.Sin(a));
            Vector3 lo = out0 * (radius + 0.09f) + Vector3.Up * (floor + 1f), hi = out0 * (radius + 0.59f) + Vector3.Up * eaves;
            b.Quad(lo + across * 0.09f, lo - across * 0.09f, hi - across * 0.09f, hi + across * 0.09f, White);
            // the gallery's rail
            float next = Mathf.Tau * (i + 1) / sides;
            Vector3 p = out0 * (radius + 0.85f), q = new Vector3(Mathf.Sin(next), 0, -Mathf.Cos(next)) * (radius + 0.85f);
            foreach (float y in (float[])[0.75f, 1.25f])
            {
                Vector3 u = Vector3.Up * (floor + y), h = Vector3.Up * 0.05f;
                b.Quad(q + u, p + u, p + u + h, q + u + h, Steel);
                b.Quad(p + u, q + u, q + u + h, p + u + h, Steel);
            }
            b.Box(p + Vector3.Up * (floor + 0.8f), new(0.05f, 1.1f, 0.05f), Steel);
        }
        b.Drum(new(0, eaves, 0), 0.45f, radius + 0.95f, radius + 0.85f, RoofGrey, sides, floor: true);
        b.Drum(new(0, eaves + 0.45f, 0), 0.7f, 1.1f, 0.9f, White, sides);
        b.Drum(new(0.9f, eaves + 0.45f, 0.9f), 3.2f, 0.05f, 0.03f, Steel, 5);
        b.Drum(new(-1.0f, eaves + 0.45f, 0.7f), 2.4f, 0.05f, 0.03f, Steel, 5);
        b.Box(new(0, eaves + 1.3f, 0), new(0.4f, 0.3f, 0.4f), Paint(0.95f, 0.98f, 0.95f, 0.95f));
    }

    /// <summary>The cab's panes, a mesh of their own: dark from outside, not drawn for who stands in the cab.</summary>
    public static void TowerGlass(PropBuilder b, TowerPlan t) =>
        b.Drum(new(0, (float)t.CabFloor + 1f, 0), 2.4f, (float)t.CabRadius + 0.05f, (float)t.CabRadius + 0.55f, Glass, 8, lid: false);

    /// <summary>The cab's floor over its slab, m.</summary>
    public const float CabSlab = 0.25f;
    /// <summary>The desks run along six of the eight sides; the two behind have the lift.</summary>
    public static readonly float[] CabDesks = [22.5f, -22.5f, 67.5f, -67.5f, 112.5f, -112.5f];
    /// <summary>From the cab's middle to the middle of a side.</summary>
    public static float CabSide(TowerPlan t) => (float)t.CabRadius * Mathf.Cos(Mathf.Pi / 8);
    /// <summary>The lift's shaft in the back of the cab: its middle on the floor, its size.</summary>
    public static (Vector3 At, Vector3 Size) CabLift(TowerPlan t) => (new(0, (float)t.CabFloor + CabSlab, (float)t.CabRadius - 1.0f), new(1.3f, 2.3f, 1.1f));
    public static (Vector3 Middle, Vector3 Size, float Turn) CabDesk(TowerPlan t, float angle)
    {
        float turn = -Mathf.DegToRad(angle), wide = 2 * (float)t.CabRadius * Mathf.Sin(Mathf.Pi / 8) * 0.74f;
        return (new Basis(Vector3.Up, turn) * new Vector3(0, 0, -(CabSide(t) - 0.42f)) + Vector3.Up * ((float)t.CabFloor + CabSlab + 0.37f), new(wide, 0.74f, 0.66f), turn);
    }

    /// <summary>What the controllers work with (#2642): desks under the windows, their screens, the lift that brings one up.</summary>
    public static void TowerCab(PropBuilder b, TowerPlan t)
    {
        Color desk = Paint(0.42f, 0.44f, 0.47f), top = Paint(0.80f, 0.78f, 0.72f), carpet = Paint(0.24f, 0.30f, 0.36f), seat = Paint(0.16f, 0.22f, 0.34f);
        Color radar = Paint(0.10f, 0.34f, 0.24f, 0.5f), strips = Paint(0.55f, 0.72f, 0.86f, 0.45f), clock = Paint(0.95f, 0.45f, 0.12f, 0.6f);
        float floor = (float)t.CabFloor + CabSlab;
        b.Drum(new(0, floor + 0.004f, 0), 0.006f, (float)t.CabRadius - 0.06f, (float)t.CabRadius - 0.06f, carpet, 8);
        int n = 0;
        foreach (float angle in CabDesks)
        {
            var (middle, size, turn) = CabDesk(t, angle);
            b.Place = new(new Basis(Vector3.Up, turn), middle);
            b.Box(new(0, -0.04f, -0.12f), size with { Y = 0.66f, Z = 0.36f }, desk);
            b.Box(new(0, 0.33f, 0), size with { Y = 0.06f }, top, floor: true);
            for (int i = 0; i < 2; i++, n++)
            {
                float x = size.X * (i == 0 ? -0.24f : 0.24f);
                b.Box(new(x, 0.38f, -0.16f), new(0.18f, 0.05f, 0.14f), Dark);
                b.Box(new(x, 0.55f, -0.18f), new(0.56f, 0.34f, 0.05f), Dark, floor: true);
                b.Quad(new(x - 0.25f, 0.41f, -0.145f), new(x + 0.25f, 0.41f, -0.145f), new(x + 0.25f, 0.69f, -0.145f), new(x - 0.25f, 0.69f, -0.145f), n % 3 == 0 ? strips : radar);
                b.Box(new(x, 0.37f, 0.10f), new(0.40f, 0.02f, 0.14f), Dark);
            }
            // a microphone on its stalk
            b.Drum(new(0, 0.36f, 0.02f), 0.26f, 0.012f, 0.008f, Dark, 5);
            b.Drum(new(0, 0.60f, 0.02f), 0.06f, 0.022f, 0.022f, Steel, 6);
            // a chair, out of the way in front of it
            if (Mathf.Abs(angle) < 100 && t.CabRadius > 4)
            {
                b.Drum(new(0.1f, -0.37f, 0.72f), 0.42f, 0.03f, 0.03f, Steel, 6);
                b.Box(new(0.1f, 0.08f, 0.72f), new(0.46f, 0.08f, 0.44f), seat, floor: true);
                b.Box(new(0.1f, 0.42f, 0.95f), new(0.44f, 0.5f, 0.07f), seat, floor: true);
            }
        }
        b.Place = Transform3D.Identity;
        var (lift, box) = CabLift(t);
        b.Box(lift + Vector3.Up * (box.Y / 2), box, White);
        float front = lift.Z - box.Z / 2;
        b.Box(lift with { Y = lift.Y + 1.02f, Z = front - 0.01f }, new(0.96f, 2.04f, 0.04f), Steel);
        b.Box(lift with { Y = lift.Y + 1.02f, Z = front - 0.035f }, new(0.02f, 2.02f, 0.01f), Dark);
        b.Box(lift + new Vector3(0.57f, 1.15f, -box.Z / 2 - 0.02f), new(0.08f, 0.14f, 0.03f), clock);
        b.Box(lift + new Vector3(0, 2.18f, -box.Z / 2 - 0.02f), new(0.5f, 0.14f, 0.03f), clock);
    }

    /// <summary>The door at a tower's foot, in the plane of its wall, looking toward <c>-Z</c>.</summary>
    public static void TowerDoor(PropBuilder b)
    {
        b.Box(new(0, 1.15f, 0.2f), new(1.5f, 2.9f, 0.64f), White, floor: true);   // (deep: a shaft has a corner there)
        b.Box(new(0, 1.02f, -0.11f), new(1.06f, 2.04f, 0.08f), Paint(0.18f, 0.32f, 0.46f), floor: true);
        b.Box(new(-0.38f, 1.02f, -0.18f), new(0.05f, 0.24f, 0.06f), Steel, floor: true);
        b.Box(new(0, 2.32f, -0.13f), new(1.3f, 0.34f, 0.04f), Paint(0.05f, 0.05f, 0.05f), floor: true);
        b.Text("TOWER", new(0, 2.22f, -0.16f), 0.2f, 0.032f, Paint(1f, 0.80f, 0.05f, 0.4f));
        b.Box(new(0, 2.66f, -0.45f), new(1.7f, 0.08f, 0.8f), RoofGrey, floor: true);
    }

    /// <summary>The top of the beacon above the building's ground.</summary>
    public static float BeaconHeight(TowerPlan t) => (float)t.CabFloor + 3.4f + 1.35f;

    // ---- the fire station ----

    /// <summary>Red bay doors toward <c>-Z</c>, on a mapped building's wall or with a building of their own behind them (+Z).</summary>
    public static void FireStation(PropBuilder b, FireStationPlan f)
    {
        float height = (float)f.Height, width = (float)f.Width;
        var (bay, up) = Bay(f);
        if (f.Building < 0)
        {
            float deep = (float)f.Depth;
            foreach (var (middle, size) in Walls(f)) b.Box(middle, size, Brick);
            b.Box(new(0, height + 0.12f, deep / 2), new(width + 0.6f, 0.36f, deep + 0.6f), RoofGrey, floor: true);
            b.Box(new(width / 2 - 2.2f, height + 2.2f, deep - 2.2f), new(3.4f, 3.8f, 3.4f), Brick);   // the hose tower
        }
        // a mapped building's wall is drawn some decimetres before its outline here and there: its doors stand clear of it
        var place = b.Place;
        float frame = f.Building >= 0 ? 0.16f + MappedOut : 0.16f;
        if (f.Building >= 0) b.Place = place * new Transform3D(Basis.Identity, new Vector3(0, 0, -MappedOut));
        for (int i = 0; i < f.Bays; i++)
        {
            float x = (i - (f.Bays - 1) / 2f) * (float)f.Pitch;
            // round the opening, a little into it: not in one plane with the wall's own edge
            foreach (int side in stackalloc[] { -1, 1 }) b.Box(new(x + side * (bay / 2 + 0.085f), up / 2 + 0.1f, -0.12f + frame / 2), new(0.2f, up + 0.2f, frame), White);
            b.Box(new(x, up + 0.085f, -0.12f + frame / 2), new(bay - 0.03f, 0.2f, frame), White, floor: true);
            // a mapped building has no inside: behind its open door it is dark
            if (f.Building >= 0) b.Quad(new(x + bay / 2, 0, -0.03f), new(x - bay / 2, 0, -0.03f), new(x - bay / 2, up, -0.03f), new(x + bay / 2, up, -0.03f), Paint(0.035f, 0.035f, 0.04f));
            // the door rolled up over it
            b.Box(new(x, up - 0.22f, -0.05f), new(bay, 0.44f, 0.06f), Door, floor: true);
            b.Box(new(x, up + 0.45f, -0.18f), new(0.5f, 0.16f, 0.44f), Paint(1f, 0.93f, 0.8f, 0.95f), floor: true);
        }
        if (height - up > 1.2f) b.Text("FIRE", new(0, up + 0.7f, -0.025f), Math.Min(0.8f, height - up - 0.6f), 0.12f, Door);
        b.Place = place;
    }

    private const float MappedOut = 0.45f;

    /// <summary>How wide and how high a bay's opening is.</summary>
    private static (float Wide, float High) Bay(FireStationPlan f) => (Math.Min(4.4f, (float)(f.Width - 1) / f.Bays - 0.6f), Math.Min(4.6f, (float)f.Height - 1.3f));

    /// <summary>The walls of a station of the airport's own, to be drawn and to bump into: the engines stand in the hall between them.</summary>
    public static IEnumerable<(Vector3 Middle, Vector3 Size)> Walls(FireStationPlan f)
    {
        const float thick = 0.3f, sunk = 1;
        var (bay, up) = Bay(f);
        float height = (float)f.Height, width = (float)f.Width, deep = (float)f.Depth, pitch = (float)f.Pitch, high = height + sunk, middle = (height - sunk) / 2;
        foreach (int side in new[] { -1, 1 }) yield return (new(side * (width - thick) / 2, middle, deep / 2), new(thick, high, deep));
        yield return (new(0, middle, deep - thick / 2), new(width - 2 * thick, high, thick));
        yield return (new(0, (up + height) / 2, thick / 2), new(width - 2 * thick, height - up, thick));
        // between the doors
        float from = -width / 2 + thick;
        for (int i = 0; i <= f.Bays; i++)
        {
            float to = i < f.Bays ? (i - (f.Bays - 1) / 2f) * pitch - bay / 2 : width / 2 - thick;
            if (to - from > 0.05f) yield return (new((from + to) / 2, (up - sunk) / 2, thick / 2), new(to - from, up + sunk, thick));
            from = to + bay;
        }
    }

    // ---- the model viewer ----

    private static Node3D Shown(Action<PropBuilder> draw)
    {
        var b = new PropBuilder();
        draw(b);
        return new MeshInstance3D { Mesh = ChunkNode.ToPropMesh(b.Data(), Material()) };
    }

    [Showcase("Airport", "airfield")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcases()
    {
        SignPanel M(string t) => new(SignLook.Mandatory, t);
        SignPanel L(string t) => new(SignLook.Location, t);
        SignPanel D(string t) => new(SignLook.Direction, t);
        yield return ("holding sign", () => Shown(b => Sign(b, [L("A"), M("15-33")], 0.9f)));
        yield return ("direction sign", () => Shown(b => Sign(b, [D("< B7"), D("{ C"), L("A"), D("C }"), D("D >")], 0.9f)));
        yield return ("sign letters", () => Shown(b =>
        {
            b.Place = new(Basis.Identity, new(0, 1.6f, 0));
            Sign(b, [D("ABCDEFGHI")], 0.9f);
            b.Place = Transform3D.Identity;
            Sign(b, [D("JKLMNOPQR")], 0.9f);
            b.Place = new(Basis.Identity, new(0, -1.6f, 0));
            Sign(b, [D("STUVWXYZ")], 0.9f);
        }));
        yield return ("edge light", () => Shown(b => EdgeLight(b, 0.35f, Paint(0.3f, 0.45f, 1f, 1f))));
        yield return ("PAPI unit", () => Shown(PapiUnit));
        yield return ("floodlight mast", () => Shown(b => Mast(b, 22)));
        yield return ("floodlights on a roof", () => Shown(b => RoofFlood(b, 0.4f, 5)));
        yield return ("windsock, light wind", () => Windsock(3, Material()));
        yield return ("windsock, strong wind", () => Windsock(8, Material()));
        TowerPlan whole = new(default, 0, 3.2, 0, 24, 5, -1, Provenance.Inferred), cab = new(default, 0, 0, 0, 0, 5.5, 0, Provenance.Mapped);
        yield return ("tower, whole", () => Shown(b => { Tower(b, whole); TowerGlass(b, whole); }));
        yield return ("tower, cab on a mapped one", () => Shown(b => { Tower(b, cab); TowerGlass(b, cab); }));
        yield return ("tower, inside its cab", () => Shown(b => TowerCab(b, cab)));
        yield return ("tower, its door", () => Shown(TowerDoor));
        yield return ("fire station", () => Shown(b => FireStation(b, new(default, 0, 4, 30, 16, 7.5, -1, Provenance.Inferred))));
        yield return ("fire station's doors on a mapped building", () => Shown(b =>
        {
            b.Box(new(0, 3.5f, 6), new(24, 7, 12), Concrete);
            FireStation(b, new(default, 0, 4, 24, 0, 7, 0, Provenance.Mapped));
        }));
    }
}
