using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.People;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Airports.Ramp;

/// <summary>An apron bus seen from near (#3010): its shell with windows, its doors' leaves, the people standing in it. Shared meshes on nodes; nothing is built again.</summary>
public partial class BusCabin : Node3D
{
    private const int Looks = 8;
    private readonly List<(MeshInstance3D Node, int Side, int Ahead)> _leaves = [];
    private readonly MultiMeshInstance3D?[] _people = new MultiMeshInstance3D?[Looks];
    private float _left = -1, _right = -1;
    private int _shown = -1, _who;
    /// <summary>Where each stands now, X to its right and Y back, and whether that is not their own spot.</summary>
    private readonly Vector2[] _stand = [.. System.Linq.Enumerable.Select(RampModels.BusSpots, s => new Vector2(-s.X, -s.Z))];
    private bool _moved;
    /// <summary>So far from the middle there is room to stand, m.</summary>
    public const float Room = 1.12f;
    private static Material? _body, _glass;

    public static BusCabin Create()
    {
        var c = new BusCabin { Name = "Cabin" };
        c.SetProcess(false);
        _body ??= HumanMeshBuilder.Material();
        _glass ??= CarRig.GlassMaterial();
        MeshInstance3D Part(Mesh mesh)
        {
            var n = new MeshInstance3D { Mesh = mesh };
            c.AddChild(n);
            MeshScratch.Paint(n, _body, _glass);
            return n;
        }
        Part(RampModels.BusShell());
        foreach (int side in new[] { -1, 1 })
            foreach (int ahead in new[] { -1, 1 })
            {
                var n = Part(RampModels.BusLeaves(side, ahead));
                n.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                c._leaves.Add((n, side, ahead));
            }
        c.Doors(0, 0);
        return c;
    }

    /// <summary>How far the doors of its right and of its left are open, 0..1: the leaves come out of the wall, then slide along it.</summary>
    public void Doors(float right, float left)
    {
        if (right == _right && left == _left) return;
        (_right, _left) = (right, left);
        foreach (var (node, side, ahead) in _leaves)
        {
            float k = side < 0 ? right : left;
            // two doors' leaves stand in the gap between them: one behind the other
            float out_ = Mathf.SmoothStep(0, 1, Mathf.Clamp(k / 0.3f, 0, 1)) * (ahead > 0 ? 0.088f : 0.143f), along = Mathf.SmoothStep(0, 1, Mathf.Clamp((k - 0.2f) / 0.8f, 0, 1)) * (RampModels.BusDoor - 0.03f);
            // (authored +X left, +Z ahead: the node is half a turn round)
            node.Position = new Vector3(-side * out_, 0, -ahead * along);
        }
    }

    /// <summary>So many people stand in it, of those who begin at a number: the same on every peer.</summary>
    public void People(int count, int who)
    {
        // (a full bus is as full as its spots are)
        int n = Shown(count);
        if (n == _shown && who == _who || n == 0 && _shown <= 0) { _shown = n; return; }
        if (n > 0 && !Ready(who)) return;
        (_shown, _who) = (n, who);
        for (int l = 0; l < Looks; l++)
            if (_people[l] is { } node)
            {
                int its = n <= l ? 0 : (n - l + Looks - 1) / Looks;
                node.Visible = its > 0;
                node.Multimesh.VisibleInstanceCount = its;
            }
    }

    /// <summary>How many are drawn of so many in it.</summary>
    public static int Shown(int count) => count <= 0 ? 0 : Math.Clamp((int)MathF.Ceiling(count * (float)RampModels.BusSpots.Length / ApronBuses.Seats), 1, RampModels.BusSpots.Length);

