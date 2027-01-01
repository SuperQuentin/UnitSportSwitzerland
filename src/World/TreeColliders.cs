using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Solid tree trunks, only where something can hit them.
///
/// <para>
/// The region has ~40 M trees and a forest tile 100k+, so trees get no collision of their own.
/// Instead a pool of trunk bodies (<see cref="StaticBody3D"/> + <see cref="CylinderShape3D"/>) is
/// laid out around each anchor that already asks the ground (<see cref="IWorldGround.CollisionAnchors"/>) for
/// collision — the local player, a vehicle rolling on its own, a server's bot — from the same trees the renderer
/// draws (<see cref="IWorldGround.Content"/>: a tile's <c>.trees</c> file, or a leaf's own, #2670), bucketed into
/// 10 m cells of the tile's own frame, so neither a cell nor a trunk changes when the origin moves (#185).
/// Cells are handed out and taken back as the anchor moves, around
/// it and around a point ahead along its velocity (a car at 150 km/h covers the whole radius in a
/// second), and never more than <see cref="BudgetPerFrame"/> trunks are placed in one frame.
/// </para>
///
/// <para>
/// Trunks are on their own layer (<see cref="Layer"/>): bodies include it in their mask, the
/// camera pull-in rays leave it out, so a chase camera in a forest is never shoved into the back of
/// the rider's head by a trunk it could see past. Shrubs (kind 1) stay walk-through. The trunk is a
/// cylinder the girth of the drawn trunk up to the whole tree height — a plane clipping a treetop
/// hits the tree's axis, not its crown, which is the simple choice rather than a crown shape.
/// </para>
/// </summary>
public partial class TreeColliders : Node3D, Core.IOriginContainer
{
    /// <summary>Collision layer bit of every trunk: layer 2.</summary>
    public const uint Layer = 1u << 1;

    public static TreeColliders? Instance { get; private set; }

    private const float Cell = 10f;
    private const float Radius = 45f;
    private const float LookAhead = 1.2f;   // seconds of travel
    private const int BudgetPerFrame = 64;
    /// <summary>The cells wanted are worked out this often, not every physics frame: at 40 m/s that is 4 m of the 45.</summary>
    private const double WantEvery = 0.1;
    /// <summary>A leaf whose content has not come yet (a server still streaming it) is asked again after this.</summary>
    private const double RetryEvery = 1.0;

    /// <summary>A cell of a tile, by its name (<see cref="IWorldGround.ContentName"/>) and its indices in the tile's frame.</summary>
    private readonly record struct CellKey(TileId Tile, int X, int Z);

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;

    /// <summary>A trunk, relative to its tile's NW corner (east, altitude, south), as the .trees file has it.</summary>
    private readonly record struct Trunk(float X, float Y, float Z, float Radius, float Height, float Crown);

    private readonly Dictionary<TileId, Dictionary<(int X, int Z), List<Trunk>>?> _tiles = new();
    private readonly HashSet<TileId> _loading = new();
    private readonly Dictionary<TileId, double> _retryAt = new();
    private readonly Dictionary<CellKey, List<StaticBody3D>> _live = new();
    private readonly Stack<StaticBody3D> _free = new();
    private readonly HashSet<CellKey> _wanted = new();
    private readonly List<CellKey> _scratch = new();
    private readonly List<TileId> _around = new();
    private double _now, _nextWant;
    private int _epoch;

    public int LiveTrunks { get; private set; }
    /// <summary>Main-thread milliseconds spent in the last physics frame.</summary>
    public double LastMs { get; private set; }
    public double MaxMs { get; set; }

    public TreeColliders(IWorldGround ground, WorldOrigin origin)
    {
        Name = "TreeColliders";
        _ground = ground;
        _origin = origin;
        Instance = this;
    }

