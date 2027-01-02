using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests. What a match shows, decided from numbers (#2408 phase 2, steps 13 and 15):
// the other players' bodies, the top-centre clock and roster, the reveal's bar and the results table.

/// <summary>What the player sees and hears of another body this frame (see <see cref="PaintRemote.Of"/>).</summary>
public readonly record struct PaintShown(bool Figure, bool Marmot, bool Bump, bool Tag, bool Steps, bool Concealed);

/// <summary>The decisions behind the other players' bodies in a match, from the replicated pose and what the server said about it.</summary>
public static class PaintRemote
{
    /// <summary>The longest a body stays hidden after the server brought it back, whether or not it reached its spawn (the interpolator glides in the meantime).</summary>
    public const double HoldAfterUp = 1.2;
    /// <summary>The least it stays hidden after the server brought it back: the body copy's interpolation delay and a little more.</summary>
    public const double HoldAtLeast = 0.35;
    /// <summary>A body this close to its spawn (m) has arrived.</summary>
    public const float Arrived = 1.5f;
    /// <summary>A body that just shot is drawn up for this long (s): the stay-up after its last shot and the pose that confirms it.</summary>
    public const double ShotShowSeconds = PaintTuning.ShootStayUp + 0.2;

    /// <summary>
    /// What is shown of a body. <paramref name="alive"/>: the pose says so, the server's events say so, and it is no longer gliding to its spawn.
    /// <paramref name="exposed"/>: the server's own paint check said this swimmer has none under it, whatever its pose claims, so it is a marmot in plain view.
    /// Standing: the figure with its marker; a marmot (diving off paint, or exposed): the marmot; a swimmer in paint: <b>nothing</b> (no figure, tag, steps,
    /// bubble or marker on any map) unless it moves faster than <see cref="PaintTuning.BumpSpeed"/>, which shows the bump and its wake. A splatted body shows
    /// nothing either. An enemy's name tag is never shown; a teammate's, only while the body itself is.
    /// </summary>
    public static PaintShown Of(in PaintPose pose, bool alive, bool exposed, float speed, bool teammate)
    {
        if (!alive) return new PaintShown(false, false, false, false, false, true);
        bool swimming = pose.Dive && pose.InPaint && !exposed;
        bool standing = !pose.Dive;
        bool marmot = pose.Dive && !swimming;
        bool bump = swimming && speed >= PaintTuning.BumpSpeed;
        return new PaintShown(standing, marmot, bump, teammate && !swimming, standing, swimming);
    }

    /// <summary>Whether a body brought back at <paramref name="upAt"/> may be drawn again: it stayed hidden long enough and reached its spawn, or the wait ran out.</summary>
    public static bool Settled(double now, double upAt, float distanceToSpawn)
    {
        double since = now - upAt;
        if (since < HoldAtLeast) return false;
        return distanceToSpawn <= Arrived || since >= HoldAfterUp;
    }

    // ---- the wall direction in the pose: 2 bits, the side of its wall a climbing body is on ----

    /// <summary>The 2-bit direction of a wall's outward normal (arena-local): 0 -x, 1 +x, 2 -z, 3 +z.</summary>
    public static int WallDir(Vector3 normal) =>
        MathF.Abs(normal.X) > MathF.Abs(normal.Z) ? (normal.X < 0f ? 0 : 1) : (normal.Z < 0f ? 2 : 3);

    /// <summary>The wall's outward normal for a 2-bit direction (the opposite of <see cref="WallDir"/>).</summary>
    public static Vector3 WallNormal(int dir) => (dir & 3) switch
    {
        0 => new Vector3(-1f, 0f, 0f),
        1 => new Vector3(1f, 0f, 0f),
        2 => new Vector3(0f, 0f, -1f),
        _ => new Vector3(0f, 0f, 1f),
    };

    // ---- the aim pitch, 6 bits above the pose (about 2.4 degrees a step, so a steady aim sends nothing) ----

    public const float AimRange = 1.3f;
    private const int AimMax = (1 << PaintPose.AimBits) - 1;

    /// <summary>The view pitch (rad, + up) as a step 0..63, the ends of <see cref="AimRange"/>.</summary>
    public static int EncodeAim(float pitch) => (int)MathF.Round((Math.Clamp(pitch, -AimRange, AimRange) + AimRange) / (2f * AimRange) * AimMax);

    public static float DecodeAim(int bits) => Math.Clamp(bits, 0, AimMax) / (float)AimMax * (2f * AimRange) - AimRange;

    /// <summary>Whether a swimmer's pose shows it hidden to the others when the server said nothing against it: what a shooter's client may skip when it aims.</summary>
    public static bool HidesInPaint(in PaintPose pose, bool exposed) => pose.Dive && pose.InPaint && !exposed;
}

/// <summary>One seat of the roster at the top of a match's HUD.</summary>
public enum PaintSeat : byte { Empty, Up, Down }

/// <summary>What the top-centre clock says this instant.</summary>
public readonly record struct PaintClockState(string Text, int Count, bool Go, int LastSecond, bool Danger);

/// <summary>The top-centre HUD of a match as numbers: the clock, the countdown figure, the last-seconds cue and the four seats of each side.</summary>
public static class PaintMatchHud
{
    public const int Seats = 4;
    /// <summary>The seconds before the end that the clock turns urgent and ticks.</summary>
    public const int LastSeconds = 10;
    /// <summary>How long "Go" stays after the countdown ends, s.</summary>
    public const double GoSeconds = 1.0;

    /// <summary><c>m:ss</c>, rounded up so the clock reads 0:01 until the very end.</summary>
    public static string Mmss(double seconds)
    {
        int t = Math.Max(0, (int)Math.Ceiling(seconds));
        return $"{(t / 60).ToString(CultureInfo.InvariantCulture)}:{(t % 60).ToString("00", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The clock for a game at <paramref name="now"/>: the full length and a 5-4-3-2-1 before the start, the time left while playing (urgent and ticking in the last ten seconds), then nothing.</summary>
    public static PaintClockState Clock(PaintMatchState g, double now)
    {
        switch (g.Phase)
        {
            case PaintPhase.Countdown:
                return new PaintClockState(Mmss(g.EndsAt - g.PlayingAt), Math.Max(1, (int)Math.Ceiling(g.PlayingAt - now)), false, 0, false);
            case PaintPhase.Playing:
            {
                double left = g.EndsAt - now;
                bool go = now - g.PlayingAt < GoSeconds;
                int last = left > 0 && left <= LastSeconds ? (int)Math.Ceiling(left) : 0;
                return new PaintClockState(Mmss(left), 0, go, last, last > 0);
            }
            default:
                return new PaintClockState("", 0, false, 0, false);
        }
    }

    /// <summary>The seats of one side, in slot order: who is in, and who is splatted just now. A player who left shows empty.</summary>
    public static void SeatsOf(PaintMatchState g, PaintTeam team, Func<int, bool> alive, Span<PaintSeat> into)
    {
        into.Clear();
        // in slot order without a sort or an allocation: the HUD asks every few frames
        int n = 0, last = -1;
        var members = g.Members;
        while (n < into.Length)
        {
            PaintMember? next = null;
            for (int j = 0; j < members.Count; j++)
                if (members[j].Team == team && members[j].Slot > last && (next == null || members[j].Slot < next.Slot)) next = members[j];
            if (next == null) break;
            last = next.Slot;
            into[n++] = !next.Present ? PaintSeat.Empty : alive(next.Slot) ? PaintSeat.Up : PaintSeat.Down;
        }
    }
}

/// <summary>One row of the results table.</summary>
public readonly record struct PaintResultRow(int Slot, string Name, PaintTeam Team, int Painted, int Hits, int Downs, bool Me, bool Left, bool Bot = false);

/// <summary>The reveal and the results as numbers: the percentages, the bar, the winner's line and the table.</summary>
public static class PaintResults
{
    /// <summary>The share of the scoring cells a team holds, in tenths of a percent (rounded), for a bar and a line.</summary>
    public static int Permille(int cells, int scoring) => scoring <= 0 ? 0 : (int)Math.Round(1000.0 * Math.Clamp(cells, 0, scoring) / scoring);

    public static string Percent(int permille) => (permille / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + " %";

    /// <summary>How far the bar has filled at <paramref name="t"/> (0..1 through the reveal): nothing for the first tenth, full by 0.6, eased out.</summary>
    public static float Fill(float t)
    {
        float k = Math.Clamp((t - 0.1f) / 0.5f, 0f, 1f);
        return 1f - (1f - k) * (1f - k);
    }

    /// <summary>The winner is named from this point of the reveal on.</summary>
    public const float NameAt = 0.68f;

    public static float Progress(PaintMatchState g, double now) =>
        (float)Math.Clamp((now - (g.RevealEnds - PaintMatchState.RevealSeconds)) / PaintMatchState.RevealSeconds, 0.0, 1.0);

    /// <summary>The winner's line for a viewer on <paramref name="mine"/>.</summary>
    public static string Winner(PaintMatchState g, PaintTeam mine)
    {
        if (g.Winner == PaintTeam.None) return g.Forfeit ? "No one is left: a draw" : "A draw";
        string who = g.Winner == mine ? "Your team wins" : $"Team {g.Winner} wins";
        return g.Forfeit ? who + " (the others left)" : who;
    }

    /// <summary>The rows, the winning team first (a draw: the viewer's), each team by ground painted, then splats.</summary>
    public static List<PaintResultRow> Table(PaintMatchState g, long me)
    {
        var first = g.Winner != PaintTeam.None ? g.Winner : (g.Find(me)?.Team ?? PaintTeam.A);
        return g.Members
            .Select(m => new PaintResultRow(m.Slot, m.Name, m.Team, m.Painted, m.Hits, m.Downs, m.Peer == me, !m.Present, m.Bot))
            .OrderBy(r => r.Team == first ? 0 : 1).ThenByDescending(r => r.Painted).ThenByDescending(r => r.Hits).ThenBy(r => r.Slot)
            .ToList();
    }

    /// <summary>Ground painted as square metres (a cell is 0.25 m a side).</summary>
    public static int Metres(int cells) => (int)Math.Round(cells * PaintGrid.Cell * PaintGrid.Cell);
}
