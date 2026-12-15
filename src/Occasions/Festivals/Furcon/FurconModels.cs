using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using static UnitSport.Occasions.PropColors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's site props (#2342), shown in the model viewer under "Furcon": the banner arch over the way from the station to the
/// hotel and the logo flag of the ring round it. Frames are vertex-coloured prop meshes (the style kit's prop material); the cloths
/// carry the logo texture (<see cref="FurconLogo.Material"/>, drawn once). Built once per site, nothing moves or is rebuilt per frame.
/// </summary>
public static class FurconModels
{
    private static readonly Color Teal = Matte(FurconBrand.Teal.R, FurconBrand.Teal.G, FurconBrand.Teal.B);
    private static readonly Color Rose = Matte(FurconBrand.Rose.R, FurconBrand.Rose.G, FurconBrand.Rose.B);
    private static readonly Color Cream = Matte(FurconBrand.Cream.R, FurconBrand.Cream.G, FurconBrand.Cream.B);
    private static readonly Color Pole = Matte(0.86f, 0.86f, 0.84f);
    private static readonly Color Foot = Matte(0.32f, 0.32f, 0.34f);

    /// <summary>The arch's clear width and the height of its beam, m.</summary>
    public const float ArchWidth = 5.2f, ArchHeight = 4.4f;

    /// <summary>The arch's frame: two teal posts on weighted feet, a cream beam, the banner board with rose edges, a row of pennants.</summary>
    public static ArrayMesh ArchFrame()
    {
        var s = new MeshScratch();
        float half = ArchWidth / 2;
        foreach (float x in new[] { -half, half })
        {
            s.Box(new Vector3(x, 0.12f, 0), new Vector3(0.7f, 0.24f, 0.9f), Foot);
            s.Tube(new Vector3(x, 0.24f, 0), new Vector3(x, ArchHeight + 0.2f, 0), 0.13f, 0.11f, Teal, 8);
            s.Box(new Vector3(x, ArchHeight + 0.32f, 0), new Vector3(0.3f, 0.2f, 0.3f), Rose);
        }
        s.Box(new Vector3(0, ArchHeight, 0), new Vector3(ArchWidth + 0.5f, 0.26f, 0.26f), Cream);
        // the banner board under the beam: cream, a rose edge top and bottom (the logo sits on it both sides)
        s.Box(new Vector3(0, ArchHeight - 0.95f, 0), new Vector3(ArchWidth - 0.4f, 1.5f, 0.06f), Cream);
        s.Box(new Vector3(0, ArchHeight - 0.19f, 0), new Vector3(ArchWidth - 0.38f, 0.1f, 0.09f), Rose);   // 1 cm proud of the board at each end, 1 cm under the beam (zfight)
        s.Box(new Vector3(0, ArchHeight - 1.72f, 0), new Vector3(ArchWidth - 0.38f, 0.1f, 0.09f), Rose);
        // teal and rose pennants hanging off the beam's ends
        for (int k = 0; k < 6; k++)
        {
            float x = -half + 0.35f + k * 0.14f;
            s.Box(new Vector3(x, ArchHeight - 0.3f, 0.16f), new Vector3(0.1f, 0.3f, 0.02f), k % 2 == 0 ? Teal : Rose);
            s.Box(new Vector3(-x, ArchHeight - 0.3f, 0.16f), new Vector3(0.1f, 0.3f, 0.02f), k % 2 == 0 ? Teal : Rose);
        }
        return s.Build();
    }

