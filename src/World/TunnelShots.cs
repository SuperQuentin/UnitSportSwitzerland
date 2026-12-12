using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// <c>--tunnelshots[,DIR]</c> (#2193): pictures of the motorway tunnel nearest <c>--at</c>. It reads the road tiles round
/// <c>--at</c> from the chunk source, takes the nearest mouth of a bore at least <see cref="MinHalf"/> wide (a motorway or
/// expressway tube) and shoots: the portal as a driver comes up to it and from
/// above to one side, the entrance zone, the interior a few hundred metres in, the first SOS niche
/// close up (walkway, door, signs) and a look back out to the mouth. PNGs in DIR (default <c>test_output/tunnels</c>);
/// <c>RESULT: ok</c> when the portal was shot. Windowed (headless draws nothing).
/// </summary>
public partial class TunnelShots : Node
{
    public static (bool Requested, string? Dir) Arg => CmdArgs.FlagWithShot("--tunnelshots");

    /// <summary>A bore at least this wide (half, m) is a motorway or expressway tube.</summary>
    private const float MinHalf = 4.5f;

    /// <summary>How far in the interior shots stand, m (past the entrance zone, see the note motorway-tunnels).</summary>
    private static float InteriorAt => CmdArgs.Float("--tunnelshotsin") ?? 260f;

    private readonly string _dir;
    private readonly System.Func<Terrain.ChunkManager?> _chunks;

    public TunnelShots(string? dir, System.Func<Terrain.ChunkManager?> chunks)
    {
        Name = "TunnelShots";
        _dir = dir ?? "res://test_output/tunnels";
        _chunks = chunks;
    }

    public override void _Ready() => _ = Run();

    private static void Log(string s) => GD.Print($"[tunnelshots] {s}");

