using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Birds;

/// <summary>
/// <c>godot --path . -- --cootcheck[,dir] --world fixture --chunks fixture:lake</c> (#3290): a raft of coots off the
/// lake's beach. Looking away leaves them swimming; looking at them sets the dance off (ring on the water, tune);
/// it ends by itself and they rest; a shot, or someone walking up, ends a dance and they all fly. Windowed, with a
/// folder, saves pictures of the phases there. Non-zero exit on any failure.
/// </summary>
public partial class CootProbe : Node
{
    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly BirdLife _birds;
    private readonly string? _shots;
    private bool _ok = true;

    public CootProbe(IWorldGround ground, WorldOrigin origin, BirdLife birds, string? shots)
    {
        _ground = ground;
        _origin = origin;
        _birds = birds;
        _shots = shots;
    }

    public static (bool Requested, string? Shot) ParseArgs() => CmdArgs.FlagWithShot("--cootcheck");

    private void Check(bool condition, string what)
    {
        GD.Print($"[coots] {(condition ? "ok  " : "FAIL")} {what}");
        _ok &= condition;
    }

    private SignalAwaiter Frame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task<bool> Until(Func<bool> done, double seconds)
    {
        for (double t = 0; t < seconds; t += GetProcessDeltaTime())
        {
            if (done()) return true;
            await Frame();
        }
        return done();
    }

    private Task Wait(double seconds) => Until(() => false, seconds);

    /// <summary>
    /// How far <paramref name="birds"/>' water lines are from the drawn water over <paramref name="seconds"/>, at worst,
    /// hops left out; infinite when nothing could be measured.
    /// </summary>
    private async Task<float> OffWater(List<Bird> birds, double seconds)
    {
        float worst = 0f;
        int seen = 0;
        for (double t = 0; t < seconds; t += GetProcessDeltaTime())
        {
            await Frame();
            foreach (var b in birds)
            {
                if (b.State != Bird.Mode.Swimming) continue;
                if (b.Dancing)
                {
                    float age = (float)(Net.ClockSync.SimNow - b.DanceStart);
                    float Hop(float at) => CootDance.Pose(at, b.DanceIndex, b.DanceCount, b.DanceRadius, b.DanceSoloist).Hop;
                    if (Hop(age) > 0.003f || Hop(age - 0.05f) > 0.003f) continue;
                }
                if (!World.WaterField.TryLevelAt(b.Node.GlobalPosition, out float level)) return float.PositiveInfinity;
                worst = Mathf.Max(worst, Mathf.Abs(b.WaterLine - level));
                seen++;
            }
        }
        return seen > 0 ? worst : float.PositiveInfinity;
    }

    /// <summary>Touching the water: the underside this close over it, at most.</summary>
    private const float Touch = 0.02f;

    /// <summary>Each bird's least and greatest height of its underside over the water, sampled each frame until <paramref name="done"/>.</summary>
    private async Task<(float[] Low, float[] High)> Clearance(List<Bird> birds, Func<bool> done)
    {
        var low = new float[birds.Count];
        var high = new float[birds.Count];
        System.Array.Fill(low, float.PositiveInfinity);
        System.Array.Fill(high, float.NegativeInfinity);
        for (double t = 0; t < 10 && !done(); t += GetProcessDeltaTime())
        {
            await Frame();
            for (int i = 0; i < birds.Count; i++)
            {
                if (!World.WaterField.TryLevelAt(birds[i].Node.GlobalPosition, out float level)) continue;
                float over = birds[i].Underside - level;
                low[i] = Mathf.Min(low[i], over);
                high[i] = Mathf.Max(high[i], over);
            }
        }
        return (low, high);
    }

    private List<Bird> Dancers() => _birds.Birds.Where(b => b.Dancing).ToList();

