// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, StageBlockingTests).

using System;
using System.Collections.Generic;

namespace UnitSport.Concert;

/// <summary>Someone or something on the deck the lead walks round: an ellipse, stage frame.</summary>
public readonly record struct StageArea(float X, float Z, float Rx, float Rz, bool Visit);

/// <summary>
/// The ground the lead has, stage frame (x across, z towards the audience): an end stage's deck (x within the width, z from minus the
/// depth to 0) with its catwalk and B-stage ahead, <see cref="CatwalkDrop"/> lower; or in the round a square about the middle.
/// Home is the lead's mark, where a song starts and ends.
/// </summary>
public sealed record StageFloor(float Width, float Depth, bool Round, float Catwalk, float BStage, float CatwalkDrop,
    float HomeX, float HomeZ, StageArea[] Areas)
{
    /// <summary>How far the lead keeps from others, m.</summary>
    public const float Keep = 0.9f;
    /// <summary>Half widths of the catwalk and the B-stage (<c>StagePlan.BuildEnd</c>).</summary>
    public const float CatwalkHalf = 2f, BStageHalf = 6f;

    private readonly SafeZone[] _zones = Array.Empty<SafeZone>();

    /// <summary>The stage's safe zones: <see cref="Clear"/> keeps a body's middle out of them.</summary>
    public SafeZone[] Zones
    {
        get => _zones;
        init { _zones = value; Strip = StageZones.Strip(value, Width, Depth, Round); }
    }

    /// <summary>How far in from the deck's front (in the round, from every side) the zones there push everybody, m.</summary>
    public float Strip { get; private init; }

    /// <summary>The furthest downstage a body's middle comes (an end stage), and the line the front of the stage is played from.</summary>
    public float Front => Math.Min(-0.3f, -Strip);
    public float Line => Math.Min(-0.45f, Front - 0.1f);
    /// <summary>The same in the round: how far from the middle, across and along.</summary>
    public float Rim => Width / 2f - Math.Max(0.55f, Strip);

    /// <summary>The floor of <paramref name="e"/>'s stage, the others on it as <paramref name="areas"/>, the lead's mark and the stage's safe zones.</summary>
    public static StageFloor Of(ConcertEvent e, StageArea[] areas, float homeX, float homeZ, SafeZone[] zones)
    {
        bool round = e.Layout == StageLayout.Center;
        float catwalk = 0f, bStage = 0f;
        if (e.Layout == StageLayout.Thrust)
        {
            // as StagePlan.BuildEnd lays it
            float ahead = 2 * e.Stadium.FrontHalfV - 1.5f - e.Depth;
            catwalk = Math.Min(30f, ahead * 0.32f);
            bStage = Math.Min(12f, ahead * 0.12f);
        }
        return new StageFloor(e.Width, round ? e.Width : e.Depth, round, catwalk, bStage, 0.6f, homeX, homeZ, areas) { Zones = zones };
    }

    public bool OnDeck(float x, float z)
    {
        float hw = Width / 2f;
        if (Round) return MathF.Abs(x) <= Rim && MathF.Abs(z) <= Rim;
        if (MathF.Abs(x) <= hw - 0.55f && z >= -Depth + 0.75f && z <= Front) return true;
        if (Catwalk <= 0f) return false;
        // the way through the front strip to the catwalk: the gap its rows leave at the mouth
        if (MathF.Abs(x) <= StageZones.Mouth - StageZones.Flame - StageZones.Body && z > Front && z <= -0.3f) return true;
        return MathF.Abs(x) <= CatwalkHalf - 0.55f && z >= -0.55f && z <= Catwalk + 0.55f
            || MathF.Abs(x) <= BStageHalf - 0.55f && z >= Catwalk + 0.5f && z <= Catwalk + BStage - 0.55f;
    }

    public bool Clear(float x, float z)
    {
        foreach (var a in Areas)
        {
            float dx = (x - a.X) / (a.Rx + Keep), dz = (z - a.Z) / (a.Rz + Keep);
            if (dx * dx + dz * dz < 1f) return false;
        }
        return StageZones.Free(_zones, x, z);
    }

    /// <summary>A straight walk that stays on the deck and clear of everyone.</summary>
    public bool Open(float ax, float az, float bx, float bz)
    {
        float len = MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        int n = Math.Max(1, (int)(len / 0.2f) + 1);
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n, x = ax + (bx - ax) * t, z = az + (bz - az) * t;
            if (!OnDeck(x, z) || !Clear(x, z)) return false;
        }
        return true;
    }

    /// <summary>
    /// The walk from a to b over the floor, leg by leg: straight, or by a clear lane round whoever stands there, and on and off the
    /// lower catwalk by its lip. Where there is no way it stops short of b, or is empty.
    /// </summary>
    public List<(float X, float Z, bool Hop)> Route(float ax, float az, float x, float z)
    {
        var legs = new List<(float, float, bool)>();
        bool Out(float pz) => !Round && Catwalk > 0f && pz > 0f;
        if (Out(az) != Out(z))
        {
            // the catwalk lies lower: to the lip, off it with a jump, then on (and the same way back)
            float lip = Out(z) ? -0.45f : 0.45f;
            Add(legs, ref ax, ref az, 0f, lip);
            if (MathF.Abs(ax) > 0.01f || MathF.Abs(az - lip) > 0.3f) return new();
            legs.Add((0f, -lip, true));
            ax = 0f; az = -lip;
        }
        Add(legs, ref ax, ref az, x, z);
        return legs;
    }

    private void Add(List<(float, float, bool)> legs, ref float ax, ref float az, float x, float z)
    {
        if (Open(ax, az, x, z))
        {
            legs.Add((x, z, false));
            ax = x; az = z;
            return;
        }
        // round by a clear lane: in front of the band first, else behind it
        foreach (float lane in new[] { Line, Line - 0.95f, Line - 1.95f, HomeZ, HomeZ + 1.8f, HomeZ - 1.8f, 2.4f, -2.4f - HomeZ })
        {
            if (!Open(ax, az, ax, lane) || !Open(ax, lane, x, lane) || !Open(x, lane, x, z)) continue;
            legs.Add((ax, lane, false));
            legs.Add((x, lane, false));
            legs.Add((x, z, false));
            ax = x; az = z;
            return;
        }
    }
}

