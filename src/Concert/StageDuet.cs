// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, StageDuetTests).

using System;
using System.Collections.Generic;

namespace UnitSport.Concert;

/// <summary>
/// The duet at a moment (#2888): the move both dance and how long it has run (beats), how far both have turned to each other
/// (<paramref name="Face"/> 0 the crowd .. 1 face to face) and how much the head and eyes are on the other
/// (<paramref name="Look"/> 0..1). <paramref name="Eyes"/> while the two hold each other's eye (with a smile).
/// </summary>
public readonly record struct DuetState(StageMove Move, float MoveBeats, float Face, bool Eyes, float Look);

/// <summary>
/// A duet's choreography through one song (#2888): eight-beat cells of moves that read well for two, a glance at each other at the
/// end of every second one, and on each drop: turn to face, wind up, jump together, bounce face to face, clap back out to the crowd.
/// Planned once from the song; <see cref="At"/> is a function of the beat alone, the same on every peer.
/// </summary>
public sealed class StageDuet
{
    /// <summary>A cell of one move, beats.</summary>
    public const int Cell = 8;
    /// <summary>Beats before a drop the turn to each other starts, and the wind-up; drops closer than this are one.</summary>
    public const double Approach = 8.0, Windup = 4.0;
    /// <summary>The turn at a glance, against the crowd (0) and face to face (1).</summary>
    public const float GlanceFace = 0.45f;
    /// <summary>The glance's place in its cell, beats: the eyes are there from <see cref="GlanceOn"/> to <see cref="GlanceOff"/>.</summary>
    private const double GlanceFrom = 4.5, GlanceOn = 5.5, GlanceOff = 7.25;

    private static readonly StageMove[] Gentle = { StageMove.StepTouch, StageMove.HeadNodGroove, StageMove.ArmSweep };
    private static readonly StageMove[] Verse = { StageMove.StepTouch, StageMove.Grapevine, StageMove.HeadNodGroove, StageMove.PointOut, StageMove.ArmSweep };
    private static readonly StageMove[] Big =
        { StageMove.OverheadClap, StageMove.OverheadWave, StageMove.ArmSweep, StageMove.PointOut, StageMove.SpinTurn, StageMove.StepTouch, StageMove.Grapevine };

    private readonly StageMove[] _cells;
    private readonly bool[] _travels;
    /// <summary>A canon's cell (#3058): who is out of step (the lead, else the partner) and by how many beats, behind positive.</summary>
    private readonly (bool Lead, float Beats)[] _canon;
    private readonly List<(double At, int Pogo)> _drops = new();

    public StageDuet(StageSong song)
    {
        int cells = Math.Max(1, (song.Bars.Length * 4 + Cell - 1) / Cell);
        _cells = new StageMove[cells];
        var rng = new Random(unchecked((int)(song.Seed * 2654435761u)));
        var last = StageMove.Dance;
        for (int c = 0; c < cells; c++)
        {
            var kind = song.Bars.Length == 0 ? ShowSection.Groove : song.Bars[Math.Min(c * 2, song.Bars.Length - 1)];
            var pool = song.Ballad || kind == ShowSection.Calm ? Gentle : kind is ShowSection.Chorus or ShowSection.Peak ? Big : Verse;
            int i = rng.Next(pool.Length);
            if (pool[i] == last) i = (i + 1 + rng.Next(pool.Length - 1)) % pool.Length;
            _cells[c] = last = pool[i];
        }
        double previous = double.NegativeInfinity;
        foreach (double d in song.Drops)
        {
            if (d < Approach || d - previous < Approach) continue;
            _drops.Add((d, 4 + rng.Next(3) * 2));
            previous = d;
        }
        // walking and canons only in the cells with no glance (the even ones) and clear of every drop's sequence (#3058)
        _travels = new bool[cells];
        _canon = new (bool, float)[cells];
        rng = new Random(unchecked((int)(song.Seed * 3266489917u + 1)));
        bool leadLate = rng.Next(2) == 0;
        for (int c = 0; c < cells; c += 2)
        {
            if (DropOver(c * Cell, (c + 1) * Cell) >= 0) continue;
            if (rng.NextDouble() < (song.Ballad ? 0.35 : 0.6)) Walk(c, song.Ballad, rng);
            if (rng.NextDouble() >= (song.Ballad ? 0.3 : 0.7)) continue;
            // the two take turns to be the late one: that one hangs back, or the other runs ahead
            float by = rng.Next(5) switch { 0 => 0.5f, 1 or 2 => 1f, _ => 2f };
            _canon[c] = rng.Next(2) == 0 ? (leadLate, by) : (!leadLate, -by);
            leadLate = !leadLate;
        }
    }

