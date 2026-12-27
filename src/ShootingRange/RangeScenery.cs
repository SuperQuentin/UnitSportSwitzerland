using Godot;
using UnitSport.Core;
using UnitSport.Occasions;

namespace UnitSport.ShootingRange;

/// <summary>A range end built: its node (in the range's frame, <see cref="RangePoint"/> axes: X to the shooters' right, Y up, Z toward the shooters) and what it cost.</summary>
public sealed record RangeBuilt(Node3D Root, int Triangles);

/// <summary>
/// The models of a shooting range (#2407, stage 2), built from a <see cref="RangeLayout"/> and a ground. Two ends, each one mesh and a few labels:
/// <see cref="Targets"/> (a frame with its ring face and lane number per lane, the stop butt behind: a timber front and an earth bank, only
/// where the ground behind does not already rise) and <see cref="Firing"/> (per lane a concrete pad outside the facade, a mat or a table,
/// a number plate; a light canopy on posts; a red flag on a pole). Authored in the range's frame; the placement sets the root's transform.
/// The geometry is <see cref="RangeParts"/>'s. Built when a tile is furnished, never per frame; solids (posts, the butt's front, tables) are boxes in a <c>StaticBody3D</c> on the trees' layer.
/// Cartoon first: flat vertex colours through the prop material, so every style shows them.
/// </summary>
public static class RangeScenery
{
    /// <summary>The prop material the world's props wear (fog set), or a fresh one for a showcase.</summary>
    public static ShaderMaterial NewMaterial()
    {
        var m = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        m.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(m);
        return m;
    }

    /// <summary>The target end (<see cref="RangeParts.Targets"/>) as nodes.</summary>
    public static RangeBuilt Targets(RangeLayout l, Func<double, double, double> ground, Material? material = null) =>
        Finish(new Node3D { Name = "RangeTargets" }, RangeParts.Targets(l, ground), material);

    /// <summary>The firing end (<see cref="RangeParts.Firing"/>) as nodes: a root with nothing for a row with no firing point.</summary>
    public static RangeBuilt Firing(RangeLayout l, Func<double, double, double> ground, Material? material = null) =>
        Finish(new Node3D { Name = "RangeFiring" }, RangeParts.Firing(l, ground), material);

    private static ShaderMaterial? _flag;

    /// <summary>The range flag's cloth: the festival flag's shader, rippling by <c>TIME</c> in the shader (no mesh change), the cross painted over in the red.</summary>
    private static ShaderMaterial FlagMaterial()
    {
        if (_flag != null) return _flag;
        var red = new Color(0.80f, 0.08f, 0.08f);
        _flag = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/flag_cloth.gdshader") };
        _flag.SetShaderParameter("field", red);
        _flag.SetShaderParameter("cross_colour", red);
        _flag.SetShaderParameter("swing", 0.15f);
        return _flag;
    }

    private static readonly Dictionary<(TargetType, TargetType), ArrayMesh> Hung = new();

