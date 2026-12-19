using Godot;

namespace UnitSport.Concert;

/// <summary>What carries a broadcast camera, and so how it may move.</summary>
public enum RigKind : byte
{
    /// <summary>On a tripod or a platform: it only pans, tilts and zooms.</summary>
    Fixed,
    /// <summary>A dolly on a track: along the rails, nowhere else.</summary>
    Rail,
    /// <summary>A cable cam on four wires from the roof: anywhere in a box over the pitch.</summary>
    Wire,
    /// <summary>A jib (a crane arm on a base): the arm swings and booms up and down.</summary>
    Jib,
    /// <summary>A Steadicam on stage: walks round the artists.</summary>
    Steadicam,
    /// <summary>A drone: anywhere above and round the stadium.</summary>
    Drone,
    /// <summary>
    /// A head-cam on the lead artist (#2059): it goes where their head goes, facing where it faces
    /// (<see cref="CameraRig.Mount"/>); an operator only looks a little round that way and zooms.
    /// </summary>
    Head,
}

/// <summary>
/// One broadcast camera of a concert (#885): what carries it (<see cref="RigKind"/>), where it may go
/// (a track's two ends, a wire cam's box, a jib's base and arm), and where it is: <see cref="S"/> along a
/// track or a jib's swing, <see cref="Boom"/> a jib's height, <see cref="P"/> a free camera's position,
/// <see cref="Yaw"/>, <see cref="Pitch"/> and <see cref="Fov"/>. Stadium frame. Nobody at it, it moves
/// on its own from the clock (the same on every peer); a player operating it moves it, and its state
/// goes to everyone (<see cref="ConcertService"/>).
/// </summary>
public sealed class CameraRig
{
    public required string Name { get; init; }
    public required RigKind Kind { get; init; }
    /// <summary>A track's ends; a fixed camera's place (A); a jib's base (A); a Steadicam's and a drone's centre (A).</summary>
    public Vector3 A { get; init; }
    public Vector3 B { get; init; }
    /// <summary>A wire cam's box; a jib's arm length (Box.X); a Steadicam's or a drone's radius (Box.X), a drone's height range (Box.Y..Box.Z).</summary>
    public Vector3 BoxMin { get; init; }
    public Vector3 BoxMax { get; init; }
    public float Arm { get; init; }
    /// <summary>Where it looks when nobody aims it.</summary>
    public required Func<double, Vector3> Target { get; init; }
    /// <summary>Nothing of it shows (a head-cam).</summary>
    public bool Hidden { get; init; }
    /// <summary>It films the lead artist (<see cref="Target"/> is where they are): the auto-director may take close shots of the singer with it (#2501).</summary>
    public bool OnArtist { get; init; }
    /// <summary>A crew member works it (#985): how far below the lens their feet are (a jib's: at its base); 0 nobody stands at it.</summary>
    public float Crewed { get; init; }
    /// <summary>
    /// A track's rails' top over the floor under them (#2059): 0 on the floor, a riser's or a trestle's height. The
    /// dolly's deck rides <see cref="Carriage"/> over the rails, its lens <see cref="Dolly"/> over the deck.
    /// </summary>
    public float Rise { get; init; }
    /// <summary>How tall a view (metres at its target) it keeps on its own: its zoom follows the distance; 0 rests at <see cref="FovRest"/>.</summary>
    public float Frame { get; init; }
    /// <summary>
    /// A wire cam's no-fly column (#2059): a round stage's rig in the middle of its box, centre (X, Z) and top (Y),
    /// <see cref="ColumnRadius"/> wide; 0 none (an end stage's box stops in front of it).
    /// </summary>
    public Vector3 Column { get; init; }
    public float ColumnRadius { get; init; }

    /// <summary>
    /// The ground it takes on the pitch (#985), stadium frame, <paramref name="margin"/> round its kit and
    /// its operator: a track's rails and dolly, a jib's whole sweep (±70°, the counterweight behind), a
    /// crewed tripod. Null for what flies, rides wires or works on the deck.
    /// </summary>
    public CrewZone? Footprint(float margin = 1f)
    {
        static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
        switch (Kind)
        {
            case RigKind.Rail:
                return CrewZone.Along(Name, Flat(A), Flat(B), 0.9f + margin, 0.9f + margin);
            case RigKind.Jib:
                var dir = Flat(B).Normalized();
                return CrewZone.Along(Name, Flat(A) - dir * (0.3f * Arm), Flat(A) + dir * Arm, Arm * MathF.Sin(Mathf.DegToRad(70f)) + margin, margin);
            case RigKind.Fixed when Crewed > 0 && !Hidden:
                return CrewZone.Along(Name, Flat(A), Flat(A), 0.9f + margin, 0.9f + margin);
            default:
                return null;
        }
    }