    /// <summary>Makes cell <paramref name="c"/> a walking one: a travelling move, and still never the same move two cells running.</summary>
    private void Walk(int c, bool ballad, Random rng)
    {
        _travels[c] = true;
        var before = c > 0 ? _cells[c - 1] : StageMove.Dance;
        // a ballad walks on the step touch alone
        var move = ballad || before == StageMove.Grapevine || before != StageMove.StepTouch && rng.Next(2) == 0 ? StageMove.StepTouch : StageMove.Grapevine;
        _cells[c] = move;
        for (int n = c - 1; n <= c + 1; n += 2)
        {
            if (n < 0 || n >= _cells.Length || _cells[n] != move) continue;
            int far = n + (n - c);
            // a neighbour whose free arm is up or moving: nodding to the groove, it hung beside the walk
            _cells[n] = far >= 0 && far < _cells.Length && _cells[far] == StageMove.ArmSweep ? StageMove.PointOut : StageMove.ArmSweep;
        }
    }

    /// <summary>The choreography's cells.</summary>
    public int Cells => _cells.Length;

    /// <summary>Whether the two walk to another station in cell <paramref name="cell"/> (#3058).</summary>
    public bool Travels(long cell) => cell >= 0 && cell < _travels.Length && _travels[cell];

    /// <summary>
    /// How many beats a dancer is behind the other's song (ahead: negative) at <paramref name="beat"/> (#3058): eased in and out within
    /// a canon's cell, so the dance's beat never runs backwards nor jumps, and 0 by its end.
    /// </summary>
    public float Lag(double beat, bool lead)
    {
        double b = Math.Max(0.0, beat);
        long cell = (long)(b / Cell);
        if (cell >= _canon.Length) return 0f;
        var (who, by) = _canon[cell];
        if (by == 0f || who != lead) return 0f;
        double t = b - cell * Cell, ease = Math.Max(2.0, 1.875 * Math.Abs(by));
        return by * Smooth(t / ease) * Smooth((Cell - t) / ease);
    }

    /// <summary>A drop: its beat, when the turn to each other starts and when both are back to the crowd.</summary>
    public (double At, double From, double To) DropAt(int k) => (_drops[k].At, _drops[k].At - Approach, _drops[k].At + 3 + _drops[k].Pogo + 4);

    /// <summary>The drop whose sequence the beats <paramref name="from"/>..<paramref name="to"/> overlap (of two, the one whose jump is still to come); -1 none.</summary>
    public int DropOver(double from, double to)
    {
        int found = -1;
        for (int k = 0; k < _drops.Count; k++)
        {
            var d = DropAt(k);
            if (d.To <= from || d.From >= to) continue;
            found = k;
            if (d.At + 2 > from) break;
        }
        return found;
    }

    /// <summary>Whether the beats <paramref name="from"/>..<paramref name="to"/> hold a beat of a glance (the end of every second cell).</summary>
    public static bool GlanceIn(double from, double to)
    {
        for (long c = Math.Max(0, (long)(from / Cell)); c * Cell < to; c++)
            if ((c & 1) == 1 && Math.Min(to, c * Cell + GlanceOff) - Math.Max(from, c * Cell + GlanceOn) >= 1.0) return true;
        return false;
    }