    public override async void _Ready()
    {
        _birds.AutoSpawn = false;
        var (e, n) = SpawnPoint.ParseTarget();
        var start = _origin.ToWorld(e, n, 0);
        Core.GameSettings.Current.ThirdPerson = false;   // the pictures from where the player stands are from its eyes
        var player = new FootPlayer { Name = "CootProbe", Terrain = _ground };
        AddChild(player);
        _ground.AddAnchor(player, collision: true);
        _birds.PlayerOverride = () => player;
        // the lake's beach: the water starts 40 m east of the course's start
        var beach = start + Vector3.Right * 28f;
        var raft = start + Vector3.Right * 52f;
        player.LeaveInterior(beach with { Y = 3000 }, 0f);
        Check(await Until(() => _ground.TryGetHeight(beach, out _) && _ground.TryGetWaterLevel(raft, out _), 30), "the lake is loaded");

        // the yaws that look east (at the raft) and west
        const float east = -Mathf.Pi * 0.5f, west = Mathf.Pi * 0.5f;
        async Task Stand(Vector3 at, float yaw)
        {
            player.LeaveInterior(at with { Y = _birds.Ground(at) + 0.5f }, 0f);
            player.Velocity = Vector3.Zero;
            player.LookYaw = yaw;
            player.LookPitch = -0.1f;
            await Until(() => player.IsOnFloor(), 3);
        }
        foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
        await Stand(beach, west);
        Check(_birds.SpawnRaft(raft, 7), "a raft of 7 coots on the water");
        await Wait(3);
        Check(Dancers().Count == 0, "looking away, they only swim");
        float off = await OffWater(_birds.Birds.ToList(), 1);
        Check(off < 0.02f, $"swimming, their water lines are on the water (off by {off * 100:F1} cm)");
        await Picture(_birds.Birds.Aggregate(Vector3.Zero, (sum, b) => sum + b.Node.GlobalPosition) / _birds.Birds.Count(), "swim");

        player.LookYaw = east;
        Check(await Until(() => Dancers().Count >= CootDance.MinRaft, 3), $"looking at them, they dance ({Dancers().Count})");
        var dancers = Dancers();
        if (dancers.Count > 0)
        {
            var first = dancers[0];
            double began = first.DanceStart;
            float Age() => (float)(Net.ClockSync.SimNow - began);
            Check(dancers.Count == 7 && first.DanceRadius > 0f, $"all seven, in a ring of {first.DanceRadius:F1} m");
            Check(await Until(() => _birds.TunePlaying, 1), "the tune plays");
            float Out(Bird b) => new Vector2(b.Node.GlobalPosition.X - b.DanceCentre.X, b.Node.GlobalPosition.Z - b.DanceCentre.Z).Length();
            var solos = dancers.Where(b => b.DanceIndex == b.DanceSoloist).ToList();
            Check(solos.Count == 1 && dancers.All(b => b.DanceSoloist == first.DanceSoloist), $"one soloist (place {first.DanceSoloist})");
            foreach (var (age, name) in new[] { (9f, "bob"), (24.6f, "wings"), (0f, "solo"), (39.5f, "chase"), (45.3f, "finale") })
            {
                if (name == "solo")
                {
                    if (solos.Count == 1) await Solo(player, solos[0], dancers, Age, Out);
                    continue;
                }
                await Until(() => Age() >= age, 55);
                float worst = dancers.Max(b => Mathf.Abs(Out(b) - b.DanceRadius));
                Check(dancers.All(b => b.Dancing && b.State == Bird.Mode.Swimming) && worst < 0.1f, $"at {age:F0} s all on the ring (off by {worst:F2} m)");
                // the finale is one hop after another: nothing to measure there
                if (name != "finale")
                {
                    off = await OffWater(dancers, 0.6);
                    Check(off < 0.02f, $"and on the water (off by {off * 100:F1} cm)");
                }
                await Picture(first.DanceCentre, name);
                double until = Age() + 1.1;
                var (low, high) = await Clearance(dancers, () => Age() >= until);
                // wings and finale hop: they may leave the water, and every one of them comes down on it again
                Check(low.Max() < Touch, $"{name}: every underside meets the water (highest of the lows {low.Max() * 100:F1} cm)");
                if (name is "bob" or "chase") Check(high.Max() < Touch, $"{name}: and stays on it ({high.Max() * 100:F1} cm at most)");
                if (name == "wings") await FromTheBeach(player, first.DanceCentre);
            }
            Check(await Until(() => Dancers().Count == 0, 10) && Age() is > CootDance.Duration - 0.5f and < CootDance.Duration + 1f, $"the dance ends after {Age():F1} s");
            Check(dancers.All(b => b.State == Bird.Mode.Swimming), "and they swim on");
            await Wait(5);
            Check(Dancers().Count == 0, "still looked at, they rest");
            Check(!_birds.TunePlaying, "the tune has faded out");
        }

        await Gate(player, raft + Vector3.Back * 14f, Stand, east);
        // the player's own zoom on a solo, with a mouse that is never quite still, at 10 and 20 m, in both views
        var second = raft + Vector3.Back * 14f;
        foreach (var (far, thirdPerson, then) in new[] { (10f, true, "keys"), (20f, false, "turn"), (10f, false, "focus"), (20f, true, "turn") })
        {
            foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
            await Stand(beach, east - 0.45f);
            Check(_birds.SpawnRaft(second, 5) && await Until(() => Dancers().Count == 5, 3), $"a raft dances for the zoom ({Dancers().Count})");
            if (Dancers().Count > 0) await Zoom(player, Dancers()[0], Stand, east, far, thirdPerson, then);
        }
        // a shot ends the next raft's dance
        var dancers2 = Dancers();
        _birds.Shoot(player.GlobalPosition + Vector3.Up * 1.6f, Vector3.Up, player);
        Check(dancers2.Count > 0 && dancers2.All(b => !b.Dancing && b.State == Bird.Mode.Flying), "a shot ends it and they all fly");

        // bolder than swimmers, but not to be walked into
        var third = raft + Vector3.Forward * 14f;
        foreach (var b in _birds.Birds.ToList()) { b.Node.QueueFree(); _birds.Remove(b); }
        await Stand(beach, east + 0.45f);
        Check(_birds.SpawnRaft(third, 5) && await Until(() => Dancers().Count == 5, 3), $"a third raft dances ({Dancers().Count})");
        dancers = Dancers();
        await Wait(CootDance.Gather + 1);
        if (dancers.Count > 0)
        {
            var centre = dancers[0].DanceCentre;
            await Stand(centre + Vector3.Left * (dancers[0].DanceRadius + 8f), east);
            await Wait(1);
            Check(dancers.All(b => b.Dancing), "they dance on with someone 8 m off");
            await Stand(centre + Vector3.Left * (dancers[0].DanceRadius + 2f), east);
            Check(await Until(() => dancers.All(b => !b.Dancing && b.State == Bird.Mode.Flying), 2), "walked up to, the whole raft flies");
        }

        await Until(() => !ClipRecorder.Busy, 300);
        GD.Print(_ok ? "[coots] RESULT: ok" : "[coots] RESULT: FAILED");
        if (_ground.HasAnchor(player)) _ground.RemoveAnchor(player);
        GetTree().Quit(_ok ? 0 : 1);
    }

