using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Interiors.Patrons;
using UnitSport.Terrain;

namespace UnitSport.World;

/// <summary>
/// The street's stationary people (#2318, street life of #2250): on S6's benches, at stops, before shop windows and
/// chatting in pairs, per tile, client-side and cosmetic like the walkers (nothing on the wire: every client places the
/// same people from the tile's plan and the shared clock). Spots from <see cref="StreetDwellerPlan"/>; who is there when,
/// how they are drawn and posed is the venue patrons' (<see cref="VenuePatrons.ForStreet"/>, #1244): S2's people, skinned
/// within 30 m and posed once in a while (no mesh rebuilt), still copies further, none past 160 m; a change only out of view.
/// </summary>
public partial class StreetDwellers : Node
{
    private const string NodeName = "StreetDwellers";

    /// <summary><c>--nodwellers</c>: none (before/after shots).</summary>
    public static readonly bool Enabled = !CmdArgs.Has("--nodwellers");

    /// <summary><c>--dwellerlog</c>: each tile's spots by kind as it is furnished.</summary>
    private static readonly bool Log = CmdArgs.Has("--dwellerlog");

    private readonly IWorldGround _ground;

    public StreetDwellers(IWorldGround ground)
    {
        Name = NodeName;
        _ground = ground;
    }

    public StreetDwellers() : this(null!) { }

    public override void _Ready()
    {
        if (_ground == null) return;
        _ground.TileFurnished += OnFurnished;
        _ground.TileUnfurnished += OnUnfurnished;
    }

    public override void _ExitTree()
    {
        if (_ground == null) return;
        _ground.TileFurnished -= OnFurnished;
        _ground.TileUnfurnished -= OnUnfurnished;
    }

    private static void OnUnfurnished(GroundTile tile, ChunkNode node) => node.GetNodeOrNull(NodeName)?.QueueFree();

