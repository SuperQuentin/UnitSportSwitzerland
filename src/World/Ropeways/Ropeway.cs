using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What carries the rider (#912). swissTLM3D does not tell a gondola from an aerial tramway: both are
/// <see cref="Gondola"/> until OSM says <see cref="CableCar"/> (#915). A <see cref="Carpet"/> is a belt on the snow: no cable, no
/// carriers, no stations (<see cref="LiftCarpet"/>). <b>Append-only</b>.
/// </summary>
public enum RopewayKind : byte { Gondola, Chair, TBar, RopeTow, CableCar, Carpet }

/// <summary>
/// One lift (#912): its way-up cable in LV95 (east, north) with the surveyed cable altitude, from the
/// bottom station to the top, and how it runs: the kind's defaults, then what OSM says of it
/// (<see cref="Apply"/>, #915). Pure, so the joining and the motion are unit-tested.
/// </summary>
public sealed class RopewayLine
{
    public RopewayKind Kind { get; private set; }
    /// <summary>The way-up cable's points in LV95 east (and <see cref="N"/> north, <see cref="Alt"/> altitude): not the map's line (<see cref="Drawn"/>).</summary>
    public double[] E { get; private set; }
    public double[] N { get; private set; }
    public float[] Alt { get; private set; }
    /// <summary>Point <paramref name="i"/> of the way-up cable in LV95 (0 = the bottom station, ^1 = the top).</summary>
    public (double E, double N) Point(Index i) => (E[i], N[i]);
    /// <summary>Distance along the cable, flat, from the bottom station.</summary>
    public float[] Arc { get; private set; }
    public float Length => Arc[^1];
    /// <summary>The bottom station rounded to a metre: the same on every peer, the line's name in play.</summary>
    public long Key { get; }
    /// <summary><see cref="Key"/> folded to an int, never 0: what a rider replicates.</summary>
    public int Id { get; }

    /// <summary>Cable speed between the stations, m/s.</summary>
    public float Speed { get; private set; }
    /// <summary>Between two carriers on a loop, m.</summary>
    public float Spacing { get; private set; }
    /// <summary>The carrier's floor or seat below the cable, m (0 for a drag lift: the rod reaches the snow).</summary>
    public float Hang { get; private set; }
    /// <summary>The return side's (or the second cabin's track's) offset to the left of the way up, m.</summary>
    public float Side => Math.Max(_twinGap, Gauge);
    /// <summary>Between the two cables the map draws of this lift (<see cref="RopewayJoin.MergeTwins"/>), m; 0 when it draws one. Told before <see cref="Apply"/>.</summary>
    public float TwinGap { set { _twinGap = value; Lay(); } }
    private float _twinGap;
    /// <summary>The least the two sides are apart: carriers passing each other clear by over a metre (a chair is 0.6 m a seat wide).</summary>
    private float Gauge => Kind switch
    {
        RopewayKind.Gondola => 4.5f, RopewayKind.CableCar => !Small ? 8f : Island ? 6f : 4.5f, RopewayKind.Chair => Math.Max(4.5f, Seats * 0.6f + 1.5f),
        RopewayKind.TBar => 1.5f, RopewayKind.Carpet => 0f, _ => 1f,
    };
    /// <summary>A cable car boarded from one platform between its two cabins, at both ends: there is no room outside its tracks.</summary>
    public bool Island { get; set; }
    /// <summary>
    /// The one track of a cable car people can reach, at both ends (0: the first cabin's, on the right looking up; 1: the second's), where
    /// there is room neither outside both tracks nor between them. The other cabin runs shut. Null: both are boarded.
    /// </summary>
    public int? Only { get; private set; }
    /// <summary>Seats on a chair, places in a cabin.</summary>
    public int Seats { get; private set; }
    /// <summary>The name OSM gives it, or empty.</summary>
    public string Name { get; private set; } = "";

    /// <summary>A cable car: two cabins shuttling on their own tracks, not a loop of carriers.</summary>
    public bool Shuttle => Kind == RopewayKind.CableCar;
    /// <summary>
    /// A small cable car, the usual one: up to <see cref="SmallSeats"/> people in a cabin 2 m wide and 2.6 m long, its tracks
    /// closer together. By its places where they are known, else as the data worked out (<see cref="RopewayInfo.Small"/>).
    /// </summary>
    public bool Small { get; private set; }
    public const int SmallSeats = 15;
    /// <summary>One rides in it, behind doors.</summary>
    public bool Cabin => Kind is RopewayKind.Gondola or RopewayKind.CableCar;
    /// <summary>Its carriers let go of the cable in the stations and go through them slowly (#3383); fixed grips go through at full speed.</summary>
    public bool Detachable { get; private set; }

    /// <summary>
    /// How fast a detached carrier goes past the platform, m/s: a cabin slow enough to walk into (makers give under 0.3), a
    /// chair at a brisk walk (0.8 to 1.2 by the French regulator).
    /// </summary>
    public float Boarding => Kind == RopewayKind.Gondola ? 0.3f : 1f;
    /// <summary>How far from the end, on either side, it goes that slowly, m.</summary>
    public float Platform => Kind == RopewayKind.Gondola ? RopewayCable.GondolaPlatform : RopewayCable.ChairPlatform;
    /// <summary>What one carrier takes up on the station's rail with its gap, m.</summary>
    public float CarrierRoom => Kind == RopewayKind.Gondola ? CabinRoom(Side / 2) : 2.6f;
    /// <summary>A gondola cabin's half width and half length, m: a bench at either end, longer for more people. (Here and not in the cabin's shape: the map's tools compile this file.)</summary>
    public const float GondolaHalfWidth = 0.95f;
    public float GondolaHalfLength => Math.Clamp(0.55f + 0.05f * Seats, 0.75f, 1.3f);

    /// <summary>
    /// How far behind one another two gondola cabins follow without touching, along a rail that turns with this radius, m: on
    /// the turn their inner corners come together first. With the racks on their ends and a gap.
    /// </summary>
    private float CabinRoom(float radius)
    {
        float half = GondolaHalfLength + 0.25f;
        return MathF.Max(2 * half, 2 * radius * MathF.Atan(half / MathF.Max(0.1f, radius - GondolaHalfWidth)));
    }

    /// <summary>One carrier's round trip (#3383), worked out once for the line as it is.</summary>
    public LiftProfile Profile => _profile ??= new LiftProfile(this);
    private LiftProfile? _profile;

    public RopewayLine(RopewayKind kind, double[] e, double[] n, float[] alt)
    {
        // bottom first
        if (alt[^1] < alt[0])
        {
            Array.Reverse(e); Array.Reverse(n); Array.Reverse(alt);
        }
        _map = (e, n, alt);
        (E, N, Alt, Arc) = (e, n, alt, Along(e, n));
        Key = (long)Math.Round(e[0]) * 10_000_000L + (long)Math.Round(n[0]);
        Id = (int)(Key ^ (Key >> 31)) | 1;
        SetKind(kind);
        Lay();
    }

    private static float[] Along(double[] e, double[] n)
    {
        var arc = new float[e.Length];
        for (int i = 1; i < e.Length; i++) arc[i] = arc[i - 1] + (float)Math.Sqrt((e[i] - e[i - 1]) * (e[i] - e[i - 1]) + (n[i] - n[i - 1]) * (n[i] - n[i - 1]));
        return arc;
    }

    /// <summary>
    /// Lays the way-up cable from the map's points: shorter by so many metres at its ends (<see cref="RopewayInfo.Back0"/>), and half the
    /// track distance to the right. The map draws a lift as one line through the middle of its pylons and station buildings (measured at
    /// 1,470 ends and on aerial pictures, #3383); only where it draws both cables (<see cref="TwinGap"/>) is its line the cable itself.
    /// </summary>
    private void Lay(float bottom = 0, float top = 0)
    {
        var (e, n, alt) = _map;
        (E, N, Alt) = ([.. e], [.. n], [.. alt]);
        Arc = Along(E, N);
        Shorten(bottom, top);
        if (_twinGap <= 0 && !Goods && Side / 2 is > 0 and var by) (E, N) = Beside(E, N, by);
        Arc = Along(E, N);
        (_supports, _profile) = (null, null);
    }

    private readonly (double[] E, double[] N, float[] Alt) _map;

    /// <summary>The map's own point <paramref name="i"/> of this lift in LV95 (0 = the bottom station's, ^1 = the top's): what the data is matched by.</summary>
    public (double E, double N) Drawn(Index i)
    {
        var (e, n, _) = _map;
        return (e[i], n[i]);
    }

    /// <summary>A line as far to the right of another at its corners as between them; what is shorter than 2 m, a scrap at a tile's seam, turns it nowhere.</summary>
    internal static (double[] E, double[] N) Beside(double[] e, double[] n, double right)
    {
        int count = e.Length;
        // to the right of the way from the last point 2 m before one, or on to the first 2 m after it
        (double X, double Y)? Right(int i, int step)
        {
            for (int k = i + step; k >= 0 && k < count; k += step)
            {
                double de = (e[k] - e[i]) * step, dn = (n[k] - n[i]) * step, d = double.Hypot(de, dn);
                if (d >= 2) return (dn / d, -de / d);
            }
            return null;
        }
        var (oe, on) = (new double[count], new double[count]);
        for (int i = 0; i < count; i++)
        {
            var a = Right(i, -1) ?? Right(i, 1) ?? (0, 0);
            var b = Right(i, 1) ?? a;
            double by = right / Math.Max(0.5, 1 + a.X * b.X + a.Y * b.Y);
            (oe[i], on[i]) = (e[i] + (a.X + b.X) * by, n[i] + (a.Y + b.Y) * by);
        }
        return (oe, on);
    }

    private void Shorten(float bottom, float top)
    {
        if (bottom <= 0 && top <= 0 || Length - bottom - top < 30) return;
        var (e, n, alt) = (new List<double>(), new List<double>(), new List<float>());
        void Add(double east, double north, float height)
        {
            e.Add(east);
            n.Add(north);
            alt.Add(height);
        }
        void Cut(float s)
        {
            int i = 1;
            while (i < Arc.Length - 1 && Arc[i] < s) i++;
            float t = (s - Arc[i - 1]) / Math.Max(1e-4f, Arc[i] - Arc[i - 1]);
            Add(E[i - 1] + (E[i] - E[i - 1]) * t, N[i - 1] + (N[i] - N[i - 1]) * t, Alt[i - 1] + (Alt[i] - Alt[i - 1]) * t);
        }
        Cut(bottom);
        for (int i = 0; i < Arc.Length; i++)
            if (Arc[i] > bottom + 0.01f && Arc[i] < Length - top - 0.01f) Add(E[i], N[i], Alt[i]);
        Cut(Length - top);
        (E, N, Alt) = ([.. e], [.. n], [.. alt]);
        Arc = Along(E, N);
    }

    private void SetKind(RopewayKind kind)
    {
        Kind = kind;
        _profile = null;
        _supports = null;
        Detachable = kind is RopewayKind.Gondola or RopewayKind.Chair;
        (Speed, Spacing, Hang, Seats) = kind switch
        {
            RopewayKind.Gondola => (5f, 45f, 3.2f, 8),
            RopewayKind.CableCar => (8f, 0f, 4.5f, 60),
            RopewayKind.Chair => (4.5f, 22f, 2.3f, 4),
            RopewayKind.TBar => (3f, 14f, 0f, 2),
            RopewayKind.Carpet => (LiftCarpet.UsualSpeed, 8f, 0f, 1),
            _ => (2f, 8f, 0f, 1),
        };
    }

    /// <summary>
    /// What OSM says of this lift (#915): its true kind, its speed from the ride's duration (else a
    /// fixed-grip chair is slow), its seats and its name. A return side found by twin joining is kept.
    /// </summary>
    public void Apply(RopewayInfo info)
    {
        SetKind(info.Type switch
        {
            "cable_car" => RopewayKind.CableCar,
            "gondola" or "mixed_lift" => RopewayKind.Gondola,
            "chair_lift" => RopewayKind.Chair,
            "drag_lift" or "t-bar" or "j-bar" or "platter" => RopewayKind.TBar,
            "rope_tow" => RopewayKind.RopeTow,
            "magic_carpet" => RopewayKind.Carpet,
            _ => Kind,
        });
        Lay();
        if (Kind == RopewayKind.Carpet) Speed = LiftCarpet.SpeedOf(Length, info.Minutes);
        else if (info.Minutes > 0) Speed = Math.Clamp(Shuttle ? Cruise(info.Minutes * 60f) : Length / (info.Minutes * 60f), 0.8f, 12f);
        else if (Kind == RopewayKind.Chair && info.Detachable == false) Speed = FixedGripSpeed;
        // unless OSM says, a chair as slow as a fixed grip may go is one (US code: 2.5 m/s with three seats, 3 with one)
        if (Kind == RopewayKind.Chair) (Detachable, _supports) = (info.Detachable ?? Speed > 3f, null);
        if (info.Seats > 0) (Seats, _profile) = (info.Seats, null);
        Small = Shuttle && (info.Seats > 0 ? info.Seats <= SmallSeats : info.Small == true);
        Name = info.Name;
        Access = info.Access;
        _described = true;
        (Capacity, Bubble, Heating) = (info.Capacity ?? 0, info.Bubble == true, info.Heating == true);
        var (footE, footN) = Drawn(0);
        bool same = GlobalPos.HorizontalDistance(info.E0, info.N0, footE, footN) <= GlobalPos.HorizontalDistance(info.E1, info.N1, footE, footN);
        float?[] ground = same ? [info.Ground0, info.Ground1] : [info.Ground1, info.Ground0];
        _closed = same ? [info.Closed0 == true, info.Closed1 == true] : [info.Closed1 == true, info.Closed0 == true];
        _hall = same ? [info.Hall0, info.Hall1] : [info.Hall1, info.Hall0];
        _doors = same ? [info.Doors0, info.Doors1] : [info.Doors1, info.Doors0];
        _ahead = same ? [info.Ahead0 ?? 0, info.Ahead1 ?? 0] : [info.Ahead1 ?? 0, info.Ahead0 ?? 0];
        _room = same ? [info.Room0, info.Room1] : [info.Room1, info.Room0];
        (Island, _profile) = (Shuttle && info.Island == true, null);
        Only = Shuttle && info.Only is 0 or 1 ? same ? info.Only : 1 - info.Only : null;
        _turn = same ? [info.Turn0 ?? 0, info.Turn1 ?? 0] : [info.Turn1 ?? 0, info.Turn0 ?? 0];
        _booth = same ? [info.Booth0 ?? 0, info.Booth1 ?? 0] : [info.Booth1 ?? 0, info.Booth0 ?? 0];
        _long = same ? [info.Long0, info.Long1] : [info.Long1, info.Long0];
        _side = same ? [info.Side0, info.Side1] : [1 - info.Side1, 1 - info.Side0];
        Lay((same ? info.Back0 : info.Back1) ?? 0, (same ? info.Back1 : info.Back0) ?? 0);   // (its seats and kind say how far apart its sides are)
        _mast = Length < 4 * RopewayCable.MastAt ? new float?[2] : same ? [info.Mast0, info.Mast1] : [info.Mast1, info.Mast0];
        for (int end = 0; end < 2; end++)
            if (ground[end] is { } level) StandOn(end == 1, level);
    }

    /// <summary>
    /// The cable's end at the height its carriers need above the ground their platform stands on: the map draws it several metres
    /// higher, at the drive or the roof. The bends within the station come down with it, so that no kink is left there.
    /// </summary>
    private void StandOn(bool top, float ground)
    {
        int end = top ? E.Length - 1 : 0;
        float by = ground + StationCable - Alt[end];
        for (int i = 0; i < E.Length; i++)
            if (i == end || i > 0 && i < E.Length - 1 && Math.Abs(Arc[i] - Arc[end]) < 20) Alt[i] += by;
        _grounded[top ? 1 : 0] = true;
        _supports = null;
    }

    /// <summary>
    /// The cable's height on a mast just out of a station (<see cref="RopewayCable.MastAt"/>), where the lowered cable alone would
    /// bring a carrier too near the ground; null where none is needed.
    /// </summary>
    private float?[] _mast = new float?[2];

    /// <summary>The cable above the ground of a station, m: a chair's riders stand up from its seat, a cabin's floor is a hand above the ground.</summary>
    public float StationCable => Kind switch
    {
        RopewayKind.Chair => Hang + 0.5f,
        RopewayKind.TBar => 4f,
        RopewayKind.RopeTow or RopewayKind.Carpet => 1f,
        _ => Hang + LiftStationPlan.CabinFloor,
    };

    /// <summary>Whether the ground at an end is known, so that the station's height comes from it (else from the cable the map draws).</summary>
    public bool Grounded(bool top) => _grounded[top ? 1 : 0];
    private readonly bool[] _grounded = new bool[2];
    /// <summary>Whether the real station at an end is a closed hall.</summary>
    public bool Closed(bool top) => _closed[top ? 1 : 0];
    private bool[] _closed = new bool[2];
    /// <summary>A closed end's hall, its outer faces in the station's frame, and its doors (<see cref="LiftHall"/>); null, nobody gets in there.</summary>
    public LiftRect? Hall(bool top) => Closed(top) && _hall[top ? 1 : 0] is { Length: 4 } h ? new LiftRect(h[0], h[1], h[2], h[3]) : null;
    private float[]?[] _hall = new float[]?[2];
    public IReadOnlyList<float> Doors(bool top) => _doors[top ? 1 : 0] ?? [];
    private float[]?[] _doors = new float[]?[2];
    /// <summary>How far on from its hall the carriers go through the rest of the building, m (<see cref="RopewayInfo.Ahead0"/>).</summary>
    public float Ahead(bool top) => _ahead[top ? 1 : 0];
    private float[] _ahead = new float[2];
    /// <summary>How far past an end people may stand between the tracks of an <see cref="Island"/>, m; null: far enough.</summary>
    public float? Room(bool top) => _room[top ? 1 : 0];
    private float?[] _room = new float?[2];
    /// <summary>Which place an end's queue has (0 the usual one, <see cref="LiftStationPlan"/>), and its length or the exit's, m; null: as usual.</summary>
    public int Turn(bool top) => _turn[top ? 1 : 0];

    private int[] _booth = [0, 0];
    /// <summary>Which of its places an end's control cabin stands at (<see cref="LiftStationPlan.BoothPlaces"/>).</summary>
    public int Booth(bool top) => _booth[top ? 1 : 0];
    private int[] _turn = new int[2];
    public float? Long(bool top) => _long[top ? 1 : 0];
    private float?[] _long = new float?[2];
    /// <summary>The one track people get on and off at an end (0: on the right looking up the line), null: as usual.</summary>
    public int? Served(bool top) => Shuttle ? Only : Kind == RopewayKind.Gondola ? _side[top ? 1 : 0] : null;
    private int?[] _side = new int?[2];
    /// <summary>Null for everybody's lift; <c>private</c> or <c>disused</c>.</summary>
    public string? Access { get; private set; }
    /// <summary>
    /// A ropeway for goods: carries nobody, so has no carriers and no stations. The map gives a hut's or a farm's one the kind of a
    /// rope tow (<c>Transportseil</c>); one for skiers is in OpenStreetMap.
    /// </summary>
    public bool Goods => Kind == RopewayKind.RopeTow && !_described;
    private bool _described;
    /// <summary>People an hour, 0 when not known; whether its chairs have a bubble, or heated seats.</summary>
    public int Capacity { get; private set; }
    public bool Bubble { get; private set; }
    public bool Heating { get; private set; }

    private const float FixedGripSpeed = 2.3f;

    /// <summary>The full speed of a cable car that takes <paramref name="seconds"/> end to end, getting up to it and braking included.</summary>
    private float Cruise(float seconds)
    {
        double a = LiftProfile.ShuttleAccel, root = (double)seconds * seconds - 4 * Length / a;
        return (float)(root <= 0 ? Math.Sqrt(a * Length) : a * (seconds - Math.Sqrt(root)) / 2);
    }

    /// <summary>
    /// The cable at <paramref name="s"/> m from the bottom (clamped), and its flat direction up the line (unit east, north): level
    /// through the stations, hanging between the map's points (its pylons) in between (#3383).
    /// </summary>
    public (double E, double N, float Alt, float DirE, float DirN) At(float s)
    {
        s = Math.Clamp(s, 0f, Length);
        int i = Array.BinarySearch(Arc, s);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, Arc.Length - 1);
        float seg = Arc[i] - Arc[i - 1];
        float t = seg < 1e-4f ? 0f : (s - Arc[i - 1]) / seg;
        double de = E[i] - E[i - 1], dn = N[i] - N[i - 1];
        float len = (float)GlobalPos.HorizontalDistance(E[i], N[i], E[i - 1], N[i - 1]);
        return (E[i - 1] + de * t, N[i - 1] + dn * t, Height(s),
            len < 1e-4f ? 0f : (float)(de / len), len < 1e-4f ? 1f : (float)(dn / len));
    }

    /// <summary>Whether the line, or its return side, comes this near an LV95 place, m, flat (at most 25 m farther also counts).</summary>
    public bool PassesWithin(double e, double n, double reach)
    {
        const float step = 50;
        reach += Side + step / 2;
        for (float s = 0; s < Length + step; s += step)
        {
            var (le, ln, _, _, _) = At(s);
            if (GlobalPos.HorizontalDistance(le, ln, e, n) < reach) return true;
        }
        return false;
    }

    /// <summary>How far from each end the cable runs level: past the platform, where the carriers keep their height, m.</summary>
    public float Level => Math.Min(Length / 4, Kind switch
    {
        RopewayKind.CableCar => RopewayCable.CableCarLevel, RopewayKind.TBar or RopewayKind.RopeTow or RopewayKind.Carpet => 2f, _ => Platform + RopewayCable.Beyond,
    });

    /// <summary>The supports of the cable: metres from the bottom and altitude, the level stretches' ends among them.</summary>
    public IReadOnlyList<(float S, float Alt)> Supports => _supports ??= FindSupports();
    private (float S, float Alt)[]? _supports;

    private (float, float)[] FindSupports()
    {
        float level = Level;
        var at = new List<(float, float)> { (0, Alt[0]), (level, Alt[0]) };
        if (_mast[0] is { } first) at.Add((RopewayCable.MastAt, first));
        for (int i = 1; i < Alt.Length - 1; i++)
            if (Arc[i] > Clear(0) && Arc[i] < Length - Clear(1) && Arc[i] > at[^1].Item1 + 1) at.Add((Arc[i], Alt[i]));
        if (_mast[1] is { } last) at.Add((Length - RopewayCable.MastAt, last));
        at.Add((Length - level, Alt[^1]));
        at.Add((Length, Alt[^1]));
        return [.. at];

        // no bend of the map's counts within a station's reach: where the ends came down to the ground, as far as a mast stands
        float Clear(int end) => 6 + (_grounded[end] && Length >= 4 * RopewayCable.MastAt && Kind is RopewayKind.Gondola or RopewayKind.Chair or RopewayKind.CableCar ? RopewayCable.MastAt : level);
    }

    private float Height(float s)
    {
        var at = _supports ??= FindSupports();
        int lo = 0, hi = at.Length - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (at[mid].S <= s) lo = mid; else hi = mid - 1;
        }
        var (a, b) = (at[lo], at[lo + 1]);
        float span = b.S - a.S;
        if (span < 1e-3f) return a.Alt;
        float t = (s - a.S) / span, straight = a.Alt + (b.Alt - a.Alt) * t;
        if (lo == 0 || lo == at.Length - 2) return straight;
        return straight - RopewayCable.Sag(span, t);
    }

    /// <summary>Over how far past the platform a station's rail bends to the cable's slope, m.</summary>
    private const float RailBend = RopewayCable.RailBend;

    /// <summary>
    /// How high a carrier's grip is <paramref name="s"/> metres up the line: the cable's height, but level past a station's
    /// platform, where people get on and off, then bending to the cable. A cable car stands at the end and a drag lift's rod
    /// reaches the snow: both keep the cable's.
    /// </summary>
    public float Rail(float s)
    {
        float cable = At(s).Alt;
        if (Kind is not (RopewayKind.Gondola or RopewayKind.Chair)) return cable;
        bool top = s > Length / 2;
        float from = (top ? Length - s : s) - Platform, bend = Math.Min(RailBend, Length / 2 - Platform);
        if (from >= bend || bend <= 0) return cable;
        float t = Math.Max(0, from / bend), end = top ? Alt[^1] : Alt[0];
        return end + (cable - end) * t * t * (3 - 2 * t);
    }
}

