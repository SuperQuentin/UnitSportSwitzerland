// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, DuetTravelTests).

using System;

namespace UnitSport.Concert;

/// <summary>
/// Where the two of a duet go on the deck (#3058): from station to station in the travelling cells of <see cref="StageDuet"/>, now and
/// then swapping sides (the lead passes in front, the partner behind). Planned once from the song's seed and the floor, so every peer
/// and a late joiner read the same; stations are clear deck, off the front strip, with a straight way between them.
/// </summary>
public sealed class DuetTravel
{
    /// <summary>Each stands this far from the pair's middle, m.</summary>
    public const float Half = StageDuet.Beside / 2f;
    /// <summary>The fastest either walks, m/s: a song, a ballad.</summary>
    public const float Speed = 1.2f, BalladSpeed = 0.7f;
    /// <summary>
    /// The two go round each other only in songs this slow: a lead whose partner stays put has to walk the whole half circle about them
    /// in one cell, so that the two keep the same sides whether or not the partner comes along.
    /// </summary>
    public const float SwapBpm = 95f;
    /// <summary>A leg starts this long into its cell and ends as long before its end, beats.</summary>
    private const double Settle = 0.5;

    private readonly record struct Leg(float Ax, float Az, float Bx, float Bz, float From, float To);

    private readonly Leg[] _legs;

    /// <summary>False where the floor has no room for two to stand: no travel.</summary>
    public bool Fits { get; }
    /// <summary>The furthest a pair goes in one cell, m.</summary>
    public float Reach { get; }

    public DuetTravel(StageDuet duet, StageSong song, StageFloor floor)
    {
        _legs = new Leg[duet.Cells];
        float speed = song.Ballad ? BalladSpeed : Speed;
        // a smoothstep's peak is 1.5 times its mean
        Reach = (float)(speed * (StageDuet.Cell - 2 * Settle) * 60.0 / Math.Max(1f, song.Bpm) / 1.5);
        var rng = new Random(unchecked((int)(song.Seed * 2246822519u + 1)));
        float rim = Math.Max(0f, Math.Min(floor.Rim - 1f, 4f)), side = Math.Max(0f, Math.Min(floor.Width / 2f - 1.5f, 5f));
        float zMax = floor.Round ? rim : floor.Front - Half;
        float zMin = floor.Round ? -rim : Math.Min(zMax, Math.Max(floor.HomeZ - 0.5f, -floor.Depth + 1.5f));
        float xMax = floor.Round ? rim : side;
        float x = floor.HomeX, z = (zMin + zMax) / 2f, turn = 0f;
        Fits = Holds(floor, x, z, turn);
        for (int i = 0; i < 80 && !Fits; i++)
        {
            x = (float)(rng.NextDouble() * 2 - 1) * xMax;
            z = zMin + (float)rng.NextDouble() * (zMax - zMin);
            Fits = Holds(floor, x, z, turn);
        }
        for (int c = 0; c < _legs.Length; c++)
        {
            var leg = new Leg(x, z, x, z, turn, turn);
            if (Fits && duet.Travels(c))
                for (int i = 0; i < 40; i++)
                {
                    float to = rng.Next(10) < 3 && song.Bpm <= SwapBpm ? MathF.PI - turn : turn;
                    float a = (float)(rng.NextDouble() * Math.Tau), far = Math.Min(Reach, 0.8f + (float)rng.NextDouble() * Reach);
                    // going round each other is a walk too
                    if (to != turn) far = Math.Min(far, Reach - MathF.PI * Half);
                    if (far < 0f) continue;
                    var next = new Leg(x, z, Math.Clamp(x + MathF.Cos(a) * far, -xMax, xMax), Math.Clamp(z + MathF.Sin(a) * far, zMin, zMax), turn, to);
                    if (!Open(floor, next)) continue;
                    leg = next;
                    break;
                }
            _legs[c] = leg;
            (x, z, turn) = (leg.Bx, leg.Bz, leg.To);
        }
    }

    private static bool Holds(StageFloor floor, float x, float z, float turn)
    {
        float dx = MathF.Cos(turn) * Half, dz = MathF.Sin(turn) * Half;
        return floor.OnDeck(x + dx, z + dz) && floor.Clear(x + dx, z + dz) && floor.OnDeck(x - dx, z - dz) && floor.Clear(x - dx, z - dz);
    }

