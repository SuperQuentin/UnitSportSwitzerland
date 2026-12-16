using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Phone;

/// <summary>
/// The trip through the eye (#2400), watched frame by frame. <c>--phonecheck --tripchecks</c> runs the four cases (suit and no suit, third and
/// first person), what stops a trip (Esc, a jump that fails, a place that never loads, death in each phase) and the eyes that cannot be entered;
/// <c>--tripfilm</c> makes one trip for a clip (<c>--tripto E,N</c>, <c>--tripfrom map</c>).
/// </summary>
public partial class PhoneProbe
{
    /// <summary>What one trip did.</summary>
    private sealed class TripSeen
    {
        public bool Jumped, Ended, Entered, Cancelled;
        public float BlackAtJump = -1f, BlackBefore = -1f, MostBlack, Nearest = 9f;
        public int Clipped, Through, Inside, Blocked, Jerks, Flown;
        public string FirstBad = "";
        public float WorstMove, WorstTurn, WorstZoom;
        public double JumpAt = -1, EndAt = -1;
        public double InSeconds, OutSeconds;
        public readonly List<string> Phases = new();
    }

    private void SetView(FootPlayer me, bool third)
    {
        if (me.ChoseFirstPerson != third) return;
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.CameraToggle, Pressed = down });
    }

    private async Task Wear(FootPlayer me, string suit, long outfit = 0, Avatar.Headwear hat = Avatar.Headwear.None, byte? eyes = null)
    {
        var worn = suit.Length > 0 ? Avatar.Fursuits.Named(suit) : null;
        if (suit.Length > 0) Check(worn != null, $"the suit {suit} exists");
        if (worn != null && eyes is { } shape) worn = new Avatar.Fursuit(worn) { EyeShape = shape };
        string code = worn?.Encode() ?? "";
        GameSettings.Current.FursuitCode = code;
        me.FursuitCode = code;
        me.OutfitBits = outfit;
        me.HeadwearId = (int)hat;
        await Wait(0.8);
    }

    /// <summary>
    /// One trip, every frame of it. <paramref name="each"/> sees the phase and the time 0..1 and may interfere; the lens is checked against the figure's
    /// posed mesh (neither in it nor cutting it with its near plane), against what stands between it and the head, and for jumps between frames.
    /// </summary>
    private async Task<TripSeen> WatchTrip(FootPlayer me, PhoneController phone, GlobalPos to, Action<PhoneController.Trip, float>? each = null, double limit = 60)
    {
        var seen = new TripSeen();
        var from = me.Global;
        Transform3D last = default;
        float lastHalf = 0f, lastBlack = 0f, lastT = 0f;
        var lastPhase = PhoneController.Trip.None;
        ulong start = Time.GetTicksUsec(), before = start;
        Teleporter.Instance?.TeleportTo(to, "probe place");
        for (int frame = 0; ; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            // the frame just drawn, whole: this one's own work has not begun
            ulong now = Time.GetTicksUsec();
            double at = (now - start) / 1e6;
            var (phase, _, t, legSeconds) = phone.TripNow;
            if (phase != lastPhase) { seen.Phases.Add($"{phase} {at:F2}"); }
            if (!seen.Jumped && Math.Abs(me.Global.OffsetTo(from).East) >= 20)
            {
                seen.Jumped = true;
                seen.JumpAt = at;
                seen.BlackAtJump = phone.TripBlack;
                seen.BlackBefore = lastBlack;
            }
            if (phase is PhoneController.Trip.In or PhoneController.Trip.Out) seen.Entered |= me.FlightEnters;
            float black = phone.TripBlack;
            seen.MostBlack = Mathf.Max(seen.MostBlack, black);
            if (me.CameraOrNull is { } cam)
            {
                var pose = cam.GlobalTransform;
                float half = Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
                if (me.PhoneFlightLeg != 0 && black < 1f)
                {
                    seen.Flown++;
                    LookForClips(me, cam, seen, $"{phase} {t:F2}");
                }
                if (frame > 0 && black < 1f && lastBlack < 1f)
                {
                    // in 60ths of a second of the leg's own time (a frame moves it by its length, at most 0.05 s)
                    float step = Mathf.Max(1f, 60f * (phase == lastPhase && legSeconds > 0f ? Mathf.Abs(t - lastT) * legSeconds : Mathf.Min((now - before) / 1e6f, PhoneTrip.MaxStepSeconds)));
                    // a turn is seen by what the lens shows: the same angle is more through a long lens
                    float move = pose.Origin.DistanceTo(last.Origin) / step;
                    float turn = Mathf.RadToDeg(pose.Basis.GetRotationQuaternion().AngleTo(last.Basis.GetRotationQuaternion())) / step;
                    float zoom = Mathf.Abs(Mathf.Log(half / lastHalf)) / step;
                    seen.WorstMove = Mathf.Max(seen.WorstMove, move);
                    seen.WorstTurn = Mathf.Max(seen.WorstTurn, turn);
                    seen.WorstZoom = Mathf.Max(seen.WorstZoom, zoom);
                    if (move > 0.30f || turn > 12f || zoom > 0.30f)
                    {
                        seen.Jerks++;
                        if (seen.FirstBad.Length == 0) seen.FirstBad = $"{phase} {t:F2}: {move * 100f:F0} cm, {turn:F1} deg, zoom {zoom:F2} a 60th";
                    }
                }
                last = pose;
                lastHalf = half;
            }
            lastBlack = black;
            lastT = t;
            before = now;
            lastPhase = phase;
            if (phase == PhoneController.Trip.None && black <= 0f && (frame > 5)) { seen.Ended = true; seen.EndAt = at; break; }
            if (at > limit) break;
            each?.Invoke(phase, t);
        }
        Log($"  phases {string.Join(", ", seen.Phases)}; jump at {seen.JumpAt:F2} s; nearest the figure {seen.Nearest * 100f:F1} cm over {seen.Flown} frames; most a 60th: {seen.WorstMove * 100f:F1} cm, {seen.WorstTurn:F1} deg, zoom {seen.WorstZoom:F3} {seen.FirstBad}");
        return seen;
    }

    private Vector3[] _faces = System.Array.Empty<Vector3>();

    private void LookForClips(FootPlayer me, Camera3D cam, TripSeen seen, string when)
    {
        if (me.DrawnHead is not { } drawn) return;
        var lens = cam.GlobalPosition;
        // a wall or the ground between the head and the lens
        var ray = PhysicsRayQueryParameters3D.Create(drawn.Head, lens, uint.MaxValue, me.SelfExclude);
        var hit = me.Space.IntersectRay(ray);
        if (hit.Count > 0)
        {
            seen.Blocked++;
            if (seen.FirstBad.Length == 0) seen.FirstBad = $"{when}: {((Node)hit["collider"]).Name} between the head and the lens";
        }
        if (lens.DistanceTo(drawn.Head) > 1f || Avatar.SkinnedFigure.MeshOf(drawn.Figure) is not { } mesh) return;
        _faces = mesh.GetFaces();
        var toFigure = drawn.Figure.GlobalTransform.AffineInverse();
        var p = toFigure * lens;
        var view = toFigure.Basis * -cam.GlobalBasis.Z;
        float scale = drawn.Figure.GlobalBasis.Y.Length();
        view = view.Normalized();
        float near = cam.Near / scale, halfDiagonal = Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f) * 2.1f;
        float nearest = float.MaxValue;
        bool clip = false;
        int crossings = 0;
        // inside: an odd number of faces along a ray away from the head
        var away = (p - toFigure * drawn.Head).Normalized();
        for (int i = 0; i + 2 < _faces.Length; i += 3)
        {
            Vector3 a = _faces[i], b = _faces[i + 1], c = _faces[i + 2];
            if ((b - a).Cross(c - a).LengthSquared() < 1e-14f) continue;   // a sliver with no face
            if (Geometry3D.RayIntersectsTriangle(p, away, a, b, c).VariantType != Variant.Type.Nil) crossings++;
            var q = ClosestOnTriangle(p, a, b, c);
            float d = q.DistanceTo(p);
            nearest = Mathf.Min(nearest, d);
            if (d > near * 2f) continue;
            float deep = (q - p).Dot(view);
            if (deep > 0f && deep < near && ((q - p) - view * deep).Length() < near * halfDiagonal) clip = true;
        }
        seen.Nearest = Mathf.Min(seen.Nearest, nearest * scale);
        // a suit's held eye is looked at through its muzzle or ear by a far near plane (PhoneEyeHeld, #2400): that is meant, and counted apart
        if (clip && cam.Near > 0.081f) seen.Through++;
        else if (clip) { seen.Clipped++; if (seen.FirstBad.Length == 0) seen.FirstBad = $"{when}: the near plane ({cam.Near * 100f:F1} cm) cuts the figure at {nearest * scale * 100f:F1} cm"; }
        // two layers (a garment over the skin) cross together: an odd count and a face right there
        if (crossings % 2 == 1 && nearest * scale < 0.02f) { seen.Inside++; if (seen.FirstBad.Length == 0) seen.FirstBad = $"{when}: inside the figure ({crossings} faces ahead)"; }
    }

    private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
        if (d1 <= 0f && d2 <= 0f) return a;
        var bp = p - b;
        float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
        if (d3 >= 0f && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
        if (d6 >= 0f && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        float n = 1f / (va + vb + vc);
        return a + ab * (vb * n) + ac * (vc * n);
    }

    private readonly record struct ViewThen(bool First, float Near, float Fov, Vector3 Off, float Pitch);

    /// <summary>The ordinary view, from the body: what a trip must leave as it was.</summary>
    private static ViewThen ViewNow(FootPlayer me)
    {
        var cam = me.CameraOrNull!;
        return new ViewThen(me.ChoseFirstPerson, cam.Near, cam.Fov, cam.GlobalPosition - me.GlobalPosition, cam.GlobalRotation.X);
    }

    /// <summary>After a trip, however it ended: the game's own camera, the controls the body's, nothing black, the phone away.</summary>
    private async Task CheckNormalView(FootPlayer me, PhoneController phone, string tag, ViewThen then, bool phoneAway = true)
    {
        var now = ViewNow(me);
        float off = now.Off.DistanceTo(then.Off);
        Check(me.PhoneFlightLeg == 0 && Mathf.Abs(now.Near - then.Near) < 1e-4f && Mathf.Abs(now.Fov - then.Fov) < 0.5f && now.First == then.First,
            $"{tag}: the game's own lens again (near {now.Near:F3}, {now.Fov:F1} degrees, first person {now.First})");
        if (phoneAway)
        {
            var pose = me.CameraOrNull!.GlobalTransform;
            await Wait(0.7);
            var later = me.CameraOrNull!.GlobalTransform;
            float moved = pose.Origin.DistanceTo(later.Origin), turned = Mathf.RadToDeg(pose.Basis.GetRotationQuaternion().AngleTo(later.Basis.GetRotationQuaternion()));
            Check(moved < 0.06f && turned < 1f, $"{tag}: it ended on the ordinary view, which stays ({moved * 100f:F1} cm, {turned:F2} deg after it; {off * 100f:F0} cm from the view before the trip)");
            Check(!phone.IsOut && me.PhoneState == FootPlayer.PhonePocketState && me.PhoneModel is not { Visible: true }, $"{tag}: the phone is away");
        }
        Check(!phone.TripRunning && phone.TripBlack <= 0f && !UiFocus.TextEntryActive && MouseCapture.Mode == (Platform.IsTouch ? MouseCapture.Mode : Input.MouseModeEnum.Captured),
            $"{tag}: nothing black, the keys and the mouse are the body's (black {phone.TripBlack:F2}, keys held {UiFocus.TextEntryActive}, mouse {MouseCapture.Mode})");
        var here = me.GlobalPosition;
        // the action, not a key event: the game lets go of a key the system does not hold after a long frame
        Input.ActionPress(PlayerInput.MoveForward);
        await Wait(1.5);
        Input.ActionRelease(PlayerInput.MoveForward);
        await Wait(0.4);
        Check(me.GlobalPosition.DistanceTo(here) > 1f, $"{tag}: and W walks ({me.GlobalPosition.DistanceTo(here):F1} m)");
    }

    private async Task OpenFor(FootPlayer me, PhoneController phone, PhoneScreens.Page page = PhoneScreens.Page.Home)
    {
        if (!phone.IsOut) await Press(PlayerInput.Phone, 0.9);
        phone.Open(page);
        for (int i = 0; i < 40 && me.PhoneInEyes && page == PhoneScreens.Page.Home && !me.PhoneEyeHeldNow; i++) await Wait(0.1);
        await Wait(1.0);
    }

    private int _tripSide = 1;

    /// <summary>The next place: a few hundred metres off, there and back.</summary>
    private GlobalPos NextPlace(FootPlayer me) => me.Global.Moved(300 * (_tripSide = -_tripSide), 40 * _tripSide);

    private async Task WholeTrip(FootPlayer me, PhoneController phone, string tag, bool third, bool enters, PhoneScreens.Page page = PhoneScreens.Page.Home)
    {
        Log($"--- {tag}");
        SetView(me, third);
        await Wait(1.2);
        var then = ViewNow(me);
        Check(then.First == !third, $"{tag}: {(third ? "third" : "first")} person");
        await OpenFor(me, phone, page);
        bool held = me.PhoneEyeHeldNow;
        var ways = new HashSet<string>();
        float shutOut = 0f;
        var seen = await WatchTrip(me, phone, NextPlace(me), (phase, t) =>
        {
            if (t > 0f && (phase is PhoneController.Trip.In or PhoneController.Trip.Out)) ways.Add($"{phase} {phone.TripNow.Way}");
            if (phase == PhoneController.Trip.Out) shutOut = Mathf.Max(shutOut, phone.TripBlack);
        });
        string want = $"In {(held || third ? PhoneTrip.Way.Lens : PhoneTrip.Way.Lids)}, Out {(third ? PhoneTrip.Way.Lens : PhoneTrip.Way.Lids)}";
        Check(string.Join(", ", ways) == want, $"{tag}: goes {want} ({string.Join(", ", ways)}; from a suit's eye {held})");
        Check(seen.Jumped && seen.BlackAtJump >= 1f && seen.BlackBefore >= 1f, $"{tag}: the jump is in the full black, a frame of it drawn before ({seen.BlackBefore:F2}, {seen.BlackAtJump:F2})");
        Check(seen.Ended, $"{tag}: the trip ends ({seen.EndAt:F1} s)");
        if (third || held)
        {
            Check(seen.Flown > 10 && seen.Entered == enters, $"{tag}: the lens flies, {(enters ? "into" : "up to")} the eye");
            Check(seen.Clipped == 0 && seen.Inside == 0, $"{tag}: never in the head nor cutting it before the black ({seen.Inside} inside, {seen.Clipped} cut of {seen.Flown}; a suit's muzzle or ear looked through in {seen.Through})");
            Check(seen.Blocked == 0, $"{tag}: nothing of the world between the lens and the head ({seen.Blocked})");
        }
        Check(seen.Jerks == 0, $"{tag}: one continuous move outside the black ({seen.Jerks} jumps; {seen.FirstBad})");
        await CheckNormalView(me, phone, tag, then);
    }

    private async Task TripChecks(FootPlayer me, PhoneController phone)
    {
        if (Rendered) GetWindow().Size = new Vector2I(1280, 720);
        // the wardrobe publishes the hat and the outfit four times a second: the probe dresses the figure itself here
        foreach (var node in GetTree().Root.FindChildren("*", "Node", true, false))
            if (node is Occasions.OccasionHats wardrobe) wardrobe.ProcessMode = ProcessModeEnum.Disabled;
        string only = CmdArgs.Value("--tripchecks", 1, true) ?? "";
        bool Runs(string part) => only.Length == 0 || only == part;
        if (Runs("cases"))
        {
            await Wear(me, "");
            Check(me.FursuitCode == "" && !me.PhoneInEyes, "no suit: there really is none");
            await WholeTrip(me, phone, "no suit, third person", true, true);
            await WholeTrip(me, phone, "no suit, third person, from the map", true, true, PhoneScreens.Page.Map);
            await WholeTrip(me, phone, "no suit, first person", false, true);
            await Wear(me, "Kemono fox");
            Check(me.PhoneInEyes, "a suit with big eyes (KemonoRound)");
            await WholeTrip(me, phone, "suit, third person", true, true);
            await WholeTrip(me, phone, "suit, third person, from the map", true, true, PhoneScreens.Page.Map);
            await WholeTrip(me, phone, "suit, first person", false, true);
        }
        if (Runs("walls"))
            foreach (string suit in new[] { "", "Kemono fox" })
            {
                await Wear(me, suit);
                await Alley(me, phone, suit.Length > 0 ? "suit, into an alley" : "no suit, into an alley");
            }
        if (Runs("stops"))
            foreach (string suit in new[] { "", "Kemono fox" })
            {
                await Wear(me, suit);
                SetView(me, true);
                await Wait(1.0);
                await Stops(me, phone, suit.Length > 0 ? "suit" : "no suit");
            }
        if (Runs("eyes"))
        {
            await Wear(me, "", new Avatar.Outfit(0).With(Avatar.WearSlot.Eyes, 3).Bits);
            await WholeTrip(me, phone, "black shades", true, false);
            await Wear(me, "", 0, Avatar.Headwear.SpaceHelmet);
            await WholeTrip(me, phone, "closed helmet", true, false);
            await Wear(me, "Wolf", eyes: 4);
            Check(!me.PhoneInEyes && me.FursuitCode.Length > 0, "a wolf with the older, small eyes");
            await WholeTrip(me, phone, "small-eyed suit", true, false);
            await Wear(me, "Toonie dog");
            Check(me.PhoneInEyes, "a suit with big eyes (ToonPie)");
            await WholeTrip(me, phone, "toon suit", true, true);
        }
    }

    /// <summary>The new place is a blind alley 1.5 m wide, its end 1.2 m behind the player and a roof over it: the lens comes out and round without leaving it.</summary>
    private async Task Alley(FootPlayer me, PhoneController phone, string tag)
    {
        Log($"--- {tag}");
        SetView(me, true);
        await Wait(1.0);
        await OpenFor(me, phone);
        StaticBody3D? walls = null;
        double black = -1;
        var seen = await WatchTrip(me, phone, NextPlace(me), (phase, t) =>
        {
            if (walls != null || phase != PhoneController.Trip.Black) return;
            if (black < 0) black = RealClock.Now;
            if (RealClock.Now - black < 0.5 || !me.IsOnFloor()) return;   // set down, not still falling the last metres
            walls = new StaticBody3D { Name = "Alley", CollisionLayer = 1 };
            var turn = new Basis(Vector3.Up, me.LookYaw);   // the view's back is +Z
            foreach (var (at, size) in new[] { (new Vector3(-0.85f, 1.5f, -1f), new Vector3(0.2f, 3f, 6f)), (new Vector3(0.85f, 1.5f, -1f), new Vector3(0.2f, 3f, 6f)),
                         (new Vector3(0f, 1.5f, 1.3f), new Vector3(2f, 3f, 0.2f)), (new Vector3(0f, 2.5f, -1f), new Vector3(2f, 0.2f, 6f)) })
            {
                walls.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = at });
                if (Rendered) walls.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = new StandardMaterial3D { AlbedoColor = new Color(0.6f, 0.45f, 0.35f) } }, Position = at });
            }
            me.GetParent().AddChild(walls);
            walls.GlobalTransform = new Transform3D(turn, me.GlobalPosition);
        });
        Check(walls != null && seen.Ended && seen.Flown > 10, $"{tag}: flown");
        float arm = me.CameraOrNull!.GlobalPosition.DistanceTo(me.DrawnHead?.Head ?? default);
        Check(arm < 1.6f, $"{tag}: the ordinary camera is in the alley too ({arm:F2} m from the head)");
        Check(seen.Blocked == 0 && seen.Clipped == 0 && seen.Inside == 0, $"{tag}: never through a wall, the roof or the head ({seen.Blocked} behind a wall, {seen.Inside} inside, {seen.Clipped} cut of {seen.Flown}; {seen.FirstBad})");
        Check(seen.Jerks == 0, $"{tag}: and in one continuous move ({seen.Jerks} jumps; {seen.FirstBad})");
        walls?.QueueFree();
        await Wait(0.5);
    }

    private async Task Stops(FootPlayer me, PhoneController phone, string who)
    {
        // Esc half way in
        string tag = $"{who}, Esc at half of In";
        Log($"--- {tag}");
        await OpenFor(me, phone);
        var there = me.Global;
        var held = me.CameraOrNull!.GlobalTransform;
        bool pressed = false;
        float most = 0f;
        var seen = await WatchTrip(me, phone, NextPlace(me), (phase, t) =>
        {
            most = Mathf.Max(most, t);
            if (pressed || phase != PhoneController.Trip.In || t < 0.5f) return;
            pressed = true;
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Escape, PhysicalKeycode = Godot.Key.Escape, Pressed = down });
        });
        Check(pressed && seen.Ended && !seen.Jumped && Math.Abs(there.OffsetTo(me.Global).East) < 2, $"{tag}: no jump (In got to {most:F2})");
        Check(seen.Phases.Any(p => p.StartsWith("Back")) && seen.Jerks == 0, $"{tag}: the lens goes back the way it came ({seen.Jerks} jumps; {seen.FirstBad})");
        float off = me.CameraOrNull!.GlobalPosition.DistanceTo(held.Origin);
        Check(off < 0.05f && phone.IsOut, $"{tag}: to the view of the open phone ({off * 100f:F1} cm)");
        Check(!UiFocus.TextEntryActive, $"{tag}: the keys are the body's again");

        // a jump that fails once it is black: out where it went in
        tag = $"{who}, a refused trip";
        Log($"--- {tag}");
        var then = new ViewThen(false, 0.05f, 0f, default, 0f);
        phone.PutAway();
        for (int i = 0; i < 60 && phone.IsOut; i++) await Wait(0.1);
        await Wait(0.8);
        then = ViewNow(me);
        await OpenFor(me, phone);
        there = me.Global;
        var target = Teleporter.Instance!.ActiveTarget;
        seen = await WatchTrip(me, phone, NextPlace(me), (phase, _) => Teleporter.Instance!.ActiveTarget = () => null);
        Teleporter.Instance!.ActiveTarget = target;
        Check(seen.Ended && !seen.Jumped && seen.MostBlack >= 1f && Math.Abs(there.OffsetTo(me.Global).East) < 2, $"{tag}: black, then out at the old place ({string.Join(", ", seen.Phases)})");
        Check(seen.Phases.Any(p => p.StartsWith("Out")) && seen.Jerks == 0 && phone.TripNote?.StartsWith("Could not") == true, $"{tag}: with its message ({phone.TripNote}; {seen.FirstBad})");
        await CheckNormalView(me, phone, tag, then);

        // a place that never loads
        tag = $"{who}, a place that never lands";
        Log($"--- {tag}");
        await OpenFor(me, phone);
        phone.DeafToArrival = true;
        seen = await WatchTrip(me, phone, NextPlace(me));
        phone.DeafToArrival = false;
        Check(seen.Ended && seen.EndAt < PhoneTrip.HardLimitSeconds + 1 && phone.TripNote?.Contains("loading") == true, $"{tag}: it comes out by itself after {seen.EndAt:F1} s with a message ({phone.TripNote})");
        await CheckNormalView(me, phone, tag, then);

        foreach (var dies in new[] { PhoneController.Trip.In, PhoneController.Trip.Black, PhoneController.Trip.Out })
        {
            tag = $"{who}, death during {dies}";
            Log($"--- {tag}");
            await OpenFor(me, phone);
            bool dead = false;
            double diedAt = 0, clearAt = 0;
            seen = await WatchTrip(me, phone, NextPlace(me), (phase, t) =>
            {
                if (dead || phase != dies || t < 0.4f && dies != PhoneController.Trip.Black) return;
                dead = true;
                diedAt = RealClock.Now;
                me.TakeDamage(1000f);
            });
            clearAt = RealClock.Now;
            Check(dead && seen.Ended && clearAt - diedAt < 1.0, $"{tag}: the black is gone {clearAt - diedAt:F2} s later (health {me.Health:F0})");
            Check(me.PhoneFlightLeg == 0 && !UiFocus.TextEntryActive, $"{tag}: the camera and the keys are the game's");
            // the spawn point's tiles are read by threads, and the trips have led kilometres away: on the wall clock (--fixed-fps)
            while (RealClock.Now - clearAt < 60 && (me.Health <= 0f || !me.IsOnFloor())) await Wait(0.1);
            Check(me.Health > 0f, $"{tag}: up again at the spawn point ({RealClock.Now - clearAt:F0} s)");
            await Wait(2.0);
            await CheckNormalView(me, phone, tag, then);
        }
    }

    /// <summary>One trip to look at, in a clip: the open phone for a moment, the way through, the new place for a moment.</summary>
    private async Task TripFilm(FootPlayer me, PhoneController phone)
    {
        if (CmdArgs.Float("--pyaw") is { } yaw) me.LookYaw = -Mathf.DegToRad(yaw);
        await Wait(2.0);
        Log($"film: {Avatar.Fursuit.Decode(me.FursuitCode)?.ToString() ?? "no suit"}, first person {me.ChoseFirstPerson}");
        await OpenFor(me, phone, CmdArgs.Value("--tripfrom") == "map" ? PhoneScreens.Page.Map : PhoneScreens.Page.Home);
        await Wait(1.0);
        var to = me.Global.Moved(300, 40);
        if (CmdArgs.Value("--tripto")?.Split(',') is [var e, var n]) to = GlobalPos.FromLv95(double.Parse(e, System.Globalization.CultureInfo.InvariantCulture), double.Parse(n, System.Globalization.CultureInfo.InvariantCulture), 0.0);
        await WatchTrip(me, phone, to);
        await Wait(2.0);
    }
}