    private static float Smooth(double x)
    {
        float t = (float)Math.Clamp(x, 0.0, 1.0);
        return t * t * (3f - 2f * t);
    }

    public DuetState At(double beat)
    {
        double b = Math.Max(0.0, beat);
        int cell = (int)Math.Min(_cells.Length - 1, (long)(b / Cell));
        var move = _cells[cell];
        double since = b - cell * Cell;
        float face = 0f, look = 0f;
        // a glance at the end of every second cell
        if (((long)(b / Cell) & 1) == 1)
        {
            double in_ = b % Cell;
            look = Smooth((in_ - GlanceFrom) / (GlanceOn - GlanceFrom)) * (1f - Smooth((in_ - GlanceOff) / (Cell - GlanceOff)));
            face = GlanceFace * look;
        }
        // the drops: what is on now, and where the cell's move takes over again
        double resume = cell * Cell;
        for (int i = 0; i < _drops.Count; i++)
        {
            var (d, pogo) = _drops[i];
            if (b < d - Approach) break;
            double windup = i + 1 < _drops.Count ? _drops[i + 1].At - Windup : double.PositiveInfinity;
            double turnOut = d + 3 + pogo, end = turnOut + 4;
            float f = Smooth((b - (d - Approach)) / 3.0) * (1f - Smooth((b - turnOut) / 4.0));
            float l = Smooth((b - (d - Approach)) / 1.5) * (1f - Smooth((b - turnOut) / 2.0));
            face = Math.Max(face, f);
            look = Math.Max(look, l);
            if (b >= d - Windup && b < d - 1) { move = StageMove.CrouchToCrowd; since = b - (d - Windup); }
            else if (b >= d - 1 && b < Math.Min(d + 3, windup)) { move = StageMove.JumpOnDrop; since = b - (d - 1); }
            else if (b >= d + 3 && b < Math.Min(turnOut, windup)) { move = StageMove.Pogo; since = b - (d + 3); }
            else if (b >= turnOut && b < Math.Min(end, windup)) { move = StageMove.OverheadClap; since = b - turnOut; }
            if (b >= end) resume = Math.Max(resume, end);
        }
        if (move == _cells[cell]) since = b - resume;
        return new DuetState(move, (float)Math.Max(0.0, since), face, look > 0.98f, look);
    }

    /// <summary>
    /// How a dancer turns to the other: the body by <paramref name="face"/> of the way to <paramref name="bearing"/> (rad from the crowd,
    /// positive left), the head making up <paramref name="look"/> of the rest, as far as a neck goes (<see cref="LeadGaze.HeadMax"/>).
    /// </summary>
    public static (float Body, float Head) Turn(float bearing, float face, float look)
    {
        float body = bearing * face;
        return (body, Math.Clamp(bearing * Math.Max(face, look) - body, -LeadGaze.HeadMax, LeadGaze.HeadMax));
    }

    /// <summary>
    /// Where the lead stands beside a duet partner at (<paramref name="x"/>, <paramref name="z"/>): <see cref="Beside"/> m to the side
    /// nearer the lead, at the partner's depth (never past the front strip), on clear deck with a way there; else the other side; else null.
    /// </summary>
    public static (float X, float Z)? Place(StageFloor floor, float leadX, float leadZ, float x, float z, float side = 0f)
    {
        if (!floor.Round && !(floor.Catwalk > 0f && z > 0f)) z = Math.Min(z, floor.Front);
        // the side the pair's way wants them on (#3058), else the nearer one
        float near = side != 0f ? MathF.Sign(side) : leadX >= x ? 1f : -1f;
        for (int i = 0; i < 2; i++)
        {
            float px = x + (i == 0 ? near : -near) * Beside;
            if (!floor.OnDeck(px, z) || !floor.Clear(px, z)) continue;
            var way = floor.Route(leadX, leadZ, px, z);
            if (way.Count > 0 && way[^1].X == px && way[^1].Z == z) return (px, z);
        }
        return null;
    }

    /// <summary>How far beside the partner the lead stands, m.</summary>
    public const float Beside = 1.5f;
}