/// <summary>Joins the per-tile pieces of the ropeways into whole lines (#912), one line per lift (#915).</summary>
public static class RopewayJoin
{
    /// <summary>One clipped piece: (east, north, altitude) triplets in LV95.</summary>
    public readonly record struct Piece(RopewayKind Kind, double[] Points);

    private static (long, long) Snap(double e, double n) => ((long)Math.Round(e * 2), (long)Math.Round(n * 2));

    /// <summary>
    /// Chains pieces that share an end (to 0.5 m, as a tile seam leaves them) into lines, each once,
    /// bottom station first. Lines shorter than <paramref name="minLength"/> are dropped (a scrap at a
    /// tile corner). Twins, the two cables of one lift that swissTLM3D draws side by side, become one
    /// (<see cref="MergeTwins"/>). <paramref name="info"/>, when given, is applied to each line.
    /// </summary>
    public static List<RopewayLine> Join(IReadOnlyList<Piece> pieces, float minLength = 30f, RopewayInfoIndex? info = null)
    {
        var ends = new Dictionary<(long, long), List<int>>();
        void AddEnd(double e, double n, int piece)
        {
            var k = Snap(e, n);
            if (!ends.TryGetValue(k, out var list)) ends[k] = list = new List<int>();
            list.Add(piece);
        }
        for (int p = 0; p < pieces.Count; p++)
        {
            var pts = pieces[p].Points;
            if (pts.Length < 6) continue;
            AddEnd(pts[0], pts[1], p);
            AddEnd(pts[^3], pts[^2], p);
        }

        var used = new bool[pieces.Count];
        var lines = new List<RopewayLine>();
        // start from an end no other piece shares: the station, not a seam; then any left (a loop)
        for (int pass = 0; pass < 2; pass++)
            for (int p = 0; p < pieces.Count; p++)
            {
                if (used[p] || pieces[p].Points.Length < 6) continue;
                var pts = pieces[p].Points;
                bool startFree = ends[Snap(pts[0], pts[1])].Count == 1, endFree = ends[Snap(pts[^3], pts[^2])].Count == 1;
                if (pass == 0 && !startFree && !endFree) continue;
                var e = new List<double>();
                var n = new List<double>();
                var a = new List<float>();
                int cur = p;
                bool forward = pass == 1 || startFree;
                while (true)
                {
                    used[cur] = true;
                    var q = pieces[cur].Points;
                    int count = q.Length / 3;
                    for (int k = 0; k < count; k++)
                    {
                        int i = forward ? k : count - 1 - k;
                        if (e.Count > 0 && k == 0) continue;   // the shared end, once
                        e.Add(q[i * 3]); n.Add(q[i * 3 + 1]); a.Add((float)q[i * 3 + 2]);
                    }
                    var tail = Snap(e[^1], n[^1]);
                    int next = -1;
                    foreach (int o in ends[tail])
                        if (!used[o] && pieces[o].Kind == pieces[p].Kind) { next = o; break; }
                    if (next < 0) break;
                    var np = pieces[next].Points;
                    forward = Snap(np[0], np[1]) == tail;
                    cur = next;
                }
                var line = new RopewayLine(pieces[p].Kind, e.ToArray(), n.ToArray(), a.ToArray());
                if (line.Length >= minLength) lines.Add(line);
            }
        // which OSM lift each line is: two lines that are two different lifts are never twins
        var matched = new Dictionary<RopewayLine, RopewayInfo?>();
        foreach (var line in lines)
        {
            var ((e0, n0), (e1, n1)) = (line.Drawn(0), line.Drawn(^1));
            matched[line] = info?.Match(e0, n0, e1, n1);
        }
        lines = MergeTwins(lines, sameLift: (a, b) => matched[a] == matched[b]);
        foreach (var line in lines)
            if (matched[line] is { } found) line.Apply(found);
        return lines;
    }

