using Godot;
using UnitSport.Core;
using static UnitSport.Avatar.A320Layout;

namespace UnitSport.Avatar;

/// <summary>The A320 seen from afar (#2606): the same outline in about a thousand triangles, one mesh with nothing that moves, and its gear in another.</summary>
public static partial class A320MeshBuilder
{
    private static readonly Color WindowBand = new(0.55f, 0.58f, 0.63f);

    /// <summary>One mesh for every tail colour, built once. Node space, origin on the ground between the main wheels.</summary>
    public static ArrayMesh Far(Color tail)
    {
        if (_far.TryGetValue(tail, out var mesh)) return mesh;
        var m = new MeshScratch();
        // the hull: the skin's rows at a few stations, closed; the windows as a band
        float[] stations = { TailZ, -17f, -14f, -11.5f, BarrelRear, BarrelFront, 13.4f, 15f, 16.2f, 17.1f, NoseZ };
        int rows = Levels.Length - 1;
        var colours = new Color[rows * 2];
        for (int k = 0; k < rows; k++) colours[k] = colours[rows * 2 - 1 - k] = k == WindowRow ? WindowBand : RowColour(k, tail);
        var rings = new Vector3[stations.Length][];
        for (int i = 0; i < stations.Length; i++)
        {
            var r = rings[i] = new Vector3[rows * 2];
            for (int k = 0; k < rows; k++) (r[k], r[rows + k]) = (Po(stations[i], H[k], 1), Po(stations[i], H[rows - k], -1));
        }
        m.Loft(rings, colours, White);
        // the windscreen: a dark patch over the nose, bent where the hull's stations and rows bend, so that it stays off the skin
        foreach (int sg in new[] { 1, -1 })
        {
            Vector3 Off(float z, float h, float off)
            {
                var (a, _, b) = Section(z);
                var n = new Vector3(sg * Mathf.Sqrt(Mathf.Max(0f, 1f - h * h)) / a, h / b, 0f);
                return Po(z, h, sg) + n.Normalized() * off;
            }
            Vector3[] Glass(float z, float low, float high) => new[] { Off(z, low, 0.03f), Off(z, H[8], 0.03f), Off(z, high, 0.03f), Off(z, 0.55f, -0.1f) };
            m.Loft(new[] { Glass(15.3f, 0.42f, 0.72f), Glass(16.2f, 0.385f, 0.74f), Glass(17.1f, 0.35f, H[9]) }, Rep(Dark, 4), Dark);
        }

        var edges = new[] { WingTop, WingTop, WingTop, WingTop, Edge, WingUnder, WingUnder, WingUnder, WingUnder };
        var stab = new[] { WingTop, WingTop, Edge, WingUnder, WingUnder };
        foreach (int sg in new[] { 1, -1 })
        {
            m.Loft(new[] { WingRing(sg, 0.6f, 1f), WingRing(sg, WingRootX, 1f), WingRing(sg, WingKinkX, 1f), WingRing(sg, WingTipX, 1f) }, edges, Edge);
            // the sharklet's foot: just clear of the wing's end face in front, and of its underside behind
            float y = Ymid(WingTipX) + 0.006f, up = SharkletHeight, xt = WingTipX + 0.12f * up;
            m.Loft(new[]
            {
                new[] { new Vector3(sg * (WingTipX + 0.015f), y, WingTipLeadingZ), new Vector3(sg * (WingTipX + 0.1f), y, WingTipTrailingZ), new Vector3(sg * (WingTipX - 0.1f), y, WingTipTrailingZ) },
                new[] { new Vector3(sg * xt, y + up, WingTipLeadingZ - 0.55f * up), new Vector3(sg * (xt + 0.05f), y + up, WingTipTrailingZ - 0.15f * up), new Vector3(sg * (xt - 0.05f), y + up, WingTipTrailingZ - 0.15f * up) },
            }, Rep(tail, 3), tail);
            Vector3[] Ring(float x) => new[] { StabPt(sg, x, 0f, 0), StabPt(sg, x, 0.3f, 1), StabPt(sg, x, 1f, 1), StabPt(sg, x, 1f, -1), StabPt(sg, x, 0.3f, -1) };
            m.Loft(new[] { Ring(0f), Ring(StabTipX) }, stab, Edge);
            float ex = sg * EngineX;
            m.Tube(new Vector3(ex, EngineY, EngineInletZ), new Vector3(ex, EngineY, 5.6f), 1.0f, NacelleRadius, White, 10);
            m.Tube(new Vector3(ex, EngineY, 5.6f), new Vector3(ex, EngineY, 4.1f), NacelleRadius, 0.62f, White, 10);
            m.Tube(new Vector3(ex, EngineY, 4.1f), new Vector3(ex, EngineY, EngineExhaustZ - 0.1f), 0.5f, 0.1f, Hull, 6);
            m.Tube(new Vector3(ex, EngineY, EngineInletZ + 0.03f), new Vector3(ex, EngineY, EngineInletZ - 0.1f), 0.9f, 0.9f, Dark, 10);
            m.Box(new Vector3(ex, EngineY + NacelleRadius - 0.05f, 4.8f), new Vector3(0.2f, 0.4f, 3f), Hull);
        }
        Vector3[] Fin(float y) => new[] { FinPt(y, 0f, 0), FinPt(y, 0.3f, 1), FinPt(y, 1f, 1), FinPt(y, 1f, -1), FinPt(y, 0.3f, -1) };
        m.Loft(new[] { Fin(5.4f), Fin(FinTopY) }, Rep(tail, 5), tail);
        return _far[tail] = m.Build();
    }
    private static readonly Dictionary<Color, ArrayMesh> _far = new();

    /// <summary>Its gear, down.</summary>
    public static ArrayMesh FarGear()
    {
        if (_farGear != null) return _farGear;
        var m = new MeshScratch();
        foreach (int sg in new[] { 1, -1 })
        {
            float x = sg * MainGearX, z = MainHinge.Z;
            m.Tube(new Vector3(x, 2.5f, z), new Vector3(x, MainWheelRadius, z), 0.15f, 0.1f, Grey, 5);
            foreach (float off in new[] { -WheelSpread, WheelSpread })
                m.Tube(new Vector3(x + off - MainWheelWidth / 2, MainWheelRadius, z), new Vector3(x + off + MainWheelWidth / 2, MainWheelRadius, z), MainWheelRadius, MainWheelRadius, Dark, 8);
        }
        m.Tube(NoseHinge, new Vector3(0, NoseWheelRadius, NoseGearZ), 0.12f, 0.07f, Grey, 5);
        m.Tube(new Vector3(-0.32f, NoseWheelRadius, NoseGearZ), new Vector3(0.32f, NoseWheelRadius, NoseGearZ), NoseWheelRadius, NoseWheelRadius, Dark, 8);
        return _farGear = m.Build();
    }
    private static ArrayMesh? _farGear;

    [Showcase("Aircraft", "A320 seen from afar", Figure = true)]
    private static ArrayMesh ShowcaseFar() => Far(new Color(0.75f, 0.1f, 0.14f));

    [Showcase("Aircraft", "A320 gear seen from afar", Figure = true)]
    private static ArrayMesh ShowcaseFarGear() => FarGear();
}