/// <summary>
/// The lead's bounce on the beat (#2597): knees give and the body dips on every beat of a fast song, low on the beat and rising
/// between. A pure function of the tempo and the plan, so every peer draws the same one.
/// </summary>
public static class StageBounce
{
    /// <summary>No bounce at this tempo and below, all of it from <see cref="FullBpm"/>.</summary>
    public const float NoneBpm = 100f, FullBpm = 155f;
    /// <summary>The most the body travels, top to bottom, m.</summary>
    public const float MaxHeight = 0.05f;
    /// <summary>The most it accelerates, m/s^2 (a jog in place): very fast songs get a lower bounce, not a harder one.</summary>
    public const float MaxAccel = 7f;

    /// <summary>Top to bottom of the bounce at <paramref name="bpm"/> with the music pushing, m.</summary>
    public static float Height(float bpm)
    {
        if (bpm <= NoneBpm) return 0f;
        float x = Math.Min(1f, (bpm - NoneBpm) / (FullBpm - NoneBpm));
        float w = MathF.Tau * bpm / 60f;
        // a sinusoid of this height accelerates height / 2 * w^2 at its ends
        return Math.Min(x * x * (3f - 2f * x) * MaxHeight, 2f * MaxAccel / (w * w));
    }

    /// <summary>How far down the body is, 0..1, at <paramref name="beat"/>: all the way on the beat, up half way to the next.</summary>
    public static float Dip(double beat) => 0.5f + 0.5f * MathF.Cos(MathF.Tau * (float)(beat - Math.Floor(beat)));

    /// <summary>How hard the music pushes, 0..1: the chorus and the drop all of it, a verse some, a break or an intro hardly any.</summary>
    public static float Push(ShowSection section, bool ballad) =>
        (section switch { ShowSection.Calm => 0.15f, ShowSection.Groove => 0.4f, _ => 1f }) * (ballad ? 0.2f : 1f);