    /// <summary>The solo: the soloist alone in the middle, the others still on the ring; a close-up of each of its four figures.</summary>
    private async Task Solo(FootPlayer player, Bird soloist, List<Bird> dancers, Func<float> age, Func<Bird, float> fromCentre)
    {
        float face = soloist.DanceBaseYaw + CootDance.SoloFace(soloist.DanceCount);
        // close, low and a little to the side of where it looks, inside the ring
        Vector3 Eye(float side) => soloist.DanceCentre + new Vector3(Mathf.Sin(face + side), 0, Mathf.Cos(face + side)) * 0.95f;
        var filming = _shots != null && DisplayServer.GetName() != "headless";
        Camera3D? cam = null;
        var hidden = new List<CanvasLayer>();
        var was = GetViewport().GetCamera3D();
        var water = soloist.DanceCentre;
        void Look(float side)
        {
            if (cam == null) return;
            cam.GlobalPosition = Eye(side) with { Y = water.Y + 0.3f };
            cam.LookAt(water + Vector3.Up * 0.12f);
        }
        if (filming)
        {
            await Until(() => age() >= CootDance.SoloStart - 0.2f, 45);
            cam = new Camera3D { Fov = 33f, Near = 0.02f, Attributes = new CameraAttributesPractical { DofBlurFarEnabled = true, DofBlurFarDistance = 1.5f, DofBlurFarTransition = 1.5f, DofBlurAmount = 0.06f } };
            AddChild(cam);
            water = soloist.DanceCentre;
            if (World.WaterField.TryLevelAt(water, out float level)) water.Y = level;
            Look(0.65f);
            cam.MakeCurrent();
            hidden = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(l => l.Visible).ToList();
            foreach (var l in hidden) l.Visible = false;
            ClipRecorder.Film(GetTree(), "coot-solo");
        }
        foreach (var (at, name, side) in new[] { (30.25f, "shuffle", 0.65f), (32.35f, "pirouette", 0.65f), (33.75f, "run", 0.65f), (35.9f, "bow", 1.25f) })
        {
            var (from, to) = name switch { "shuffle" => (30.1f, 31.4f), "pirouette" => (31.6f, 32.9f), "run" => (33.3f, 34.2f), _ => (35.1f, 35.9f) };
            await Until(() => age() >= from, 45);
            var one = new List<Bird> { soloist };
            var (low, high) = await Clearance(one, () => age() >= at);
            await Frame();   // the birds posed at this age, not at the frame before a hitch
            Check(soloist.Dancing && fromCentre(soloist) < 0.3f && dancers.All(b => b == soloist || Mathf.Abs(fromCentre(b) - b.DanceRadius) < 0.1f),
                $"solo, {name}: the soloist in the middle ({fromCentre(soloist):F2} m), the others on the ring");
            if (cam != null)
            {
                // still pictures may move the camera; the film keeps one view after the last
                Look(side);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Save($"solo_{name}");
                Look(0.65f);
            }
            var (lowAfter, highAfter) = await Clearance(one, () => age() >= to);
            float least = Mathf.Min(low[0], lowAfter[0]), most = Mathf.Max(high[0], highAfter[0]);
            // the run is a patter: its tail meets the water on each step; the others never leave it
            Check(name == "run" ? least < Touch && most < 2f * Touch : most < Touch,
                $"solo, {name}: the underside is on the water ({least * 100:F1} to {most * 100:F1} cm over it)");
        }
        float off = await OffWater(dancers, 0.2);
        Check(off < 0.02f, $"and on the water (off by {off * 100:F1} cm)");
        await Until(() => age() >= CootDance.SoloEnd + 0.3f, 45);
        await Frame();
        Check(dancers.All(b => Mathf.Abs(fromCentre(b) - b.DanceRadius) < 0.1f), "the soloist is back on the ring for the chase");
        if (cam == null) return;
        ClipRecorder.Cut();   // it encodes in the background; waited for before quitting
        foreach (var l in hidden) l.Visible = true;
        was?.MakeCurrent();
        cam.QueueFree();
    }

