using Godot;
using UnitSport.Occasions.Festivals.Furcon;

namespace UnitSport.Interiors;

/// <summary>
/// Draws only the rooms that can be seen (#2342), in a building with room doors (<see cref="InteriorGenerator.HasRoomDoors"/>). Each room's part of the
/// mesh and what stands in it (furniture, props, figures, lights, particles, mirrors) hangs under one node, shown while the room is reached from the eyes
/// without crossing a shut door (<see cref="RoomGraph"/>). A door counts as open from the server's word, before its leaf has moved, until it is fully shut:
/// a room is there before the leaf uncovers it. Players and bots are nodes of their own and ask <see cref="Shows"/>
/// (<see cref="InteriorManager.RoomShown"/>).
///
/// <para>
/// The eyes are the viewport's camera, whichever it is (first or third person, photo, spectator, free, the headset's), the local player's own head (a
/// selfie's lens is near it) and the street, for the portal cameras that look in by an open street door (<see cref="DoorPortals"/>) and for a camera
/// somewhere else. A camera in no room of the building it stands in (above a ceiling) sees it all.
/// </para>
/// <para>Only drawing: collision, sounds, the server's state and every script go on in a room that is not drawn.</para>
/// </summary>
public partial class RoomSight : Node
{
    /// <summary>Where a room is, in the plan's frame.</summary>
    private readonly record struct Box(float X0, float Z0, float X1, float Z1, float Y0, float Y1)
    {
        public bool Holds(Vector3 p, float by) => p.X > X0 - by && p.X < X1 + by && p.Z > Z0 - by && p.Z < Z1 + by && p.Y > Y0 && p.Y < Y1;
    }

    /// <summary>An eye this far into a wall is in the rooms on both sides of it, m: half a wall and the near plane.</summary>
    private const float EyeSlack = 0.12f;
    /// <summary>A figure's reach: in a doorway it is in both rooms, m.</summary>
    private const float BodySlack = 0.45f;

    private readonly InteriorNode _node;
    private readonly InteriorLayout _layout;
    private readonly Box[] _rooms;
    private readonly RoomGraph _graph;
    private readonly Node3D?[] _content;
    /// <summary>What stands in several rooms at once: shown while any of them is.</summary>
    private readonly List<(Node3D Root, int[] Rooms)> _across = new();
    private readonly List<EntrancePlan> _entrances;
    /// <summary>The room behind each street door, -1 for none.</summary>
    private readonly int[] _halls;
    private bool[] _seeds, _seedsWere, _open, _openWere;
    private readonly bool[] _shown;
    private bool _ran;
    /// <summary>Draws every room whatever the doors (the measurement's other half, in the same run).</summary>
    public static bool ShowAll;

    /// <summary>A room's number over all the floors of a plan.</summary>
    public static int Number(InteriorLayout l, int floor, int room)
    {
        for (int f = 0; f < floor; f++) room += l.Floors[f].Rooms.Count;
        return room;
    }

    /// <summary>The number of the room holding a point of a floor, or -1.</summary>
    public static int Number(InteriorLayout l, int floor, float x, float z)
    {
        if (floor < 0 || floor >= l.Floors.Count) return -1;
        int r = InteriorNav.RoomAt(l.Floors[floor], new Vector2(x, z));
        return r < 0 ? -1 : Number(l, floor, r);
    }

