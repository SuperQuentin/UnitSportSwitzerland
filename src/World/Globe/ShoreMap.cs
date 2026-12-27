using System.Runtime.InteropServices;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.World;

/// <summary>
/// The land round the camera as real water mirrors it where the picture does not show it (#2957): a square of
/// heights (trees and houses included) and ground colours in three rings, read from the globe's pyramid on a worker and
/// marched by <c>shaders/common/shore_map.gdshaderinc</c>. Its frame is fixed to the Earth, so the floating origin only
/// changes the matrix, and its cells lie on whole multiples, so a new square has the old one's cells where they overlap; what
/// differs fades in. Only where water mirrors its shore at all (<see cref="StyleKit.WaterMirrors"/>).
/// </summary>
public partial class ShoreMap : Node
{
    public const int Rings = 3, N = 128;

    /// <summary>Metres a cell, ring by ring; the shader's <c>SHORE_HALF</c> goes with them.</summary>
    private static readonly double[] Cell = [8, 40, 320];

    /// <summary>The pyramid's level each ring reads, and how many samples a cell takes each way.</summary>
    private static readonly int[] Level = [12, 10, 9], Samples = [1, 2, 3];

    /// <summary>The square moves by whole outer cells, once the camera is this far from its middle.</summary>
    private const double Snap = 320, MoveAt = 200;

    /// <summary>Past this the frame is laid anew at the camera: its up leans, and half floats are coarse far above its zero.</summary>
    private const double FrameReach = 8000, FrameRise = 400;

    private const double HighestM = 4000, RetryS = 10;
    private const int Steps = 12;
    private const double StepS = 0.05;

    /// <summary>No land known here.</summary>
    private const float Nothing = -30000f;

    /// <summary>Whether real water mirrors by the map now: <see cref="ShorePanorama"/> goes with it.</summary>
    public static bool Shown { get; private set; }

    private static readonly StringName GMap = "world_shore_map", GFrame = "world_shore_frame", GShown = "world_shore_shown";

    private sealed record Square(FrameAxes Axes, double X, double Z, float[] Cells, bool Whole);

    private sealed record Tile(CubeTile Heights, byte[]? Colour, CubeFarFeatures? Stands);

    private readonly WorldOrigin _origin;
    private readonly PyramidSource _pyramid;
    private readonly Dictionary<CubeKey, Tile?> _tiles = new();   // the worker's own: one job at a time
    private readonly byte[][] _upload = [new byte[N * N * 8], new byte[N * N * 8], new byte[N * N * 8]];
    private Texture2DArray? _texture;
    private Square? _shown, _coming;
    private float[] _from = [];
    private Task<(Square Square, float[] From)>? _building;
    private Task? _mixing;
    private int _step;
    private double _nextStep, _retry, _clock;
    private float _strength = -1f;
    private OriginFrame? _frame;

    /// <summary>The worker's time for the last square, ms.</summary>
    public static double BuiltMs { get; private set; }

    public ShoreMap(WorldOrigin origin, PyramidSource pyramid)
    {
        Name = "ShoreMap";
        _origin = origin;
        _pyramid = pyramid;
    }

    public ShoreMap() : this(null!, null!) { }

    public override void _Ready() => ProcessPriority = 10;

    public override void _ExitTree() => Strength(0f);

    public override void _Process(double delta)
    {
        _clock += delta;
        bool wanted = StyleKit.WaterMirrors && _origin.Body == BodyId.Earth && !WorldChoice.FunActive;
        var cam = wanted ? GetViewport()?.GetCamera3D() : null;
        if (cam == null || _origin.AltitudeOf(cam.GlobalPosition) is < -1000 or > HighestM)
        {
            Strength(0f);
            return;
        }
        var eye = cam.GlobalPosition;
        if (_building is { IsCompleted: true } done)
        {
            _building = null;
            if (done.IsCompletedSuccessfully && _shown == null) GD.Print($"[shore] the land round the camera read in {BuiltMs:F0} ms, whole {done.Result.Square.Whole}");
            if (done.IsCompletedSuccessfully) (_coming, _from, _step) = (done.Result.Square, done.Result.From, 0);
            else GD.PushWarning($"[shore] {done.Exception?.InnerException?.Message}");
        }
        if (_coming != null) Advance();
        else if (_building == null && NeedsNew(eye)) Start(eye);
        if (_shown == null) return;
        if (!ReferenceEquals(_frame, _origin.Frame)) Place(eye);
        Strength(Mathf.MoveToward(Mathf.Max(_strength, 0f), 1f, (float)delta * 2f));
    }

