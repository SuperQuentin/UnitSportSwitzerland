using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (docs/plans/paint-arena-phase2.md section 3).

/// <summary>What <see cref="PaintRules.CheckMove"/> says about a new pose.</summary>
public enum PaintMoveVerdict { Ok, TooFast, TooHigh, ThroughWall, OutOfBounds }

/// <summary>What <see cref="PaintRules.ShotEdge"/> says about a shot's dive edge.</summary>
public enum PaintEdgeCall { Ok, Hold, Diving }

/// <summary>
/// The server's rules for one match, each a pure function so a unit test can pass and fail it (section 3 of the phase 2 design). Every
/// tolerance is a named constant here: a client that is honest on a bad link must pass, a forged one must not gain much.
/// </summary>
public static class PaintRules
{
    // ---- firing --------------------------------------------------------------------------------------------------
    /// <summary>The fire-rate budget: shots it holds, and how much faster than the weapon fires it refills (<c>HitGuard</c>'s values).</summary>
    public const float BucketDepth = 3f, BucketLeeway = 1f / 0.85f;
    /// <summary>Seconds a charge may exceed the time since the last accepted shot.</summary>
    public const double ChargeGrace = 0.15;
    /// <summary>Tank units a shot may overdraw (the server's tank is a little behind the client's).</summary>
    public const float TankSlack = 3f;
    /// <summary>The muzzle must be this near the body (m) in the last <see cref="MuzzleLookback"/> seconds, plus the distance of <see cref="MuzzleSpeedSeconds"/> at top speed.</summary>
    public const float MuzzleReach = 1.3f, ChestHeight = 1.2f;
    public const double MuzzleLookback = 0.4, MuzzleSpeedSeconds = 0.1;
    /// <summary>
    /// How long a shot waits for the replicated pose to catch up with it (the pose and the shot ride different channels), and how long after the pose moved on
    /// (the marmot went back under) a shot made before that is still told apart from one claimed while hidden.
    /// </summary>
    public const double ShotHoldMax = 0.4, EdgeGrace = 0.5;

    // ---- hits ----------------------------------------------------------------------------------------------------
    /// <summary>A claim may arrive this long (s) after the shot's own lifetime (the link's delay).</summary>
    public const double ClaimLateGrace = 0.5;
    /// <summary>How far (m) a claimed point may be from the server's own arc, and the window (s) back in which the victim must have been there.</summary>
    public const float PathSlack = 0.6f;
    public const double VictimWindow = 0.6;
    public const float VictimSlack = 0.6f, VictimSpeedSlack = 0.05f, VictimSlackMax = 1.0f;

    // ---- the dive and paint --------------------------------------------------------------------------------------
    /// <summary>Seconds a dive stays backed after the paint under it is gone, and how long standing in enemy paint goes unpunished.</summary>
    public const double DiveGrace = PaintTuning.DiveGraceSeconds;
    /// <summary>Seconds a pose may say "hidden in paint" over bare floor before the others draw and shoot it as a marmot.</summary>
    public const double ExposedAfter = 0.4;
    public const double EnemyPaintDelay = 0.2;
    /// <summary>A climb needs own paint on a wall this near (m).</summary>
    public const float ClimbReach = 0.8f;

    // ---- movement ------------------------------------------------------------------------------------------------
    /// <summary>The fastest honest speeds (m/s) and the margin a link's bunching adds; metres of slack on top of any distance.</summary>
    public const float MaxSpeed = PaintTuning.SwimSpeed, MaxClimbSpeed = 7.5f, SpeedMargin = 1.25f, PositionSlack = 1.5f;
    public const double SpeedWindow = 1.0;
    /// <summary>Two poses this close in time must not have a wall between them, tested at <see cref="BodyCentre"/> metres above the feet.</summary>
    public const double WallCheckGap = 0.1;
    public const float BodyCentre = 0.5f;
    /// <summary>Strikes that put a player back, and the seconds they are counted in; the seconds the checks pause after an entry or a respawn.</summary>
    public const int StrikesAllowed = 3;
    public const double StrikeWindow = 2.0, MovePause = 1.0;
    /// <summary>The arena's bounds grow by this much (m) before a pose is out; below this height nothing is.</summary>
    public const float BoundsMargin = 1.5f, BoundsFloor = -4f;

    // ---- teams ---------------------------------------------------------------------------------------------------
    public const int MaxPerTeam = 4, PartyImbalance = 2;

    /// <summary>The refilling fire-rate budget of one shooter.</summary>
    public struct FireBucket
    {
        private float _tokens;
        private double _at;
        private bool _started;