    /// <summary>
    /// Drops every trunk and every tree tile read so far: called when real terrain replaces the
    /// generated stand-in, whose trees are not the real ones. Cells are re-filled as anchors move.
    /// </summary>
    public void Forget()
    {
        foreach (var bodies in _live.Values)
            foreach (var b in bodies) { b.ProcessMode = ProcessModeEnum.Disabled; _free.Push(b); }
        _live.Clear();
        LiveTrunks = 0;
        _tiles.Clear();
        _loading.Clear();
        _retryAt.Clear();
        _epoch++;   // what is still being read is of the old world
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _PhysicsProcess(double delta)
    {
        long t0 = Stopwatch.GetTimestamp();
        _now += delta;
        PlaceTrunks();
        Net.ServerStats.Ran("trees", t0);   // a no-op but on a server run with --serverstats (#837)
    }

    private void PlaceTrunks()
    {
        var watch = Stopwatch.StartNew();
        if (_now >= _nextWant)
        {
            _nextWant = _now + WantEvery;
            _wanted.Clear();
            // the Earth's trees: none on another body, whose places would name leaves of the Earth
            if (_ground.Origin?.Body is null or BodyId.Earth)
                foreach (var anchor in _ground.CollisionAnchors)
                {
                    if (!IsInstanceValid(anchor) || !anchor.IsInsideTree()) continue;
                    var at = anchor.GlobalPosition;
                    Want(at);
                    var v = anchor is CharacterBody3D body ? body.Velocity with { Y = 0 } : Vector3.Zero;
                    if (v.LengthSquared() > 4f) Want(at + v.LimitLength(40f / LookAhead) * LookAhead);
                }
        }

        // release cells nobody wants any more
        _scratch.Clear();
        foreach (var key in _live.Keys) if (!_wanted.Contains(key)) _scratch.Add(key);
        foreach (var key in _scratch)
        {
            foreach (var b in _live[key]) { b.ProcessMode = ProcessModeEnum.Disabled; _free.Push(b); }
            LiveTrunks -= _live[key].Count;
            _live.Remove(key);
        }

        // place new ones, nearest first is not worth sorting for: the budget is a whole radius
        int placed = 0;
        foreach (var key in _wanted)
        {
            if (placed >= BudgetPerFrame) break;
            if (_live.ContainsKey(key)) continue;
            var trunks = TrunksIn(key, out bool ready);
            if (!ready) continue;   // its tile is still loading: try again next frame
            var list = new List<StaticBody3D>(trunks?.Count ?? 0);
            if (trunks != null)
                foreach (var t in trunks) { list.Add(Place(key.Tile, t)); placed++; }
            _live[key] = list;
            LiveTrunks += list.Count;
        }

        LastMs = watch.Elapsed.TotalMilliseconds;
        MaxMs = System.Math.Max(MaxMs, LastMs);
    }

    /// <summary>The disc of cells round a point, in the frame of every tile it reaches: a tree is in one tile only, whatever the frames' turn.</summary>
    private void Want(Vector3 at)
    {
        _ground.NamesAround(at, Radius, _around);
        int r = Mathf.CeilToInt(Radius / Cell);
        foreach (var tile in _around)
        {
            var local = _origin.TileLocal(tile, at);
            int cx = Mathf.FloorToInt(local.X / Cell), cz = Mathf.FloorToInt(local.Z / Cell);
            for (int i = -r; i <= r; i++)
                for (int j = -r; j <= r; j++)
                    if (i * i + j * j <= r * r) _wanted.Add(new CellKey(tile, cx + i, cz + j));
        }
    }

    /// <summary>Every trunk in a cell; <paramref name="ready"/> is false while its tile is loading.</summary>
    private List<Trunk>? TrunksIn(CellKey key, out bool ready)
    {
        ready = _tiles.TryGetValue(key.Tile, out var cells);
        if (!ready) { Load(key.Tile); return null; }
        return cells != null && cells.TryGetValue((key.X, key.Z), out var list) ? list : null;
    }

    private async void Load(TileId tile)
    {
        if (_ground.Content is not { } source || _loading.Contains(tile)) return;
        if (_retryAt.TryGetValue(tile, out double at) && _now < at) return;
        _loading.Add(tile);
        int epoch = _epoch;
        try
        {
            var trees = await source.LoadTreesAsync(tile);
            var cells = trees == null ? null : await Task.Run(() => Bucket(trees));
            if (epoch != _epoch) return;
            // a leaf with nothing yet may still be on its way from the server: asked again, not taken for bare
            if (cells == null && Terrain.Leaves.LeafStandIn.IsStandIn(tile)) _retryAt[tile] = _now + RetryEvery;
            else _tiles[tile] = cells;
        }
        catch (System.Exception e)
        {
            GD.PushWarning($"[trees] tile {tile}: {e.Message}");
            if (epoch == _epoch) _tiles[tile] = null;
        }
        finally { if (epoch == _epoch) _loading.Remove(tile); }
        // ponytail: loaded tiles are never evicted; ~50 bytes a trunk, a forest tile ~5 MB. Evict when a long drive shows it.
    }

    private static Dictionary<(int X, int Z), List<Trunk>> Bucket(List<TreeInstance> trees)
    {
        var cells = new Dictionary<(int X, int Z), List<Trunk>>();
        foreach (var t in trees)
        {
            if (t.Kind == 1) continue;   // shrubs: walk through them
            // the drawn trunk: 0.10 of the crown radius (ChunkNode.ConeMesh/CrownMesh),
            // clamped to what a real trunk measures
            float slender = t.Kind switch { 2 => 0.34f, 3 => 0.40f, _ => 0.26f };
            float r = Mathf.Clamp(t.Height * slender * 0.10f, 0.12f, 0.5f);
            var key = (Mathf.FloorToInt(t.X / Cell), Mathf.FloorToInt(t.Z / Cell));
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new();
            list.Add(new Trunk(t.X, t.Y, t.Z, r, Mathf.Max(t.Height, 1.5f), t.Height * slender));
        }
        return cells;
    }

    private StaticBody3D Place(TileId tile, Trunk t)
    {
        if (!_free.TryPop(out var body))
        {
            body = new StaticBody3D { CollisionLayer = Layer, CollisionMask = 0 };
            body.AddChild(new CollisionShape3D { Shape = new CylinderShape3D() });
            AddChild(body);
        }
        var shape = (CylinderShape3D)body.GetChild<CollisionShape3D>(0).Shape;
        shape.Radius = t.Radius;
        shape.Height = t.Height;
        var at = _origin.TileToWorld(tile, new Vector3(t.X, t.Y, t.Z));
        body.GlobalPosition = at + Vector3.Up * (t.Height * 0.5f - 0.3f);   // a little into the ground on a slope
        body.ProcessMode = ProcessModeEnum.Inherit;
        return body;
    }

    /// <summary>
    /// Whether trees close the level sight line from <paramref name="eye"/> along <paramref name="way"/> (flat, unit) for
    /// <paramref name="reach"/> metres: a drawn crown across it whose top is over the eye. Crowns have no collider and
    /// trunks only near a body, so no ray can tell. Null while a tile's trees are still being read (asked for here). #3295.
    /// </summary>
    public bool? Screens(Vector3 eye, Vector3 way, float reach)
    {
        const float Widest = 8f;   // the largest drawn crown, m
        var found = new List<TileId>();
        _ground.NamesAround(eye + way * (reach * 0.5f), reach * 0.5f + Widest, found);
        bool unread = false;
        foreach (var tile in found)
        {
            if (!_tiles.TryGetValue(tile, out var cells))
            {
                Load(tile);
                // asked before and answered with nothing (a bare leaf, #2670): no trees there
                unread |= !_retryAt.ContainsKey(tile);
                continue;
            }
            if (cells == null) continue;
            var a = _origin.TileLocal(tile, eye);
            var b = _origin.TileLocal(tile, eye + way * reach);
            var to = new Vector2(b.X - a.X, b.Z - a.Z);
            float length = to.Length();
            var dir = to / length;
            for (int i = Mathf.FloorToInt((Mathf.Min(a.X, b.X) - Widest) / Cell); i <= Mathf.FloorToInt((Mathf.Max(a.X, b.X) + Widest) / Cell); i++)
                for (int j = Mathf.FloorToInt((Mathf.Min(a.Z, b.Z) - Widest) / Cell); j <= Mathf.FloorToInt((Mathf.Max(a.Z, b.Z) + Widest) / Cell); j++)
                {
                    if (!cells.TryGetValue((i, j), out var list)) continue;
                    foreach (var t in list)
                    {
                        var rel = new Vector2(t.X - a.X, t.Z - a.Z);
                        float along = rel.Dot(dir);
                        // the outer twigs of a crown let the view by
                        if (along < 0 || along > length || t.Y + t.Height <= a.Y || Mathf.Abs(rel.Cross(dir)) > t.Crown * 0.6f) continue;
                        return true;
                    }
                }
        }
        return unread ? null : false;
    }

    /// <summary>The live trunk nearest a point, for checks.</summary>
    public (Vector3 Base, float Radius)? NearestLive(Vector3 at, float minDistance = 0f)
    {
        (Vector3, float)? best = null;
        float bestD = float.MaxValue;
        foreach (var list in _live.Values)
            foreach (var b in list)
            {
                var p = b.GlobalPosition;
                float d = new Vector2(p.X - at.X, p.Z - at.Z).Length();
                if (d < minDistance || d >= bestD) continue;
                var shape = (CylinderShape3D)b.GetChild<CollisionShape3D>(0).Shape;
                bestD = d;
                best = (p - Vector3.Up * (shape.Height * 0.5f - 0.3f), shape.Radius);
            }
        return best;
    }
}
