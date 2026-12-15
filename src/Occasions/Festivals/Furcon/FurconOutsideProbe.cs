using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconoutside</c> (#2342, phase 3): the outdoors of the convention. <c>--furconsurvey</c> prints the ground and the solids round the
/// hostel on the real tiles (how the terrace's place was chosen); the check itself is added below it.
/// </summary>
public partial class FurconOutsideProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconoutside") || CmdArgs.Has("--furconsurvey");

    private readonly Func<FootPlayer?> _me;

    public FurconOutsideProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furconoutside", "", "furconoutside_") => _me = me;
    public FurconOutsideProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        if (CmdArgs.Has("--furconsurvey"))
        {
            if (CmdArgs.Has("--sdump")) await Dump();
            else await Survey();
            await Finish(0);
            return;
        }
        await Finish(0);
    }

    // ---- the survey --------------------------------------------------------------------------------

    private async Task Survey()
    {
        var ground = GetParent<ClientWorld>().GroundForChecks!;
        var origin = ground.Origin!;
        var centre = GlobalPos.FromLv95(CmdDouble("--sx", 2658744.3), CmdDouble("--sy", 1176092.0), 0);
        int half = (int)CmdDouble("--shalf", 90), step = (int)CmdDouble("--sstep", 3);
        double hunit = CmdDouble("--sunit", 1);
        var tiles = new Dictionary<TileId, BuildingTile?>();
        async Task<BuildingTile?> Tile(TileId t)
        {
            if (!tiles.TryGetValue(t, out var bt)) tiles[t] = bt = await ground.Content!.LoadBuildingsAsync(t);
            return bt;
        }
        var rows = new List<string>();
        var heights = new List<string>();
        double hmin = double.MaxValue;
        var hgrid = new double?[2 * half / step + 1, 2 * half / step + 1];
        for (int j = 0, dn = half; dn >= -half; dn -= step, j++)
        {
            var b = new StringBuilder();
            for (int i = 0, de = -half; de <= half; de += step, i++)
            {
                var p = centre.Moved(de, dn);
                var l = p.Lv95;
                var tile = TileId.FromLv95(l.E, l.N);
                char c = '.';
                if (await Tile(tile) is { } bt)
                {
                    var (x, z) = tile.Local(l.E, l.N);
                    foreach (var bld in bt.Buildings)
                    {
                        if (!bld.Covers((float)x, (float)z)) continue;
                        c = bld.Egid == 1397537 ? 'H' : bld.Egid == 1397536 ? 'T' : 'b';
                        break;
                    }
                }
                b.Append(c);
                if (ground.TryGetHeight(origin.ToWorld(p), out float h)) { hgrid[j, i] = h; hmin = Math.Min(hmin, h); }
            }
            rows.Add(b.ToString());
        }
        double href = hgrid[half / step, half / step] ?? hmin;
        GD.Print($"[furconsurvey] centre {centre.Lv95.E:F0} {centre.Lv95.N:F0}, {step} m cells, north up, east right; H hostel, T hotel, b other");
        for (int j = 0; j < rows.Count; j++)
        {
            var h = new StringBuilder();
            for (int i = 0; i < rows[j].Length; i++)
                h.Append(hgrid[j, i] is { } v ? "0123456789abcdefghijklmnopqrstuvwxyz"[Math.Clamp((int)Math.Round((v - href) / hunit) + 18, 0, 35)] : '?');
            GD.Print($"[furconsurvey] {rows[j]}  {h}");
        }
        GD.Print($"[furconsurvey] the middle's ground {href:F1} m is digit i (18), one digit {hunit} m; lowest {hmin:F1}");
        // the hostel's solid: its oriented box
        var hostelTile = TileId.FromLv95(centre.Lv95.E, centre.Lv95.N);
        if (await Tile(hostelTile) is { } ht)
            foreach (var bld in ht.Buildings)
                if (bld.Egid is 1397537 or 1397536)
                {
                    var o = BuildingOutline.Compute(bld, hostelTile);
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[furconsurvey] egid {bld.Egid}: centre {o.CenterE:F1} / {o.CenterN:F1}, yaw {o.YawDeg:F1} deg, length {o.Length:F1}, width {o.Width:F1}, floors {bld.Floors}, ground {bld.MinY:F1}..{bld.MaxY:F1}"));
                }
    }

    /// <summary>Writes the ground and the solids round the site as CSV (1 cell a <c>--sstep</c> m, metres east and north of the hotel's point) for planning the outdoors off line.</summary>
    private async Task Dump()
    {
        var ground = GetParent<ClientWorld>().GroundForChecks!;
        var origin = ground.Origin!;
        var hotel = GlobalPos.FromLv95(2658804.5, 1176024.4, 0);
        double e0 = CmdDouble("--se0", -140), e1 = CmdDouble("--se1", 420), n0 = CmdDouble("--sn0", -200), n1 = CmdDouble("--sn1", 250), step = CmdDouble("--sstep", 3);
        var tiles = new Dictionary<TileId, List<(Building B, float X0, float X1, float Z0, float Z1)>>();
        async Task<List<(Building B, float X0, float X1, float Z0, float Z1)>> Tile(TileId t)
        {
            if (tiles.TryGetValue(t, out var l)) return l;
            l = new();
            if (await ground.Content!.LoadBuildingsAsync(t) is { } bt)
                foreach (var b in bt.Buildings)
                {
                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                    for (int i = 0; i + 8 < b.Triangles.Length; i += 3)
                    {
                        x0 = Math.Min(x0, b.Triangles[i]); x1 = Math.Max(x1, b.Triangles[i]);
                        z0 = Math.Min(z0, b.Triangles[i + 2]); z1 = Math.Max(z1, b.Triangles[i + 2]);
                    }
                    l.Add((b, x0, x1, z0, z1));
                }
            return tiles[t] = l;
        }
        var sb = new StringBuilder("e,n,h,b\n");
        int cells = 0;
        for (double n = n0; n <= n1; n += step)
            for (double e = e0; e <= e1; e += step)
            {
                var p = hotel.Moved(e, n);
                var l = p.Lv95;
                var tile = TileId.FromLv95(l.E, l.N);
                int code = 0;
                var (x, z) = tile.Local(l.E, l.N);
                foreach (var (b, x0, x1, z0, z1) in await Tile(tile))
                {
                    if (x < x0 || x > x1 || z < z0 || z > z1 || !b.Covers((float)x, (float)z)) continue;
                    code = b.Egid == 1397537 ? 1 : b.Egid == 1397536 ? 2 : 3;
                    break;
                }
                string h = ground.TryGetHeight(origin.ToWorld(p), out float hh) ? hh.ToString("F2", CultureInfo.InvariantCulture) : "";
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"{e:F0},{n:F0},{h},{code}\n"));
                cells++;
            }
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("res://test_output/furcon/survey_cells.csv"), sb.ToString());
        GD.Print($"[furconsurvey] {cells} cells written; ground at the hotel {(ground.TryGetHeight(origin.ToWorld(hotel), out float hg) ? hg : float.NaN):F2}");

        var roads = new StringBuilder("class,width,pts\n");
        foreach (var tile in new[] { new TileId(2658, 1176), new TileId(2658, 1175), new TileId(2659, 1176), new TileId(2659, 1175), new TileId(2657, 1176) })
            if (await ground.Content!.LoadRoadsAsync(tile) is { } rt)
                foreach (var seg in rt.Segments)
                {
                    var pts = new List<string>();
                    bool near = false;
                    for (int i = 0; i < seg.PointCount; i++)
                    {
                        var (le, ln) = seg.Lv95(tile, i);
                        var (east, north, _) = hotel.OffsetTo(GlobalPos.FromLv95(le, ln, 0));
                        if (east > e0 && east < e1 && north > n0 && north < n1) near = true;
                        pts.Add(string.Create(CultureInfo.InvariantCulture, $"{east:F1}:{north:F1}"));
                    }
                    if (near) roads.Append(string.Create(CultureInfo.InvariantCulture, $"{seg.Class},{seg.Width:F1},{string.Join(' ', pts)}\n"));
                }
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("res://test_output/furcon/survey_roads.csv"), roads.ToString());
        GD.Print("[furconsurvey] roads written");
    }

    private static double CmdDouble(string flag, double fallback) =>
        CmdArgs.Value(flag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
}