    /// <summary>
    /// Two lines of one kind whose bottom stations and top stations both lie within
    /// <paramref name="reach"/> m of each other are one lift drawn as its two cables: the first is
    /// kept, the gap between them its return side. Unless <paramref name="sameLift"/> says they are
    /// two lifts: OSM names Médran 2 and Médran 4, two gondolas side by side above Verbier.
    /// </summary>
    public static List<RopewayLine> MergeTwins(List<RopewayLine> lines, double reach = 40,
        Func<RopewayLine, RopewayLine, bool>? sameLift = null)
    {
        var dropped = new bool[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            if (dropped[i]) continue;
            for (int j = i + 1; j < lines.Count; j++)
            {
                if (dropped[j] || lines[j].Kind != lines[i].Kind || sameLift?.Invoke(lines[i], lines[j]) == false) continue;
                var a = lines[i];
                var b = lines[j];
                double Apart(Index end)
                {
                    var ((ae, an), (be, bn)) = (a.Drawn(end), b.Drawn(end));
                    return GlobalPos.HorizontalDistance(ae, an, be, bn);
                }
                double bottom = Apart(0);
                double top = Apart(^1);
                if (bottom > reach || top > reach) continue;
                dropped[j] = true;
                a.TwinGap = (float)((bottom + top) / 2);
            }
        }
        var kept = new List<RopewayLine>();
        for (int i = 0; i < lines.Count; i++) if (!dropped[i]) kept.Add(lines[i]);
        return kept;
    }
}