    private static bool Open(StageFloor floor, in Leg leg)
    {
        for (int i = 0; i <= 200; i++)
        {
            float q = i / 200f;
            if (!Holds(floor, leg.Ax + (leg.Bx - leg.Ax) * q, leg.Az + (leg.Bz - leg.Az) * q, leg.From + (leg.To - leg.From) * q)) return false;
        }
        return true;
    }

    private Leg LegAt(double beat, out float q)
    {
        double b = Math.Max(0.0, beat);
        long cell = (long)(b / StageDuet.Cell);
        if (cell >= _legs.Length) { q = 1f; return _legs[^1]; }
        double t = Math.Clamp((b - cell * StageDuet.Cell - Settle) / (StageDuet.Cell - 2 * Settle), 0.0, 1.0);
        q = (float)(t * t * (3 - 2 * t));
        return _legs[cell];
    }

    /// <summary>Which side of the pair the lead has at <paramref name="beat"/>: the angle from the partner, 0 towards +x, pi towards -x.</summary>
    public float Side(double beat)
    {
        var leg = LegAt(beat, out float q);
        return leg.From + (leg.To - leg.From) * q;
    }

    /// <summary>Where the lead (or the partner) stands at <paramref name="beat"/>, stage frame.</summary>
    public (float X, float Z) Spot(double beat, bool lead)
    {
        var leg = LegAt(beat, out float q);
        float turn = leg.From + (leg.To - leg.From) * q, side = lead ? Half : -Half;
        return (leg.Ax + (leg.Bx - leg.Ax) * q + MathF.Cos(turn) * side, leg.Az + (leg.Bz - leg.Az) * q + MathF.Sin(turn) * side);
    }
}

/// <summary>
/// One dancer's place in a duet (#2888, #3058) as a plan: walking the pair's way (<see cref="DuetTravel"/>), or, when the partner is not
/// on it (VR, their own stick, no room), by where the partner really is: the lead beside them and, in the travelling cells, a step round
/// them; the partner where they stand. The move and its bounce are the dancer's own, behind or ahead in a canon (<see cref="StageDuet.Lag"/>).
/// </summary>
public sealed class DuetPlace : IStageBlocking
{
    private readonly StageDuet _duet;
    private readonly DuetTravel? _travel, _sides;
    private readonly double _offset, _stepBeats;
    private readonly float _rate, _round, _sway, _depth;
    private readonly bool _isRound;
    private readonly long _since;

    /// <summary>Where the plan was made: the lead's place beside the partner, or the partner's.</summary>
    public float X { get; }
    public float Z { get; }
    public float PartnerX { get; }
    public float PartnerZ { get; }
    public StageSong Song { get; }
    public bool Lead { get; }
    /// <summary>Walking the pair's way, not standing by the partner.</summary>
    public bool Follows => _travel != null;
    public double StepBeats => _stepBeats;

    private DuetPlace(StageDuet duet, StageSong song, double offset, bool lead, bool round, double since, DuetTravel? travel)
    {
        (_duet, _travel, Song, _offset, Lead, _isRound) = (duet, travel, song, offset, lead, round);
        _stepBeats = StageSong.StepBeatsOf(song.Bpm);
        _rate = (float)(song.Bpm / 60.0 / _stepBeats);
        // a canon starts with the cell after the plan's: never in the middle of one
        _since = (long)(Math.Max(0.0, since - offset) / StageDuet.Cell) + 1;
    }

    /// <summary>A dancer on the pair's way, from the beat <paramref name="since"/>.</summary>
    public DuetPlace(StageDuet duet, DuetTravel travel, StageSong song, double offset, bool lead, bool round, double since)
        : this(duet, song, offset, lead, round, since, travel) { }