    /// <summary>A 6.2 m white pole with a rose finial; its cloth is <see cref="FlagCloth"/>.</summary>
    public static ArrayMesh FlagPole()
    {
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.08f, 0), new Vector3(0.45f, 0.16f, 0.45f), Foot);
        s.Tube(new Vector3(0, 0.16f, 0), new Vector3(0, 6.2f, 0), 0.07f, 0.045f, Pole, 6);
        s.Box(new Vector3(0, 6.3f, 0), new Vector3(0.16f, 0.16f, 0.16f), Rose);
        s.Box(new Vector3(0.75f, 6.08f, 0), new Vector3(1.5f, 0.04f, 0.04f), Pole);   // the cross arm the cloth hangs from
        return s.Build();
    }

    /// <summary>A square of cloth (the logo's UVs) in the XY plane, its top edge's middle at <paramref name="top"/>, both sides drawn by the material.</summary>
    public static ArrayMesh Cloth(Vector3 top, float size)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float h = size / 2;
        var a = top + new Vector3(-h, 0, 0);
        var b = top + new Vector3(h, 0, 0);
        var c = top + new Vector3(h, -size, 0);
        var d = top + new Vector3(-h, -size, 0);
        void V(Vector3 p, float u, float v)
        {
            st.SetNormal(Vector3.Back);
            st.SetUV(new Vector2(u, v));
            st.AddVertex(p);
        }
        V(a, 0, 0); V(b, 1, 0); V(c, 1, 1);
        V(a, 0, 0); V(c, 1, 1); V(d, 0, 1);
        return st.Commit();
    }

    /// <summary>The flag's cloth: 1.5 m square under the cross arm.</summary>
    public static ArrayMesh FlagCloth() => Cloth(new Vector3(0.78f, 6.05f, 0), 1.5f);

    /// <summary>The logo on the arch's banner, a hair in front of the board on each side.</summary>
    public static ArrayMesh BannerLogo(float side) => Cloth(new Vector3(0, ArchHeight - 0.3f, side * 0.04f), 1.3f);

    /// <summary>The prop material the frames share (the style kit's, steady, fogged like the occasion props).</summary>
    public static ShaderMaterial FrameMaterial()
    {
        var m = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        m.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(m);
        return m;
    }

    /// <summary>The arch as one node: its frame and the logo on both faces of the banner.</summary>
    [Showcase("Furcon", "Banner arch")]
    public static Node3D BannerArch() => BannerArch(FrameMaterial());

    public static Node3D BannerArch(Material frame)
    {
        var n = new Node3D { Name = "FurconArch" };
        n.AddChild(new MeshInstance3D { Name = "Frame", Mesh = ArchFrame(), MaterialOverride = frame });
        n.AddChild(new MeshInstance3D { Name = "LogoFront", Mesh = BannerLogo(1), MaterialOverride = FurconLogo.Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        n.AddChild(new MeshInstance3D { Name = "LogoBack", Mesh = BannerLogo(-1), MaterialOverride = FurconLogo.Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return n;
    }

    private static ArrayMesh? _pole, _cloth;

    /// <summary>A logo flag of the ring: the pole and its cloth (the meshes built once and shared by every flag).</summary>
    [Showcase("Furcon", "Logo flag")]
    public static Node3D LogoFlag() => LogoFlag(FrameMaterial());

    public static Node3D LogoFlag(Material frame)
    {
        var n = new Node3D { Name = "FurconFlag" };
        n.AddChild(new MeshInstance3D { Name = "Pole", Mesh = _pole ??= FlagPole(), MaterialOverride = frame });
        n.AddChild(new MeshInstance3D { Name = "Cloth", Mesh = _cloth ??= FlagCloth(), MaterialOverride = FurconLogo.Material });
        return n;
    }

    // ---- inside the hotel and hostel (phase 2) ---------------------------------------------------------

    private static readonly Color Orange = Matte(0.93f, 0.48f, 0.10f);
    private static readonly Color Stem = Matte(0.30f, 0.46f, 0.16f);
    private static readonly Color Web = Matte(0.92f, 0.92f, 0.90f);
    private static readonly Color Blade = Matte(0.84f, 0.84f, 0.86f);

    /// <summary>A lounge fan's three blades round their hub, in the XY plane facing +Z, radius <see cref="FanBladeRadius"/>; the node spins it, the mesh never changes.</summary>
    public const float FanBladeRadius = 0.2f;

    public static ArrayMesh FanBlades()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, -0.02f), new Vector3(0, 0, 0.04f), 0.035f, 0.035f, Rose, 8);
        for (int k = 0; k < 3; k++)
        {
            float a = k * Mathf.Tau / 3 + Mathf.Pi / 2;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            s.Tube(dir * 0.03f, dir * FanBladeRadius, 0.03f, 0.045f, Blade, 4);
        }
        return s.Build();
    }

    /// <summary>A pumpkin, 0.3 m across: a squat orange body in three rings and a green stem.</summary>
    public static ArrayMesh Pumpkin()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, 0), new Vector3(0, 0.07f, 0), 0.10f, 0.15f, Orange, 8);
        s.Tube(new Vector3(0, 0.07f, 0), new Vector3(0, 0.18f, 0), 0.15f, 0.15f, Orange, 8);
        s.Tube(new Vector3(0, 0.18f, 0), new Vector3(0, 0.25f, 0), 0.15f, 0.08f, Orange, 8);
        s.Box(new Vector3(0, 0.285f, 0), new Vector3(0.05f, 0.08f, 0.05f), Stem);
        return s.Build();
    }

    /// <summary>A cobweb in a ceiling corner: lying in the XZ plane at y = 0, its corner at the origin, spreading to +X and +Z, 0.6 m a side.</summary>
    public static ArrayMesh Cobweb()
    {
        var s = new MeshScratch();
        const float len = 0.6f, th = 0.008f;
        s.Tube(new Vector3(0, 0, 0), new Vector3(len, 0, 0), th, th, Web, 3);
        s.Tube(new Vector3(0, 0, 0), new Vector3(0, 0, len), th, th, Web, 3);
        s.Tube(new Vector3(0, 0, 0), new Vector3(len * 0.7f, 0, len * 0.7f), th, th, Web, 3);
        foreach (float r in new[] { 0.2f, 0.35f, 0.5f })
        {
            s.Tube(new Vector3(r, 0, 0), new Vector3(r * 0.92f, 0, r * 0.38f), th, th, Web, 3);
            s.Tube(new Vector3(r * 0.92f, 0, r * 0.38f), new Vector3(r * 0.71f, 0, r * 0.71f), th, th, Web, 3);
            s.Tube(new Vector3(r * 0.71f, 0, r * 0.71f), new Vector3(r * 0.38f, 0, r * 0.92f), th, th, Web, 3);
            s.Tube(new Vector3(r * 0.38f, 0, r * 0.92f), new Vector3(0, 0, r), th, th, Web, 3);
        }
        return s.Build();
    }

    /// <summary>The lounge fan as the viewer shows it: the interior's standing fan with its blades on (they turn in the interior).</summary>
    [Showcase("Furcon", "Lounge fan")]
    public static Node3D LoungeFan()
    {
        var m = FrameMaterial();
        var n = new Node3D { Name = "FurconFan" };
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.02f, 0), new Vector3(0.36f, 0.04f, 0.36f), Teal);
        s.Tube(new Vector3(0, 0.04f, 0), new Vector3(0, 1.2f, 0), 0.025f, 0.025f, Pole, 6);
        s.Tube(new Vector3(0, 1.25f, 0.09f), new Vector3(0, 1.25f, 0.1f), 0.26f, 0.26f, Pole, 12);
        n.AddChild(new MeshInstance3D { Name = "Stand", Mesh = s.Build(), MaterialOverride = m });
        n.AddChild(new MeshInstance3D { Name = "Blades", Mesh = FanBlades(), MaterialOverride = m, Position = new Vector3(0, 1.25f, 0.04f) });
        return n;
    }

    [Showcase("Furcon", "Pumpkin")]
    public static Node3D PumpkinProp() => One("FurconPumpkin", Pumpkin());

    [Showcase("Furcon", "Cobweb")]
    public static Node3D CobwebProp() => One("FurconCobweb", Cobweb());

    private static Node3D One(string name, ArrayMesh mesh)
    {
        var n = new Node3D { Name = name };
        n.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh, MaterialOverride = FrameMaterial() });
        return n;
    }
}