    /// <summary>What is left of it in a move: none off the ground, down on a knee or the heels, or bowing.</summary>
    public static float Allows(StageMove move) => move switch
    {
        StageMove.JumpOnDrop or StageMove.StarJump or StageMove.SpinJump or StageMove.Pogo or StageMove.KneeSlide
            or StageMove.KneelBallad or StageMove.CrouchToCrowd or StageMove.Bow => 0f,
        StageMove.LeanToCrowd => 0.5f,
        _ => 1f,
    };
}

/// <summary>A song as the blocking reads it: its bars (4 beats each, beat 0 the first downbeat), their sections and how much each is sung.</summary>
public sealed record StageSong(float Bpm, ShowSection[] Bars, float[] Sung, double[] Drops, bool Ballad, bool HipHop, uint Seed, float Felt = 0f)
{
    /// <summary>The tempo a listener hears: twice <see cref="Bpm"/> where the grid took every other kick.</summary>
    public float FeltBpm => Felt > 0f ? Felt : Bpm;

    /// <summary>Beats to a step: a step on every beat, every other beat when fast, two a beat when slow, so 1.3 to 2.65 steps a second.</summary>
    public static double StepBeatsOf(float bpm) => bpm / 60f > 2.65f ? 2.0 : bpm / 60f < 1.3f ? 0.5 : 1.0;
}

/// <summary>
/// The lead's blocking through one song (#2597), planned once: phrases of four bars, each with somewhere to go and a way there,
/// standing moves where they arrive, the front edge and a jump on every drop, a few bars played to a lens, home and a bow at the
/// end. <see cref="At"/> is a lookup: any beat, the same on every peer.
/// </summary>
public sealed class ShowBlocking : IStageBlocking
{
    /// <summary>The longest step walking forwards, backwards and sideways, m.</summary>
    public const float StepForward = 0.65f, StepBack = 0.45f, StepSide = 0.3f;
    /// <summary>The body turns at most this far into a crossing, the head staying with the crowd.</summary>
    private const float IntoWalk = 1.15f;

    private readonly record struct Walk(double T0, double T1, float Ax, float Az, float Bx, float Bz, float Yaw0, float Yaw, float Crowd, int Steps, bool Hop);
    private readonly record struct Cue(double T0, double T1, StageMove Move);
    private readonly record struct Window(double T0, double T1);

    private readonly List<Walk> _walks = new();
    private readonly List<Cue> _cues = new();
    private readonly List<Window> _lens = new();
    private readonly StageFloor _floor;
    private readonly StageSong _song;
    private readonly float _rate;

    public double StepBeats { get; }
    public double Beats => _song.Bars.Length * 4.0;
    public StageFloor Floor => _floor;

    public ShowBlocking(StageFloor floor, StageSong song)
    {
        _floor = floor;
        _song = song;
        StepBeats = StageSong.StepBeatsOf(song.Bpm);
        _rate = (float)(song.Bpm / 60.0 / StepBeats);
        var rng = new Random((int)song.Seed);
        PlanWalks(rng);
        PlanLens(rng);
        PlanMoves(rng);
    }

    // ---- reading -------------------------------------------------------------------------------------

