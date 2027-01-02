using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Ground grading on cube leaves (#3565, the realistic engine; docs/notes/tools/cube-grade.md, maths in <see cref="CubeGrade"/>).
///
/// <code>
/// --cube-grade pads|town --cube-out REGION [--cube-box minE,minN,maxE,maxN] [--strength 0..1] [--max-change M]
///   [--cube-temp DIR] [--jobs N]
/// </code>
///
/// <para>
/// <c>pads</c> (after the heights and buildings, before the roads): each building is seated on the ground its outline
/// samples choose (only its <see cref="LeafKind.Buildings"/> record moves) and the ground under it is levelled to it.
/// <c>town</c> (after the road network): roads and footprints fixed, the ground between filled smoothly.
/// </para>
///
/// <para>
/// Everything is computed from the region as it was, then written frame by frame through <see cref="LeafWriter"/>'s seam
/// rule, so the bytes are the same for any <c>--jobs</c>. The manifest's sources mark the region before the first leaf is
/// written; a second run of the same pass is refused (exit 3): it would grade graded ground.
/// </para>
/// </summary>
public static class CubeGradeStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-grade");

    /// <summary>What the manifest's sources start with once a pass ran.</summary>
    public static string Mark(string mode) => $"ground graded {mode} (#3565)";

    /// <summary>How far the passes that ran may have moved the ground together, metres, from the manifest's sources; 0 without one.</summary>
    public static double Allowed(IEnumerable<string> sources) => sources
        .Where(s => s.StartsWith(Mark("pads"), StringComparison.Ordinal) || s.StartsWith(Mark("town"), StringComparison.Ordinal))
        .Select(s => Regex.Match(s, @", at most ([0-9.]+) m$"))
        .Sum(m => m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0);

    private sealed record Options(string Mode, string Region, (double MinE, double MinN, double MaxE, double MaxN)? Box,
        double Strength, double Cap, int Jobs);

    private static Options? Parse(IReadOnlyList<string> args)
    {
        string? mode = null, region = null, error = null;
        (double, double, double, double)? box = null;
        double strength = 1;
        double? cap = null;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count && error == null; i++)
        {
            // every option takes a value, and a value starting with '-' is never one
            string option = args[i];
            string? value = i + 1 < args.Count && !args[i + 1].StartsWith('-') ? args[++i] : null;
            if (value == null) { error = $"{option} wants a value"; break; }
            bool Number(string s, out double d) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && double.IsFinite(d);
            switch (option)
            {
                case "--cube-grade": if (value is "pads" or "town") mode = value; else error = "--cube-grade pads|town"; break;
                case "--cube-out": region = value; break;
                case "--cube-temp": break;   // every stage's: this one keeps nothing
                case "--strength":
                    if (!Number(value, out strength) || strength < 0 || strength > 1) error = "--strength is 0 to 1";
                    break;
                case "--max-change":
                    if (Number(value, out double m) && m > 0 && m <= 10) cap = m; else error = "--max-change is metres, over 0 and at most 10";
                    break;
                case "--jobs":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out jobs) || jobs < 1 || jobs > 256) error = "--jobs is 1 to 256";
                    break;
                case "--cube-box":
                    var v = new double[4];
                    var parts = value.Split(',');
                    if (parts.Length != 4 || !Enumerable.Range(0, 4).All(k => Number(parts[k], out v[k])) || v[0] >= v[2] || v[1] >= v[3])
                        error = "--cube-box minE,minN,maxE,maxN (LV95 m)";
                    else box = (v[0], v[1], v[2], v[3]);
                    break;
                default: error = $"unknown option {option}"; break;
            }
        }
        if (error == null && (mode == null || region == null)) error = "--cube-grade pads|town needs --cube-out REGION";
        if (error == null) return new Options(mode!, region!, box, strength, cap ?? (mode == "pads" ? CubeGrade.PadCap : CubeGrade.TownCap), jobs);
        Console.Error.WriteLine($"--cube-grade: {error}");
        return null;
    }

    public static int Run(IReadOnlyList<string> args, CancellationToken ct = default)
    {
        if (Parse(args) is not { } o) return 2;
        var clock = Stopwatch.StartNew();
        string manifestPath = Path.Combine(o.Region, CubeManifest.FileName);
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"--cube-grade: no {CubeManifest.FileName} in {o.Region}: build the heights first (--cube)"); return 2; }
        var manifest = CubeManifest.FromJson(File.ReadAllText(manifestPath));
        if (manifest.Sources.Any(s => s.StartsWith(Mark(o.Mode), StringComparison.Ordinal)))
        {
            Console.Error.WriteLine($"--cube-grade: {o.Region} is already graded ({o.Mode}): build its heights again to grade it differently");
            return 3;
        }
        if (o.Strength == 0) { Console.WriteLine($"cube grade {o.Mode}: strength 0, nothing changed"); return 0; }

        var region = new Region(o.Region, manifest);
        bool roads = manifest.Tiles.Any(t => t.Kinds?.Contains(nameof(LeafKind.Roads)) == true);
        if (o.Mode == "pads" && roads) { Console.Error.WriteLine("--cube-grade pads: the region has roads already: pads go before --cube-roads, or they would leave the roads off the ground"); return 3; }
        if (o.Mode == "town" && !roads) { Console.Error.WriteLine("--cube-grade town: no roads in the region: run --cube-network first"); return 2; }

        var targets = new HashSet<CubeKey>();
        foreach (var t in manifest.Tiles)
        {
            if (t.Kinds?.Contains(nameof(LeafKind.Heights)) != true) continue;
            var key = CubeKey.Parse(t.Key);
            if (key.Level != manifest.LeafLevel) continue;
            if (o.Box is { } b)
            {
                var c = key.Centre;
                var (e, n) = SwissGeodesy.ToLv95(c.LatDeg, c.LonDeg);
                if (e < b.MinE || e > b.MaxE || n < b.MinN || n > b.MaxN) continue;
            }
            targets.Add(key);
        }
        if (targets.Count == 0) { Console.Error.WriteLine("--cube-grade: no leaf with heights (inside the box)"); return 2; }
        var frames = new FrameDriver(targets, 0, SwissSeaLevel.Instance, manifest.BundleLevel).Frames;
        var par = new ParallelOptions { MaxDegreeOfParallelism = o.Jobs, CancellationToken = ct };

        var output = new ConcurrentDictionary<CubeKey, List<LeafSection>>();
        var stats = o.Mode == "pads" ? Pads(o, region, frames, targets, output, par) : Town(o, region, frames, targets, output, par);

        // marked before the first leaf is written: a run stopped half way leaves a region that refuses a second one
        var sources = manifest.Sources.ToList();
        sources.Add(string.Create(CultureInfo.InvariantCulture, $"{Mark(o.Mode)}: strength {o.Strength}, at most {o.Cap} m"));
        LeafWriter.WriteManifest(o.Region, manifest.LeafLevel, manifest.BundleLevel, sources);
        LeafKind[] kinds = o.Mode == "pads" ? [LeafKind.Heights, LeafKind.Buildings] : [LeafKind.Heights];
        var writer = new LeafWriter(o.Region, manifest.BundleLevel, kinds, [LatticeKind.Heights]);
        foreach (var plan in frames)
        {
            var sections = new Dictionary<CubeKey, List<LeafSection>>();
            foreach (var key in plan.Core) sections[key] = output[key];
            writer.WriteFrame(plan, sections);
        }
        LeafWriter.WriteManifest(o.Region, manifest.LeafLevel, manifest.BundleLevel, sources);
        Console.WriteLine($"{stats}; {targets.Count} leaves, {clock.Elapsed.TotalSeconds:F1} s, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        return 0;
    }

    // ---- the region as it was ------------------------------------------------------------------------------------

    private sealed class Region
    {
        // the entries' compressed bytes, all of them: nothing here is read again from disk once a frame is rewritten
        private readonly Dictionary<CubeKey, byte[]> _entries = new();
        private readonly ConcurrentDictionary<CubeKey, Lazy<CubeTile?>> _heights = new();
        private readonly ConcurrentDictionary<CubeKey, Lazy<byte[]?>> _cover = new();
        private readonly int _frameLevel;

        public Region(string dir, CubeManifest manifest)
        {
            _frameLevel = manifest.BundleLevel;
            foreach (var path in Directory.EnumerateFiles(dir, "*.cubl").Order(StringComparer.Ordinal))
                foreach (var (key, bytes) in CubeBundle.ReadAllEntries(path))
                    _entries[key] = bytes;
        }

        public LeafSection? Section(CubeKey key, LeafKind kind) =>
            _entries.TryGetValue(key, out var bytes) ? CubeLeafCodec.ReadSection(bytes, kind) : null;

        public bool HasHeights(CubeKey key) => Section(key, LeafKind.Heights) != null;

        public CubeTile? Heights(CubeKey key) =>
            _heights.GetOrAdd(key, k => new Lazy<CubeTile?>(() => Section(k, LeafKind.Heights) is { } s ? LeafHeights.Decode(s) : null)).Value;

        public byte[]? Cover(CubeKey key) =>
            _cover.GetOrAdd(key, k => new Lazy<byte[]?>(() => Section(k, LeafKind.Cover) is { } s ? LeafCover.Decode(s) : null)).Value;

        public BuildingTile? Buildings(CubeKey key) => Section(key, LeafKind.Buildings) is { } s ? LeafBuildings.Decode(s) : null;

        public RoadTile? Roads(CubeKey key) => Section(key, LeafKind.Roads) is { } s ? LeafRoads.Decode(s) : null;

        /// <summary>Lets the decoded lattices go: a frame at a time is held.</summary>
        public void Forget()
        {
            _heights.Clear();
            _cover.Clear();
        }
    }

    /// <summary>A leaf's window: its lattice and its neighbours' round it, and the way into it from another leaf's anchor frame.</summary>
    private sealed class Leaf
    {
        public required CubeKey Key;
        public required CubeTile Tile;
        public required LeafTransform T;
        public required CubeGrade.Window W;
        public byte[]? Water;   // 1 where the window's cover says water

        /// <summary>A point of <paramref name="from"/>'s anchor frame as this window's metres and its ellipsoidal height.</summary>
        public (double P, double Q, double H) Map(CubeKey from, EnuFrame anchor, float x, float y, float z)
        {
            var (i, j, h) = Lattice(from, anchor, x, y, z);
            var (p, q) = W.Metres(i, j);
            return (p, q, h);
        }

        public (double I, double J, double H) Lattice(CubeKey from, EnuFrame anchor, float x, float y, float z)
        {
            if (from == Key) return T.LocalToLattice(x, y, z);
            var (lx, ly, lz) = T.Anchor.ToLocal(anchor.ToEcef(x, y, z));
            return T.LocalToLattice(lx, ly, lz);
        }
    }

    private static Leaf Load(Region region, WorkFrame frame, CubeKey key, int margin, bool water)
    {
        var tile = region.Heights(key)!;
        int bits = tile.Bits, n = 1 << bits, side = n + 1;
        var t = new LeafTransform(frame, key, bits);
        double h0 = tile.Heights.FirstOrDefault(h => !float.IsNaN(h));
        var o = t.LatticeToLocal(0, 0, h0);
        var ei = t.LatticeToLocal(n, 0, h0);
        var ej = t.LatticeToLocal(0, n, h0);
        var w = new CubeGrade.Window
        {
            Cells = n, Margin = margin, H = new float[(side + 2 * margin) * (side + 2 * margin)],
            Ax = (ei.X - o.X) / n, Ay = (ei.Z - o.Z) / n, Bx = (ej.X - o.X) / n, By = (ej.Z - o.Z) / n,
        };
        var wet = water ? new byte[w.H.Length] : null;
        CubeKey? last = null;
        CubeTile? other = null;
        byte[]? cover = null, ownCover = water ? region.Cover(key) : null;
        for (int j = -margin; j <= n + margin; j++)
            for (int i = -margin; i <= n + margin; i++)
            {
                int at = w.Index(i, j);
                if (i >= 0 && j >= 0 && i <= n && j <= n)
                {
                    w.H[at] = tile.Heights[j * side + i];
                    if (ownCover != null && ownCover[j * side + i] == (byte)CoverClass.Water) wet![at] = 1;
                    continue;
                }
                w.H[at] = float.NaN;
                if (CubeWaterLattice.Past(key.Face, key.Level, bits, (long)key.X * n + i, (long)key.Y * n + j) is not var (leaf, index)) continue;
                if (leaf != last)
                {
                    last = leaf;
                    other = region.Heights(leaf);
                    cover = water ? region.Cover(leaf) : null;
                }
                if (other == null || other.Bits != bits) continue;
                w.H[at] = other.Heights[index];
                if (cover != null && cover[index] == (byte)CoverClass.Water) wet![at] = 1;
            }
        return new Leaf { Key = key, Tile = tile, T = t, W = w, Water = wet };
    }

    /// <summary>The footprints of a leaf's and its neighbours' buildings in the window, in a fixed order.</summary>
    private static List<CubeGrade.Footprint> Footprints(Leaf leaf, Func<CubeKey, BuildingTile?> buildings)
    {
        var list = new List<CubeGrade.Footprint>();
        foreach (var key in leaf.Key.Neighbours().Append(leaf.Key).OrderBy(k => k.Face).ThenBy(k => k.Y).ThenBy(k => k.X))
        {
            if (buildings(key) is not { } tile) continue;
            var anchor = key.Anchor;
            foreach (var b in tile.Buildings)
                if (b.Kind != BuildingKind.UnderConstruction
                    && CubeGrade.FootprintOf(b.Triangles, b.MinY, (x, y, z) => leaf.Map(key, anchor, x, y, z)) is { } f)
                    list.Add(f);
        }
        return list;
    }

    // ---- the changes ---------------------------------------------------------------------------------------------

    private sealed class Changes
    {
        private readonly ConcurrentBag<float[]> _all = new();

        /// <summary>
        /// The leaf's new heights (the old section when nothing moves by half a quantum). A vertex shared with a leaf that
        /// has heights but is not graded stays, so the edge stays one.
        /// </summary>
        public LeafSection Apply(Region region, Leaf leaf, float[] delta, double strength, HashSet<CubeKey> targets)
        {
            var tile = leaf.Tile;
            int n = leaf.W.Cells, side = n + 1;
            var heights = (float[])tile.Heights.Clone();
            var changed = new List<float>();
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    int k = j * side + i;
                    float d = (float)(delta[k] * strength);
                    if (float.IsNaN(heights[k]) || !(Math.Abs(d) >= 0.5f * tile.Quantum)) continue;
                    if ((i == 0 || j == 0 || i == n || j == n)
                        && LeafSeam.Holders(leaf.Key, 1, i, j).Any(h => !targets.Contains(h.Key) && region.HasHeights(h.Key))) continue;
                    heights[k] += d;
                    if (i < n && j < n) changed.Add(Math.Abs(d));   // each vertex counted by one leaf
                }
            _all.Add(changed.ToArray());
            if (heights.AsSpan().SequenceEqual(tile.Heights)) return region.Section(leaf.Key, LeafKind.Heights)!;
            return LeafHeights.Encode(new CubeTile
            {
                Key = tile.Key, Bits = tile.Bits, Heights = heights, Quantum = tile.Quantum, Roads = tile.Roads, Buildings = tile.Buildings,
            });
        }

        public override string ToString()
        {
            var all = _all.SelectMany(a => a).ToArray();
            Array.Sort(all);
            return all.Length == 0 ? "no vertex changed"
                : string.Create(CultureInfo.InvariantCulture, $"{all.Length:N0} vertices changed, max {all[^1]:F2} m, p99 {all[(int)(0.99 * (all.Length - 1))]:F2} m");
        }
    }

    // ---- pads ----------------------------------------------------------------------------------------------------

    /// <summary>Outline samples against the walls: the ground more than 5 cm under the base (a gap), or off the ground level the base was made for.</summary>
    private sealed class Walls
    {
        public long Samples, Gaps, Off;

        public void Add(CubeGrade.Window w, CubeGrade.Footprint f, double lift)
        {
            var samples = CubeGrade.OutlineSamples(w, f);
            Interlocked.Add(ref Samples, samples.Count);
            Interlocked.Add(ref Gaps, samples.Count(h => h < f.Base + lift - 0.05));
            Interlocked.Add(ref Off, samples.Count(h => Math.Abs(h - (f.Level + lift)) > 0.05));
        }

        public override string ToString() => $"{Gaps:N0} gaps, {Off:N0} off level of {Samples:N0}";
    }

    private static string Pads(Options o, Region region, IReadOnlyList<FramePlan> frames, HashSet<CubeKey> targets,
        ConcurrentDictionary<CubeKey, List<LeafSection>> output, ParallelOptions par)
    {
        var changes = new Changes();
        var before = new Walls();
        var after = new Walls();
        var seated = new ConcurrentDictionary<CubeKey, BuildingTile>();   // the targets' buildings where one moved
        int moved = 0, footprintCount = 0;
        double worstLift = 0;
        var gate = new object();

        // 1: every building seated on the ground as it is, before any pad reads a neighbour's
        foreach (var plan in frames)
        {
            var frame = new WorkFrame(plan.Cell, SwissSeaLevel.Instance);
            Parallel.ForEach(plan.Core, par, key =>
            {
                if (region.Buildings(key) is not { } tile) return;
                var leaf = Load(region, frame, key, CubeGrade.TownMargin, water: false);
                var anchor = key.Anchor;
                var buildings = tile.Buildings.ToList();
                bool any = false;
                for (int k = 0; k < buildings.Count; k++)
                {
                    var b = buildings[k];
                    if (b.Kind == BuildingKind.UnderConstruction
                        || CubeGrade.FootprintOf(b.Triangles, b.MinY, (x, y, z) => leaf.Map(key, anchor, x, y, z)) is not { } f) continue;
                    var samples = CubeGrade.OutlineSamples(leaf.W, f);
                    if (samples.Count == 0) continue;
                    before.Add(leaf.W, f, 0);
                    // local Y is the ellipsoid's normal at the leaf's anchor: 1e-4 off a building's own, a tenth of a millimetre
                    float lift = (float)((CubeGrade.ChooseGround(samples, o.Cap) - f.Level) * o.Strength);
                    if (!(Math.Abs(lift) >= 0.02f)) continue;
                    var t = (float[])b.Triangles.Clone();
                    for (int v = 1; v < t.Length; v += 3) t[v] += lift;
                    buildings[k] = new Building
                    {
                        Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, Dwellings = b.Dwellings,
                        MinY = b.MinY + lift, MaxY = b.MaxY + lift, Triangles = t, Lining = b.Lining, Shaft = b.Shaft,
                    };
                    any = true;
                    lock (gate) { moved++; worstLift = Math.Max(worstLift, Math.Abs(lift)); }
                }
                if (any) seated[key] = tile.With(buildings);
            });
            region.Forget();
        }

        // 2: the pads, from every building round each leaf at its new seat
        foreach (var plan in frames)
        {
            var frame = new WorkFrame(plan.Cell, SwissSeaLevel.Instance);
            Parallel.ForEach(plan.Core, par, key =>
            {
                var leaf = Load(region, frame, key, CubeGrade.TownMargin, water: true);
                var footprints = Footprints(leaf, k => seated.GetValueOrDefault(k) ?? region.Buildings(k));
                var delta = CubeGrade.Pads(leaf.W, footprints, o.Cap);
                int side = leaf.W.Cells + 1;
                for (int k = 0; k < delta.Length; k++)
                    if (leaf.Water![leaf.W.Index(k % side, k / side)] != 0) delta[k] = 0;   // a lake keeps its surface
                var sections = new List<LeafSection> { changes.Apply(region, leaf, delta, o.Strength, targets) };
                if (seated.TryGetValue(key, out var tile)) sections.Add(LeafBuildings.Encode(tile));
                else if (region.Section(key, LeafKind.Buildings) is { } kept) sections.Add(kept);
                output[key] = sections;

                // how its own walls stand now: on the graded ground of this leaf (past its edge, the ground as it was)
                var graded = leaf.W;
                var heights = LeafHeights.Decode(sections[0]).Heights;
                for (int j = 0; j < side; j++)
                    for (int i = 0; i < side; i++) graded.H[graded.Index(i, j)] = heights[j * side + i];
                if ((seated.GetValueOrDefault(key) ?? region.Buildings(key)) is not { } own) return;
                var anchor = key.Anchor;
                foreach (var b in own.Buildings)
                    if (b.Kind != BuildingKind.UnderConstruction
                        && CubeGrade.FootprintOf(b.Triangles, b.MinY, (x, y, z) => leaf.Map(key, anchor, x, y, z)) is { } f)
                    {
                        after.Add(graded, f, 0);
                        Interlocked.Increment(ref footprintCount);
                    }
            });
            region.Forget();
        }
        return string.Create(CultureInfo.InvariantCulture,
            $"cube grade pads: {footprintCount:N0} footprints, {moved:N0} buildings re-seated (max {worstLift:F2} m); {changes}; wall samples over 5 cm before: {before}; after: {after}");
    }

    // ---- the town ground -----------------------------------------------------------------------------------------

    /// <summary>Metres round a retaining wall's face, a bridge or a tunnel, and a stream where the ground keeps its height.</summary>
    private const double WallKeepM = 5.0, StructureKeepM = 3.0, StreamKeepM = 2.0;

    private static string Town(Options o, Region region, IReadOnlyList<FramePlan> frames, HashSet<CubeKey> targets,
        ConcurrentDictionary<CubeKey, List<LeafSection>> output, ParallelOptions par)
    {
        var changes = new Changes();
        long roadVertices = 0, roadsMoved = 0;
        bool covered = targets.Any(k => region.Section(k, LeafKind.Cover) != null);
        if (!covered) Console.WriteLine("cube grade town: the region has no cover yet: only mapped streams, not lakes or wide rivers, are kept as they are");

        foreach (var plan in frames)
        {
            var frame = new WorkFrame(plan.Cell, SwissSeaLevel.Instance);
            Parallel.ForEach(plan.Core, par, key =>
            {
                var leaf = Load(region, frame, key, CubeGrade.TownMargin, water: true);
                var w = leaf.W;
                int size = w.Size, m = w.Margin, n = w.Cells, side = n + 1;
                var footprints = Footprints(leaf, region.Buildings);
                var roads = region.Roads(key);
                var around = key.Neighbours().OrderBy(k => k.Face).ThenBy(k => k.Y).ThenBy(k => k.X)
                    .Select(k => (Key: k, Tile: region.Roads(k))).Where(r => r.Tile != null).ToDictionary(r => r.Key, r => r.Tile!);
                var bands = LeafRoadBlend.For(key, roads, k => around.GetValueOrDefault(k));

                var kinds = new CubeGrade.Kind[size * size];
                var roadH = new float[size * size];
                for (int i = 0; i < kinds.Length; i++)
                    if (leaf.Water![i] != 0) kinds[i] = CubeGrade.Kind.Keep;
                foreach (var (from, tile) in around.Select(r => (r.Key, r.Value)).Append((key, roads!)))
                    if (tile != null) Keep(leaf, from, tile, kinds);
                var built = new bool[size * size];
                foreach (var f in footprints)
                    f.Around(w, CubeGrade.FootprintShoulder, -m, n + m, (i, j, d) =>
                    {
                        int at = w.Index(i, j);
                        kinds[at] = CubeGrade.Kind.Footprint;
                        if (d <= 0.5) built[at] = true;
                    });
                if (bands != null)
                    for (int j = -m; j <= n + m; j++)
                        for (int i = -m; i <= n + m; i++)
                        {
                            int at = w.Index(i, j);
                            float h = w.H[at];
                            if (float.IsNaN(h) || kinds[at] == CubeGrade.Kind.Footprint) continue;
                            var (x, y, z) = leaf.T.LatticeToLocal(i, j, h);
                            if (Band(bands, x, z) is not var (lo, hi)) continue;
                            if (hi - lo < 1e-3f && float.IsFinite(lo))
                            {
                                kinds[at] = CubeGrade.Kind.Road;
                                roadH[at] = (float)(h + (lo - y));
                            }
                            else if (!float.IsFinite(lo) || !float.IsFinite(hi)) kinds[at] = CubeGrade.Kind.Keep;   // over a bore, under an island
                        }

                var change = CubeGrade.Town(w, kinds, roadH, CubeGrade.Urban(built, size, w.CellM), o.Cap);
                var delta = new float[side * side];
                for (int j = 0; j < side; j++)
                    for (int i = 0; i < side; i++) delta[j * side + i] = change[w.Index(i, j)];
                var section = changes.Apply(region, leaf, delta, o.Strength, targets);
                output[key] = [section];

                // the ground walked under the leaf's road vertices, before and after
                if (roads == null || bands == null) return;
                var heights = LeafHeights.Decode(section).Heights;
                var now = new CubeGrade.Window { Cells = n, Margin = 0, Ax = w.Ax, Ay = w.Ay, Bx = w.Bx, By = w.By, H = heights };
                foreach (var seg in roads.Segments.Where(RoadEmbankment.IsAtGrade))
                    for (int p = 0; p < seg.PointCount; p++)
                    {
                        float x = seg.Points[p * 3], y = seg.Points[p * 3 + 1], z = seg.Points[p * 3 + 2];
                        var (i, j, _) = leaf.T.LocalToLattice(x, y, z);
                        if (!(i >= 0 && j >= 0 && i < n && j < n) || Band(bands, x, z) is not var (lo, hi)) continue;
                        double a = w.Sample(i, j), b = now.Sample(i, j);
                        if (double.IsNaN(a) || double.IsNaN(b)) continue;
                        double local = leaf.T.LatticeToLocal(i, j, a).Y;
                        double walkedBefore = Math.Clamp(local, lo, Math.Max(lo, hi));
                        double walkedAfter = Math.Clamp(local + (b - a), lo, Math.Max(lo, hi));
                        Interlocked.Increment(ref roadVertices);
                        if (Math.Abs(walkedAfter - walkedBefore) > 0.05) Interlocked.Increment(ref roadsMoved);
                    }
            });
            region.Forget();
        }
        return $"cube grade town: {changes}; road vertices whose ground moved over 5 cm: {roadsMoved:N0} of {roadVertices:N0}";
    }

    /// <summary>The road band at the nearest cell of the blend's 1 m grid, or null where no road constrains it.</summary>
    private static (float Lo, float Hi)? Band(LeafRoadBlend.Bands bands, double x, double z)
    {
        const int n = ChunkFormat.GridSize;
        double gx = x + LeafRoadBlend.Offset, gz = z + LeafRoadBlend.Offset;
        if (!(gx >= 0 && gz >= 0 && gx <= n - 1 && gz <= n - 1)) return null;
        int k = (int)Math.Round(gz) * n + (int)Math.Round(gx);
        return float.IsNaN(bands.Lo[k]) ? null : (bands.Lo[k], bands.Hi[k]);
    }

    /// <summary>Marks the ground a leaf's roads keep: round retaining walls, bridges, tunnels and watercourses.</summary>
    private static void Keep(Leaf leaf, CubeKey from, RoadTile tile, CubeGrade.Kind[] kinds)
    {
        var anchor = from.Anchor;
        void Line(float[] points, int stride, int count, double radius)
        {
            if (count < 2) return;
            var previous = leaf.Map(from, anchor, points[0], points[1], points[2]);
            for (int k = 1; k < count; k++)
            {
                var next = leaf.Map(from, anchor, points[k * stride], points[k * stride + 1], points[k * stride + 2]);
                if (double.IsFinite(previous.P + previous.Q + next.P + next.Q))
                    CubeGrade.Stamp(leaf.W, previous.P, previous.Q, next.P, next.Q, radius, i => kinds[i] = CubeGrade.Kind.Keep);
                previous = next;
            }
        }
        foreach (var prop in tile.LinearProps)
            if (prop.Type is LinearPropType.RetainingWallFill or LinearPropType.RetainingWallCut)
                Line(prop.Points, 4, prop.PointCount, WallKeepM);
        foreach (var seg in tile.Segments)
            if ((seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) Line(seg.Points, 3, seg.PointCount, seg.Width * 0.5 + StructureKeepM);
            else if (RoadFormat.IsWatercourse(seg.Class)) Line(seg.Points, 3, seg.PointCount, seg.Width * 0.5 + StreamKeepM);
    }
}
