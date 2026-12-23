using Godot;
using UnitSport.Core;

namespace UnitSport.Interiors;

/// <summary>
/// A building with room doors (#2342, <see cref="InteriorGenerator.HasRoomDoors"/>) is drawn a room at a time: which stretch of the mesh is
/// which room's (<see cref="MeshData.Parts"/>), and the leaf of its doors.
/// </summary>
public static partial class InteriorMeshBuilder
{
    /// <summary>A stretch of the vertices that belongs to a room (its number over all floors, <see cref="RoomSight.Number"/>), or to none (-1: always drawn).</summary>
    public readonly record struct RoomPart(int Room, int From, int To);

    /// <summary>The stretches as they are laid down; null for a building drawn whole.</summary>
    [ThreadStatic] private static List<(int Room, int From)>? _parts;

    /// <summary>What is laid down from here on belongs to <paramref name="room"/> (-1: to none). Gives back whose it was.</summary>
    private static int Into(Scratch s, int room)
    {
        if (_parts == null) return -1;
        int was = _parts.Count > 0 ? _parts[^1].Room : -1;
        if (was != room || _parts.Count == 0) _parts.Add((room, s.V.Count));
        return was;
    }

    /// <summary>The same for the room holding a point of floor <paramref name="f"/> (none: -1).</summary>
    private static void IntoAt(Scratch s, InteriorLayout l, int f, float x, float z)
    {
        if (_parts != null) Into(s, RoomSight.Number(l, f, x, z));
    }

    private static void IntoAt(Scratch s, InteriorLayout l, int f, RectPlan r) => IntoAt(s, l, f, (r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2);

    private static RoomPart[]? TakeParts(Scratch s)
    {
        if (_parts is not { } p) return null;
        _parts = null;
        var parts = new RoomPart[p.Count];
        for (int i = 0; i < parts.Length; i++) parts[i] = new RoomPart(p[i].Room, p[i].From, i + 1 < p.Count ? p[i + 1].From : s.V.Count);
        return parts;
    }

    /// <summary>How far a room door's leaf laps the wall beside its doorway: no chink onto a room that is not drawn, m.</summary>
    public const float RoomLeafLap = 0.04f;

    private static readonly Color DoorOak = C(0.66f, 0.46f, 0.28f), DoorBand = C(0.24f, 0.42f, 0.46f), DoorSteel = C(0.76f, 0.78f, 0.80f), DoorBar = C(0.60f, 0.62f, 0.64f);

    /// <summary>
    /// A room door's leaf in its hinge's frame, as <see cref="Leaf"/>: x from the hinge across the opening (toward -x when <paramref name="mirrored"/>), z
    /// 0..<paramref name="thickness"/> toward the corridor. A hotel's: oak with a teal band, a steel kick plate and a push plate with a bar handle on both faces.
    /// </summary>
    public static MeshData RoomLeaf(float width, float height, float thickness, bool mirrored = false)
    {
        var s = new Scratch();
        void Box(float x0, float y0, float z0, float x1, float y1, float z1, Color col) =>
            s.Box(new Vector3(mirrored ? -x1 : x0, y0, z0), new Vector3(mirrored ? -x0 : x1, y1, z1), col, false);
        Box(0, 0.005f, 0, width, height, thickness, DoorOak);
        foreach (var (a, b, c) in new[] { (-0.014f, 0f, -0.05f), (thickness, thickness + 0.014f, thickness + 0.05f) })
        {
            Box(0.08f, 1.32f, a, width - 0.05f, 1.50f, b, DoorBand);
            Box(0.08f, 0.04f, a, width - 0.05f, 0.26f, b, DoorSteel);
            float h0 = width - 0.17f, h1 = width - 0.09f;
            Box(h0, 0.86f, a, h1, 1.24f, b, DoorSteel);
            Box(h0 + 0.02f, 0.92f, Math.Min(a, c), h1 - 0.02f, 1.18f, Math.Max(b, c), DoorBar);
        }
        return new MeshData(s.V.ToArray(), s.C.ToArray(), s.Col.ToArray());
    }

    /// <summary>A public room's pair, half open, and a bedroom's leaf beside it, shut.</summary>
    [Showcase("Furcon", "Room doors")]
    private static Node3D ShowcaseRoomDoors()
    {
        var root = new Node3D { Name = "RoomDoors" };
        var material = Styles.StyleKit.Material(Styles.MaterialRole.Interior);
        var pair = DoorLeaf.CreateRoom("pair", Transform3D.Identity, 1.8f, 2.3f, material);
        pair.SetSwing(0.5f);
        root.AddChild(pair);
        var single = DoorLeaf.CreateRoom("single", new Transform3D(Basis.Identity, new Vector3(2.2f, 0, 0)), 1.0f, 2.05f, material);
        single.SetSwing(0);
        root.AddChild(single);
        return root;
    }
}