        /// <summary>Spends a token if there is one; they come back at <see cref="BucketLeeway"/> / <see cref="PaintTuning.FireInterval"/> a second.</summary>
        public bool TryTake(double now)
        {
            if (!_started) { _started = true; _tokens = BucketDepth; _at = now; }
            _tokens = MathF.Min(BucketDepth, _tokens + (float)Math.Max(0, now - _at) * BucketLeeway / PaintTuning.FireInterval);
            _at = now;
            if (_tokens < 1f) return false;
            _tokens -= 1f;
            return true;
        }
    }

    /// <summary>What a charge may be: what the time since the last accepted shot allows (plus <see cref="ChargeGrace"/>), never more than asked.</summary>
    public static float ClampCharge(float charge, double sinceLastShot) =>
        charge <= 0f ? 0f : MathF.Min(charge, (float)((sinceLastShot + ChargeGrace) / PaintTuning.ChargeSeconds));

    /// <summary>The muzzle is near the body's chest in the last <see cref="MuzzleLookback"/> seconds and a ray from the chest to it meets no wall.</summary>
    public static bool MuzzleOk(ArenaLayout layout, PaintHistory history, Vector3 muzzle, double now)
    {
        float reach = MuzzleReach + (float)(MaxSpeed * SpeedMargin * MuzzleSpeedSeconds);
        if (history.Count == 0 || !history.Within(muzzle, now - MuzzleLookback, now, reach)) return false;
        var last = history.Last.Feet + Vector3.Up * ChestHeight;
        return !layout.Raycast(last, muzzle, out _, out _, out _);
    }

    /// <summary>
    /// A shot ordered with the replicated pose (#2408): the shooter's message says how many dive edges (goes under, comes up; mod 16) its body had made when the shot left.
    /// <see cref="PaintEdgeCall.Ok"/>: the pose of that edge is up (not diving), and still the latest or just left. <see cref="PaintEdgeCall.Hold"/>: the pose has not reached
    /// that edge yet, the shot waits for it. <see cref="PaintEdgeCall.Diving"/>: the pose of that edge dives, or the edge is long gone: a marmot does not shoot, and a shot that
    /// claims an edge the replicated pose never showed up is never accepted. <paramref name="dive"/> and <paramref name="seen"/> are indexed by edge (16).
    /// </summary>
    public static PaintEdgeCall ShotEdge(int edge, int last, ReadOnlySpan<bool> dive, ReadOnlySpan<double> seen, double now)
    {
        if ((uint)edge >= 16u || (uint)last >= 16u) return PaintEdgeCall.Diving;
        int ahead = (edge - last) & 15;
        if (ahead == 0) return dive[edge] ? PaintEdgeCall.Diving : PaintEdgeCall.Ok;
        if (ahead <= 3) return PaintEdgeCall.Hold;
        // the pose has moved on since the shot left: fine when the shot's own edge was up and the pose left it only just now
        // (the pose is sent at 30 Hz and a stalled frame sends fewer: the edge of a short pop may never have been seen, so its state is the one of the latest pose flipped once per
        // edge since, every edge being a flip, and the time it was left is bounded by when the latest pose came)
        int behind = 16 - ahead;
        if (behind > 2 || dive[last] ^ ((behind & 1) == 1)) return PaintEdgeCall.Diving;
        return now - seen[last] <= EdgeGrace ? PaintEdgeCall.Ok : PaintEdgeCall.Diving;
    }

    /// <summary>Whether a claim for a shot accepted at <paramref name="acceptedAt"/> can still be made at <paramref name="now"/>.</summary>
    public static bool ClaimInTime(double acceptedAt, double now, int ageSteps) =>
        now - acceptedAt <= PaintTuning.ShotLifetime + ClaimLateGrace && ageSteps <= (int)MathF.Ceiling(PaintTuning.ShotLifetime / PaintArc.StepSeconds);

    /// <summary>The claimed point is on the shot's own arc after <paramref name="ageSteps"/> steps (the arc not ended on a face before), within <see cref="PathSlack"/>.</summary>
    public static bool PathOk(ArenaLayout layout, Vector3 muzzle, Vector3 dir, PaintTeam team, float charge, int ageSteps, Vector3 point)
    {
        if (!PaintArc.PointAfter(layout, muzzle, dir, team, charge, ageSteps, out var prev, out var pos)) return false;
        return PaintHistory.AxisDistance(point, prev, pos, 0f) <= PathSlack;
    }

    /// <summary>The victim's body was at the claimed point within the last <see cref="VictimWindow"/> seconds (its speed widens the margin, to at most <see cref="VictimSlackMax"/>).</summary>
    public static bool VictimThere(PaintHistory history, Vector3 point, double now) =>
        history.Within(point, now - VictimWindow, now, MathF.Min(VictimSlackMax, VictimSlack + history.Speed() * VictimSpeedSlack));