    /// <summary>
    /// A dancer by a partner who stands at (<paramref name="px"/>, <paramref name="pz"/>), the lead's place at (<paramref name="x"/>,
    /// <paramref name="z"/>). The lead steps round them where <paramref name="floor"/> has the room, in front or else behind, and keeps
    /// the side <paramref name="sides"/> has them on, going round as the pair's way does, so walking over to it they never cross.
    /// </summary>
    public DuetPlace(StageDuet duet, StageSong song, StageFloor floor, double offset, bool lead, float x, float z, float px, float pz, double since,
        DuetTravel? sides = null)
        : this(duet, song, offset, lead, floor.Round, since, null)
    {
        (X, Z, PartnerX, PartnerZ) = (x, z, px, pz);
        _sides = sides;
        _round = x >= px ? 0f : MathF.PI;
        // as far round as a walk of a cell takes it
        double seconds = (StageDuet.Cell - 1) * 60.0 / Math.Max(1f, song.Bpm);
        _sway = (float)Math.Min(1.1, (song.Ballad ? DuetTravel.BalladSpeed : DuetTravel.Speed) * seconds / (1.5 * Math.PI * StageDuet.Beside));
        foreach (float depth in new[] { 1f, -1f })
        {
            bool clear = true;
            for (int i = 0; i <= 16 && clear; i++)
            {
                // a sway from the one side, or all the way round to the other
                var at = sides == null ? Round(px, pz, _round, _sway * i / 16f, depth) : Round(px, pz, 0f, MathF.PI * i / 16f, depth);
                clear = floor.OnDeck(at.X, at.Z) && floor.Clear(at.X, at.Z);
            }
            if (clear) { _depth = depth; break; }
        }
    }

    private static (float X, float Z) Round(float px, float pz, float side, float by, float depth) =>
        (px + MathF.Cos(side) * MathF.Cos(by) * StageDuet.Beside, pz + depth * MathF.Sin(by) * StageDuet.Beside);

    private (float X, float Z) Spot(double b)
    {
        if (_travel != null) return _travel.Spot(b, Lead);
        if (!Lead) return (PartnerX, PartnerZ);
        long cell = (long)(Math.Max(0.0, b) / StageDuet.Cell);
        float side = _sides?.Side(b) ?? _round;
        double t = Math.Clamp((b - cell * StageDuet.Cell - 0.5) / (StageDuet.Cell - 1), 0.0, 1.0);
        // no room to go round in: at the place beside them
        if (_depth == 0f) return (X, Z);
        // a step round them and back in a travelling cell with no change of sides
        bool crossing = _sides != null && _sides.Side(cell * StageDuet.Cell) != _sides.Side((cell + 1) * StageDuet.Cell - 0.01);
        float by = _duet.Travels(cell) && !crossing ? _sway * (float)Math.Sin(Math.PI * t * t * (3 - 2 * t)) * MathF.Cos(side) : 0f;
        var at = Round(PartnerX, PartnerZ, 0f, side + by, _depth);
        // the place may be short of a full side in depth (the front strip): kept so
        return (at.X, at.Z + (Z - PartnerZ));
    }

    private float Lag(double beat) => (long)(Math.Max(0.0, beat - _offset) / StageDuet.Cell) >= _since ? _duet.Lag(beat - _offset, Lead) : 0f;

    /// <summary>How far behind (ahead: negative) the song this dancer is at <paramref name="beat"/>, beats.</summary>
    public float LagAt(double beat) => Lag(beat);

    public StageState At(double beat)
    {
        double b = beat - _offset;
        var d = _duet.At(b);
        var (x, z) = Spot(b);
        const double h = 0.05;
        var (ax, az) = Spot(b - h);
        var (bx, bz) = Spot(b + h);
        float per = (float)(Song.Bpm / 60.0 / (2 * h));
        double stride = beat / _stepBeats * 0.5;
        return new StageState(x, z, (bx - ax) * per, (bz - az) * per, _isRound ? MathF.Atan2(x, z) : 0f, (float)(stride - Math.Floor(stride)), _rate,
            d.Move, Math.Max(0f, d.MoveBeats - Lag(beat)), 0f);
    }

    /// <summary>The bounce under the duet's move, m, as the plan's own is (<see cref="ShowBlocking.BounceAt"/>).</summary>
    public float Dip(double beat)
    {
        var d = _duet.At(beat - _offset);
        if (Song.Bars.Length == 0) return 0f;
        var section = Song.Bars[Math.Clamp((int)Math.Floor((beat - _offset) / 4.0), 0, Song.Bars.Length - 1)];
        return StageBounce.Height(Song.FeltBpm) * StageBounce.Push(section, Song.Ballad) * StageBounce.Allows(d.Move)
            * StageBounce.Dip((beat - Lag(beat)) * Song.FeltBpm / Song.Bpm);
    }
}