    /// <summary>A programme's card (#2499) hung over a lane's own while it is shot, its middle at the origin: one node, its mesh built once for the game.</summary>
    public static MeshInstance3D HungCard(TargetType type, TargetType lane, Material? material)
    {
        if (!Hung.TryGetValue((type, lane), out var mesh)) Hung[(type, lane)] = mesh = Build(RangeParts.HungCard(type, lane));
        return new MeshInstance3D { Name = "ProgrammeCard", Mesh = mesh, MaterialOverride = material ?? NewMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    // ---- shared parts -------------------------------------------------------------------------------------------------------------------------

    private static RangeBuilt Finish(Node3D root, RangePartList parts, Material? material)
    {
        if (parts.Mesh.Triangles == 0) return new RangeBuilt(root, 0);
        root.AddChild(new MeshInstance3D { Name = "Structure", Mesh = Build(parts.Mesh), MaterialOverride = material ?? NewMaterial() });
        foreach (var n in parts.Numbers) AddNumber(root, n.Number, n.At, n.Height, n.Both, n.Dark);
        if (parts.Flag is { } at)
            root.AddChild(new MeshInstance3D
            {
                Name = "Flag", Mesh = Occasions.Festivals.Fahnen.FahnenFlag.Cloth(), MaterialOverride = FlagMaterial(),
                Transform = new Transform3D(Basis.FromScale(new Vector3(0.9f, 0.6f, 1f)), at),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        if (parts.Solids.Count > 0)
        {
            var sb = new StaticBody3D { Name = "Solid", CollisionLayer = World.TreeColliders.Layer, CollisionMask = 0 };
            foreach (var (c, s) in parts.Solids)
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = s }, Position = c });
            root.AddChild(sb);
        }
        return new RangeBuilt(root, parts.Mesh.Triangles + (parts.Flag != null ? 96 : 0));
    }

    private static ArrayMesh Build(RangeMesh m)
    {
        ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = m.Points.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = m.Colours.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = m.Indices.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>A lane's number as lettering facing +Z (never mirrored: a Label3D reads from its front), another turned half round for a two-sided frame.</summary>
    private static void AddNumber(Node3D root, int number, Vector3 at, float height, bool both, bool dark = false)
    {
        const int fontSize = 64;
        Label3D One(float yaw, float z) => Styles.ZoomRanges.Track(new Label3D
        {
            Name = "Number" + number,
            Text = number.ToString(),
            Font = Interiors.NeonSign.SignFont(),
            FontSize = fontSize,
            PixelSize = height / fontSize / 0.72f,
            Modulate = dark ? new Color(0.12f, 0.12f, 0.13f) : new Color(0.97f, 0.97f, 0.93f),
            OutlineSize = dark ? 0 : 8,
            OutlineModulate = new Color(0.12f, 0.12f, 0.13f),
            Shaded = false,
            DoubleSided = false,
            VisibilityRangeEnd = 140f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(new Basis(Vector3.Up, yaw), at with { Z = at.Z * z }),
        });
        root.AddChild(One(0, 1));
        if (both) root.AddChild(One(Mathf.Pi, -1));
    }

    // ---- the model viewer (--models): each end of a few ranges, on level ground ------------------------------------------------------------------

    private static RangeLayout Sample(int distance, double length, bool resolved, double firingLift = 0, double targetLift = 0, string blocked = "")
    {
        var a = UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000, 1200000, 500);
        var b = UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000 + length, 1200000, 500);
        var row = new UnitSport.Terrain.Format.ShootingRangeRecord("sample", a, b, resolved ? distance : 0,
            resolved ? UnitSport.Terrain.Format.ShootingSide.Left : UnitSport.Terrain.Format.ShootingSide.None,
            resolved ? UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000, 1200000 + distance, 500) : null,
            resolved ? UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000 + length, 1200000 + distance, 500) : null, "sample",
            resolved ? UnitSport.Terrain.Format.ShootingConfidence.Mapped : UnitSport.Terrain.Format.ShootingConfidence.Unresolved, "", "", firingLift, targetLift, blocked, Flag: 1);
        return RangeLayout.Of(row, []);
    }

    [Showcase("Shooting range")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcases()
    {
        foreach (var (label, dist, len, resolved, fl, tl, blocked) in new[]
        {
            ("300 m", 300, 17.0, true, 0.0, 0.0, ""), ("300 m lifted", 300, 17.0, true, 1.1, 0.7, "3"), ("50 m", 50, 9.6, true, 0.0, 0.0, ""), ("25 m", 25, 4.5, true, 0.0, 0.0, ""),
            ("Unresolved", 0, 6.8, false, 0.0, 0.0, ""),
        })
        {
            var l = Sample(dist, len, resolved, fl, tl, blocked);
            yield return ($"Targets {label}", () => Targets(l, l.TableGround).Root);
            if (resolved)
                yield return ($"Firing {label}", () =>
                {
                    var built = Firing(l, l.TableGround).Root;
                    built.Position = new Vector3(0, 0, -(float)l.Lanes[0].Firing!.Value.Z);   // the firing end next to the origin
                    var holder = new Node3D();
                    holder.AddChild(built);
                    return holder;
                });
        }
        foreach (var t in Enum.GetValues<TargetType>())
            yield return ($"Face {t}", () =>
            {
                var parts = new RangePartList(new RangeMesh(), [], []);
                RangeParts.AddFrame(parts.Mesh, parts.Solids, t, 0, 0, RangeLayout.FaceHeightFor(TargetFace.Of(t).HalfWidth > 0.5 ? 300 : 50), both: false, detail: true);
                return Finish(new Node3D(), parts, null).Root;
            });
        // the programmes' cards as they hang on a lane (#2499)
        foreach (var (type, lane) in new[] { (TargetType.A5, TargetType.Rifle300), (TargetType.B4, TargetType.Rifle300), (TargetType.RapidPistol, TargetType.Pistol) })
            yield return ($"Hung {type}", () =>
            {
                double height = RangeLayout.FaceHeightFor(lane == TargetType.Rifle300 ? 300 : 25);
                var parts = new RangePartList(new RangeMesh(), [], []);
                RangeParts.AddFrame(parts.Mesh, parts.Solids, lane, 0, 0, height, both: false, detail: true);
                var root = Finish(new Node3D(), parts, null).Root;
                var card = HungCard(type, lane, null);
                card.Position = new Vector3(0, (float)height, RangeParts.HungAt);
                root.AddChild(card);
                return root;
            });
    }
}
