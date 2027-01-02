using System;
using Godot;
using UnitSport.PaintArena;

namespace UnitSport.Bots;

// Plain C#, no Godot nodes: linked into the unit tests (PaintTacticsTests; docs/notes/bots/paint-arena.md).

/// <summary>How well a paint bot plays: from its <see cref="BotProfile"/>, the knobs its brain reads. No knob sees or hits more than a player could.</summary>
/// <param name="Reaction">Seconds from first seeing an enemy to shooting at it.</param>
/// <param name="AimDeg">The most its aim is off, degrees.</param>
/// <param name="TurnDegPerSecond">How fast it turns its view.</param>
/// <param name="FireShare">The share of the time it holds the trigger in a fight and while painting.</param>
/// <param name="ChargeChance">How often it holds a charged shot instead, at middle range.</param>
/// <param name="FightRange">How far it starts a fight, metres.</param>
/// <param name="SwimTravel">Whether it swims through own paint to get somewhere.</param>
public readonly record struct PaintSkill(float Reaction, float AimDeg, float TurnDegPerSecond, float FireShare, float ChargeChance, float FightRange,
    float RetreatHealth, float RetreatTank, bool SwimTravel)
{
    public static PaintSkill From(BotProfile p) => p.Difficulty switch
    {
        BotDifficulty.Easy => new(p.ReactionSeconds, p.AimErrorDeg * 1.8f, 130f, 0.45f, 0f, 12f, 28f, 5f, false),
        BotDifficulty.Hard => new(p.ReactionSeconds, p.AimErrorDeg, 520f, 1f, 0.2f, 18f, 45f, 12f, true),
        _ => new(p.ReactionSeconds, p.AimErrorDeg * 1.3f, 270f, 0.8f, 0.1f, 15f, 40f, 10f, true),
    };
}

/// <summary>The paint bots' decisions that need no game: angles, the stick, sight, when to run for paint, what ground is worth going to.</summary>
public static class PaintTactics
{
    /// <summary>Half the sight cone, degrees (<see cref="BotSenses.FieldOfView"/> is the whole), and how near a body is noticed all round (steps, the paint it throws).</summary>
    public const float HalfSight = 75f, NearSense = 4f, SightRange = 40f;
    /// <summary>The eye's and the pivot's height over the feet, standing.</summary>
    public const float Eye = 1.55f, Pivot = 1.45f;

    public static float YawTo(Vector3 from, Vector3 to) => MathF.Atan2(-(to.X - from.X), -(to.Z - from.Z));

    public static float PitchTo(Vector3 from, Vector3 to) => MathF.Atan2(to.Y - from.Y, MathF.Max(0.01f, new Vector2(to.X - from.X, to.Z - from.Z).Length()));

    /// <summary>The stick (x right, y back) that walks along the arena-local <paramref name="wish"/> while looking at <paramref name="yaw"/>.</summary>
    public static Vector2 Stick(Vector3 wish, float yaw)
    {
        float s = MathF.Sin(yaw), c = MathF.Cos(yaw);
        var stick = new Vector2(wish.X * c - wish.Z * s, wish.X * s + wish.Z * c);
        return stick.LengthSquared() > 1f ? stick.Normalized() : stick;
    }

    /// <summary>An angle moved toward another by at most <paramref name="step"/> radians, the short way round.</summary>
    public static float Turn(float from, float to, float step)
    {
        float d = MathF.IEEERemainder(to - from, MathF.Tau);
        return from + Math.Clamp(d, -step, step);
    }

    /// <summary>
    /// Whether an eye looking along <paramref name="yaw"/> sees a body with its feet at <paramref name="feet"/>: within range, inside the cone (or very near),
    /// and its head or its middle not behind a solid. <paramref name="aim"/> is the seen point to shoot at.
    /// </summary>
    public static bool Sees(ArenaLayout layout, Vector3 eye, float yaw, Vector3 feet, bool marmot, out Vector3 aim)
    {
        aim = feet + Vector3.Up * (marmot ? PaintTuning.MarmotHeight * 0.5f : 1.0f);
        var to = feet - eye;
        float flat = new Vector2(to.X, to.Z).Length();
        if (flat > SightRange) return false;
        if (flat > NearSense && MathF.Abs(MathF.IEEERemainder(YawTo(eye, feet) - yaw, MathF.Tau)) > HalfSight * MathF.PI / 180f) return false;
        if (!layout.Raycast(eye, aim, out _, out _, out _)) return true;
        aim = feet + Vector3.Up * (marmot ? PaintTuning.MarmotHeight * 0.9f : 1.6f);
        return !layout.Raycast(eye, aim, out _, out _, out _);
    }

    /// <summary>Whether a bot goes (or stays) in its own paint to heal and refill: in when hurt or low, out again only when well stocked.</summary>
    public static bool Retreat(bool retreating, float health, float tank, in PaintSkill skill) =>
        retreating ? health < 75f || tank < 70f : health <= skill.RetreatHealth || tank < skill.RetreatTank;

    /// <summary>The <paramref name="k"/>-th node in <paramref name="team"/>'s order: team B's is team A's turned half way round, so neither side's ties are broken in its favour.</summary>
    private static int Seen(PaintNav nav, PaintTeam team, int k) => team == PaintTeam.B ? nav.Twin(k) : k;