    /// <summary>Its lens: the widest and the tightest field of view, and the one it rests at.</summary>
    public float FovWide { get; init; } = 70f;
    public float FovTight { get; init; } = 8f;
    public float FovRest { get; init; } = 45f;

    /// <summary>
    /// A head-cam's mount, set every frame from the artist's posed head (<see cref="ConcertCameras"/>, smoothed): every
    /// peer poses the artists from the same beat, so every peer computes the same; its look is relative to it.
    /// </summary>
    public Transform3D Mount = Transform3D.Identity;

    /// <summary>
    /// The shot the auto-director has asked of it (#2501, <see cref="ConcertCameras"/>): <see cref="ShotBlend"/> 0..1 how much of it
    /// shows (it eases in before a cut and out after), <see cref="ShotAt"/> the subject, <see cref="ShotView"/> how tall a view to keep
    /// there, m, with no lens tighter than <see cref="ShotMinFov"/>. Zero blend: the rig's own framing, as before.
    /// </summary>
    public float ShotBlend, ShotView;
    public Vector3 ShotAt;
    /// <summary>
    /// A shot on the lead that has taken in somebody else standing in its frame (another artist or a
    /// player on the deck): 0..1 how much the framing films the two of them instead of the lead alone
    /// (<see cref="ConcertCameras"/>, which eases it and moves <see cref="ShotAt"/>/<see cref="ShotView"/>).
    /// </summary>
    public float ShotPair;
    public const float ShotMinFov = 2.4f;
    /// <summary>
    /// Where the shot wants the camera itself (#2501): a track's <see cref="S"/>, a jib's swing and boom, a wire cam's place, so a shot of the singer is
    /// taken from the front; <see cref="ShotMove"/> on while it does, and it eases from the rig's own place by the shot's blend.
    /// </summary>
    public bool ShotMove;
    public float ShotS, ShotBoom;
    public Vector3 ShotP;

    /// <summary>How far an operator may turn a head-cam from the way the head faces: yaw, pitch (radians).</summary>
    public const float HeadYaw = 0.6f, HeadPitch = 0.4f;

    // where it is now
    public float S, Boom = 0.5f;
    public Vector3 P;
    public float Yaw, Pitch, Fov = 45f;
    /// <summary>The player operating it (a peer id; offline 1), 0 when it runs on its own.</summary>
    public long Operator;

    /// <summary>Where the lens is for the current state.</summary>
    public Vector3 Position => Kind switch
    {
        RigKind.Rail => A.Lerp(B, Mathf.Clamp(S, 0f, 1f)),
        RigKind.Jib => JibHead(),
        RigKind.Fixed => A,
        RigKind.Head => Mount.Origin,
        _ => P,
    };

    private Vector3 JibHead()
    {
        // the arm swings round the base (S, -1..1 is ±70°) and booms (0 low, 1 high)
        float swing = S * Mathf.DegToRad(70f), lift = Mathf.Lerp(-0.25f, 0.9f, Boom);
        var dir = new Vector3(MathF.Sin(swing) * MathF.Cos(lift), MathF.Sin(lift), MathF.Cos(swing) * MathF.Cos(lift));
        return A + new Vector3(0, 1.8f, 0) + Turn(dir) * Arm;
    }

    /// <summary>A jib's arm points along B (from its base) at swing 0.</summary>
    private Vector3 Turn(Vector3 d)
    {
        float yaw = Mathf.Atan2(B.X, B.Z);
        return d.Rotated(Vector3.Up, yaw);
    }

    /// <summary>The camera's look, from its yaw and pitch (−Z forward at yaw 0).</summary>
    public Basis Basis => Kind == RigKind.Head ? Mount.Basis * Basis.FromEuler(new Vector3(Pitch, Yaw, 0)) : Basis.FromEuler(new Vector3(Pitch, Yaw, 0));