    private RoomSight(InteriorNode node)
    {
        Name = "RoomSight";
        ProcessPriority = 1002;   // after the cameras are placed for this frame (DoorPortals, 1001), before it is drawn
        _node = node;
        _layout = node.Layout;
        var l = _layout;
        var rooms = new List<Box>();
        var links = new List<RoomGraph.Link>();
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                var b = new Box(r.X0, r.Z0, r.X1, r.Z1, l.FloorY(f) - 0.3f, l.FloorY(f) + Math.Max(l.ClearOf(r), l.StoreyHeight) + 0.1f);
                foreach (var c in r.Corners()) b = b with { X0 = Math.Min(b.X0, c.X), Z0 = Math.Min(b.Z0, c.Y), X1 = Math.Max(b.X1, c.X), Z1 = Math.Max(b.Z1, c.Y) };
                rooms.Add(b);
            }
        _rooms = rooms.ToArray();
        _entrances = l.AllEntrances().ToList();
        _halls = new int[_entrances.Count];
        int n = _rooms.Length;
        for (int f = 0; f < l.Floors.Count; f++)
        {
            var floor = l.Floors[f];
            for (int i = 0; i < floor.Rooms.Count; i++)
            {
                foreach (var o in floor.Rooms[i].Openings)
                {
                    // through a doorway, an arch or an inner window (a kitchen's hatch): the room half a metre past it
                    if (o.Kind == OpeningKind.Entry || o.Kind == OpeningKind.Window && o.Other < 0) continue;
                    var (at, outward, _) = floor.Rooms[i].WallFrame(o);
                    var past = at + outward * 0.5f;
                    int to = Number(l, f, past.X, past.Y);
                    if (to >= 0) links.Add(new(Number(l, f, i), to, DoorIn(l, f, at)));
                }
            }
            // a stair's shaft joins the floors; so does a room several storeys high to whatever is planned over it
            if (f > 0)
                foreach (var h in floor.Holes)
                {
                    float x = (h.X0 + h.X1) / 2, z = (h.Z0 + h.Z1) / 2;
                    if (Number(l, f, x, z) is >= 0 and var up && Number(l, f - 1, x, z) is >= 0 and var down) links.Add(new(up, down));
                }
        }
        for (int e = 0; e < _entrances.Count; e++)
        {
            var p = _entrances[e];
            int room = Number(l, l.EntranceFloor(p), p.X + p.InX * 0.3f, p.Z + p.InZ * 0.3f);
            _halls[e] = room;
            if (room >= 0) links.Add(new(room, n, l.InnerDoors.Count + e));
        }
        _graph = new RoomGraph(n, links);
        _seeds = new bool[n + 1];
        _seedsWere = new bool[n + 1];
        _shown = new bool[n + 1];
        _open = new bool[l.InnerDoors.Count + _entrances.Count];
        _openWere = new bool[_open.Length];
        _content = new Node3D?[n];
    }

    /// <summary>The leaf hanging in the doorway at a plan point of floor <paramref name="f"/>, or -1.</summary>
    private static int DoorIn(InteriorLayout l, int f, Vector2 at)
    {
        for (int i = 0; i < l.InnerDoors.Count; i++)
        {
            if (l.InnerDoors[i].Floor != f) continue;
            var (d, _) = InteriorManager.InnerDoorway(l, l.InnerDoors[i]);
            if (Math.Abs(d.X - at.X) < 0.05f && Math.Abs(d.Z - at.Y) < 0.05f) return i;
        }
        return -1;
    }

    /// <summary>
    /// Gives a built interior its sight: its rooms' meshes (<paramref name="meshes"/>, a room's at its number + 1) and everything already hung in the node
    /// but its doors go under the room they stand in. What is not known to be in a room stays where it is, always drawn.
    /// </summary>
    public static RoomSight AddTo(InteriorNode node, ArrayMesh?[] meshes, Material material)
    {
        var sight = new RoomSight(node);
        var things = node.GetChildren();
        for (int r = 0; r < sight._rooms.Length && r + 1 < meshes.Length; r++)
            if (meshes[r + 1] is { } mesh) sight.Content(r).AddChild(new MeshInstance3D { Name = "Mesh", Mesh = mesh, MaterialOverride = material });
        foreach (var child in things)
            if (child is Node3D thing and not DoorLeaf && thing.Name != "Mesh" && sight.RoomsOf(thing) is { Length: > 0 } rooms)
            {
                node.RemoveChild(thing);
                if (rooms.Length == 1) { sight.Content(rooms[0]).AddChild(thing); continue; }
                var root = new Node3D { Name = "Across" };
                root.AddChild(thing);
                node.AddChild(root);
                sight._across.Add((root, rooms));
            }
        node.AddChild(sight);
        return sight;
    }

    private Node3D Content(int room)
    {
        if (_content[room] is { } c) return c;
        c = new Node3D { Name = $"Room{room}" };
        _node.AddChild(c);
        return _content[room] = c;
    }

    /// <summary>The rooms a thing stands in: where it is placed, or where its parts are when it sits at the plan's origin as a mere holder.</summary>
    private int[] RoomsOf(Node3D thing)
    {
        // the stage hangs its parts once it is in the tree: its room is the plan's word
        if (thing is FurconStage && ConPlaces.StageOf(_layout) is { } st) return [Number(_layout, st.Floor, _layout.Floors[st.Floor].Rooms.IndexOf(st.Room))];
        var rooms = new SortedSet<int>();
        void Add(Vector3 at)
        {
            for (int i = 0; i < _rooms.Length; i++)
                if (_rooms[i].Holds(at, 0.02f)) rooms.Add(i);
        }
        if (thing.Position != Vector3.Zero) Add(thing.Position);
        else
            foreach (var part in thing.GetChildren())
                if (part is Node3D p && p.Position != Vector3.Zero) Add(p.Position);
        return rooms.ToArray();
    }

    public override void _Process(double delta)
    {
        if (InteriorManager.Instance is not { } im) return;
        (_seeds, _seedsWere) = (_seedsWere, _seeds);
        (_open, _openWere) = (_openWere, _open);
        Array.Clear(_seeds);
        if (GetViewport()?.GetCamera3D() is { } cam) Look(cam.GlobalPosition);
        else Array.Fill(_seeds, true);
        if (im.LocalPlayer?.Invoke() is { } me && IsInstanceValid(me) && me.InteriorKey == _layout.Key) Look(me.GlobalPosition + Vector3.Up);
        if (ShowAll) Array.Fill(_seeds, true);
        int inner = _layout.InnerDoors.Count;
        for (int i = 0; i < inner; i++) _open[i] = _node.InnerSwing(i) > 0f || im.InnerDoorOpen(_layout.Key, i);
        for (int e = 0; e < _entrances.Count; e++) _open[inner + e] = im.StreetDoorOpen(_entrances[e].Door);
        if (_ran && _seeds.AsSpan().SequenceEqual(_seedsWere) && _open.AsSpan().SequenceEqual(_openWere)) return;
        _ran = true;
        _graph.Flood(_seeds, _open, _shown);
        for (int i = 0; i < _content.Length; i++)
            if (_content[i] is { } c && c.Visible != _shown[i]) c.Visible = _shown[i];
        foreach (var (root, rooms) in _across)
        {
            bool any = false;
            foreach (int r in rooms) any |= _shown[r];
            if (root.Visible != any) root.Visible = any;
        }
    }

    /// <summary>An eye at a world point: the rooms it is in, the street when it is not in this building, every room when it is but in none of them.</summary>
    private void Look(Vector3 world)
    {
        var at = _node.ToLocal(world);
        bool any = false;
        for (int i = 0; i < _rooms.Length; i++)
            if (_rooms[i].Holds(at, EyeSlack)) any = _seeds[i] = true;
        if (any) return;
        bool here = Math.Abs(at.X) < _layout.Width / 2 + 0.5f && Math.Abs(at.Z) < _layout.Depth / 2 + 0.5f
            && at.Y > _layout.FloorY(0) - 1f && at.Y < _layout.FloorY(_layout.Floors.Count) + 1f;
        if (here) Array.Fill(_seeds, true);
        else _seeds[_graph.Outside] = true;
    }

    /// <summary>Whether a body at a world point is in a room that is drawn (or in none: it is drawn then).</summary>
    public bool Shows(Vector3 world)
    {
        if (!_ran) return true;
        var at = _node.ToLocal(world) + new Vector3(0, 0.3f, 0);
        bool any = false;
        for (int i = 0; i < _rooms.Length; i++)
        {
            if (!_rooms[i].Holds(at, BodySlack)) continue;
            if (_shown[i]) return true;
            any = true;
        }
        return !any;
    }

    /// <summary>Whether the room behind a street door is drawn: behind a shut room door, the street need not be drawn in its doorway either (<see cref="DoorPortals"/>).</summary>
    public bool ShowsDoor(string door)
    {
        for (int e = 0; e < _halls.Length; e++)
            if (_entrances[e].Door == door) return !_ran || _halls[e] < 0 || _shown[_halls[e]];
        return true;
    }

    /// <summary>Whether a room of a floor is drawn (checks).</summary>
    public bool Shown(int floor, int room) => _shown[Number(_layout, floor, room)];

    /// <summary>How many rooms are drawn, of how many (checks).</summary>
    public (int Shown, int Of) Count() => (_shown.Take(_rooms.Length).Count(s => s), _rooms.Length);

    /// <summary>The kinds of the drawn rooms, floor by floor (checks).</summary>
    public string Kinds() => string.Join("; ", _layout.Floors.Select((fl, f) => (f, On: fl.Rooms.Where((_, i) => Shown(f, i)).GroupBy(r => r.Type).Select(g => $"{g.Count()} {g.Key}")))
        .Where(x => x.On.Any()).Select(x => $"floor {x.f}: {string.Join(", ", x.On)}"));

    /// <summary>The node a room's things hang under (checks).</summary>
    public Node3D? ContentOf(int floor, int room) => _content[Number(_layout, floor, room)];
}
