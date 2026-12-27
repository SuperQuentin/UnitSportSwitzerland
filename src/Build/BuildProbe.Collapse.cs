using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Build;

public partial class BuildProbe
{
    /// <summary>
    /// Taking back the one pillar everything hangs on (#3110): 54 pieces go, data and colliders at once, with a bounded
    /// number of debris bursts and crashes; one piece that falls has its own burst and crash. The frame times are
    /// printed, not judged (a loaded machine). With <c>shots</c>: <c>test_output/collapse_*.png</c>.
    /// </summary>
    private async Task CollapseChecks(FootPlayer me, Structures structures)
    {
        var visuals = structures.Visuals!;
        var (stood, yaw, pitch) = (me.GlobalPosition, me.LookYaw, me.LookPitch);
        var pillar = Slot.Volume(0, 0, 0);
        me.LookYaw = 0f;
        me.LookPitch = 0.15f;
        await Seconds(3.0);   // the earlier checks' debris is gone

        foreach (int fall in new[] { 1, 54 })
        {
            var s = Tower(me, structures, fall + 1);
            Expect(s.Pieces.Count == fall + 1, $"collapse: a tower of {fall} pieces on one pillar ({s.Pieces.Count - 1})");
            await Seconds(1.0);
            // a point inside the first floor, for the colliders
            var floor = s.Pieces.Keys.First(k => k.Class == SlotClass.Floor);
            var at = s.WorldTransform(structures.Origin) * Structures.LocalTransform(s.Pieces[floor].Piece).Origin;
            Expect(PieceAt(at) != null, "collapse: the first floor is solid");
            if (Shots && fall > 1) CollapseShot("before");
            int bursts = visuals.BurstsStarted, crashes = visuals.CrashesStarted;
            long id = s.Id;
            ulong from = Time.GetTicksUsec();
            structures.RequestRemove(id, pillar, _ => { });
            Expect(!structures.All.ContainsKey(id) && s.Pieces.Count == 0, $"collapse: all {fall} fallen pieces are gone at once");
            double worst = 0;
            async Task Time1()
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec();
                worst = Math.Max(worst, (now - from) / 1000.0);
                from = now;
            }
            await Time1();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Expect(PieceAt(at) == null && visuals.GetNodeOrNull($"S{id}") == null, "collapse: and their colliders and meshes");
            if (Shots && fall > 1)
            {
                await Seconds(0.3);
                CollapseShot("falling");
                await Seconds(0.35);
                CollapseShot("settling");
                (from, worst) = (Time.GetTicksUsec(), 0);
            }
            for (double until = GameClock.Now + 0.8; GameClock.Now < until;) await Time1();
            int wantBursts = Math.Min(fall, StructureVisuals.MaxBursts), wantCrashes = Math.Min(fall, StructureVisuals.MaxCrashes);
            Expect(visuals.BurstsStarted - bursts == wantBursts && visuals.CrashesStarted - crashes == wantCrashes,
                $"collapse of {fall}: {visuals.BurstsStarted - bursts} burst(s) and {visuals.CrashesStarted - crashes} crash(es), want {wantBursts} and {wantCrashes} (worst frame {worst:F1} ms)");
        }
        (me.LookYaw, me.LookPitch) = (yaw, pitch);
        me.GlobalPosition = stood;
    }

    private (long, Slot)? PieceAt(Vector3 at)
    {
        var ray = PhysicsRayQueryParameters3D.Create(at + Vector3.Up * 0.5f, at + Vector3.Down * 0.5f);
        var hit = Me!.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.Count == 0 ? null : Structures.PieceOf(hit["collider"].As<Node>());
    }

    private void CollapseShot(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://test_output");
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"collapse_{name}.png"));
    }

    /// <summary>A tower of <paramref name="count"/> pieces that stands on one grounded pillar, 18 m in front.</summary>
    private Structure Tower(FootPlayer me, Structures structures, int count)
    {
        var before = structures.All.Keys.ToHashSet();
        var at = new Transform3D(Basis.Identity, me.GlobalPosition + new Vector3(-1.2f, 0f, -11f));
        structures.RequestBuild(0, at, new Piece(Slot.Volume(0, 0, 0), PieceKind.Pillar, 0, BuildMaterial.Wood, true), _ => { });
        var s = structures.All.Values.First(x => !before.Contains(x.Id));
        foreach (var piece in TowerCandidates())
        {
            if (s.Pieces.Count >= count) break;
            if (BuildGrid.CannotPlace(s.Grid, piece) == null) structures.RequestBuild(s.Id, default, piece, _ => { });
        }
        return s;
    }

    private static IEnumerable<Piece> TowerCandidates()
    {
        for (int y = 1; y < 12; y++)
        {
            for (int r = 0; r <= 2; r++)
                for (int x = -r; x <= r; x++)
                    for (int z = -r; z <= r; z++)
                        if (Math.Max(Math.Abs(x), Math.Abs(z)) == r)
                            yield return new Piece(Slot.Floor(x, y, z), PieceKind.Floor, 0, BuildMaterial.Wood, false);
            for (int x = -2; x <= 2; x++)
                for (int z = -2; z <= 2; z++)
                    for (int side = 0; side < 4; side++)
                        yield return new Piece(Slot.Edge(x, y, z, side), PieceKind.Wall, 0, BuildMaterial.Wood, false);
        }
    }
}
