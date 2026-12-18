using Godot;
using UnitSport.Core;
using UnitSport.Terrain;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The convention's props outside (#2342), on every client: the banner arch on the station square, on the way from the cable car to the
/// hotel, and the ring of logo flags round it (<see cref="FurconPlaces.ArchOf"/>, <see cref="FurconPlaces.FlagsOf"/>). Stands while the
/// convention runs at a resolved site and this player has its decorations on (a player's Off for the occasion takes them away, as every
/// festival's bunting). Places are <see cref="GlobalPos"/>, put in the world by the origin and set on the ground through
/// <see cref="IWorldGround"/> (again when the ground changes, <see cref="IWorldGround.Version"/>, until every piece has found it). Built
/// once per site, looked at once a second; nothing moves. An origin container: the shifter moves its children.
/// The generic red flag ring every festival gets is not drawn for this one (<see cref="FestivalOccasion"/>): these flags are its ring.
/// </summary>
public partial class FurconSite : Node3D, IOriginContainer
{
    public const string NodeName = "FurconSite";

    public static FurconSite? Instance { get; private set; }

    private readonly IWorldGround? _ground;
    private readonly WorldOrigin _origin;
    private readonly List<(Node3D Node, GlobalPos At, double TrueYaw)> _pieces = new();
    private ResolvedSite? _site;
    private double _look;
    private int _groundVersion = int.MinValue;
    private bool _grounded;

    /// <summary>The arch and the flags stand (checks).</summary>
    public bool Built => _pieces.Count > 0;

    /// <summary>Pieces standing, and how many found the ground (checks).</summary>
    public int Pieces => _pieces.Count;

    public int OnGround { get; private set; }

    public FurconSite(IWorldGround? ground, WorldOrigin origin)
    {
        Name = NodeName;
        _ground = ground;
        _origin = origin;
    }

    public FurconSite() : this(null, WorldOrigin.SwissDefault()) { }

    public static FurconSite Create(Node world, IWorldGround? ground, WorldOrigin origin)
    {
        var s = new FurconSite(ground, origin);
        world.AddChild(s);
        return s;
    }

    public override void _EnterTree() => Instance = this;

    public override void _Ready() => AddChild(new FurconWalkLead(_ground, _origin));

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Process(double delta)
    {
        _look -= delta;
        if (_look > 0) return;
        _look = 1.0;
        Refresh();
    }

    private void Refresh()
    {
        var site = FurconService.Instance?.Site;
        bool shown = site != null && OccasionManager.Instance?.IsActive(FurconBrand.Id, OccasionFacets.Decorations) == true;
        if (!shown)
        {
            if (Built) Clear();
            return;
        }
        if (Built && _site == site)
        {
            int version = _ground?.Version ?? 0;
            if (!_grounded || version != _groundVersion) Place();
            return;
        }
        Clear();
        _site = site;
        Build(site!);
        Place();
    }

    private void Clear()
    {
        foreach (var (node, _, _) in _pieces) node.QueueFree();
        _pieces.Clear();
        _site = null;
        _grounded = false;
        OnGround = 0;
    }

    private void Build(ResolvedSite site)
    {
        var frame = FurconModels.FrameMaterial();
        var (archAt, archYaw) = FurconPlaces.ArchOf(site.Pos);
        Add(FurconModels.BannerArch(frame), archAt, archYaw);
        int k = 0;
        foreach (var at in FurconPlaces.FlagsOf(site.Pos))
        {
            // each flag's cloth flies outward from the square's middle, so the ring reads as a ring from the arch
            // (the cloth hangs along the flag's +X: a turn of atan2(north, east) about up points it there)
            var (east, north, _) = FurconPlaces.SquareOf(site.Pos).OffsetTo(at);
            Add(FurconModels.LogoFlag(frame), at, Math.Atan2(north, east));
            k++;
        }
        // the hostel's terrace with the pool and the campfire ring (phase 3): one piece on the shelf west of the hostel
        var terrace = new FurconTerrace();
        Add(terrace, site.Pos.Moved(TerraceLayout.OriginEast, TerraceLayout.OriginNorth), TerraceLayout.YawRad);
        GD.Print($"[furcon] site props: the arch, {k} flags and the terrace at {site.Name}");
    }

    private void Add(Node3D node, GlobalPos at, double trueYaw)
    {
        AddChild(node);
        _pieces.Add((node, at, trueYaw));
    }

    /// <summary>Puts every piece at its place on the ground (where the ground is known; the rest wait for it).</summary>
    private void Place()
    {
        _groundVersion = _ground?.Version ?? 0;
        int found = 0;
        foreach (var (node, at, trueYaw) in _pieces)
        {
            var w = _origin.ToWorld(at);
            if (_ground != null && _ground.TryGetHeight(w, out float h))
            {
                w.Y = h;
                found++;
            }
            node.Position = w;
            node.Rotation = new Vector3(0, _origin.WorldYaw(w, (float)trueYaw), 0);
            if (node is FurconTerrace terrace && node.IsInsideTree()) terrace.Settle(p => _ground != null && _ground.TryGetHeight(p, out float y) ? y : null);
        }
        OnGround = found;
        _grounded = found == _pieces.Count;
    }
}
