using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --balconycheck --chunks &lt;dir&gt; [--tiles E,N;E,N...]</c> (#2255): what balconies
/// and the regional looks cost on real tiles. Per tile it builds the High mesh with and without them
/// (<see cref="BuildingMeshBuilder.StreetDressOff"/>) and prints the triangles, the build time and which looks and
/// balcony kinds its buildings got. The default tiles are Geneva's old town and centre, Lausanne's 1960s blocks and
/// Valais villages at 1100-1500 m; a tile missing from the data is skipped and said so.
/// </summary>
public partial class BalconyCheck : Node
{
    public static bool ParseArgs() => CmdArgs.Has("--balconycheck");

    private static readonly (int E, int N)[] Defaults =
    [
        (2500, 1117), (2501, 1117), (2499, 1117), (2497, 1118), (2538, 1152), (2540, 1152), (2540, 1155), (2585, 1112), (2584, 1109),
    ];

    public override void _Ready()
    {
        string? dir = CmdArgs.Value("--chunks") ?? OS.GetEnvironment("CHUNKS");
        bool ok = !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
        if (!ok) GD.Print("[balcony] FAIL no --chunks directory");
        var tiles = CmdArgs.Value("--tiles") is { } list
            ? list.Split(';').Select(p => p.Split(',')).Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToArray()
            : Defaults;
        long before = 0, after = 0, reliefBefore = 0, reliefAfter = 0, estatesBefore = 0, estatesAfter = 0;
        double estatesMsBefore = 0, estatesMsAfter = 0;
        double msBefore = 0, msAfter = 0;
        int read = 0;
        foreach (var (e, n) in ok ? tiles : [])
        {
            string path = Path.Combine(dir!, $"buildings_{e}_{n}.bldg");
            if (!File.Exists(path)) { GD.Print($"[balcony] skip {e}_{n}: no buildings file"); continue; }
            BuildingTile tile;
            using (var s = File.OpenRead(path)) tile = BuildingCodec.Decode(s);
            read++;
            // once each way to warm up, then the timed builds
            Count(tile, true, out _); Count(tile, false, out _);
            Prof.On = CmdArgs.Has("--profile");
            int t0 = Count(tile, true, out double ms0);
            int t1 = Count(tile, false, out double ms1);
            Prof.On = false;
            before += t0; after += t1; msBefore += ms0; msAfter += ms1;
            // --relief: the town dress's own share (#2459), the full build against one without it
            if (CmdArgs.Has("--relief"))
            {
                BuildingMeshBuilder.ReliefOff = true;
                int tr = Count(tile, false, out _);
                BuildingMeshBuilder.ReliefOff = false;
                int dressed = Enumerable.Range(0, tile.Buildings.Count).Count(i => TownBlocks.DressOf(tile.Buildings[i].YearBuilt,
                    tile.Buildings[i].Kind, RegionalLooks.PlaceOf(tile, tile.Buildings[i])) != FacadeDress.None);
                reliefBefore += tr; reliefAfter += t1;
                GD.Print($"[balcony] {e}_{n}: relief triangles {tr} -> {t1} (+{Pct(tr, t1)} %), {dressed} of {tile.Buildings.Count} buildings in a town dress");
            }
            // --estates: the housing-estate blocks' share (#2675): the tile marked as it loads (its register doors when the data has
            // them) against the same tile with none marked
            if (CmdArgs.Has("--estates"))
            {
                string ap = Path.Combine(dir!, AddressFormat.FileName(tile.Id));
                var adr = File.Exists(ap) ? AddressFormat.Read(ap) : null;
                int marked = EstateRule.Mark(tile.Buildings, adr?.Entrances);
                Count(tile, false, out _);
                int te = Count(tile, false, out double mse);
                foreach (var bb in tile.Buildings) bb.Estate = EstateRule.Form.None;
                int tn = Count(tile, false, out double msn);
                estatesBefore += tn; estatesAfter += te; estatesMsBefore += msn; estatesMsAfter += mse;
                GD.Print($"[balcony] {e}_{n}: estates {marked} of {tile.Buildings.Count} buildings ({(adr == null ? "no address file" : $"{adr.Entrances.Length} doors")}), "
                    + $"triangles {tn} -> {te} ({Signed(Pct(tn, te))} %), build {msn:F0} -> {mse:F0} ms");
            }
            var kinds = Enumerable.Range(0, tile.Buildings.Count).Select(i => BuildingMeshBuilder.DressOf(tile, i))
                .GroupBy(d => $"{d.Look}/{d.Style.Kind}").OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}");
            GD.Print($"[balcony] {e}_{n}: {tile.Buildings.Count} buildings, triangles {t0} -> {t1} (+{Pct(t0, t1)} %), "
                + $"build {ms0:F0} -> {ms1:F0} ms; {string.Join(", ", kinds)}");
            // the pieces planned, by kind, and the building with the most
            var cover = new RoofCover(tile, _ => true);
            var pieces = new System.Collections.Generic.Dictionary<Balconies.BalconyKind, int>();
            int most = 0, mostAt = -1;
            var best = new System.Collections.Generic.Dictionary<Balconies.BalconyKind, (int Count, Balconies.Balcony First)>();
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var style = BuildingMeshBuilder.DressOf(tile, i).Style;
                if (style.Kind == Balconies.BalconyKind.None) continue;
                var plan = BuildingMeshBuilder.PlanBalconies(tile, i, style, cover);
                int c = plan.Count;
                pieces[style.Kind] = pieces.GetValueOrDefault(style.Kind) + c;
                if (c > most) { most = c; mostAt = i; }
                if (c > 0 && c > best.GetValueOrDefault(style.Kind).Count) best[style.Kind] = (c, plan[0]);
            }
            // where to look at each kind from (--spots): 22 m out from its sunniest facade, eye high, facing it
            if (CmdArgs.Has("--spots"))
                foreach (var (kind, (count, first)) in best)
                {
                    var eye = first.Origin + first.Along * ((first.Start + first.End) / 2f) + first.Out * 22f;
                    float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-first.Out.X, first.Out.Z)), 360f);
                    GD.Print($"[balcony]   spot {kind} ({count} pieces): {GlobalPos.OfTile(tile.Id, eye.X, eye.Y, eye.Z).Lv95} bearing {bearing:F0}");
                }
            GD.Print($"[balcony]   pieces {string.Join(", ", pieces.Select(kv => $"{kv.Key} {kv.Value}"))}; most {most} on building {mostAt}"
                + (mostAt >= 0 ? $" ({tile.Buildings[mostAt].Kind}, {tile.Buildings[mostAt].TriangleCount} triangles, {tile.Buildings[mostAt].Floors} floors)" : ""));
        }
        BuildingMeshBuilder.StreetDressOff = false;
        if (read > 0)
            if (CmdArgs.Has("--profile")) GD.Print($"[balcony] profile, both builds summed: {Prof.Line()}; mesh hash {Hash:x16}");
            GD.Print($"[balcony] all {read} tiles: triangles {before} -> {after} (+{Pct(before, after)} %), build {msBefore:F0} -> {msAfter:F0} ms");
        if (estatesAfter > 0) GD.Print($"[balcony] all tiles, estates: triangles {estatesBefore} -> {estatesAfter} ({Signed(Pct(estatesBefore, estatesAfter))} %), build {estatesMsBefore:F0} -> {estatesMsAfter:F0} ms");
        if (reliefAfter > 0) GD.Print($"[balcony] all tiles, relief: triangles {reliefBefore} -> {reliefAfter} (+{Pct(reliefBefore, reliefAfter)} %)");
        GD.Print($"[balcony] RESULT: {(ok && read > 0 ? "ok" : "FAILED")}");
        GetTree().Quit(ok && read > 0 ? 0 : 1);
    }

    private static string Pct(long a, long b) => a > 0 ? (100.0 * (b - a) / a).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "-";
    private static string Signed(string pct) => pct.StartsWith('-') ? pct : "+" + pct;

    private static ulong Hash;

    private static int Count(BuildingTile tile, bool off, out double ms)
    {
        BuildingMeshBuilder.StreetDressOff = off;
        var sw = Stopwatch.StartNew();
        var mesh = BuildingMeshBuilder.Build(tile, MeshDetail.High);
        ms = sw.Elapsed.TotalMilliseconds;
        // --profile: a hash of the mesh's positions, so a speed-up can show it drew the same thing
        if (Prof.On && mesh != null)
        {
            ulong h = 14695981039346656037ul;
            foreach (var v in mesh.Vertices) { h = (h ^ (ulong)BitConverter.SingleToInt32Bits(v.X)) * 1099511628211ul; h = (h ^ (ulong)BitConverter.SingleToInt32Bits(v.Y)) * 1099511628211ul; h = (h ^ (ulong)BitConverter.SingleToInt32Bits(v.Z)) * 1099511628211ul; }
            Hash ^= h + (ulong)(off ? 1 : 2);
        }
        return (mesh?.Vertices.Length ?? 0) / 3;
    }
}