    /// <summary>
    /// What going to paint a block is worth: the ground to take there, less the way to it, less for every team-mate already there or heading there.
    /// </summary>
    public static float GroundScore(float value, float distance, int mates) => value / (1f + distance / 14f) / (1f + 1.6f * mates);

    /// <summary>The nearest a place to go and paint may be, metres: nearer ground is painted from where it stands.</summary>
    public const float MinMove = 3f;

    /// <summary>
    /// The node to go and paint next, or -1: the 2 m block with the most ground that is not own (the enemy's counts more), near first, away from where
    /// the team-mates are or are going (<paramref name="mates"/>: their feet and goals, <paramref name="mateCount"/> of them).
    /// </summary>
    public static int ChooseGround(PaintNav nav, PaintTeam[] owner, PaintTeam team, Vector3 from, ReadOnlySpan<Vector3> mates, int current)
    {
        int best = -1;
        float bestScore = 0f;
        for (int k = 0; k < nav.Count; k++)
        {
            int i = Seen(nav, team, k);
            if (owner[i] == team || nav.Platform(i)) continue;
            var at = nav[i];
            if (((int)MathF.Floor(MathF.Abs(at.X)) & 1) != 0 || ((int)MathF.Floor(MathF.Abs(at.Z)) & 1) != 0) continue;   // one candidate per 2 m block
            float value = 0f;
            foreach (var e in nav.EdgesOf(i))
                if (e.Step == PaintStep.Walk && owner[e.To] != team) value += owner[e.To] == PaintTeam.None ? 1f : 1.3f;
            // not where it stands: it cannot throw at its own feet, so that block would stay the best one for ever and it would never move on
            if (value <= 1f || (at.X - from.X) * (at.X - from.X) + (at.Z - from.Z) * (at.Z - from.Z) < MinMove * MinMove) continue;
            int near = 0;
            foreach (var m in mates)
                if ((m - at).LengthSquared() < 64f) near++;
            float score = GroundScore(value, (at - from).Length() + (at.Y > from.Y + 0.5f ? 6f : 0f), near);
            if (i == current) score *= 1.25f;   // no dithering between two equal blocks
            if (score > bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    /// <summary>
    /// The ground node to throw paint at from here: 2 to 10 m off, not own, in sight, the nearest to the way it faces; -1 when there is none.
    /// </summary>
    public static int PaintSpot(PaintNav nav, PaintTeam[] owner, PaintTeam team, Vector3 feet, float yaw, uint roll)
    {
        var eye = feet + Vector3.Up * Pivot;
        Span<int> top = stackalloc int[4];
        Span<float> score = stackalloc float[4];
        int n = 0;
        for (int m = 0; m < nav.Count; m++)
        {
            int i = Seen(nav, team, m);
            if (owner[i] == team) continue;
            var at = nav[i];
            float dx = at.X - feet.X, dz = at.Z - feet.Z, d2 = dx * dx + dz * dz;
            if (d2 < 4f || d2 > 100f || at.Y > feet.Y + 1.3f) continue;
            float off = MathF.Abs(MathF.IEEERemainder(YawTo(feet, at) - yaw, MathF.Tau)) / MathF.PI;
            // a small jitter by the node and the roll, so two bots side by side do not throw at the same spot
            float s = 1.2f - off + (owner[i] == PaintTeam.None ? 0f : 0.15f) - MathF.Abs(MathF.Sqrt(d2) - 5.5f) * 0.04f + ((uint)(m * 40503) ^ roll) % 97 * 0.003f;
            int k;
            if (n < 4) k = n++;
            else if (s > score[3]) k = 3;
            else continue;
            top[k] = i; score[k] = s;
            while (k > 0 && score[k] > score[k - 1]) { (score[k], score[k - 1]) = (score[k - 1], score[k]); (top[k], top[k - 1]) = (top[k - 1], top[k]); k--; }
        }
        for (int k = 0; k < n; k++)
        {
            var at = nav[top[k]] + Vector3.Up * 0.12f;
            if (!nav.Layout.Raycast(eye, at, out _, out _, out _)) return top[k];
        }
        return -1;
    }

    /// <summary>The nearest node in own paint (the whole block around it) that no seen enemy stands next to, to sink into; -1 when there is none.</summary>
    public static int Refuge(PaintNav nav, PaintTeam[] owner, PaintTeam team, Vector3 from, ReadOnlySpan<Vector3> threats)
    {
        int best = -1;
        float bd = float.MaxValue;
        for (int k = 0; k < nav.Count; k++)
        {
            int i = Seen(nav, team, k);
            if (owner[i] != team) continue;
            var at = nav[i];
            float d = (at - from).Length() + MathF.Abs(at.Y - from.Y) * 3f;
            foreach (var t in threats)
                if ((t - at).LengthSquared() < 100f) d += 20f;
            if (d >= bd) continue;
            int own = 0, all = 0;
            foreach (var e in nav.EdgesOf(i))
                if (e.Step == PaintStep.Walk) { all++; if (owner[e.To] == team) own++; }
            if (all < 3 || own * 4 < all * 3) continue;
            bd = d;
            best = i;
        }
        return best;
    }
}