    private void OnFurnished(GroundTile tile, ChunkNode node, DoorSpot[] doors)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        // as many as the walkers' setting asks (#2253: 120 a city centre's busiest, a phone 20, the test profile none)
        float density = Math.Min(1f, GameSettings.Current.TrafficWalkers / (float)GameSettings.DefaultWalkers);
        if (!Enabled || density <= 0 || node.StreetLife is not { } life) return;
        var fronts = new List<FrontDoor>(doors.Length);
        foreach (var d in doors)
            if (d.Width > 0) fronts.Add(new FrontDoor(d.Position, d.Outward, d.Width, d.Shop != Loot.ShopType.None || d.Bank || d.Unit, d.Kind, d.Vehicle));
        float? Ground(Vector3 local)
        {
            var world = node.ToGlobal(local);
            return _ground.TryGetHeight(world, out float h) ? node.ToLocal(world with { Y = h }).Y : null;
        }
        var plan = StreetDwellerPlan.Plan(life, fronts, Ground, p => VenueTerraces.Carriageway(life.Roads, p));
        if (Log) LogTile(tile, plan);
        if (plan.Count == 0) return;
        var spots = new List<PatronSpot>(plan.Count);
        var scale = new float[plan.Count];
        foreach (var s in plan)
        {
            scale[spots.Count] = s.Scale * density;
            spots.Add(new PatronSpot(s.Group, s.Place, s.Places, s.At, s.Yaw, s.Floor, s.Seated ? PatronPose.Chair : PatronPose.Stand,
                ActivityOf(s.Kind), VenueOf(s.Kind), 0, -1));
        }
        if (VenuePatrons.ForStreet(spots, scale) is not { } people) return;
        node.AddChild(people);
        Placed.Add(people);
        if (Log) _logged.Add(people);
    }

    /// <summary>Every tile's street people (#2458: the walkers count them toward a street's crowd); freed ones dropped as read.</summary>
    private static readonly List<VenuePatrons> Placed = new();

    /// <summary>
    /// (#2458) The street people shown within <paramref name="radius"/> m of <paramref name="eye"/>, and how many of them
    /// <paramref name="camera"/> has in view. A few times a second, never per frame.
    /// </summary>
    public static (int Near, int InView) Within(Vector3 eye, float radius, Camera3D? camera)
    {
        int near = 0, seen = 0;
        for (int i = Placed.Count - 1; i >= 0; i--)
        {
            var p = Placed[i];
            if (!IsInstanceValid(p)) { Placed.RemoveAt(i); continue; }
            var (n, s) = p.ShownWithin(eye, radius, camera);
            near += n;
            seen += s;
        }
        return (near, seen);
    }

    /// <summary>
    /// (#2665) The street people's looks within <paramref name="radius"/> m of <paramref name="at"/>, each look's nearest into
    /// <paramref name="nearest"/> (indices of <c>StreetPeople.Adult</c>): a new walker wears none of them. Once a walker's spawn.
    /// </summary>
    public static void LooksWithin(Vector3 at, float radius, float[] nearest)
    {
        for (int i = Placed.Count - 1; i >= 0; i--)
        {
            var p = Placed[i];
            if (!IsInstanceValid(p)) { Placed.RemoveAt(i); continue; }
            p.LooksWithin(at, radius, nearest);
        }
    }

    private readonly List<VenuePatrons> _logged = new();
    private double _logAt;

    /// <summary><c>--dwellerlog</c>: every 5 s, how many are out, skinned and drawn as still copies.</summary>
    public override void _Process(double delta)
    {
        if (!Log || (_logAt += delta) < 5) return;
        _logAt = 0;
        int nodes = 0, shown = 0, skinned = 0, stills = 0;
        _logged.RemoveAll(n => !IsInstanceValid(n));
        foreach (var n in _logged)
        {
            var c = n.Counts();
            nodes++; shown += c.Shown; skinned += c.Skinned; stills += c.Stills;
        }
        // (#2709) how far from the eye they stand: within 40 m (the audit's measure), 100 m and 250 m
        string away = "";
        if (GetViewport()?.GetCamera3D() is { } cam)
        {
            var eye = cam.GlobalPosition;
            away = $"; {Within(eye, 40f, null).Near} within 40 m, {Within(eye, 100f, null).Near} within 100 m, {Within(eye, 250f, null).Near} within 250 m";
        }
        GD.Print($"[dwellers] {nodes} tiles: {shown} out, {skinned} skinned, {stills} still copies{away}");
    }

    public static PatronActivity ActivityOf(DwellerKind k) => k switch
    {
        DwellerKind.Bench => PatronActivity.Rest,
        DwellerKind.StopSeat or DwellerKind.StopStand or DwellerKind.Doorstep or DwellerKind.Farm => PatronActivity.Wait,
        DwellerKind.Window or DwellerKind.Garden => PatronActivity.Browse,
        _ => PatronActivity.Chat,
    };

    public static PatronVenue VenueOf(DwellerKind k) => k switch
    {
        DwellerKind.Bench => PatronVenue.StreetBench,
        DwellerKind.StopSeat or DwellerKind.StopStand => PatronVenue.StreetStop,
        DwellerKind.Window => PatronVenue.StreetWindow,
        DwellerKind.Doorstep => PatronVenue.StreetDoor,
        DwellerKind.Farm or DwellerKind.Garden => PatronVenue.StreetFarm,
        _ => PatronVenue.StreetChat,
    };

    private void LogTile(GroundTile tile, List<DwellerSpot> plan)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"[dwellers] {_ground.ContentName(tile)}: {plan.Count} places");
        foreach (var g in plan.GroupBy(s => s.Kind).OrderBy(g => g.Key))
            sb.Append(System.FormattableString.Invariant($"; {g.Key} {g.Count()} (scale {g.Average(s => s.Scale):0.00})"));
        GD.Print(sb.ToString());
    }
}
