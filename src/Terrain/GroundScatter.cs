using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Grass blades, flowers and small stones near the eye, in the realistic styles (#2732, docs/notes/styles/realistic.md): cells
/// of <see cref="CellM"/> m round the camera, each a few MultiMeshes filled once, by the ground's cover, slope and height; none
/// on a road, under a building, in water or in a pit. A cell's ground is read on the main thread, one cell a frame; its
/// instances are laid on a worker. The wind and the thinning out at the reach are the shader's (<c>real_grass</c>), so nothing is
/// rebuilt as the camera moves within its cells. Drawn only: no collision, nothing on the network.
/// <para>A plain child of the ground's own container: the floating origin moves it, and its cells with it.</para>
/// </summary>
public partial class GroundScatter : Node3D
{
    private const float CellM = 12f;
    private const int Steps = 12;             // the ground is read every metre
    private const int Side = Steps + 1;
    private const float FineM = 2.5f, MidM = 12f;   // to here the fine tufts, to there the middling ones
    private const int Steps8 = 8;             // how finely a cell's tufts thin out with its distance
    private const float CloseM = 0.33f;       // tufts stand on a jittered lattice this wide
    private const int Floats = 20;            // a transform, a colour, the custom data
    private const float ResetM = 20_000;      // so far from this node's own zero its cells would lose their millimetres

    private static readonly StringName CellPattern = "cell_pattern", ReachParam = "reach";

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly Dictionary<Vector2I, Cell> _cells = new();
    private readonly Dictionary<TileId, Task<GroundMask?>> _masks = new();
    private readonly List<Vector2I> _gone = new();
    private readonly List<TileId> _tilesGone = new();
    private readonly ShaderMaterial _grass, _stone;
    private readonly float _reach, _density;
    private Vector2I[] _ring = [];
    private Vector3 _lastAt = new(float.MaxValue, 0, 0);
    private int _terminals;
    private float _over;                      // the camera's height over the ground, metres
    private bool _busy = true;

    private sealed class Cell
    {
        public Task<Made>? Work;
        public MultiMeshInstance3D[] Nodes = [];
        public int[][] Upto = [];             // for each node, how many of its instances show at each step of Thin
        public int Tier, Shown = -1;
        public bool Partial;
        public double RetryAt;
        public readonly HashSet<TileId> Tiles = new();
    }

    private sealed record Made(float[][] Tufts, float[][] Flowers, float[] Stones, Vector3 Origin, Vector4 Pattern);

    /// <summary>What a cell's ground was when it was read, for the worker.</summary>
    private sealed class Sample
    {
        public readonly float[] Y = new float[Side * Side];
        public readonly CoverClass[] Cover = new CoverClass[Side * Side];
        public readonly bool[] Bare = new bool[Side * Side];
        public Transform3D ToWorld;
        public float Level;                   // the height, in this node's frame, the points were taken at: it leans off the world's
        public float AltitudeOver;            // altitude less world y
        public readonly List<(Transform3D FromWorld, Task<GroundMask?> Mask)> Masks = new();
    }

    /// <param name="density">0..1 of the full grass.</param>
    /// <param name="reach">How far it is drawn, metres.</param>
    public GroundScatter(IWorldGround ground, WorldOrigin origin, float density, float reach)
    {
        Name = "GroundScatter";
        _ground = ground;
        _origin = origin;
        _density = density;
        _reach = reach;
        _grass = StyleKit.Own("res://shaders/real_grass.gdshader");
        _stone = StyleKit.Own("res://shaders/real_stone.gdshader");
        _grass.SetShaderParameter(ReachParam, reach);
        _stone.SetShaderParameter(ReachParam, reach);
        RealGround.Apply(_stone, half: !StyleKit.EffectsOn);
        int r = Mathf.CeilToInt(reach / CellM) + 1;
        var ring = new List<Vector2I>();
        for (int z = -r; z <= r; z++)
            for (int x = -r; x <= r; x++)
                if (Distance(new Vector2I(x, z), new Vector2(CellM / 2, CellM / 2)) < reach) ring.Add(new Vector2I(x, z));
        ring.Sort((a, b) => a.LengthSquared().CompareTo(b.LengthSquared()));
        _ring = ring.ToArray();
    }

    public override void _EnterTree()
    {
        _ground.TileEntered += OnTile;
        _ground.TileUnloaded += OnTileGone;
        _ground.TerrainReplaced += OnReplaced;
    }

    public override void _ExitTree()
    {
        _ground.TileEntered -= OnTile;
        _ground.TileUnloaded -= OnTileGone;
        _ground.TerrainReplaced -= OnReplaced;
    }

    // a tile that came: the cells that read a hole there read it again
    private void OnTile(GroundTile tile)
    {
        foreach (var cell in _cells.Values)
            if (cell.Partial) cell.RetryAt = 0;
        _busy = true;
    }

    private void OnTileGone(GroundTile tile)
    {
        var id = _ground.ContentName(tile);
        _masks.Remove(id);
        foreach (var (at, cell) in _cells)
            if (cell.Tiles.Contains(id)) _gone.Add(at);
        DropGone();
    }

    private void OnReplaced(Func<GroundTile, bool>? which) => Clear();

    private void Clear()
    {
        foreach (var at in _cells.Keys) _gone.Add(at);
        DropGone();
        _masks.Clear();
    }

    private void DropGone()
    {
        foreach (var at in _gone)
            if (_cells.Remove(at, out var cell))
                foreach (var node in cell.Nodes) node.QueueFree();
        _gone.Clear();
        _busy = true;
    }

    /// <summary>How far a point is from a cell's square, metres.</summary>
    private static float Distance(Vector2I cell, Vector2 p)
    {
        var lo = (Vector2)cell * CellM;
        return new Vector2(Mathf.Max(Mathf.Max(lo.X - p.X, p.X - lo.X - CellM), 0), Mathf.Max(Mathf.Max(lo.Y - p.Y, p.Y - lo.Y - CellM), 0)).Length();
    }

    public override void _Process(double delta)
    {
        if (GetViewport()?.GetCamera3D() is not { } cam) return;
        if (_terminals != Airports.Terminal.AirportTerminals.Changes)
        {
            // one came or went over grass that is there
            _terminals = Airports.Terminal.AirportTerminals.Changes;
            Clear();
            _busy = true;
        }
        var local = ToLocal(cam.GlobalPosition);
        bool moved = local.DistanceSquaredTo(_lastAt) > 1f;
        if (!moved && !_busy) return;
        if (Mathf.Max(Mathf.Abs(local.X), Mathf.Abs(local.Z)) > ResetM)
        {
            Clear();
            GlobalTransform = Transform3D.Identity;
            return;
        }
        var p = new Vector2(local.X, local.Z);
        if (moved)
        {
            _lastAt = local;
            // high over the ground there is nothing to see of it
            _over = _ground.TryGetHeight(cam.GlobalPosition, out float under) ? cam.GlobalPosition.Y - under : 0;
            bool low = _over < _reach;
            Visible = low;
            foreach (var at in _cells.Keys)
                if (!low || Distance(at, p) > _reach + CellM) _gone.Add(at);
            if (_gone.Count > 0) DropGone();
            _busy = low;
            if (!low) return;
        }

        double now = RealClock.Now;
        float up = Mathf.Max(_over - 3, 0);
        var here = new Vector2I(Mathf.FloorToInt(p.X / CellM), Mathf.FloorToInt(p.Y / CellM));
        bool asked = false, committed = false, waiting = false;
        foreach (var step in _ring)
        {
            var at = here + step;
            float d = Distance(at, p);
            if (d > _reach) continue;
            if (!_cells.TryGetValue(at, out var cell)) _cells[at] = cell = new Cell { RetryAt = 0, Partial = true };
            d = Mathf.Sqrt(d * d + up * up);   // seen from above it is as far as it looks
            int tier = TierOf(d);
            if (cell.Work is { } work)
            {
                waiting = true;
                if (!work.IsCompleted || committed) continue;
                cell.Work = null;
                committed = true;
                if (work.IsCompletedSuccessfully) Commit(cell, work.Result);
                else GD.PushWarning($"[grass] {work.Exception?.GetBaseException().Message}");
                continue;
            }
            // finer tufts stay until the cell is well behind: no swapping back and forth on its edge
            if (tier < cell.Tier || tier > cell.Tier && TierOf(d - 2) > cell.Tier)
            {
                cell.Tier = tier;
                Reshape(cell);
            }
            Thin(cell, d);
            if (!cell.Partial || now < cell.RetryAt) continue;
            waiting = true;
            if (asked) continue;
            asked = true;
            cell.Tier = tier;
            Ask(at, cell, now);
        }
        _busy = waiting;
    }

    /// <summary>Main thread: the cell's ground read, its instances asked of a worker.</summary>
    private void Ask(Vector2I at, Cell cell, double now)
    {
        var s = new Sample { ToWorld = GlobalTransform, Level = _lastAt.Y };
        var middle = ToGlobal(new Vector3((at.X + 0.5f) * CellM, _lastAt.Y, (at.Y + 0.5f) * CellM));
        s.AltitudeOver = (float)_origin.AltitudeOf(middle) - middle.Y;
        int holes = 0;
        cell.Tiles.Clear();
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int k = j * Side + i;
                var w = ToGlobal(new Vector3(at.X * CellM + i, _lastAt.Y, at.Y * CellM + j));
                if (!_ground.TryGetHeight(w, out float y)) { s.Bare[k] = true; holes++; continue; }
                w.Y = y;
                s.Y[k] = y;
                _ground.TryGetCover(w, out s.Cover[k]);
                if ((i % 3) != 0 || (j % 3) != 0) continue;
                // (a terminal stands on the ground of the tiles, which know nothing of it: its lowest floor lies a hand over the meadow)
                bool bare = _ground.TryGetWaterLevel(w, out float still) && still > y - 0.05f || _ground.InPit(w)
                    || Airports.Terminal.AirportTerminals.Inside(w);
                if (bare)
                    for (int b = Math.Max(0, j - 1); b <= Math.Min(Steps, j + 1); b++)
                        for (int a = Math.Max(0, i - 1); a <= Math.Min(Steps, i + 1); a++) s.Bare[b * Side + a] = true;
                var tile = _ground.ContentName(_ground.TileAt(w));
                if (!cell.Tiles.Add(tile)) continue;
                if (!_masks.TryGetValue(tile, out var mask)) _masks[tile] = mask = GroundMask.Load(_ground.Content, tile);
                s.Masks.Add((_origin.TileTransform(tile).AffineInverse(), mask));
            }
        // a leaf not here yet: what there is now, and again when it came
        cell.Partial = holes > 0;
        cell.RetryAt = holes > 0 ? now + 5 : 0;
        if (holes == Side * Side) return;
        var pattern = Pattern(middle);
        float density = _density;
        cell.Work = Task.Run(() => Make(at, s, pattern, density));
    }

    /// <summary>A point's pattern point and the pattern x axis' angle here, as the ground under it has them (<see cref="PatternSpace"/>).</summary>
    private Vector4 Pattern(Vector3 world)
    {
        if (!_ground.PatternsOnFaces || _origin.Frame.Axes is not { } axes)
        {
            var offset = OriginShifter.PatternOffset(_origin);
            return new Vector4(world.X + offset.X, world.Z + offset.Y, 0, 0);
        }
        var normal = PatternSpace.NormalOf(_origin.ToEcef(world));
        int face = PatternSpace.PairAt(normal).A;
        var (x, z) = PatternSpace.OnFace(face, normal);
        double angle = PatternSpace.AngleIn(PatternSpace.AxisX(face, normal), axes.X, axes.Z);
        return new Vector4((float)PatternSpace.Wrap(x), (float)PatternSpace.Wrap(z), (float)angle, 0);
    }

    /// <summary>What grows and lies on a cover: how thick the grass (0..1), how tall (m), how many flowers and stones (0..1).</summary>
    public static (float Grass, float Height, float Flowers, float Stones) GrowthOf(CoverClass cover, float altitude) => cover switch
    {
        CoverClass.Open when altitude < 900 => (1f, 0.17f, 0.30f, 0.02f),
        CoverClass.Open when altitude < 1500 => (1f, 0.19f, 0.55f, 0.04f),
        CoverClass.Open when altitude < 2100 => (0.9f, 0.13f, 0.75f, 0.12f),
        CoverClass.Open when altitude < 2600 => (0.55f, 0.08f, 0.4f, 0.4f),
        CoverClass.Open when altitude < 2900 => (0.12f, 0.05f, 0.1f, 0.8f),
        CoverClass.Park or CoverClass.Cemetery or CoverClass.Institution => (1f, 0.065f, 0.15f, 0f),
        CoverClass.SportsField or CoverClass.Golf => (1f, 0.04f, 0f, 0f),
        CoverClass.GrassStrip or CoverClass.Campsite or CoverClass.Leisure => (1f, 0.08f, 0.15f, 0f),
        CoverClass.Orchard => (1f, 0.17f, 0.4f, 0.01f),
        CoverClass.Vineyard => (0.4f, 0.10f, 0.08f, 0.25f),
        CoverClass.Nursery or CoverClass.Allotment => (0.5f, 0.11f, 0.2f, 0.05f),
        CoverClass.Clearcut or CoverClass.Military => (0.75f, 0.20f, 0.25f, 0.1f),
        CoverClass.Forest => (0.18f, 0.15f, 0.02f, 0.06f),
        CoverClass.OpenForest or CoverClass.Woodland => (0.6f, 0.17f, 0.12f, 0.08f),
        CoverClass.Shrub => (0.75f, 0.2f, 0.12f, 0.2f),
        CoverClass.Wetland => (1f, 0.34f, 0.1f, 0f),
        CoverClass.Scree or CoverClass.LooseScree or CoverClass.Boulders => (0.04f, 0.07f, 0.03f, 1f),
        CoverClass.Rock or CoverClass.LooseRock => (0.05f, 0.07f, 0.03f, 0.6f),
        CoverClass.DryGrass => (0.6f, 0.2f, 0.05f, 0.05f),
        CoverClass.Tundra => (0.5f, 0.07f, 0.2f, 0.3f),
        CoverClass.LushGround => (1f, 0.28f, 0.1f, 0f),
        _ => default,
    };

    /// <summary>Worker: the cell's instances, from the ground read and the masks of the tiles it lies on.</summary>
    private static async Task<Made> Make(Vector2I at, Sample s, Vector4 pattern, float density)
    {
        var masks = new List<(Transform3D FromWorld, GroundMask Mask)>();
        foreach (var (from, task) in s.Masks)
            if (await task.ConfigureAwait(false) is { } mask) masks.Add((from, mask));
        var rng = new Random(at.X * 73856093 ^ at.Y * 19349663);
        var fromWorld = s.ToWorld.AffineInverse();
        // the cell's own zero, so its buffers hold small numbers
        var origin = new Vector3((at.X + 0.5f) * CellM, s.Level, (at.Y + 0.5f) * CellM);
        var tufts = new List<float>[GrassShapes.Variants];
        var flowers = new List<float>[GrassShapes.Variants];
        for (int v = 0; v < GrassShapes.Variants; v++) (tufts[v], flowers[v]) = (new(), new());
        var stones = new List<float>();
        int n = Mathf.RoundToInt(CellM / CloseM);
        for (int gz = 0; gz < n; gz++)
            for (int gx = 0; gx < n; gx++)
            {
                // every chance drawn whatever becomes of it, so a cell read again grows the same grass
                float x = (gx + (float)rng.NextDouble()) * CloseM, z = (gz + (float)rng.NextDouble()) * CloseM;
                double keep = rng.NextDouble(), bloom = rng.NextDouble(), stony = rng.NextDouble();
                float own = (float)rng.NextDouble(), yaw = (float)rng.NextDouble() * Mathf.Tau, size = (float)rng.NextDouble();
                int variant = rng.Next(GrassShapes.Variants);
                x = Mathf.Min(x, CellM - 0.001f);
                z = Mathf.Min(z, CellM - 0.001f);
                int i = (int)x, j = (int)z, k = j * Side + i;
                if (s.Bare[k] || s.Bare[k + 1] || s.Bare[k + Side] || s.Bare[k + Side + 1]) continue;
                float fx = x - i, fz = z - j;
                float y00 = s.Y[k], y10 = s.Y[k + 1], y01 = s.Y[k + Side], y11 = s.Y[k + Side + 1];
                float y = Mathf.Lerp(Mathf.Lerp(y00, y10, fx), Mathf.Lerp(y01, y11, fx), fz);
                var cover = s.Cover[(fz > 0.5f ? j + 1 : j) * Side + (fx > 0.5f ? i + 1 : i)];
                float altitude = y + s.AltitudeOver;
                var (grass, height, bloomy, stone) = GrowthOf(cover, altitude);
                if (grass <= 0 && stone <= 0) continue;
                float dx = (y10 + y11 - y00 - y01) / 2, dz = (y01 + y11 - y00 - y10) / 2;
                var up = new Vector3(-dx, 1, -dz).Normalized();
                // a wall holds nothing; from 35° on less and less
                float hold = Mathf.Clamp((up.Y - 0.62f) / 0.2f, 0, 1);
                if (hold <= 0) continue;
                var world = s.ToWorld * new Vector3(at.X * CellM + x, s.Level, at.Y * CellM + z);
                world.Y = y;
                bool masked = false;
                foreach (var (from, mask) in masks)
                    if (mask.Covers(from * world)) { masked = true; break; }
                if (masked) continue;
                var place = fromWorld * world - origin;
                var c = CoverPalette.ColorFor(cover, altitude, 0.5f).SrgbToLinear();
                if (stony < stone * hold * 0.05 * density)
                {
                    // most a few centimetres, a rare one a foot across
                    float r = 0.02f + 0.16f * size * size * size;
                    var rock = altitude > 1200 ? new Color(0.17f, 0.15f, 0.12f) : new Color(0.24f, 0.22f, 0.19f);
                    Put(stones, place + up * r * 0.25f, new Basis(up, yaw) * Upright(up), new Vector3(r, r, r), rock, r, own, x, z);
                }
                if (keep >= grass * hold * density) continue;
                float h = height * (0.7f + 0.6f * size);
                // upright, leaning a third of the way with the slope
                var turn = Upright(up.Lerp(Vector3.Up, 0.65f).Normalized()) * new Basis(Vector3.Up, yaw);
                Put(tufts[variant], place, turn, new Vector3(1, h, 1), c, h, own, x, z);
                if (bloom < bloomy * 0.16) Put(flowers[variant], place, turn, new Vector3(1, h * 1.05f, 1), c, h, own, x, z);
            }
        return new Made(Array.ConvertAll(tufts, Sorted), Array.ConvertAll(flowers, Sorted), Sorted(stones), origin, pattern);
    }

    private const int OwnAt = 17;             // an instance's own chance among its floats

    /// <summary>Worker: the instances by their own chance, the last to be thinned out (<c>real_grass</c>'s vertex) first.</summary>
    private static float[] Sorted(List<float> from)
    {
        int n = from.Count / Floats;
        var own = new float[n];
        var order = new int[n];
        for (int i = 0; i < n; i++) (own[i], order[i]) = (from[i * Floats + OwnAt], i);
        Array.Sort(own, order);
        var into = new float[from.Count];
        for (int i = 0; i < n; i++) from.CopyTo(order[i] * Floats, into, i * Floats, Floats);
        return into;
    }

    /// <summary>How many of a sorted buffer's instances show at each step of <see cref="Thin"/>; fade: how much of the reach their shader thins them out over.</summary>
    private static int[] Cuts(float[] buffer, float fade)
    {
        var cuts = new int[Steps8 + 1];
        int n = buffer.Length / Floats, i = 0;
        for (int k = 0; k < Steps8; k++)
        {
            while (i < n && buffer[i * Floats + OwnAt] < k / (float)Steps8 * 0.7f / fade) i++;
            cuts[k] = i;
        }
        cuts[Steps8] = n;
        return cuts;
    }

    /// <summary>The mesh of a cell's tufts by its distance: 0 fine, 1 middling, 2 far.</summary>
    public static int TierOf(float d) => d < FineM ? 0 : d < MidM ? 1 : 2;

    /// <summary>
    /// The tufts the shader has shrunk to nothing at a cell's distance are not drawn at all. The same sum as <c>real_grass</c>'s
    /// `gone`: a tuft is there while its chance is under (1 - distance / reach) / 0.7; the cell's nearest point counts.
    /// </summary>
    private void Thin(Cell cell, float d)
    {
        int step = Mathf.Clamp(Mathf.CeilToInt((1f - Mathf.Max(d - 1.5f, 0) / _reach) / 0.7f * Steps8), 0, Steps8);
        if (step == cell.Shown) return;
        cell.Shown = step;
        for (int i = 0; i < cell.Nodes.Length; i++) cell.Nodes[i].Multimesh.VisibleInstanceCount = cell.Upto[i][step];
    }

    private static Basis Upright(Vector3 up)
    {
        var x = up.Cross(Vector3.Back).Normalized();
        return new Basis(x, up, x.Cross(up));
    }

    private static void Put(List<float> into, Vector3 at, Basis turn, Vector3 size, Color c, float height, float own, float x, float z)
    {
        Vector3 a = turn.X * size.X, b = turn.Y * size.Y, d = turn.Z * size.Z;
        into.AddRange([a.X, b.X, d.X, at.X, a.Y, b.Y, d.Y, at.Y, a.Z, b.Z, d.Z, at.Z,
            c.R, c.G, c.B, 1f, height, own, x - CellM / 2, z - CellM / 2]);
    }

    /// <summary>Main thread: the new instances in, the old ones out.</summary>
    private void Commit(Cell cell, Made m)
    {
        foreach (var old in cell.Nodes) old.QueueFree();
        var nodes = new List<MultiMeshInstance3D>();
        var upto = new List<int[]>();
        for (int v = 0; v < GrassShapes.Variants; v++)
        {
            Add(m.Tufts[v], "Tufts", v, GrassShapes.Tuft(v, cell.Tier), _grass, false);
            Add(m.Flowers[v], "Flowers", v, GrassShapes.Flowers(v), _grass, false);
        }
        Add(m.Stones, "Stones", 0, World.Bodies.ScatterShapes.Mesh(Bodies.ScatterField.Kind.Rock, 0), _stone, StyleKit.EffectsOn);
        cell.Nodes = nodes.ToArray();
        cell.Upto = upto.ToArray();
        cell.Shown = -1;

        void Add(float[] buffer, string name, int v, Mesh mesh, ShaderMaterial material, bool casts)
        {
            if (buffer.Length == 0) return;
            var node = new MultiMeshInstance3D
            {
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
                    Mesh = mesh, InstanceCount = buffer.Length / Floats, Buffer = buffer,
                },
                MaterialOverride = material, Position = m.Origin,
                CastShadow = casts ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                ExtraCullMargin = 0.5f,
            };
            node.SetMeta(Kind, name == "Tufts" ? v : -1);
            node.SetInstanceShaderParameter(CellPattern, m.Pattern);
            AddChild(node);
            nodes.Add(node);
            upto.Add(Cuts(buffer, name == "Stones" ? 0.4f : 0.7f));
        }
    }

    private static readonly StringName Kind = "tuft";

    /// <summary>A cell come near or gone far: the same tufts with the other blades.</summary>
    private static void Reshape(Cell cell)
    {
        foreach (var node in cell.Nodes)
            if (node.GetMeta(Kind).AsInt32() is >= 0 and var v)
                node.Multimesh.Mesh = GrassShapes.Tuft(v, cell.Tier);
    }
}