    private MouseHand _hand = null!;
    private void Shake() => _hand.Shake();

    private async Task Press(Key key)
    {
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
            await Frame();
        }
    }

    /// <summary>
    /// Looking at a raft as one does, from 6 to 44 m, in both views, level or down at the water (pitch -0.35 to 0.1): its
    /// middle is in the zoom's gate. What the real camera arm gives, not a sum.
    /// </summary>
    private async Task Gate(FootPlayer player, Vector3 centre, Func<Vector3, float, Task> stand, float east)
    {
        var cam = player.Camera;
        cam.MakeCurrent();
        if (World.WaterField.TryLevelAt(centre, out float level)) centre.Y = level + 0.08f;
        foreach (bool thirdPerson in new[] { true, false })
        {
            player.ProbeThirdPerson = thirdPerson;
            foreach (float far in new[] { 6f, 10f, 20f, 44f })
            {
                await stand(centre + Vector3.Left * far, east);
                float low = 90f, high = -90f, across = 0f;
                bool framed = true;
                foreach (float pitch in new[] { -0.35f, -0.2f, -0.1f, 0f, 0.1f })
                {
                    player.LookPitch = pitch;
                    await Wait(0.3);
                    var at = cam.GlobalTransform.AffineInverse() * centre;
                    float up = Mathf.RadToDeg(Mathf.Atan2(at.Y, -at.Z));
                    (low, high) = (Mathf.Min(low, up), Mathf.Max(high, up));
                    across = Mathf.Max(across, Mathf.Abs(Mathf.RadToDeg(Mathf.Atan2(at.X, -at.Z))));
                    framed &= SoloZoom.Framed(at.X, at.Y, at.Z);
                }
                Check(framed, $"{far:F0} m, {(thirdPerson ? "third" : "first")} person: looked at normally it is in the gate ({low:F1} to {high:F1} deg up, {across:F1} across)");
            }
        }
    }

    /// <summary>
    /// The player's own view, <paramref name="far"/> metres from a raft's middle, with the mouse captured and never still:
    /// it narrows on the solo and the drawn view stays on the ring. Then <paramref name="then"/>: "keys" (modifiers leave
    /// it, a late key press ends it for good), "turn" (a deliberate turn ends it, calm brings it back) or "focus" (the
    /// mouse let go for a moment, and back).
    /// </summary>
    private async Task Zoom(FootPlayer player, Bird dancer, Func<Vector3, float, Task> stand, float east, float far, bool thirdPerson, string then)
    {
        string run = $"{far:F0} m, {(thirdPerson ? "third" : "first")} person";
        player.ProbeThirdPerson = thirdPerson;
        await stand(dancer.DanceCentre + Vector3.Left * far, east);
        double began = dancer.DanceStart;
        float Age() => (float)(Net.ClockSync.SimNow - began);
        var cam = player.Camera;
        cam.MakeCurrent();
        var soloist = Dancers().First(b => b.DanceIndex == b.DanceSoloist);
        await Until(() => Age() >= CootDance.SoloStart - 1f, 45);
        // the path a person's mouse takes: captured (a test's window keeps the mode and never takes the real pointer)
        if (!MouseCapture.TestWindow) { Check(false, "a test's window, for the captured mouse"); return; }
        var was = (MouseCapture.Disabled, MouseCapture.Mode);
        (MouseCapture.Disabled, MouseCapture.Mode) = (false, Input.MouseModeEnum.Captured);
        Check(Mathf.Abs(cam.Fov - FootPlayer.BaseFov) < 0.05f, $"{run}, before the solo: the player's own view ({cam.Fov:F1} deg)");
        var hidden = new List<CanvasLayer>();
        bool filming = then == "keys" && _shots != null && DisplayServer.GetName() != "headless";
        if (filming)
        {
            hidden = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(l => l.Visible).ToList();
            foreach (var l in hidden) l.Visible = false;
            ClipRecorder.Film(GetTree(), "coot-zoom");
        }
        if (then == "keys") await View("zoom_before");
        var look = new Vector2(player.LookYaw, player.LookPitch);
        var off = cam.GlobalTransform.AffineInverse() * (dancer.DanceCentre + Vector3.Up * 0.08f);
        GD.Print($"[coots] {run}: the ring's middle is {Mathf.RadToDeg(Mathf.Atan2(off.X, -off.Z)):F1} deg across, {Mathf.RadToDeg(Mathf.Atan2(off.Y, -off.Z)):F1} up");
        _hand = new MouseHand(this);
        GetTree().ProcessFrame += Shake;

        float narrow = FootPlayer.BaseFov * SoloZoom.Narrow;
        Check(await Until(() => cam.Fov < narrow + 0.3f, 6), $"{run}: the solo narrows it with the mouse never still ({cam.Fov:F1} deg at {Age():F1} s)");
        float wide = 0f, astray = 0f, moved = 0f;
        await Until(() =>
        {
            wide = Mathf.Max(wide, cam.Fov);
            var view = _birds.DrawnView(cam);
            astray = Mathf.Max(astray, Mathf.RadToDeg((-view.Basis.Z).AngleTo(dancer.DanceCentre + Vector3.Up * 0.08f - view.Origin)));
            moved = Mathf.Max(moved, new Vector2(Mathf.AngleDifference(look.X, player.LookYaw), player.LookPitch - look.Y).Length());
            return Age() >= CootDance.SoloStart + 3.3f;
        }, 8);
        Check(wide < narrow + 0.3f && astray < 1.5f && moved > 0.01f && moved < Mathf.DegToRad(6f),
            $"{run}: held, the drawn view on the ring (off by {astray:F2} deg) while the look moves {Mathf.RadToDeg(moved):F1} deg");
        if (then == "keys") await View("zoom_full");
        if (then == "focus") await View("zoom_full_other");

        if (then == "keys")
        {
            await Press(Key.Shift);
            await Press(Key.Alt);   // a tap frees the cursor (CursorToggle)
            bool freed = CursorToggle.Free;
            await Wait(0.3);
            Check(freed && cam.Fov < narrow + 0.3f, $"{run}: Alt's free cursor leaves it ({cam.Fov:F1} deg)");
            await Press(Key.Alt);
            await Press(Key.Ctrl);
            await Press(Key.Meta);
            await Wait(0.3);
            Check(cam.Fov < narrow + 0.3f, $"{run}: Shift, Alt, Ctrl and Meta leave it ({cam.Fov:F1} deg)");
            await Until(() => Age() >= CootDance.SoloStart + 5.3f, 8);
            await Press(Key.F24);
            Check(await Until(() => cam.Fov > FootPlayer.BaseFov - 1f, 2.5), $"{run}: a key press ends it ({cam.Fov:F1} deg)");
            await Wait(0.3);
            Check(cam.Fov > FootPlayer.BaseFov - 1f, $"{run}: and with under 3 s of solo left it stays so");
        }
        else
        {
            GetTree().ProcessFrame -= Shake;
            if (then == "turn") _hand.Move(new Vector2(110f, 0f));   // 14 degrees
            else MouseCapture.Mode = Input.MouseModeEnum.Visible;
            Check(await Until(() => cam.Fov > narrow + 3f, 1), $"{run}: {(then == "turn" ? "a deliberate turn" : "the mouse let go")} ends it ({cam.Fov:F1} deg)");
            if (then == "focus") MouseCapture.Mode = Input.MouseModeEnum.Captured;
            _hand = new MouseHand(this);   // from where the look is now
            GetTree().ProcessFrame += Shake;
            Check(await Until(() => cam.Fov < 30f, CootDance.SoloEnd - Age()), $"{run}: calm again, it comes back ({cam.Fov:F1} deg at {Age():F1} s)");
        }
        await Until(() => Age() >= CootDance.SoloEnd + 0.1f, 8);
        Check(await Until(() => Mathf.Abs(cam.Fov - FootPlayer.BaseFov) < 0.05f && _birds.SoloTurn == Vector2.Zero, 3) && _birds.DrawnView(cam) == cam.GetCameraTransform(),
            $"{run}: after the solo the view and the direction are the player's own again ({cam.Fov:F1} deg)");
        GetTree().ProcessFrame -= Shake;
        (MouseCapture.Disabled, MouseCapture.Mode) = was;
        if (!filming) return;
        ClipRecorder.Cut();
        foreach (var l in hidden) l.Visible = true;
    }

    /// <summary>Windowed with a folder: what is on screen, no HUD.</summary>
    private async Task View(string name)
    {
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        var layers = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(l => l.Visible).ToList();
        foreach (var l in layers) l.Visible = false;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Save(name);
        foreach (var l in layers) l.Visible = true;
    }

    private void Save(string name)
    {
        var dir = ProjectSettings.GlobalizePath("res://" + _shots);
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"coots_{name}.png"));
    }

    /// <summary>The raft as the player on the beach sees it, about 25 m off: their eye, the game's field of view.</summary>
    private async Task FromTheBeach(FootPlayer player, Vector3 centre)
    {
        player.Visible = false;   // the camera is at its eyes: not inside its own head
        await Picture(centre, "beach", player.GlobalPosition + Vector3.Up * 1.65f, 75f);
        player.Visible = true;
    }

    /// <summary>Windowed with a folder: the raft, no HUD; from a few metres, or from <paramref name="eye"/>.</summary>
    private async Task Picture(Vector3 centre, string name, Vector3? eye = null, float fov = 35f)
    {
        if (_shots == null || DisplayServer.GetName() == "headless") return;
        var was = GetViewport().GetCamera3D();
        var cam = new Camera3D { Fov = fov };
        AddChild(cam);
        cam.GlobalPosition = eye ?? centre + new Vector3(-3.5f, 1.3f, 1f);
        cam.LookAt(centre + Vector3.Up * 0.2f);
        cam.MakeCurrent();
        var layers = GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>().Where(l => l.Visible).ToList();
        foreach (var l in layers) l.Visible = false;
        await Wait(0.15);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Save(name);
        foreach (var l in layers) l.Visible = true;
        was?.MakeCurrent();
        cam.QueueFree();
    }
}

/// <summary>
/// A hand on a mouse, through the game's own input: <see cref="Shake"/> each frame gives a few counts back and forth and
/// a slow sway, never more than about 4 degrees from where it began.
/// </summary>
internal sealed class MouseHand
{
    private readonly Node _node;
    private int _frame;
    private Vector2 _at;

    public MouseHand(Node node) => _node = node;

    public void Shake()
    {
        _frame++;
        var at = new Vector2(24f * Mathf.Sin(_frame * 0.05f) + (_frame % 2 == 0 ? 3f : 0f), 12f * Mathf.Sin(_frame * 0.037f) + (_frame % 4 < 2 ? 2f : 0f));
        Move(at - _at);
        _at = at;
    }

    public void Move(Vector2 by)
    {
        // a parsed event is a window's: a window of another size than the game's scales it, which a hand's counts are not
        by *= _node.GetTree().Root.GetFinalTransform().Scale;
        Input.ParseInputEvent(new InputEventMouseMotion { Relative = by, ScreenRelative = by });
    }
}