    /// <summary>A victim whose dive was backed by paint for the whole window cannot be hit.</summary>
    public static bool VictimHidden(PaintHistory history, double now) => history.HiddenThroughout(now - VictimWindow, now);

    /// <summary>
    /// Whether a dive is backed by paint here: a swimmer needs at least the stay share of the disc under its feet to be its team's, a climber its team's
    /// paint on a wall within <see cref="ClimbReach"/> (wall direction 0..3: +x, -x, +z, -z). The caller adds <see cref="DiveGrace"/>.
    /// </summary>
    public static bool DivePainted(PaintGrid grid, Vector3 feet, PaintTeam team, bool climbing, int wallDir)
    {
        if (!climbing) return PaintDiveRules.OwnFraction(grid, feet, team) >= PaintTuning.DiveStayFraction;
        var n = wallDir switch { 0 => Vector3.Left, 1 => Vector3.Right, 2 => Vector3.Forward, _ => Vector3.Back };   // the wall's normal faces the climber
        return grid.Near(feet + Vector3.Up * ChestHeight, n, ClimbReach, out _) == team;
    }

    /// <summary>Whether a pose, <paramref name="now"/>, is a possible move from the last pose in the history: speed, climb rate, walls and the arena's bounds.</summary>
    public static PaintMoveVerdict CheckMove(ArenaLayout layout, PaintHistory history, Vector3 feet, double now)
    {
        var box = layout.Bounds.Grow(BoundsMargin);
        if (feet.X < box.Position.X || feet.X > box.End.X || feet.Z < box.Position.Z || feet.Z > box.End.Z || feet.Y < BoundsFloor || feet.Y > box.End.Y)
            return PaintMoveVerdict.OutOfBounds;
        if (history.Count == 0) return PaintMoveVerdict.Ok;
        var last = history.Last;
        if (now - last.T < WallCheckGap
            && layout.Raycast(last.Feet + Vector3.Up * BodyCentre, feet + Vector3.Up * BodyCentre, out _, out _, out _))
            return PaintMoveVerdict.ThroughWall;
        var verdict = PaintMoveVerdict.Ok;
        // against the last pose and against the pose a second ago: a burst of small moves adds up too
        for (int k = 0; k < 2 && verdict == PaintMoveVerdict.Ok; k++)
        {
            PaintHistory.Sample from;
            if (k == 0) from = last;
            else if (!history.Since(now - SpeedWindow, out from)) break;
            double dt = Math.Max(0.0, now - from.T);
            float flat = new Vector2(feet.X - from.Feet.X, feet.Z - from.Feet.Z).Length();
            if (flat > MaxSpeed * SpeedMargin * dt + PositionSlack) verdict = PaintMoveVerdict.TooFast;
            else if (feet.Y - from.Feet.Y > MaxClimbSpeed * SpeedMargin * dt + PositionSlack) verdict = PaintMoveVerdict.TooHigh;
        }
        return verdict;
    }

    /// <summary>
    /// The team a player of <paramref name="party"/> (0 = none) joins: the team holding most of its party if it has a seat and does not run
    /// <see cref="PartyImbalance"/> ahead, else the smaller team (a tie: A); <see cref="PaintTeam.None"/> when both are full. A late joiner
    /// (<paramref name="late"/>) always takes the smaller team.
    /// </summary>
    public static PaintTeam TeamFor(IEnumerable<(PaintTeam Team, int Party)> roster, int party, bool late)
    {
        int a = 0, b = 0, mateA = 0, mateB = 0;
        foreach (var (team, p) in roster)
        {
            if (team == PaintTeam.A) { a++; if (party != 0 && p == party) mateA++; }
            else if (team == PaintTeam.B) { b++; if (party != 0 && p == party) mateB++; }
        }
        PaintTeam smaller = a <= b ? PaintTeam.A : PaintTeam.B;
        PaintTeam pick = smaller;
        if (!late && mateA + mateB > 0)
        {
            var want = mateA >= mateB ? PaintTeam.A : PaintTeam.B;
            int mine = want == PaintTeam.A ? a : b, other = want == PaintTeam.A ? b : a;
            if (mine < MaxPerTeam && mine + 1 - other <= PartyImbalance) pick = want;
        }
        int count = pick == PaintTeam.A ? a : b;
        if (count < MaxPerTeam) return pick;
        var rest = pick == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        return (rest == PaintTeam.A ? a : b) < MaxPerTeam ? rest : PaintTeam.None;
    }
}