    public StageState At(double beat)
    {
        float x = _floor.HomeX, z = _floor.HomeZ, vx = 0f, vz = 0f, yaw = 0f;
        int i = Find(beat);
        if (i >= 0)
        {
            var w = _walks[i];
            double turn = Math.Min(2.0 * StepBeats, w.T1 - w.T0);
            yaw = w.Yaw0 + StageFeet.Wrap(w.Yaw - w.Yaw0) * Smooth((float)((beat - w.T0) / turn));
            if (beat >= w.T1) { x = w.Bx; z = w.Bz; }
            else if (w.Hop)
            {
                float q = (float)((beat - w.T0) / (w.T1 - w.T0)), rate = (float)(_song.Bpm / 60.0 / (w.T1 - w.T0));
                float s = Smooth(q), ds = 6f * q * (1f - q) * rate;
                x = w.Ax + (w.Bx - w.Ax) * s; z = w.Az + (w.Bz - w.Az) * s;
                vx = (w.Bx - w.Ax) * ds; vz = (w.Bz - w.Az) * ds;
            }
            else
            {
                float u = (float)((beat - w.T0) / StepBeats);
                // up to speed over the first step, down over the last: n steps cover n - 1 full ones
                float s = Travelled(u, w.Steps) / (w.Steps - 1);
                float ds = Smooth(u) * Smooth(w.Steps - u) * _rate / (w.Steps - 1);
                x = w.Ax + (w.Bx - w.Ax) * s; z = w.Az + (w.Bz - w.Az) * s;
                vx = (w.Bx - w.Ax) * ds; vz = (w.Bz - w.Az) * ds;
            }
        }
        var move = StageMove.Dance;
        float since = (float)Math.Max(0.0, beat);
        int c = FindCue(beat);
        if (c >= 0) { move = _cues[c].Move; since = (float)(beat - _cues[c].T0); }
        float lens = 0f;
        foreach (var w in _lens)
            if (beat > w.T0 && beat < w.T1)
                lens = Smooth((float)Math.Min(beat - w.T0, w.T1 - beat) / 1.5f);
        double stride = beat / StepBeats * 0.5;
        return new StageState(x, z, vx, vz, yaw, (float)(stride - Math.Floor(stride)), _rate, move, since, lens);
    }

    /// <summary>
    /// The bounce at <paramref name="beat"/>, m (top to bottom is the tempo's <see cref="StageBounce.Height"/>): the section eased
    /// across two beats at its edges, the move over its first beat, less while playing to a lens so the face stays framed.
    /// </summary>
    public float BounceAt(double beat)
    {
        float height = StageBounce.Height(_song.FeltBpm);
        if (height <= 0f || _song.Bars.Length == 0) return 0f;
        int edge = (int)Math.Floor((beat + 1.0) / 4.0);
        float push = PushOf(edge - 1) + (PushOf(edge) - PushOf(edge - 1)) * Smooth((float)((beat - edge * 4.0 + 1.0) / 2.0));
        var now = At(beat);
        float move = StageBounce.Allows(now.Move);
        if (now.MoveBeats < 1f)
        {
            float was = StageBounce.Allows(At(beat - now.MoveBeats - 0.05).Move);
            move = was + (move - was) * Smooth(now.MoveBeats);
        }
        // nothing left for the bow and what follows it
        float ending = 1f - Smooth((float)(beat - (Beats - 9.0)));
        return height * push * move * ending * (1f - 0.7f * now.ToCamera);
    }

    private float PushOf(int bar) => StageBounce.Push(_song.Bars[Math.Clamp(bar, 0, _song.Bars.Length - 1)], _song.Ballad);

    /// <summary>The bounce's own phase at <paramref name="beat"/> of the grid, 0..1 the way down.</summary>
    public float DipAt(double beat) => StageBounce.Dip(beat * _song.FeltBpm / _song.Bpm);

    /// <summary>The body's height against the main deck, m: down on the catwalk, an arc through the jump off and back up.</summary>
    public float HeightAt(double beat, out bool air)
    {
        air = false;
        int i = Find(beat);
        if (i < 0) return 0f;
        var w = _walks[i];
        if (w.Hop && beat < w.T1)
        {
            air = true;
            float q = (float)((beat - w.T0) / (w.T1 - w.T0));
            float from = LevelAt(w.Az), to = LevelAt(w.Bz);
            return from + (to - from) * Smooth(q) + 4f * q * (1f - q) * (to > from ? 0.35f : 0.2f);
        }
        return LevelAt(At(beat).Z);
    }

    private float LevelAt(float z) => !_floor.Round && z > 0f ? -_floor.CatwalkDrop : 0f;

