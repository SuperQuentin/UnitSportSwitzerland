using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// <c>--tunnelshots[,DIR]</c> (#2193): pictures of the motorway tunnel nearest <c>--at</c>. It waits for the bores of the
/// tiles round the camera (<see cref="Terrain.ChunkManager.BoresNear"/>), takes the nearest mouth of a bore at least
/// <see cref="MinHalf"/> wide (a motorway or expressway tube) and shoots: the portal as a driver comes up to it and from
/// above to one side, the entrance zone, the interior a few hundred metres in, a look along the right-hand wall
/// (walkway, niches, signs) and a look back out to the mouth. PNGs in DIR (default <c>test_output/tunnels</c>);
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
            var at = cam.GlobalPosition;
            var lv95 = SpawnPoint.ParseLv95("--at");
            List<(Vector3[] Path, float Half, float Height)> bores = new();
            for (int i = 0; i < 480; i++)
            {
                if (_chunks() is { Origin: { } origin } chunks)
                {
                    // from --at itself: the camera only gets there once the player has spawned
                    if (lv95 is var (e, n)) at = origin.ToWorld(e, n, 0) with { Y = cam.GlobalPosition.Y };
                    bores = chunks.BoresNear(at, 1500f).Where(b => b.Half >= MinHalf).ToList();
                }
                if (bores.Count > 0 && i >= 20) break;
                await Wait(0.5);
            }
            if (bores.Count == 0) { Log("no motorway bore within 1.5 km of --at"); return; }
            Log($"{bores.Count} motorway bore pieces near; half widths {string.Join(", ", bores.Select(b => b.Half.ToString("F1")).Distinct())}");

            var ground = _chunks()!.Ground;
            // a mouth: a piece end no other piece carries on from, with the ground over it lower than the crown + 3 m
            var mouths = new List<(Vector3 Mouth, int Bore, bool AtStart)>();
            for (int b = 0; b < bores.Count; b++)
            {
                var p = bores[b].Path;
                foreach (bool start in new[] { true, false })
                {
                    var end = start ? p[0] : p[^1];
                    if (bores.Where((o, k) => k != b).Any(o => o.Path[0].DistanceTo(end) < 0.5f || o.Path[^1].DistanceTo(end) < 0.5f)) continue;
                    if (ground.TryGetHeight(end, out float h) && h - (end.Y + bores[b].Height) >= RoadTunnels.MouthCover) continue;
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
            float inner = Mathf.Min(InteriorAt, length - 30f);
            if (inner > 60f)
            {
                var (pi, fi) = Along(line, inner);
                var si = new Vector3(-fi.Z, 0, fi.X);
                views.Add(("interior", pi + si * lane + Vector3.Up * 1.3f, Along(line, inner + 60f).At + si * lane + Vector3.Up * 1.6f));
                views.Add(("wall", pi + si * 0.5f + Vector3.Up * 1.6f, Along(line, inner + 14f).At + si * 6f + Vector3.Up * 1.2f));
                var (po, fo) = Along(line, Mathf.Min(140f, inner));
                var so = new Vector3(-fo.Z, 0, fo.X);
                views.Add(("outward", po - so * lane + Vector3.Up * 1.3f, m0 - so * lane + Vector3.Up * 2.5f));
            }
            foreach (var (name, eye, look) in views)
            {
                cam.GlobalPosition = eye;
                cam.LookAt(look, Vector3.Up);
                await Wait(shots == 0 ? 25 : 8);   // the tiles round it stream in (their roads a ring after the ground)
                cam.GlobalPosition = eye;   // the fly camera may have eased while it waited
                cam.LookAt(look, Vector3.Up);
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
                if (p[0].DistanceTo(line[^1]) < 0.5f) { line.AddRange(p.Skip(1)); used.Add(b); more = true; }
                else if (p[^1].DistanceTo(line[^1]) < 0.5f) { line.AddRange(p.Reverse().Skip(1)); used.Add(b); more = true; }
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
