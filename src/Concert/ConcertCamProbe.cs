using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertcamcheck</c> (#885), offline on the real tiles (<c>--chunks &lt;main&gt;/terrain_chunks --at
/// 2498751,1114890 --concert 13 --time 22</c>): the camera crew's controls through the input map, as a
/// keyboard, a pad or VR's pad would send them. Takes the pit dolly (camera 2): pushing right runs it
/// along its rails, zooming tightens its lens; takes the wire cam (camera 4, the dolly is freed): up
/// climbs it under its cables; Esc leaves it. Before that, the kit (#2059): the tracks' rails on the floor
/// or their trestle, the dollies on them under the lens, upright and following it, the wire cam's cables
/// from the roof's corners to it; and the pit dolly and side track see the artist over the deck's edge
/// and the crowd's heads from anywhere on their tracks; the artist POV rides the lead's head, the cameras on the
/// artist follow them. Windowed, saves the viewfinder, the kit from beside
/// each rig and each camera's view (<c>test_output/concert/crew_*.png</c>, <c>kit_*</c>, <c>view_*</c>).
/// </summary>
public partial class ConcertCamProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertcamcheck");

    private readonly Func<FootPlayer?> _local;
    private readonly Func<ChatManager?> _chat;
    private int _failed;

    public ConcertCamProbe(Func<FootPlayer?> local, Func<ChatManager?> chat)
    {
        _local = local;
        _chat = chat;
        Name = "ConcertCamProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concertcam] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private async Task Hold(string action, double seconds)
    {
        Input.ActionPress(action);
        await Wait(seconds);
        Input.ActionRelease(action);
        await Wait(0.1);
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        ConcertRig? rig = null;
        for (int i = 0; i < 600 && rig == null; i++)
        {
            rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (rig == null) { Finish("no concert"); return; }
        await Wait(3.0);
        Shot("crew_kit.png");
        var cams = rig.Cameras;
        if (CmdArgs.Has("--concertcamshots")) { await Pictures(cams); Finish(null); return; }
        string tag = $"{rig.Event.Stadium.Name.Split(' ', ',')[^1]}_{rig.Event.Seed}_{rig.Event.Layout}";
        GD.Print($"[concertcam] seed {rig.Event.Seed}: {rig.Event.Layout} at {rig.Event.Stadium.Name}, deck {rig.Event.DeckHeight:F2} m");
        await KitShots(cams, tag);
        await Kit(cams);
        Sight(rig, 1);
        Sight(rig, 2);
        await Pov(cams);
        await Views(cams, tag);
        Continuity(cams);

        _chat()?.Send("/concert camera take 2");
        await Wait(0.8);
        var dolly = cams.Rigs[1];
        Check(cams.Operating == 1 && dolly.Operator != 0, $"camera 2 ({dolly.Name}) taken");
        // from the middle of the track, both ends free
        dolly.S = 0.5f;
        float s0 = dolly.S, f0 = dolly.Fov;
        await Hold(PlayerInput.MoveRight, 1.5);
        await Hold(PlayerInput.MoveLeft, 0.1);
        Check(MathF.Abs(dolly.S - s0) > 0.05f, $"the stick runs it along its rails ({s0:F2} -> {dolly.S:F2})");
        await Hold(PlayerInput.CamZoomIn, 1.0);
        Check(dolly.Fov < f0 - 5f, $"zoom tightens its lens ({f0:F0}° -> {dolly.Fov:F0}°)");
        Shot("crew_dolly_viewfinder.png");

        _chat()?.Send("/concert camera take 4");
        await Wait(0.8);
        var wire = cams.Rigs[3];
        Check(cams.Operating == 3 && wire.Operator != 0 && dolly.Operator == 0, $"camera 4 ({wire.Name}) taken, the dolly freed");
        float y0 = wire.P.Y;
        await Hold(PlayerInput.FlyUp, 1.2);
        Check(wire.P.Y > y0 + 1f && wire.P.Y <= wire.BoxMax.Y + 0.01f, $"up climbs it under its cables ({y0:F1} -> {wire.P.Y:F1} m)");
        await Hold(PlayerInput.MoveForward, 1.5);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Cables(cams, cams.Anchors());
        Shot("crew_wire_viewfinder.png");

        Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = true });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = false });
        await Wait(0.8);
        Check(cams.Operating == -1 && wire.Operator == 0, $"Esc leaves the camera");
        Finish(null);
    }

    /// <summary>The pit dolly's, the side track's and the wire cam's kit from a free eye beside each (<c>kit_*.png</c>), at both ends of a track.</summary>
    private async Task KitShots(ConcertCameras cams, string tag)
    {
        var before = GetViewport().GetCamera3D();
        var eye = new Camera3D { Name = "ProbeEye", Far = 3000f, Fov = 55f };
        cams.AddChild(eye);
        eye.MakeCurrent();
        async Task From(Vector3 from, Vector3 at, string file)
        {
            eye.Transform = new Transform3D(Basis.Identity, from).LookingAt(at, Vector3.Up);
            for (int f = 0; f < 3; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Shot(file);
        }
        foreach (int i in new[] { 1, 2 })
        {
            var r = cams.Rigs[i];
            var t = ((r.B - r.A) with { Y = 0 }).Normalized();
            var n = new Vector3(t.Z, 0, -t.X);
            if (n.Dot((r.Position - r.Target(0)) with { Y = 0 }) < 0) n = -n;
            // the rig runs on its own; let it, and shoot where it is
            await From(r.Position + n * 4.5f + Vector3.Up * 2.5f - t * 2f, r.Position + Vector3.Down * 1.2f, $"kit_{tag}_cam{i + 1}.png");
        }
        var w = cams.Rigs[3];
        await From(w.Position + new Vector3(7f, -2.5f, 7f), w.Position, $"kit_{tag}_cam4_close.png");
        eye.Fov = 85f;
        var wide = new Vector3(-w.Position.X * 0.5f + 25f, 0, -w.Position.Z * 0.5f);
        await From(wide + Vector3.Up * (Floor(cams, wide) + 6f), w.Position + Vector3.Up * 4f, $"kit_{tag}_cam4_wide.png");
        before?.MakeCurrent();
        eye.QueueFree();
    }

    private static float Floor(ConcertCameras cams, Vector3 p) => cams.Floor?.Invoke(new Vector2(p.X, p.Z)) ?? 0f;

    /// <summary>
    /// The kit is where its rig is (#2059): a track's rails on the floor or on their trestle standing on it, running
    /// end to end at the rails' top; the dolly on them under the lens, upright and along the track, following it;
    /// the wire cam's four cables from the roof's corners to the camera, in its box under them.
    /// </summary>
    private async Task Kit(ConcertCameras cams)
    {
        float drop = CameraRig.Dolly + CameraRig.Carriage;
        foreach (int i in new[] { 1, 2 })
        {
            var r = cams.Rigs[i];
            float gap = r.A.Y - drop - r.Rise - Floor(cams, r.A);
            Check(MathF.Abs(gap) < 0.02f, $"{r.Name}: its rails' feet on the floor ({gap:F2} m off; rails {r.A.Y - drop - Floor(cams, r.A):F2} m up on a {r.Rise:F2} m trestle)");
            var rail = cams.GetNode<Node3D>($"Cam{i + 1}Rail0").Transform;
            Vector3 e0 = rail * new Vector3(0, 0.03f, -0.5f), e1 = rail * new Vector3(0, 0.03f, 0.5f);
            Vector3 ra = r.A - Vector3.Up * drop, rb = r.B - Vector3.Up * drop;
            float End(Vector3 e) => MathF.Min(e.DistanceTo(ra), e.DistanceTo(rb));
            Check(End(e0) < 0.4f && End(e1) < 0.4f && e0.DistanceTo(e1) > ra.DistanceTo(rb) - 0.1f,
                $"{r.Name}: a rail runs end to end under the lens ({End(e0):F2}, {End(e1):F2} m from the track's ends)");
            var dolly = cams.GetNode<Node3D>($"Cam{i + 1}Dolly");
            var along = ((r.B - r.A) with { Y = 0 }).Normalized();
            // how far it got from where it was at any look, not at the last one alone: at an end of its track it turns back,
            // and two looks either side of the turn read the same place (#2597)
            float s0 = r.S, ran = 0f;
            for (int k = 0; k < 2; k++)
            {
                var t = dolly.Transform;
                Check(t.Origin.DistanceTo(r.Position) < 0.15f && t.Basis.Y.Dot(Vector3.Up) > 0.999f && MathF.Abs(t.Basis.Z.Dot(along)) > 0.999f,
                    $"{r.Name}: the dolly under the lens at {r.S:F2}, upright, along its rails ({t.Origin.DistanceTo(r.Position):F2} m)");
                await Wait(1.5);
                ran = MathF.Max(ran, MathF.Abs(r.S - s0));
            }
            Check(ran > 0.005f, $"{r.Name}: it ran along on its own ({s0:F3} -> {r.S:F3})");
        }
        var w = cams.Rigs[3];
        var anchors = cams.Anchors();
        Check(w.P.X >= w.BoxMin.X - 0.01f && w.P.X <= w.BoxMax.X + 0.01f && w.P.Z >= w.BoxMin.Z - 0.01f && w.P.Z <= w.BoxMax.Z + 0.01f && w.BoxMax.Y < anchors[0].Y - 3f,
            $"{w.Name}: in its box ({w.BoxMin} .. {w.BoxMax}), under its anchors ({anchors[0].Y:F1} m)");
        Cables(cams, anchors);
    }

    /// <summary>
    /// The artist POV rides the lead artist's head (#2059): over three seconds it stays within 0.5 m of the posed head
    /// and moves and turns with it; the cameras on the artist aim at the lead's live (smoothed) place, near their head.
    /// </summary>
    private async Task Pov(ConcertCameras cams)
    {
        var pov = cams.Rigs[10];
        var lead = cams.Performers?.Lead;
        Check(pov.Kind == RigKind.Head && lead is { HasHead: true }, $"{pov.Name} is a head-cam on a posed lead artist");
        if (lead is not { HasHead: true }) return;
        Vector3 Head() => cams.GlobalTransform.AffineInverse() * (lead.GlobalTransform * lead.HeadPose.Origin);
        Vector3 p0 = pov.Position, f0 = pov.Basis.Z, a0 = cams.ArtistAt ?? Vector3.Zero;
        float far = 0f, moved = 0f, turned = 0f, aimed = 0f, artistMoved = 0f, missed = 0f;
        for (int k = 0; k < 12; k++)
        {
            await Wait(0.25);
            var head = Head();
            far = MathF.Max(far, pov.Position.DistanceTo(head));
            moved = MathF.Max(moved, pov.Position.DistanceTo(p0));
            turned = MathF.Max(turned, pov.Basis.Z.Normalized().AngleTo(f0.Normalized()));
            var at = cams.ArtistAt ?? Vector3.Zero;
            artistMoved = MathF.Max(artistMoved, at.DistanceTo(a0));
            aimed = MathF.Max(aimed, cams.Rigs[0].Target(0).DistanceTo(at));
            missed = MathF.Max(missed, at.DistanceTo(head));
        }
        Check(far < 0.5f && moved > 0.02f && turned > 0.01f,
            $"{pov.Name}: at the lead's head ({far:F2} m at worst), moving ({moved:F2} m) and turning ({Mathf.RadToDeg(turned):F1}°) with it");
        Check(aimed < 0.01f && missed < 0.6f && artistMoved > 0.005f,
            $"the cameras on the artist aim at the lead's live place ({aimed:F3} m off it, {missed:F2} m from the head, moving {artistMoved:F3} m)");
    }

    private void Cables(ConcertCameras cams, Vector3[] anchors)
    {
        var w = cams.Rigs[3];
        float worst = 0f;
        for (int c = 0; c < 4; c++)
        {
            var t = cams.GetNode<Node3D>($"Cam4Cable{c}").Transform;
            Vector3 e0 = t * new Vector3(0, 0, -0.5f), e1 = t * new Vector3(0, 0, 0.5f);
            float a = MathF.Min(e0.DistanceTo(anchors[c]), e1.DistanceTo(anchors[c])), p = MathF.Min(e0.DistanceTo(w.Position), e1.DistanceTo(w.Position));
            worst = MathF.Max(worst, MathF.Max(a, p));
        }
        Check(worst < 0.3f, $"{w.Name}: its four cables run from the roof's corners to the camera at {w.Position} ({worst:F2} m off at worst)");
    }

    /// <summary>
    /// A track camera sees the artist (#2059): nothing solid (the deck's edge, the barrier) between its lens and the
    /// artist's hips, and over the crowd (past the barrier) the line stays 2.1 m over the floor, over their heads.
    /// </summary>
    private void Sight(ConcertRig rig, int cam)
    {
        var cams = rig.Cameras;
        var plan = rig.Plan!;
        var r = cams.Rigs[cam];
        var g = cams.GlobalTransform;
        var hips = cams.Rigs[1].Target(0) + Vector3.Down * 0.6f;
        var o = plan.StagePoint(0, 0, 0);
        var ahead = (plan.StagePoint(0, 0, 1) - o).Normalized();
        bool round = rig.Event.Layout == StageLayout.Center;
        float hw = rig.Event.Width / 2;
        var right = (plan.StagePoint(1, 0, 0) - o).Normalized();
        // past the barrier: in front of an end stage's, round a round one's square deck
        bool OverCrowd(Vector3 p) => round ? MathF.Max(MathF.Abs((p - o).Dot(right)), MathF.Abs((p - o).Dot(ahead))) > hw + 2.6f : (p - o).Dot(ahead) > 2.6f;
        float s0 = r.S;
        foreach (float s in new[] { 0f, 0.5f, 1f })
        {
            r.S = s;
            var lens = r.Position;
            // the probe's own player may stand on a round stage
            var ray = PhysicsRayQueryParameters3D.Create(g * lens, g * hips);
            if (_local() is { } me) ray.Exclude = new Godot.Collections.Array<Rid> { me.GetRid() };
            var hit = cams.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            float low = float.MaxValue;
            for (int k = 1; k < 40; k++)
            {
                var p = lens.Lerp(hips, k / 40f);
                if (OverCrowd(p)) low = MathF.Min(low, p.Y - Floor(cams, p));
            }
            Check(hit.Count == 0 && low > 2.1f, $"{r.Name} at {s:F1} sees the artist (lens {lens.Y - Floor(cams, lens):F2} m over the floor, {lens.Y - (rig.Event.DeckHeight):F2} m over the deck, the line {(low == float.MaxValue ? "never" : low.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m")} over the crowd at its lowest{(hit.Count > 0 ? ", blocked by " + ((Node)hit["collider"]).Name : "")})");
        }
        r.S = s0;
    }

    /// <summary>Each track camera's and the wire cam's own view (the viewfinder), the tracks at both ends (<c>view_*.png</c>).</summary>
    private async Task Views(ConcertCameras cams, string tag)
    {
        foreach (int i in new[] { 1, 2, 3, 10 })
        {
            _chat()?.Send($"/concert camera take {i + 1}");
            await Wait(0.8);
            var r = cams.Rigs[i];
            foreach (float s in r.Kind == RigKind.Rail ? new[] { 0.1f, 0.9f } : new[] { 0.5f })
            {
                r.S = s;
                if (r.Kind != RigKind.Head) r.AimAt(r.Target(0));
                for (int f = 0; f < 3; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Shot($"view_{tag}_cam{i + 1}_{s * 10:F0}.png");
            }
        }
        _chat()?.Send("/concert camera leave");
        await Wait(0.8);
    }

    /// <summary>
    /// No camera ever teleports (#2597): 240 cuts held on air one after the other, the same camera again and again, cameras taken by another
    /// player, moved and let go, stepped at 60 frames a second; every rig's travel speed, acceleration, pan rate and zoom rate stay within its
    /// limits on every frame. <c>--concertcamold</c> drives the cameras as before (the state is the goal): the check must then fail.
    /// </summary>
    private void Continuity(ConcertCameras cams)
    {
        const float dt = 1f / 60f;
        var rng = new Random(2597);
        float R(float a) => (float)(rng.NextDouble() * 2 - 1) * a;
        int n = cams.Rigs.Count;
        var at = new Vector3[n];
        var vel = new Vector3[n];
        var look = new Vector3[n];   // yaw, pitch, ln fov
        var relayed = new int[n];    // frames for which a relayed operator's quicker limits still apply
        var worst = new float[4];
        var where = new string[4] { "-", "-", "-", "-" };
        RigMotion.Unlimited = CmdArgs.Has("--concertcamold");
        cams.ForcedSnaps = false;
        double t = ClockSync.ServerNow % 86400.0;
        cams.Forced = new Shot(0, ShotKind.Default, 0f);
        void Read(int i, out Vector3 p, out Vector3 l)
        {
            var r = cams.Rigs[i];
            p = r.Position;
            l = new Vector3(r.Yaw, r.Pitch, MathF.Log(r.Fov));
        }
        cams.Step(t += dt);
        for (int i = 0; i < n; i++) Read(i, out at[i], out look[i]);
        int cam = 0, taken = -1, frame = 0, cuts = 0, repeats = 0, takes = 0;
        var kinds = new[] { ShotKind.Default, ShotKind.Face, ShotKind.Bust, ShotKind.Full };
        for (int cut = 0; cut < 240; cut++, cuts++)
        {
            if (cut % 3 == 2) repeats++;
            else cam = rng.Next(n);
            cams.Forced = new Shot(cam, kinds[rng.Next(kinds.Length)], rng.Next(2) == 0 ? -1f : 1f);
            // any technique, also ones the director would not give this camera: the limits hold whatever is asked
            cams.ForcedTechnique = (Technique)rng.Next(Enum.GetValues<Technique>().Length);
            if (cut % 8 == 3) { taken = rng.Next(n); cams.SetOperator(taken, 99); takes++; }
            float[]? hands = null;
            if (taken >= 0)
            {
                var r = cams.Rigs[taken];
                hands = r.Pack();
                hands[0] = Math.Clamp(hands[0] + R(0.6f), r.Kind == RigKind.Jib ? -1f : 0f, 1f);
                hands[1] = Math.Clamp(hands[1] + R(0.5f), 0f, 1f);
                hands[2] += R(8f); hands[4] += R(8f);
                hands[5] += R(2f); hands[6] = R(0.8f); hands[7] = Math.Clamp(hands[7] + R(25f), 5f, 70f);
            }
            int frames = rng.Next(20, 140);
            for (int f = 0; f < frames; f++, frame++)
            {
                if (hands != null && f == 0) cams.SetState(taken, hands);
                cams.Step(t += dt);
                for (int i = 0; i < n; i++)
                {
                    var r = cams.Rigs[i];
                    if (r.Kind == RigKind.Head) continue;
                    if (i == taken) relayed[i] = 240;
                    var lim = relayed[i] > 0 ? RigMotion.Relayed(r.Kind) : RigMotion.Limits(r.Kind, r.Style.Whip, r.Style.Crash);
                    if (relayed[i] > 0) relayed[i]--;
                    Read(i, out var p, out var l);
                    var v = (p - at[i]) / dt;
                    float pan = new Vector2(Mathf.AngleDifference(look[i].X, l.X), l.Y - look[i].Y).Length() / dt;
                    float[] ratios = { v.Length() / lim.Move.Speed, (v - vel[i]).Length() / dt / lim.Move.Accel, pan / lim.Pan.Speed, MathF.Abs(l.Z - look[i].Z) / dt / lim.Zoom.Speed };
                    for (int k = 0; k < 4; k++)
                        if (ratios[k] > worst[k] && frame > 0) { worst[k] = ratios[k]; where[k] = $"{r.Name}, cut {cut} frame {f}, {v} m/s after {vel[i]}{(relayed[i] > 0 ? ", let go" : "")}"; }
                    (at[i], vel[i], look[i]) = (p, v, l);
                }
            }
            if (taken >= 0 && cut % 8 == 6) { cams.SetOperator(taken, 0); taken = -1; }
        }
        if (taken >= 0) cams.SetOperator(taken, 0);
        cams.Forced = null;
        cams.ForcedTechnique = Technique.LockedOn;
        cams.ForcedSnaps = true;
        RigMotion.Unlimited = false;
        GD.Print($"[concertcam] continuity: {cuts} cuts ({repeats} on the same camera again, {takes} taken and let go), {frame} frames at 60 a second");
        // an arc (a jib's, a wire cam round its column) adds the turn's own acceleration to the camera's
        string[] what = { "travel speed", "acceleration", "pan rate", "zoom rate" };
        float[] allowed = { 1.1f, 2f, 1.05f, 1.05f };
        for (int k = 0; k < 4; k++)
            Check(worst[k] <= allowed[k], $"{what[k]} never over {allowed[k]:F2} of the camera's limit on any frame: worst {worst[k]:F2} ({where[k]})");
    }

    /// <summary>
    /// <c>--concertcamshots</c> (windowed): the program's picture of a cut filmed with each of some techniques, and the Steadicam operators
    /// seen from a free eye, into <c>test_output/2597/cameras/</c>.
    /// </summary>
    private async Task Pictures(ConcertCameras cams)
    {
        string dir = ProjectSettings.GlobalizePath("res://test_output/2597/cameras");
        DirAccess.MakeDirRecursiveAbsolute(dir);
        ConcertCameras.ProgramWanted++;
        async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Save(Image image, string name)
        {
            image.SavePng($"{dir}/{name}.png");
            GD.Print($"[concertcam] picture {dir}/{name}.png");
        }
        (int Cam, ShotKind Kind, Technique T)[] wanted =
        {
            (5, ShotKind.Bust, Technique.LockedOn), (5, ShotKind.Bust, Technique.Profile), (5, ShotKind.Bust, Technique.OverShoulder),
            (5, ShotKind.Full, Technique.Silhouette), (11, ShotKind.Full, Technique.LowAngle), (5, ShotKind.Bust, Technique.Dutch),
            (3, ShotKind.Full, Technique.Overhead), (1, ShotKind.Face, Technique.LockedOn), (2, ShotKind.Full, Technique.Push),
            (0, ShotKind.Bust, Technique.Gesture), (9, ShotKind.Default, Technique.Aerial), (7, ShotKind.Default, Technique.Wide),
        };
        foreach (var (cam, kind, technique) in wanted)
        {
            cams.ForcedTechnique = technique;
            cams.Forced = new Shot(cam, kind, 1f);
            await Wait(1.6);
            await Frames(3);
            Save(cams.ProgramTexture.GetImage(), $"{technique.ToString().ToLowerInvariant()}_cam{cam + 1}_{kind.ToString().ToLowerInvariant()}");
        }
        // the operators themselves, from a few steps off each: at work, and waiting low in their corner
        var before = GetViewport().GetCamera3D();
        var eye = new Camera3D { Name = "ProbeEye", Far = 3000f, Fov = 45f };
        cams.AddChild(eye);
        eye.MakeCurrent();
        cams.ForcedTechnique = Technique.LockedOn;
        cams.Forced = new Shot(5, ShotKind.Bust, 1f);
        await Wait(2.0);
        foreach (var (rig, name) in new[] { (5, "working"), (11, "waiting") })
        {
            var r = cams.Rigs[rig];
            var at = r.Position + r.Basis.Z * 0.4f + Vector3.Down * 0.5f;
            var inward = (cams.LeadAt - r.Position) with { Y = 0 };
            inward = inward.Normalized();
            var across = inward.Cross(Vector3.Up);
            foreach (var (from, view) in new[] { (inward * 2.6f + across * 1.2f + Vector3.Up * 0.6f, "side"), (inward * 1.5f - across * 2.2f + Vector3.Up * 0.3f, "front") })
            {
                eye.Transform = new Transform3D(Basis.Identity, at + from + Vector3.Up * 0.4f).LookingAt(at, Vector3.Up);
                await Frames(4);
                Save(GetViewport().GetTexture().GetImage(), $"steadicam_{name}_{view}");
            }
        }
        before?.MakeCurrent();
        eye.QueueFree();
        cams.Forced = null;
        ConcertCameras.ProgramWanted--;
    }

    private void Finish(string? error)
    {
        if (error != null) { GD.Print($"[concertcam] RESULT: FAIL {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concertcam] RESULT: ok" : $"[concertcam] RESULT: FAIL {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[concertcam] screenshot {path}");
    }
}