    /// <summary>Aims it at a point (an unoperated camera follows its target).</summary>
    public void AimAt(Vector3 at)
    {
        var d = at - Position;
        if (d.LengthSquared() < 1e-4f) return;
        Yaw = Mathf.Atan2(-d.X, -d.Z);
        Pitch = Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length());
    }

    /// <summary>Nobody at it: where it goes on its own at a moment, and what it looks at.</summary>
    public void Auto(double t)
    {
        float s(double rate, float ph = 0) => MathF.Sin((float)(t * rate) + ph);
        switch (Kind)
        {
            case RigKind.Rail: S = 0.5f + 0.5f * s(0.12); break;
            case RigKind.Jib: S = 0.8f * s(0.17); Boom = 0.5f + 0.45f * s(0.11, 1f); break;
            case RigKind.Wire when ColumnRadius > 0:
                // round the stage's rig, never through it: an orbit that breathes in and out
                float o = (float)(t * 0.05), far = Math.Max(ColumnRadius, Math.Min(BoxMax.X - Column.X, BoxMax.Z - Column.Z));
                float rad = Mathf.Lerp(ColumnRadius, far, 0.5f + 0.5f * s(0.07));
                P = new Vector3(Column.X + rad * MathF.Cos(o), Mathf.Lerp(BoxMin.Y, BoxMax.Y, 0.5f + 0.4f * s(0.05, 2f)), Column.Z + rad * MathF.Sin(o)).Clamp(BoxMin, BoxMax);
                break;
            case RigKind.Wire:
                P = new Vector3(Mathf.Lerp(BoxMin.X, BoxMax.X, 0.5f + 0.45f * s(0.07)), Mathf.Lerp(BoxMin.Y, BoxMax.Y, 0.5f + 0.4f * s(0.05, 2f)),
                    Mathf.Lerp(BoxMin.Z, BoxMax.Z, 0.5f + 0.45f * s(0.09, 1f)));
                break;
            case RigKind.Steadicam:
                P = A + new Vector3(BoxMax.X * s(0.2), 0, BoxMax.X * 0.8f * s(0.13, 1f));
                break;
            case RigKind.Drone:
                float a = (float)(t * 0.05);
                P = A + new Vector3(BoxMax.X * MathF.Cos(a), Mathf.Lerp(BoxMax.Y, BoxMax.Z, 0.5f + 0.5f * s(0.03)), BoxMax.X * MathF.Sin(a));
                break;
        }
        if (ShotBlend > 0f && ShotMove)
        {
            float m = ShotBlend * ShotBlend * (3f - 2f * ShotBlend);
            switch (Kind)
            {
                case RigKind.Rail: S = Mathf.Lerp(S, ShotS, m); break;
                case RigKind.Jib: S = Mathf.Lerp(S, ShotS, m); Boom = Mathf.Lerp(Boom, ShotBoom, m); break;
                case RigKind.Wire: P = Clear(P.Lerp(ShotP, m)); break;
            }
        }
        if (Kind == RigKind.Head)
        {
            // straight out of the artist's eyes
            Yaw = Pitch = 0f;
            Fov = FovRest;
            return;
        }
        var at = Target(t);
        float fov = Frame > 0 ? Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(Frame / 2f / Math.Max(1f, at.DistanceTo(Position)))), FovTight, FovWide) : FovRest;
        if (ShotBlend > 0f && ShotView > 0f)
        {
            // a shot on the singer or a guest: eased in from the rig's own framing, no lens tighter than the shot's own limit
            float shot = Mathf.Clamp(Mathf.RadToDeg(2f * MathF.Atan(ShotView / 2f / Math.Max(1f, ShotAt.DistanceTo(Position)))), ShotMinFov, FovWide);
            float e = ShotBlend * ShotBlend * (3f - 2f * ShotBlend);
            at = at.Lerp(ShotAt, e);
            fov = Mathf.Lerp(fov, shot, e);
        }
        AimAt(at);
        Fov = fov;
    }

    /// <summary>A wire cam's point pushed out of its no-fly column (<see cref="Column"/>), then kept in its box.</summary>
    private Vector3 Clear(Vector3 p)
    {
        if (ColumnRadius > 0 && p.Y < Column.Y)
        {
            var d = new Vector2(p.X - Column.X, p.Z - Column.Z);
            if (d.LengthSquared() < ColumnRadius * ColumnRadius)
            {
                d = d.LengthSquared() < 1e-4f ? Vector2.Right : d.Normalized();
                p = new Vector3(Column.X + d.X * ColumnRadius, p.Y, Column.Z + d.Y * ColumnRadius);
            }
        }
        return p.Clamp(BoxMin, BoxMax);
    }

    /// <summary>
    /// The operator's hands for a frame: <paramref name="move"/> (x right, y forward, the stick or WASD),
    /// <paramref name="rise"/> (up −1..1), <paramref name="look"/> (yaw, pitch in radians), <paramref name="zoom"/> (in &gt; 0).
    /// Clamped to what the rig allows.
    /// </summary>
    public void Drive(Vector2 move, float rise, Vector2 look, float zoom, float dt)
    {
        if (Kind == RigKind.Head)
        {
            // a look round the way the head faces, and the zoom: the artist carries it
            Yaw = Mathf.Clamp(Yaw - look.X, -HeadYaw, HeadYaw);
            Pitch = Mathf.Clamp(Pitch - look.Y, -HeadPitch, HeadPitch);
            Fov = Mathf.Clamp(Fov * MathF.Exp(-zoom * dt * 1.2f), FovTight, FovWide);
            return;
        }
        Yaw -= look.X;
        Pitch = Mathf.Clamp(Pitch - look.Y, -1.45f, 1.2f);
        Fov = Mathf.Clamp(Fov * MathF.Exp(-zoom * dt * 1.2f), FovTight, FovWide);
        // movement relative to where the camera looks, flat
        var fwd = new Vector3(-MathF.Sin(Yaw), 0, -MathF.Cos(Yaw));
        var right = new Vector3(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        switch (Kind)
        {
            case RigKind.Rail:
                // along the track by the stick's push projected on it
                var track = (B - A) with { Y = 0 };
                float len = Math.Max(1f, track.Length());
                var wish = right * move.X + fwd * move.Y;
                S = Mathf.Clamp(S + wish.Dot(track / len) * 6f * dt / len, 0f, 1f);
                break;
            case RigKind.Jib:
                S = Mathf.Clamp(S + move.X * 0.6f * dt, -1f, 1f);
                Boom = Mathf.Clamp(Boom + (move.Y + rise) * 0.4f * dt, 0f, 1f);
                break;
            case RigKind.Wire:
            case RigKind.Drone:
            case RigKind.Steadicam:
                float speed = Kind == RigKind.Steadicam ? 2.5f : 9f;
                var p = P + (right * move.X + fwd * move.Y) * speed * dt + Vector3.Up * (Kind == RigKind.Steadicam ? 0 : rise * speed * 0.6f * dt);
                P = Kind switch
                {
                    RigKind.Wire => Clear(p),
                    RigKind.Steadicam => A + ((p - A) with { Y = 0 }).LimitLength(BoxMax.X),
                    _ => p with { Y = Mathf.Clamp(p.Y, BoxMax.Y, BoxMax.Z) },
                };
                break;
        }
    }

    /// <summary>The state as the wire carries it: eight floats.</summary>
    public float[] Pack() => new[] { S, Boom, P.X, P.Y, P.Z, Yaw, Pitch, Fov };

    public void Unpack(float[] v)
    {
        if (v.Length < 8) return;
        S = v[0]; Boom = v[1]; P = new Vector3(v[2], v[3], v[4]); Yaw = v[5]; Pitch = v[6]; Fov = v[7];
    }

    /// <summary>The cameras' names, by number (what <see cref="For"/> builds, in its order).</summary>
    public static readonly string[] Names =
    {
        "FOH long lens", "Pit dolly", "Side track", "Wire cam", "Jib", "Steadicam", "Crowd", "Wide FOH", "Wide far stand", "Drone", "Artist POV",
    };

    /// <summary>
    /// A tripod's lens over its platform, a dolly's over the dolly's deck, and the deck over the rails' top (its
    /// wheels; <see cref="ConcertCameras"/> draws them so).
    /// </summary>
    public const float Tripod = 1.35f, Dolly = 1.29f, Carriage = 0.2f;

    /// <summary>
    /// A concert's camera rigs, placed from its stage: the order is the cameras' numbers. <paramref name="floor"/>
    /// is the floor's height at a point of the stadium frame (a stadium's protection floor, an arena's, an open
    /// air's slope; 0 without): the tracks and the jib stand on it, never sunk under it or floating over it (#2059).
    /// </summary>
    /// <remarks>
    /// <paramref name="artistAt"/> is where the lead artist is now (their head, smoothed; null until posed): what the
    /// cameras on the artist aim at, so they follow them; without it, the lead's mark on the deck.
    /// </remarks>
    public static List<CameraRig> For(StagePlan plan, Func<Vector2, float>? floor = null, Func<Vector3?>? artistAt = null)
    {
        floor ??= _ => 0f;
        float Floor(Vector3 p) => floor(new Vector2(p.X, p.Z));
        var e = plan.Event;
        var s = e.Stadium;
        float h = e.DeckHeight, hw = e.Width / 2, d = plan.Round ? 0 : e.Depth;
        Vector3 Sp(float x, float y, float z) => plan.StagePoint(x, y, z);
        var artist = Sp(0, h + 1.5f, plan.Round ? 0 : -d * 0.35f);
        Func<double, Vector3> onArtist = artistAt == null ? _ => artist : _ => artistAt() ?? artist;
        float hu = s.FrontHalfU - 4f, hv = s.FrontHalfV - 4f;
        // the deck's front edge along the stage's axis: a round deck's is half its width out
        float front = plan.Round ? hw : 0f;
        // the platforms' cameras on tripods (#985), their operators behind them
        var across = Sp(1, 0, 0) - Sp(0, 0, 0);
        var lift = new Vector3(0, Tripod, 0);
        var fohDeck = plan.FohCamera;
        // the side track beside the deck, on the floor: an arena's is narrow, its seats come close (#985)
        bool sideways = e.Layout is StageLayout.SideEast or StageLayout.SideWest;
        float track = Math.Min(hw + 6f, (sideways ? s.FrontHalfV : s.FrontHalfU) - 2.2f);
        // and short of the floor's far corners (cut off by the seats) ahead of the deck
        float trackEnd = Math.Min(plan.Round ? 30f : 45f, (plan.Round ? s.FrontHalfV : 2 * (sideways ? s.FrontHalfU : s.FrontHalfV) - 1.5f - d) - 3f - s.FrontCorner);
        // a track between two points of the floor (stage frame), its lens at least `lens` up (stage frame) and
        // `over` over the floor: the rails on the floor, or on a riser or a trestle that tall (#2059)
        CameraRig Track(string name, float x0, float z0, float x1, float z1, float lens, float over, Func<double, Vector3> target, float fov, float frame, bool onArtist = false)
        {
            Vector3 a = Sp(x0, 0, z0), b = Sp(x1, 0, z1);
            float fa = Floor(a), fb = Floor(b), under = (fa + fb) / 2;
            float rise = Math.Max(0f, Math.Max(lens, under + over) - under - Dolly - Carriage);
            float up = rise + Carriage + Dolly;
            return new CameraRig
            {
                Name = name, Kind = RigKind.Rail, A = a + Vector3.Up * (fa + up), B = b + Vector3.Up * (fb + up), Rise = rise,
                Target = target, FovRest = fov, Frame = frame, Crewed = Dolly, OnArtist = onArtist,
            };
        }
        // a thrust's catwalk runs out through the pit: the pit dolly's track keeps to stage left of it
        float pitEnd = e.Layout == StageLayout.Thrust ? -3.2f : hw - 2f;
        // the wire cam's box under the roof's underside (where its cables are anchored), clear of the stage:
        // in front of an end stage's roof, flown PA and screens, round a round stage's rig
        float underside = s.RoofInner - s.RoofThickness, top = Math.Min(26f, underside - 4f), bottom = Math.Min(7f, top - 2f);
        var lo = new Vector3(-hu, bottom, -hv);
        var hi = new Vector3(hu, top, hv);
        if (!plan.Round)
        {
            var stop = Sp(0, 0, front + 6f);
            var ahead = Sp(0, 0, 1) - Sp(0, 0, 0);
            if (MathF.Abs(ahead.X) > MathF.Abs(ahead.Z))
            {
                if (ahead.X > 0) lo.X = Math.Min(Math.Max(lo.X, stop.X), hi.X - 4f);
                else hi.X = Math.Max(Math.Min(hi.X, stop.X), lo.X + 4f);
            }
            else if (ahead.Z > 0) lo.Z = Math.Min(Math.Max(lo.Z, stop.Z), hi.Z - 4f);
            else hi.Z = Math.Max(Math.Min(hi.Z, stop.Z), lo.Z + 4f);
        }
        var centre = Sp(0, 0, 0);
        var list = new List<CameraRig>
        {
            new() { Name = "FOH long lens", Kind = RigKind.Fixed, A = fohDeck + lift - across * 0.7f, Target = onArtist, FovRest = 14f, FovTight = 4f, Crewed = Tripod, OnArtist = true },
            // the pit dolly's lens a metre over the deck: under it, the deck's edge hid the artist, and just over
            // it the floor lights along the edge hid their legs
            Track("Pit dolly", -hw + 2f, front + 1.3f, pitEnd, front + 1.3f, h + 1.1f, 0f, onArtist, 40f, 0f, onArtist: true),
            // the side track on a trestle, its lens over the crowd's heads looking down past them at the artist (on
            // the floor it filmed the backs of heads); its zoom keeps the artist's size from both ends
            // in the round it runs along the deck's side, between its corner towers' lines of sight
            Track("Side track", -track, plan.Round ? 3f - hw : 4f, -track, plan.Round ? hw - 3f : trackEnd, h + 4f, 6.5f, onArtist, 35f, 7f, onArtist: true),
            new()
            {
                Name = "Wire cam", Kind = RigKind.Wire, P = ((lo + hi) / 2) with { Y = Math.Clamp(16f, bottom, top) },
                BoxMin = lo, BoxMax = hi, Target = onArtist, FovRest = 55f, OnArtist = true,
                // a round stage's rig: its corner towers and flown PA (hw + 3.2 out each way) and the canopy over its grid
                Column = plan.Round ? new Vector3(centre.X, e.RoofHeight + 4f, centre.Z) : default, ColumnRadius = plan.Round ? (hw + 4f) * 1.42f : 0f,
            },
            new()
            {
                Name = "Jib", Kind = RigKind.Jib, A = Sp(hw * 0.55f, 0f, front + 7f) + Vector3.Up * Floor(Sp(hw * 0.55f, 0f, front + 7f)),
                B = Sp(0, 0, front - 1f) - Sp(hw * 0.55f, 0f, front + 7f), Arm = 9f, Target = onArtist, FovRest = 42f, Crewed = 1f, OnArtist = true,
            },
            // the steadicam works the deck's front corner, the crowd camera on the other: never between the artist and the crowd
            new() { Name = "Steadicam", Kind = RigKind.Steadicam, A = Sp(hw * 0.72f, h + 1.6f, plan.Round ? hw * 0.6f : -3f), BoxMax = new Vector3(Math.Min(2.5f, hw * 0.25f), 0, 0), Target = onArtist, FovRest = 60f, Crewed = 1.6f, OnArtist = true },
            new() { Name = "Crowd", Kind = RigKind.Fixed, A = Sp(-(hw - 1.2f), h + 2.2f, plan.Round ? hw - 1.2f : -0.8f), Target = _ => Sp(0, 1.5f, 25f), FovRest = 70f },
            new() { Name = "Wide FOH", Kind = RigKind.Fixed, A = fohDeck + lift + across * 0.7f, Target = _ => Sp(0, h + 4f, -d * 0.5f), FovRest = 50f, Crewed = Tripod },
            // on its tower out on the floor; with no room for one, on the front of house platform's middle
            new() { Name = "Wide far stand", Kind = RigKind.Fixed, A = (plan.FarCamera ?? fohDeck) + lift, Target = _ => Sp(0, h + 3f, -d * 0.5f), FovRest = 45f, Crewed = Tripod },
            new()
            {
                Name = "Drone", Kind = RigKind.Drone, A = Vector3.Zero, P = new Vector3(120f, 70f, 0),
                BoxMax = new Vector3(120f, 45f, 110f), Target = _ => new Vector3(0, 5f, 0), FovRest = 55f,
            },
            // the artist's own head-cam: nothing to see of it; it rides the lead's head (Mount), from their mark until posed
            new()
            {
                Name = "Artist POV", Kind = RigKind.Head, A = artist, Mount = new Transform3D(Basis.LookingAt(Sp(0, 0, 1) - Sp(0, 0, 0), Vector3.Up), artist),
                Target = _ => Sp(0, 2f, 30f), FovRest = 75f, Hidden = true,
            },
        };
        foreach (var r in list)
        {
            r.Fov = r.FovRest;
            if (r.Kind == RigKind.Steadicam) r.P = r.A;
            if (r.Kind == RigKind.Wire) r.P = r.Clear(r.P);
        }
        return list;
    }
}