    private bool NeedsNew(Vector3 eye)
    {
        if (_shown is not { } s) return _clock >= _retry;
        var (x, y, z) = s.Axes.FromEcef(_origin.Frame.ToEcef(eye));
        bool moved = Math.Max(Math.Abs(x - s.X), Math.Abs(z - s.Z)) > MoveAt || Math.Abs(y) > FrameRise * 2;
        return moved || !s.Whole && _clock >= _retry;
    }

    private void Start(Vector3 eye)
    {
        _retry = _clock + RetryS;
        var at = _origin.Frame.ToEcef(eye);
        var axes = _shown?.Axes;
        double x = 0, y = 0, z = 0;
        if (axes != null) (x, y, z) = axes.FromEcef(at);
        if (axes == null || Math.Abs(x) > FrameReach || Math.Abs(z) > FrameReach || Math.Abs(y) > FrameRise)
        {
            axes = FrameAxes.Enu(at);
            x = z = 0;
        }
        double cx = Math.Round(x / Snap) * Snap, cz = Math.Round(z / Snap) * Snap;
        var old = _shown;
        int month = DayNight.Instance is { Sky: { } sky } ? sky.Date.Month : 7;
        _building = Task.Run(() =>
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var square = Read(axes, cx, cz, month);
            var from = old == null ? square.Cells : Moved(old, square);
            BuiltMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return (square, from);
        });
    }

    // ---- main thread: fading a new square in ----------------------------------------------------------

    private void Advance()
    {
        if (_mixing is { IsCompleted: false } || _clock < _nextStep) return;
        var next = _coming!;
        if (_mixing != null)
        {
            _mixing = null;
            Show(next);
            _nextStep = _clock + StepS;
            // the first square needs no fading: its strength rises instead
            if (ReferenceEquals(_from, next.Cells) || _step >= Steps) { _coming = null; _from = []; return; }
        }
        float k = ReferenceEquals(_from, next.Cells) ? 1f : Mathf.SmoothStep(0f, 1f, _step / (float)Steps);
        _step++;
        var from = _from;
        _mixing = Task.Run(() => Mix(from, next.Cells, k, _upload));
    }

    private void Show(Square square)
    {
        var layers = new Godot.Collections.Array<Image>();
        for (int r = 0; r < Rings; r++)
        {
            var image = Image.CreateFromData(N, N, false, Image.Format.Rgbah, _upload[r]);
            if (_texture != null) _texture.UpdateLayer(image, r);
            else layers.Add(image);
        }
        if (_texture == null)
        {
            _texture = new Texture2DArray();
            _texture.CreateFromImages(layers);
            RenderingServer.GlobalShaderParameterSet(GMap, _texture.GetRid());
        }
        if (ReferenceEquals(_shown, square)) return;
        _shown = square;
        _frame = null;
    }

    private void Place(Vector3 eye)
    {
        var f = _origin.Frame;
        var s = _shown!;
        Vector3 To(Vector3 w)
        {
            var (x, y, z) = s.Axes.FromEcef(f.ToEcef(w));
            return new((float)(x - s.X), (float)y, (float)(z - s.Z));
        }
        var o = To(eye);
        const float arm = 1000f;
        var turn = new Basis((To(eye + Vector3.Right * arm) - o) / arm, (To(eye + Vector3.Up * arm) - o) / arm, (To(eye + Vector3.Back * arm) - o) / arm).Orthonormalized();
        RenderingServer.GlobalShaderParameterSet(GFrame, new Projection(new Transform3D(turn, o - turn * eye)));
        _frame = f;
    }

    private void Strength(float to)
    {
        if (to == _strength) return;
        _strength = to;
        Shown = to > 0f;
        RenderingServer.GlobalShaderParameterSet(GShown, to);
    }

    // ---- worker --------------------------------------------------------------------------------------

    private static void Mix(float[] from, float[] to, float k, byte[][] upload)
    {
        for (int r = 0; r < Rings; r++)
        {
            var half = MemoryMarshal.Cast<byte, Half>(upload[r].AsSpan());
            int o = r * N * N * 4;
            for (int i = 0; i < half.Length; i++) half[i] = (Half)(from[o + i] + (to[o + i] - from[o + i]) * k);
        }
    }

    /// <summary>The old square's land at the new one's cells, so a refresh starts from what was drawn; the new one's own past it.</summary>
    private static float[] Moved(Square old, Square now)
    {
        var cells = new float[now.Cells.Length];
        var c = new float[4];
        for (int r = 0; r < Rings; r++)
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int o = ((r * N + j) * N + i) * 4;
                    double x = now.X + (i + 0.5 - N / 2) * Cell[r], z = now.Z + (j + 0.5 - N / 2) * Cell[r];
                    double rise = 0;
                    if (!ReferenceEquals(old.Axes, now.Axes) && !old.Axes.Equals(now.Axes))
                    {
                        var (ox, oy, oz) = old.Axes.FromEcef(now.Axes.ToEcef(x, now.Cells[o + 3], z));
                        rise = now.Cells[o + 3] - oy;
                        (x, z) = (ox, oz);
                    }
                    bool held = Look(old, x - old.X, z - old.Z, c) && c[3] > Nothing / 2 && now.Cells[o + 3] > Nothing / 2;
                    for (int k = 0; k < 4; k++) cells[o + k] = held ? c[k] : now.Cells[o + k];
                    if (held) cells[o + 3] += (float)rise;
                }
        return cells;
    }

    // the shader's shore_at
    private static bool Look(Square s, double x, double z, float[] c)
    {
        double far = Math.Max(Math.Abs(x), Math.Abs(z));
        for (int r = 0; r < Rings; r++)
        {
            double fi = x / Cell[r] + N / 2 - 0.5, fj = z / Cell[r] + N / 2 - 0.5;
            if (far > Cell[r] * N / 2 * 0.95 || fi < 0 || fj < 0 || fi >= N - 1 || fj >= N - 1) continue;
            int i = (int)fi, j = (int)fj;
            float u = (float)(fi - i), v = (float)(fj - j);
            int a = ((r * N + j) * N + i) * 4, b = a + N * 4;
            for (int k = 0; k < 4; k++)
                c[k] = Mathf.Lerp(Mathf.Lerp(s.Cells[a + k], s.Cells[a + 4 + k], u), Mathf.Lerp(s.Cells[b + k], s.Cells[b + 4 + k], u), v);
            return true;
        }
        return false;
    }

    private Square Read(FrameAxes axes, double cx, double cz, int month)
    {
        var used = new HashSet<CubeKey>();
        var cells = new float[Rings * N * N * 4];
        bool whole = true;
        for (int r = 0; r < Rings; r++)
        {
            int n = Samples[r];
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    var colour = Vector3.Zero;
                    float sum = 0f, top = Nothing;
                    int got = 0;
                    for (int s = 0; s < n * n; s++)
                    {
                        double x = cx + (i - N / 2 + (s % n + 0.5) / n) * Cell[r], z = cz + (j - N / 2 + (s / n + 0.5) / n) * Cell[r];
                        if (!At(axes, x, z, r, month, used, ref whole, out float y, out var c)) continue;
                        colour += c;
                        sum += y;
                        top = Math.Max(top, y);
                        got++;
                    }
                    int o = ((r * N + j) * N + i) * 4;
                    if (got > 0) colour /= got;
                    (cells[o], cells[o + 1], cells[o + 2]) = (colour.X, colour.Y, colour.Z);
                    // a ridge is its crest, not the mean of its sides
                    cells[o + 3] = got == 0 ? Nothing : (sum / got + top) * 0.5f;
                }
        }
        foreach (var k in _tiles.Keys.Where(k => !used.Contains(k)).ToList()) _tiles.Remove(k);
        return new Square(axes, cx, cz, cells, whole);
    }

    private bool At(FrameAxes axes, double x, double z, int ring, int month, HashSet<CubeKey> used, ref bool whole, out float y, out Vector3 colour)
    {
        (y, colour) = (Nothing, Vector3.Zero);
        var (face, u, v, _) = CubeSphere.FromEcef(axes.ToEcef(x, 0, z));
        for (int level = Level[ring]; level >= 0; level--)
        {
            // coarser than the region's own the pyramid knows no valley: good for a far skyline, not for the next shore
            if (level < PyramidBase.MinFinestLevel && ring == 0) return false;
            var key = CubeKey.FromFace(face, u, v, level);
            if (!_pyramid.Has(key)) continue;
            used.Add(key);
            if (!_tiles.TryGetValue(key, out var tile) && (tile = Load(key, month)) != null) _tiles[key] = tile;
            if (tile == null) { whole = false; continue; }
            double side = 1 << level;
            double fx = Math.Clamp((u + 1) * 0.5 * side - key.X, 0, 1), fy = Math.Clamp((v + 1) * 0.5 * side - key.Y, 0, 1);
            var t = tile.Heights;
            int last = t.Side - 1;
            double gi = fx * last, gj = fy * last;
            int i = Math.Min((int)gi, last - 1), j = Math.Min((int)gj, last - 1);
            double a = gi - i, b = gj - j;
            double h = (t.HeightAt(i, j) * (1 - a) + t.HeightAt(i + 1, j) * a) * (1 - b) + (t.HeightAt(i, j + 1) * (1 - a) + t.HeightAt(i + 1, j + 1) * a) * b;
            if (double.IsNaN(h)) continue;
            float forest = 0f, built = 0f;
            if (tile.Stands is { } stands)
            {
                (forest, built, _, float skin) = stands.At((float)fx * CubeFarFeatures.Cells, (float)fy * CubeFarFeatures.Cells);
                h += skin;
            }
            y = (float)axes.FromEcef(CubeSphere.ToEcef(face, u, v, h)).Y;
            colour = Ground(tile.Colour, fx, fy, forest, built);
            return true;
        }
        return false;
    }

    // linear, as the realistic materials come out on the whole: the pyramid's own colours are the Cartoon palette's
    private static readonly Vector3 Meadow = new(0.085f, 0.115f, 0.035f), Wood = new(0.030f, 0.045f, 0.018f), Rock = new(0.19f, 0.18f, 0.165f),
        Snow = new(0.75f, 0.78f, 0.82f), Lake = new(0.03f, 0.06f, 0.07f), House = new(0.30f, 0.25f, 0.20f);

    private static Vector3 Ground(byte[]? weights, double fx, double fy, float forest, float built)
    {
        var c = Meadow;
        if (weights != null)
        {
            int o = ((int)(fy * (GlobeGround.Side - 1) + 0.5) * GlobeGround.Side + (int)(fx * (GlobeGround.Side - 1) + 0.5)) * GlobeGround.Stride;
            c = Meadow.Lerp(Wood, weights[o + 1] / 255f).Lerp(Rock, weights[o + 2] / 255f).Lerp(Snow, weights[o + 3] / 255f).Lerp(Lake, weights[o] / 255f);
        }
        return c.Lerp(Wood, forest).Lerp(House, built);
    }

    private Tile? Load(CubeKey key, int month)
    {
        if (_pyramid.Heights(key) is not { } heights) return null;
        byte[]? colour = null;
        if (_pyramid.Colour(key, month) is { } webp)
        {
            using var image = new Image();
            if (image.LoadWebpFromBuffer(webp) == Error.Ok) colour = GlobeGround.Weigh(image.GetWidth(), image.GetHeight(), image.GetPixel);
        }
        return new Tile(heights, colour, _pyramid.Features(key));
    }
}