    private int Find(double beat)
    {
        int lo = 0, hi = _walks.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_walks[mid].T0 <= beat) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    private int FindCue(double beat)
    {
        int lo = 0, hi = _cues.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_cues[mid].T0 <= beat) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found >= 0 && beat < _cues[found].T1 ? found : -1;
    }

    /// <summary>Full steps covered <paramref name="u"/> steps into a walk of <paramref name="n"/>: the integral of its two ramps.</summary>
    private static float Travelled(float u, int n)
    {
        static float Ramp(float x) => x * x * x - x * x * x * x * 0.5f;
        if (u <= 0f) return 0f;
        if (u >= n) return n - 1f;
        if (u <= 1f) return Ramp(u);
        if (u <= n - 1f) return u - 0.5f;
        return n - 1f - Ramp(n - u);
    }

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    // ---- where to go ----------------------------------------------------------------------------------

    private readonly record struct Spot(float X, float Z, int Side, bool Band);

    private double _t;
    private float _x, _z, _yaw, _crowd;

    private void PlanWalks(Random rng)
    {
        _x = _floor.HomeX; _z = _floor.HomeZ;
        var spots = Spots(rng);
        var turn = new List<int>();   // the sides not yet visited this round of them
        double end = Math.Max(0.0, Beats - 12.0);
        int drop = 0;
        _t = 4.0;
        // beats it takes to be home again from a place, by the longest way round
        double HomeFrom(float x, float z) =>
            (MathF.Abs(x - _floor.HomeX) + MathF.Abs(z - _floor.HomeZ) + 4f) / (StepBack * 0.75f) * StepBeats + 8.0;
        while (_t < end - HomeFrom(_x, _z))
        {
            int bar = Math.Clamp((int)(_t / 4.0), 0, _song.Bars.Length - 1);
            var kind = _song.Bars[bar];
            double phrase = (Math.Floor(_t / 16.0) + 1) * 16.0;
            for (int b = bar + 1; b * 4 < phrase && b < _song.Bars.Length; b++)
                if (_song.Bars[b] != kind) { phrase = b * 4.0; break; }
            while (drop < _song.Drops.Length && _song.Drops[drop] <= _t) drop++;
            double next = drop < _song.Drops.Length ? _song.Drops[drop] : double.MaxValue;
            // beats to the front edge from here: leave for the drop in time
            double toFront = (_floor.Round ? _floor.Width / 2f : MathF.Abs(_floor.Line - _z)) / StepForward * StepBeats + 4.0;
            if (next < end && next - _t < Math.Max(16.0, toFront))
            {
                // at the front edge in good time for the drop, and stay there for what follows it
                float fx = (float)(rng.NextDouble() * 3.0 - 1.5);
                var front = _floor.Round ? RoundSide(rng.Next(4), 0f) : new Spot(fx, _floor.Line, 1, false);
                Go(front, Math.Min(next - 1.0 - _t, end - _t - HomeFrom(front.X, front.Z)), false);
                _t = Math.Max(_t, Math.Min(end, next + 16.0));
                continue;
            }
            double travel = kind switch { ShowSection.Calm => 0.3, ShowSection.Groove => 0.85, ShowSection.Chorus => 1.0, ShowSection.Peak => 0.8, _ => 0.0 };
            if (_song.Ballad) travel *= 0.6;
            if (rng.NextDouble() < travel && phrase - _t >= 4.0)
            {
                if (turn.Count == 0)
                    for (int s = 0; s < (_floor.Round ? 4 : _floor.Catwalk > 0f ? 4 : 3); s++) turn.Insert(rng.Next(turn.Count + 1), s);
                int side = turn[0];
                // the chorus crosses the stage; a verse also visits the band
                if (!_floor.Round && kind == ShowSection.Chorus && turn.Contains(_x > 0 ? 0 : 1)) side = _x > 0 ? 0 : 1;
                // the catwalk is for a chorus or a peak
                if (side == 3 && !_floor.Round && kind is not (ShowSection.Chorus or ShowSection.Peak))
                    side = turn.Count > 1 ? turn[1] : rng.Next(3);
                bool band = kind == ShowSection.Groove && rng.NextDouble() < 0.25;
                if (!band) turn.Remove(side);
                var options = spots.FindAll(s => band ? s.Band : !s.Band && s.Side == side);
                if (options.Count == 0) options = spots;
                var to = options[rng.Next(options.Count)];
                double room = Math.Min(next - 1.0 - _t, end - _t - HomeFrom(to.X, to.Z));
                Go(to, room, kind == ShowSection.Calm || _song.Ballad);
            }
            _t = Math.Max(_t, phrase);
        }
        // home for the bow
        Go(new Spot(_floor.HomeX, _floor.HomeZ, 2, false), double.MaxValue, false);
    }

    private Spot RoundSide(int side, float along)
    {
        float r = Math.Min(_floor.Width / 2f - 0.75f, _floor.Rim - 0.1f);
        return side switch
        {
            0 => new Spot(along, r, 0, false), 1 => new Spot(r, along, 1, false),
            2 => new Spot(along, -r, 2, false), _ => new Spot(-r, along, 3, false),
        };
    }

    /// <summary>The places worth walking to: corners, the edge, the centre, upstage, beside the band, the catwalk's end.</summary>
    private List<Spot> Spots(Random rng)
    {
        var all = new List<Spot>();
        float hw = _floor.Width / 2f;
        void Add(float x, float z, int side, bool band = false)
        {
            if (_floor.OnDeck(x, z) && _floor.Clear(x, z)) all.Add(new Spot(x, z, side, band));
        }
        if (_floor.Round)
            for (int s = 0; s < 4; s++)
                foreach (float along in new[] { 0f, -hw * 0.45f, hw * 0.45f })
                {
                    var p = RoundSide(s, along);
                    Add(p.X, p.Z, s);
                }
        else
        {
            foreach (var (s, sign) in new[] { (0, -1f), (1, 1f) })
            {
                Add(sign * (hw - 1.0f), _floor.Line - 0.05f, s);
                Add(sign * hw * 0.55f, _floor.Line, s);
                Add(sign * hw * 0.35f, _floor.HomeZ + 1.6f, s);
            }
            Add(0f, _floor.Line, 2);
            Add((float)(rng.NextDouble() - 0.5) * 3f, _floor.Line - 0.75f, 2);
            Add(0f, _floor.HomeZ, 2);
            Add(0f, _floor.HomeZ - 1.8f, 2);
            if (_floor.Catwalk > 0f)
            {
                Add(0f, _floor.Catwalk + _floor.BStage * 0.6f, 3);
                Add(-3.5f, _floor.Catwalk + _floor.BStage * 0.5f, 3);
                Add(3.5f, _floor.Catwalk + _floor.BStage * 0.5f, 3);
            }
        }
        foreach (var a in _floor.Areas)
        {
            if (!a.Visit) continue;
            Add(a.X, a.Z + a.Rz + StageFloor.Keep + 0.15f, 2, true);
            float toward = a.X > _floor.HomeX ? -1f : 1f;
            Add(a.X + toward * (a.Rx + StageFloor.Keep + 0.15f), a.Z, 2, true);
        }
        if (all.Count == 0) all.Add(new Spot(_floor.HomeX, _floor.HomeZ, 2, false));
        return all;
    }

    /// <summary>A walk there, by the front lane when the straight way is taken, cut short to the <paramref name="room"/> in beats.</summary>
    private void Go(Spot to, double room, bool slow)
    {
        var legs = _floor.Route(_x, _z, to.X, to.Z);
        double stop = room >= double.MaxValue ? double.MaxValue : _t + room;
        foreach (var (lx, lz, hop) in legs)
        {
            float bx = lx, bz = lz;
            float dx = bx - _x, dz = bz - _z, len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < (room >= double.MaxValue ? 0.02f : 0.25f)) continue;
            double t0 = Math.Ceiling(_t / StepBeats - 1e-6) * StepBeats;
            float crowd = _floor.Round ? MathF.Atan2(bx, bz) : 0f;
            float yaw = crowd;
            if (!hop && len > 2.5f)
            {
                float off = StageFeet.Wrap(MathF.Atan2(dx, dz) - crowd);
                // across or downstage: the body turns into the walk; upstage they walk backwards, facing the crowd
                if (MathF.Abs(off) < 2.0f) yaw = crowd + Math.Clamp(off, -IntoWalk, IntoWalk);
            }
            float c = MathF.Cos(MathF.Atan2(dx, dz) - yaw);
            float step = c >= 0 ? StepSide + (StepForward - StepSide) * c : StepSide + (StepBack - StepSide) * -c;
            if (slow) step *= 0.75f;
            int n = Math.Max(2, (int)MathF.Ceiling(len / step) + 1);
            if (hop) n = Math.Max(1, (int)Math.Round(2.0 / StepBeats));
            if (t0 + n * StepBeats > stop)
            {
                if (hop) return;
                // as far as there is time for, short of where they meant to be
                int fit = (int)((stop - t0) / StepBeats);
                if (fit < 3) return;
                float part = (fit - 1f) / (n - 1f);
                bx = _x + dx * part; bz = _z + dz * part;
                n = fit;
                if (bz > -0.55f && !_floor.Round && _floor.Catwalk > 0f && (_z > 0f) != (bz > 0f)) return;
            }
            double t1 = t0 + n * StepBeats;
            _walks.Add(new Walk(t0, t1, _x, _z, bx, bz, _yaw, yaw, crowd, Math.Max(2, n), hop));
            _x = bx; _z = bz; _yaw = yaw; _crowd = crowd;
            _t = t1;
        }
        // arrived: turn to the crowd there
        if (MathF.Abs(StageFeet.Wrap(_yaw - _crowd)) > 0.02f)
        {
            double t0 = Math.Ceiling(_t / StepBeats - 1e-6) * StepBeats;
            _walks.Add(new Walk(t0, t0 + 2 * StepBeats, _x, _z, _x, _z, _yaw, _crowd, _crowd, 2, false));
            _yaw = _crowd;
            _t = t0 + 2 * StepBeats;
        }
    }

    // ---- playing to a lens ----------------------------------------------------------------------------

    private void PlanLens(Random rng)
    {
        int bars = _song.Bars.Length, budget = bars / 5, used = 0;
        var wanted = new List<int>();
        foreach (double d in _song.Drops)
            if (rng.NextDouble() < 0.7) wanted.Add((int)(d / 4.0) + 1);
        var lines = new List<int>();
        for (int b = 4; b + 2 < bars - 3; b += 2)
            if (_song.Sung[b] + _song.Sung[b + 1] > 1.1f) lines.Insert(rng.Next(lines.Count + 1), b);
        // with no vocal to go by, the choruses
        if (lines.Count == 0)
            for (int b = 8; b + 2 < bars - 3; b += 4)
                if (_song.Bars[b] is ShowSection.Chorus or ShowSection.Peak) lines.Insert(rng.Next(lines.Count + 1), b);
        wanted.AddRange(lines);
        foreach (int b in wanted)
        {
            if (used + 2 > budget) break;
            if (b < 2 || b + 2 > bars - 3 || _lens.Exists(w => b * 4.0 < w.T1 + 16.0 && (b + 2) * 4.0 > w.T0 - 16.0)) continue;
            _lens.Add(new Window(b * 4.0, (b + 2) * 4.0));
            used += 2;
        }
    }

    // ---- what they do ---------------------------------------------------------------------------------

    private bool WalksIn(double t0, double t1)
    {
        foreach (var w in _walks)
            if (w.T0 < t1 && w.T1 > t0 && (MathF.Abs(w.Bx - w.Ax) + MathF.Abs(w.Bz - w.Az) > 0.01f)) return true;
        return false;
    }

    private void PlanMoves(Random rng)
    {
        double end = Math.Max(0.0, Beats - 8.0);
        var jumps = new List<double>();
        foreach (double d in _song.Drops)
            if (d >= 8.0 && d < end - 8.0 && !WalksIn(d - 1.0, d + 3.0)) jumps.Add(d);
        var last = StageMove.Dance;
        for (double t = 0; t < end; t += 8.0)
        {
            double t1 = Math.Min(end, t + 8.0);
            int bar = Math.Min((int)(t / 4.0), _song.Bars.Length - 1);
            var kind = _song.Bars[bar];
            bool sung = _song.Sung[bar] > 0.02f || bar + 1 < _song.Sung.Length && _song.Sung[bar + 1] > 0.02f;
            var here = At(t + 4.0);
            bool walking = WalksIn(t, t1);
            bool front = !_floor.Round && here.Z > _floor.Line - 0.45f || _floor.Round && MathF.Max(MathF.Abs(here.X), MathF.Abs(here.Z)) > _floor.Rim - 0.65f;
            bool lens = _lens.Exists(w => w.T0 < t1 && w.T1 > t);
            var pool = new List<StageMove>();
            if (lens)
            {
                pool.Add(StageMove.PointOut);
                if (!walking && front) pool.Add(StageMove.LeanToCrowd);
            }
            else if (walking)
            {
                pool.Add(StageMove.Strut);
                if (kind is ShowSection.Groove or ShowSection.Calm) { pool.Add(StageMove.HeadNodGroove); pool.Add(StageMove.Dance); }
                if (kind is ShowSection.Chorus or ShowSection.Peak)
                    pool.AddRange(new[] { StageMove.PointOut, StageMove.OverheadWave, StageMove.ArmSweep, StageMove.OverheadClap });
            }
            else
            {
                switch (kind)
                {
                    case ShowSection.Calm:
                        pool.AddRange(new[] { StageMove.HandToHeart, StageMove.ReachUp, StageMove.ArmSweep, StageMove.Dance, StageMove.LookToBand });
                        if (_song.Ballad && sung) pool.Add(StageMove.KneelBallad);
                        break;
                    case ShowSection.Chorus:
                        pool.AddRange(new[] { StageMove.PointOut, StageMove.OverheadWave, StageMove.OverheadClap, StageMove.ArmSweep, StageMove.ReachUp,
                            StageMove.StepTouch, StageMove.SpinTurn, StageMove.Dance });
                        if (!sung) pool.AddRange(new[] { StageMove.MicToCrowd, StageMove.Conduct });
                        break;
                    case ShowSection.Peak:
                        pool.AddRange(new[] { StageMove.Pogo, StageMove.StarJump, StageMove.SpinJump, StageMove.OverheadClap, StageMove.KneeSlide, StageMove.SpinTurn });
                        // a fast song's drop bounces more often
                        if (_song.FeltBpm >= 140f && !_song.Ballad) pool.AddRange(new[] { StageMove.Pogo, StageMove.Pogo });
                        break;
                    default:
                        pool.AddRange(new[] { StageMove.StepTouch, StageMove.Grapevine, StageMove.HeadNodGroove, StageMove.Dance, StageMove.LookToBand });
                        if (_song.HipHop) pool.Add(StageMove.Moonwalk);
                        if (!sung) pool.Add(StageMove.Conduct);
                        break;
                }
                if (front && !_song.Ballad) { pool.Add(StageMove.LeanToCrowd); pool.Add(StageMove.CrouchToCrowd); }
                if (front && kind != ShowSection.Calm && !sung) pool.Add(StageMove.MicToCrowd);
            }
            // never the same twice running when there is a choice
            if (pool.Count > 1) pool.RemoveAll(m => m == last);
            var move = pool[rng.Next(pool.Count)];
            last = move;
            _cues.Add(new Cue(t, t1, move));
        }
        foreach (double d in jumps) Cut(d - 1.0, d + 3.0, StageMove.JumpOnDrop);
        if (Beats >= 16.0) Cut(end, end + 4.0, StageMove.Bow);
    }

    /// <summary>A one-shot laid over the cues: what it cuts into keeps its move before and after it.</summary>
    private void Cut(double t0, double t1, StageMove move)
    {
        for (int i = _cues.Count - 1; i >= 0; i--)
        {
            var c = _cues[i];
            if (c.T1 <= t0 || c.T0 >= t1) continue;
            _cues.RemoveAt(i);
            if (c.T1 > t1) _cues.Insert(i, c with { T0 = t1 });
            if (c.T0 < t0) _cues.Insert(i, c with { T1 = t0 });
        }
        int at = 0;
        while (at < _cues.Count && _cues[at].T0 < t0) at++;
        _cues.Insert(at, new Cue(t0, t1, move));
    }
}