    private async Task Wait(double seconds) =>
        await ToSignal(GetTree().CreateTimer(seconds, processAlways: true, processInPhysics: false, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);

    private async Task Run()
    {
        int shots = 0;
        bool portal = false;
        try
        {
            if (GetViewport().GetCamera3D() is not { } cam) { Log("no camera"); return; }
            // the road tiles round --at, read from the source: the streamed tiles keep their bores only where collision is built
            if (SpawnPoint.ParseLv95("--at") is not var (e, n)) { Log("needs --at E,N"); return; }
            Terrain.ChunkManager? chunks = null;
            for (int i = 0; i < 240 && (chunks = _chunks()) is not { Origin: not null, Source: not null }; i++) await Wait(0.5);
            if (chunks is not { Origin: { } origin, Source: { } source }) { Log("no terrain"); return; }
            var at = origin.ToWorld(e, n, 0);
            var plannedIn = origin.Frame;   // the views are in this frame: the floating origin moves as the camera travels
            var centre = TileId.FromLv95(e, n);
            var bores = new List<(Vector3[] Path, float Half, float Height)>();
            var seams = new List<bool[]>();   // per bore: whether each end lies on its tile's edge (the neighbour carries on)
            for (int de = -1; de <= 1; de++)
                for (int dn = -1; dn <= 1; dn++)
                {
                    var id = new TileId(centre.E + de, centre.N + dn);
                    if (await source.LoadRoadsAsync(id) is not { } tile) continue;
                    foreach (var seg in tile.Segments)
                    {
                        if (!RoadTunnels.IsBore(seg) || RoadTunnels.HalfWidth(seg) < MinHalf) continue;
                        var path = new Vector3[seg.PointCount];
                        for (int i = 0; i < path.Length; i++)
                            path[i] = origin.TileToWorld(id, new Vector3(seg.Points[i * 3], seg.Points[i * 3 + 1], seg.Points[i * 3 + 2]));
                        bool Seam(int i) => seg.Points[i * 3] is < 0.05f or > 999.95f || seg.Points[i * 3 + 2] is < 0.05f or > 999.95f;
                        bores.Add((path, RoadTunnels.HalfWidth(seg), RoadTunnels.ClearHeight(seg, tile)));
                        seams.Add([Seam(0), Seam(seg.PointCount - 1)]);
                        Log($"bore in {id}: {seg.Class}, {seg.PointCount} points, ribbon {seg.Width:F1} m, one-way {seg.Attributes.OneWay}, lanes {seg.Attributes.LanesForward}/{seg.Attributes.LanesBackward}");
                    }
                }
            if (bores.Count == 0) { Log("no motorway bore in the tiles round --at"); return; }

            // a mouth: a piece end no other piece carries on from, not on a tile edge
            var mouths = new List<(Vector3 Mouth, int Bore, bool AtStart)>();
            for (int b = 0; b < bores.Count; b++)
            {
                var p = bores[b].Path;
                foreach (bool start in new[] { true, false })
                {
                    var end = start ? p[0] : p[^1];
                    if (seams[b][start ? 0 : 1]) continue;
                    if (bores.Where((o, k) => k != b).Any(o => o.Path[0].DistanceTo(end) < 0.5f || o.Path[^1].DistanceTo(end) < 0.5f)) continue;
                    mouths.Add((end, b, start));
                }
            }
            if (mouths.Count == 0) { Log("no mouth among the bores near --at"); return; }
            var pick = mouths.OrderBy(m => ((m.Mouth - at) with { Y = 0 }).LengthSquared()).First();
            var line = Chain(bores, pick.Bore, pick.AtStart);
            float length = 0;
            for (int i = 1; i < line.Count; i++) length += line[i].DistanceTo(line[i - 1]);
            Log($"mouth at {pick.Mouth} (half {bores[pick.Bore].Half:F1} m, clear {bores[pick.Bore].Height:F1} m), {length:F0} m of bore behind it in the loaded tiles");

            DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(_dir));
            var (m0, f0) = Along(line, 0f);
            var s0 = new Vector3(-f0.Z, 0, f0.X);   // to the right of a driver going in
            float lane = 1.9f;
            var views = new List<(string Name, Vector3 Eye, Vector3 Look)>
            {
                ("portal_drive", m0 - f0 * 45f + s0 * lane + Vector3.Up * 1.3f, m0 + f0 * 20f + s0 * lane + Vector3.Up * 1.6f),
                ("portal_wide", m0 - f0 * 32f - s0 * 16f + Vector3.Up * 10f, m0 + Vector3.Up * 3f),
            };
            var (e1, fe) = Along(line, 25f);
            var se = new Vector3(-fe.Z, 0, fe.X);
            views.Add(("entrance", e1 + se * lane + Vector3.Up * 1.3f, Along(line, 85f).At + se * lane + Vector3.Up * 1.6f));
            // the first SOS niche: 50 m in, on the right of traffic going in (TunnelBoreBuilder's spacing from the mouth)
            var (n0, fn) = Along(line, 40f);
            var sn = new Vector3(-fn.Z, 0, fn.X);
            views.Add(("niche", n0 - sn * 1.0f + Vector3.Up * 1.6f, Along(line, 50f).At + sn * 6f + Vector3.Up * 1.6f));
            float inner = Mathf.Min(InteriorAt, length - 30f);
            if (inner > 60f)
            {
                var (pi, fi) = Along(line, inner);
                var si = new Vector3(-fi.Z, 0, fi.X);
                views.Add(("interior", pi + si * lane + Vector3.Up * 1.3f, Along(line, inner + 60f).At + si * lane + Vector3.Up * 1.6f));
                var (po, fo) = Along(line, Mathf.Min(140f, inner));
                var so = new Vector3(-fo.Z, 0, fo.X);
                views.Add(("outward", po - so * lane + Vector3.Up * 1.3f, m0 - so * lane + Vector3.Up * 2.5f));
            }
            foreach (var (name, eye0, look0) in views)
            {
                // the floating origin moves as the camera travels: each view is mapped from the frame it was planned in
                cam.GlobalPosition = origin.Since(plannedIn).Point(eye0);
                cam.LookAt(origin.Since(plannedIn).Point(look0), Vector3.Up);
                // the tiles round it stream in (their roads a ring after the ground): as the shot runner, until every tile
                // within 3 rings is complete for 2 s, at most 4 minutes
                await Wait(3);
                double held = 0;
                for (double waited = 0; held < 2 && waited < 120; waited += 0.5)
                {
                    var here = cam.GlobalPosition;
                    held = chunks.SettledNear(here, 3) && chunks.CompleteNear(here, 3) ? held + 0.5 : 0;
                    await Wait(0.5);
                }
                if (held < 2) Log($"{name}: the tiles round it never settled; taken as it is");
                var eye = origin.Since(plannedIn).Point(eye0);
                cam.GlobalPosition = eye;   // the fly camera may have eased while it waited
                cam.LookAt(origin.Since(plannedIn).Point(look0), Vector3.Up);
                // the HUD off, as --nohud does for --shot
                foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
                    if (!layer.IsInGroup(ShotRunner.FilmOverlay)) layer.Visible = false;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                string path = ProjectSettings.GlobalizePath($"{_dir}/{name}.png");
                GetViewport().GetTexture().GetImage().SavePng(path);
                Log($"{name}: eye {eye} -> {path}");
                shots++;
                portal |= name == "portal_drive";
            }
        }
        catch (System.Exception e) { GD.PrintErr(e.ToString()); }
        GD.Print(portal ? "RESULT: ok" : "RESULT: FAILED (no portal shot)");
        GetTree().Quit(portal ? 0 : 1);
    }

    /// <summary>The bore's centreline from the mouth inward, carried on through the pieces that continue it.</summary>
    private static List<Vector3> Chain(List<(Vector3[] Path, float Half, float Height)> bores, int first, bool atStart)
    {
        var line = new List<Vector3>(atStart ? bores[first].Path : bores[first].Path.Reverse());
        var used = new HashSet<int> { first };
        for (bool more = true; more;)
        {
            more = false;
            for (int b = 0; b < bores.Count && !more; b++)
            {
                if (used.Contains(b)) continue;
                var p = bores[b].Path;
                if (p[0].DistanceTo(line[^1]) < 1.5f) { line.AddRange(p.Skip(1)); used.Add(b); more = true; }
                else if (p[^1].DistanceTo(line[^1]) < 1.5f) { line.AddRange(p.Reverse().Skip(1)); used.Add(b); more = true; }
            }
        }
        return line;
    }

    /// <summary>The point <paramref name="d"/> metres along the line and the line's plan direction there.</summary>
    private static (Vector3 At, Vector3 Dir) Along(List<Vector3> line, float d)
    {
        for (int i = 1; i < line.Count; i++)
        {
            float l = line[i].DistanceTo(line[i - 1]);
            var dir = ((line[i] - line[i - 1]) with { Y = 0 }).Normalized();
            if (d <= l || i == line.Count - 1) return (line[i - 1].Lerp(line[i], Mathf.Clamp(d / Mathf.Max(l, 1e-3f), 0f, 1f)), dir);
            d -= l;
        }
        return (line[0], Vector3.Forward);
    }
}
