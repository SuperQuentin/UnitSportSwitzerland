using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Cinema;
using UnitSport.Core;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Adventure.Story;

public partial class StoryCheck
{
    /// <summary>
    /// <c>--prologuecheck --prologue-scout &lt;file&gt;</c>: stages the scenes with the game open. Each line added to the file is done
    /// once, in order:
    /// <list type="bullet">
    /// <item><c>step p2 2 [keep|forget]</c>: the mission's step 2 is on (a cutscene waits at its second 0); <c>at 7.5</c>: its second.</item>
    /// <item><c>cam lens x y z x y z</c>: eye and look on the stage (<see cref="Pt.Set"/>); <c>map lens E N h E N h</c>: over the ground;
    /// <c>on who lens x y z x y z</c>: both from that figure; <c>put who right back heading [pose]</c>: a figure; <c>shot</c>: the scene's own again.</item>
    /// <item><c>go E N</c>, <c>beside cast</c>, <c>look heading</c>; <c>who</c>: where everyone is; <c>say /command</c>; <c>occlusion off</c>;
    /// <c>pic name</c>; <c>wait s</c>; <c>quit</c>.</item>
    /// </list>
    /// </summary>
    private async Task Scout(string file)
    {
        var film = StoryCutscenePlayer.Instance!;
        int done = 0;
        double until = RealClock.Now + 2700;
        GD.Print($"{Log} scouting, orders from {file}");
        while (RealClock.Now < until)
        {
            string[] lines = System.IO.File.Exists(file) ? await System.IO.File.ReadAllLinesAsync(file) : [];
            if (lines.Length <= done)
            {
                await Seconds(0.3);
                continue;
            }
            string line = lines[done++].Trim();
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 0) continue;
            if (a[0] == "quit") break;
            try { await Order(film, a); }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or InvalidOperationException) { GD.Print($"{Log} not understood: {line} ({e.Message})"); }
            GD.Print($"{Log} did: {line}");
        }
    }

    private async Task Order(StoryCutscenePlayer film, string[] a)
    {
        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        Vector3 V(int i) => new(F(a[i]), F(a[i + 1]), F(a[i + 2]));
        Spot S(int i) => new(double.Parse(a[i], CultureInfo.InvariantCulture), double.Parse(a[i + 1], CultureInfo.InvariantCulture), F(a[i + 2]));
        void Try(Pt eye, Pt look, float lens) => film.Tried = new CutShot { Keys = [new Key(0, eye, look, lens)] };
        switch (a[0])
        {
            case "step": await Jump(film, "story-" + a[1], int.Parse(a[2], CultureInfo.InvariantCulture), a.Length > 3 ? a[3] : null); break;
            case "at": film.HeldAt = F(a[1]); break;
            case "cam": Try(Pt.Set(V(2).X, V(2).Y, V(2).Z), Pt.Set(V(5).X, V(5).Y, V(5).Z), F(a[1])); break;
            case "map": Try(S(2), S(5), F(a[1])); break;
            case "on": Try(Pt.On(a[1], V(3).X, V(3).Y, V(3).Z), Pt.On(a[1], V(6).X, V(6).Y, V(6).Z), F(a[2])); break;
            case "shot": film.Tried = null; film.TriedAt.Clear(); break;
            case "put": film.TriedAt[a[1]] = new CutState(F(a[2]), F(a[3]), F(a[4]), 0, 0, a.Length > 5 ? Enum.Parse<CutPose>(a[5]) : CutPose.Stand, true); break;
            case "go": await Go(new AreaTarget("a place", double.Parse(a[1], CultureInfo.InvariantCulture), double.Parse(a[2], CultureInfo.InvariantCulture), 1)); break;
            case "beside": await Beside(Svc.Quests.Resolve(Svc.Quests.RunningStory(Q)!)!, a[1], "scout"); break;
            case "look": Me!.LookYaw = Mathf.DegToRad(-F(a[1])); break;
            case "say": Chat?.Send(string.Join(' ', a[1..])); break;
            case "occlusion": GetViewport().UseOcclusionCulling = a[1] == "on"; break;
            case "wait": await Seconds(F(a[1])); break;
            case "pic": await Seconds(0.7); Picture(a[1]); break;
            case "who":
                var me = Me!;
                var eye = GetViewport().GetCamera3D()!;
                GD.Print($"{Log} me {me.Global} yaw {Mathf.RadToDeg(-me.LookYaw):F0}, body turned {Mathf.RadToDeg(-me.GlobalRotation.Y):F0}; camera {eye.Name} {eye.GlobalPosition - me.GlobalPosition} looking {-eye.GlobalBasis.Z}; film {film.Scene} {film.Now} {film.At:F1}, its stage {film.StageOver:F2} over the ground");
                foreach (var cast in StoryCast.All)
                    if ((film.On(cast.Id) ?? StoryActors.Instance?.Undirected(cast.Id)) is { } node)
                        GD.Print($"{Log} {cast.Id} {node.GlobalPosition - me.GlobalPosition} from me, {node.GlobalPosition - eye.GlobalPosition} from the camera, seen {node.IsVisibleInTree()}, {Under(node.GlobalPosition)}");
                break;
            default: throw new FormatException("no such order");
        }
    }

    /// <summary>How far a point is over the ground the story asks, and over what a ray down from two metres above it meets.</summary>
    private string Under(Vector3 p)
    {
        var hit = GetViewport().World3D.DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 2, p + Vector3.Down * 20));
        string solid = hit.Count == 0 ? "nothing solid" : $"{p.Y - hit["position"].AsVector3().Y:F2} over {(hit["collider"].AsGodotObject() as Node)?.Name}";
        return $"{(StoryActors.Instance?.Ground(p) is { } y ? p.Y - y : float.NaN):F2} over the ground, {solid}";
    }

    /// <summary>A mission's step, as if everything before it had been played.</summary>
    private async Task Jump(StoryCutscenePlayer film, string id, int step, string? tin)
    {
        film.Tried = null;
        film.TriedAt.Clear();
        film.HeldAt = null;
        Q.Active.Clear();
        Q.Done.Clear();
        foreach (var m in StoryCatalog.Main.Missions)
        {
            if (m.Id == id) break;
            Q.Done[m.Id] = 1;
        }
        Svc.Progress(Local)!.Touch(QuestsProgress.Section);
        await Seconds(0.6);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Svc.Quests.Start(Q, id, now, given: true) is { } why) GD.Print($"{Log} {id}: {why}");
        var state = Q.Active[id];
        state.Step = state.Checkpoint = step;
        if (tin != null) (state.Set ??= new())[StoryPrologue.Tin] = tin;
        film.HeldAt = 0.05;
        Svc.Progress(Local)!.Touch(QuestsProgress.Section);
        if (Svc.Quests.Resolve(id)!.Steps[step] is not CutsceneStep cut)
        {
            film.HeldAt = null;
            return;
        }
        await Until(() => film.Scene == cut.Cutscene && film.Now == StoryCutscenePlayer.Phase.Playing, 60);
        if (Windowed) await Settled();
    }
}