    /// <summary>They make room for the players in it (<see cref="BusRoom"/>), who are given in its own plane.</summary>
    public void Give(IReadOnlyList<Vector2> players)
    {
        if (_shown <= 0 || players.Count == 0 && !_moved) return;
        _moved = false;
        for (int i = 0; i < _shown; i++)
        {
            var s = RampModels.BusSpots[i];
            var own = new Vector2(-s.X, -s.Z);
            var to = BusRoom.Stand(own, players, Room);
            _moved |= to != own;
            if (to.DistanceSquaredTo(_stand[i]) < 1e-4f && to != own || to == _stand[i]) continue;
            _stand[i] = to;
            _people[i % Looks]?.Multimesh.SetInstanceTransform(i / Looks, Placed(i));
        }
    }

    private Transform3D Placed(int i) => new(new Basis(Vector3.Up, i * 2.399f), new Vector3(_stand[i].X, RampModels.BusSpots[i].Y, _stand[i].Y));

    /// <summary>For the checks: how near the nearest of them stands to a place in its plane, m.</summary>
    public float Nearest(Vector2 to)
    {
        float near = float.PositiveInfinity;
        for (int i = 0; i < _shown; i++) near = MathF.Min(near, _stand[i].DistanceTo(to));
        return near;
    }

    private static int LookOf(int who, int l) => (int)((uint)(who * 7 + l * 5) % CrowdLooks.Travellers);

    /// <summary>The figures' still copies are there, and put where they stand.</summary>
    private bool Ready(int who)
    {
        if (!CrowdLooks.Ready) CrowdLooks.Bake(1);
        for (int l = 0; l < Looks; l++) if (CrowdLooks.Still(LookOf(who, l), CrowdLooks.Stand) == null) return false;
        if (_people[0] != null && who == _who) return true;
        for (int l = 0; l < Looks; l++)
        {
            var mesh = CrowdLooks.Still(LookOf(who, l), CrowdLooks.Stand)!;
            if (_people[l] is { } had) { had.Multimesh.Mesh = mesh; continue; }
            int n = (RampModels.BusSpots.Length - l + Looks - 1) / Looks;
            var all = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = n, VisibleInstanceCount = 0 };
            var places = MultiMeshPack.Buffer(all, null);
            for (int i = 0; i < n; i++) MultiMeshPack.Transform(places, i * MultiMeshPack.Stride(all), Placed(l + i * Looks));
            all.Buffer = places;
            _people[l] = new MultiMeshInstance3D
            {
                Name = $"People{l}", Multimesh = all, MaterialOverride = HumanMeshBuilder.FigureMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-1.5f, 0, -11), new Vector3(3, 2.6f, 15)), Visible = false,
            };
            AddChild(_people[l]);
        }
        return true;
    }

    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCabin()
    {
        static Node3D Of(float right, float left, int people)
        {
            var c = Create();
            c.Doors(right, left);
            if (people > 0) { while (!CrowdLooks.Ready) CrowdLooks.Bake(1000); c.People(people, 3); }
            foreach (var w in RampModels.Wheels(RampVehicle.Bus))
                c.AddChild(new MeshInstance3D { Mesh = RampModels.Wheel(w.Radius, w.Width, w.Out), MaterialOverride = HumanMeshBuilder.Material(), Position = new Vector3(0, w.Radius, -w.Z) });
            return c;
        }
        yield return ("Apron bus, doors open on its right", () => Of(1, 0, 0));
        yield return ("Apron bus, doors half open", () => Of(0.5f, 0.5f, 0));
        yield return ("Apron bus with a flight's people", () => Of(0, 0, 57));
    }
}

/// <summary>The apron bus to who walks in it (<see cref="PlayerDecks"/>): a floor between walls; nobody but its driver drives it, and all stand.</summary>
public sealed class ApronBusRide : Rideable
{
    public static readonly ApronBusRide One = new();
    private VehicleDeck[]? _decks;
    public override RideKind Kind => RideKind.OnFoot;
    public override string Label => "Apron bus";
    public override string Blurb => "";
    public override VehicleDeck[] Decks => _decks ??= [RampModels.BusDeck()];
    public override Node3D BuildVisual(int riderIndex, Outfit outfit = default) => BusCabin.Create();
    public override void Step(in RideInput input, in RideGround ground, float dt, ref RideMotion motion) { }
}
