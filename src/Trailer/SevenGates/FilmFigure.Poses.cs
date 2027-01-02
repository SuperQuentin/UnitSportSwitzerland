using System;
using Godot;
using UnitSport.Avatar;
using UnitSport.Combat;

namespace UnitSport.Trailer;

// The moves. Joints are in the rig's author space, HumanMeshBuilder.Joint order. A Body is written in the figure's own
// terms: x to its right, y up, z ahead; "R" its right side (the rig's left, the phone hand), "L" its left (the sword hand).
public sealed partial class FilmFigure
{
    private const float UpperArm = 0.271f, Forearm = 0.245f, Thigh = 0.435f, Shin = 0.415f, Ankle = 0.085f;

    /// <summary>Beyond the joints: the head turned and lifted, the sword's size and the way its blade points (x right, y up, z ahead).</summary>
    private readonly record struct Extra(float Gaze = 0f, float Lift = 0f, float Sword = 1f, Vector3 Blade = default,
        Vector3 PalmPhone = default, Vector3 PalmSword = default, float Roll = 1f)
    {
        /// <summary>Which way the right and left hands' fingers point (x right, y up, z ahead); zero: on along the forearm.</summary>
        public Vector3 AimR { get; init; }
        public Vector3 AimL { get; init; }
    }

    private struct Body
    {
        public Vector3 Hip;
        /// <summary>Trunk: bent forward, to the right, turned to the left (rad); Hunch bends the chest further.</summary>
        public float Lean, Roll, Twist, Hunch;
        /// <summary>Head: chin down, cocked to the right (rad).</summary>
        public float Nod, Tilt;
        /// <summary>Hands from their shoulders: out, up, ahead (the trunk's own axes).</summary>
        public Vector3 HandR, HandL, ElbowR, ElbowL;
        /// <summary>Ankles: out from the middle, height, ahead. Toe: how far the toes point down, m.</summary>
        public Vector3 FootR, FootL, KneeR, KneeL;
        public float ToeR, ToeL;

        public static Body Stand() => new()
        {
            Hip = new(0f, 0.95f, 0f),
            HandR = new(0.045f, -0.50f, 0.03f), HandL = new(0.045f, -0.50f, 0.03f),
            ElbowR = new(0.3f, -0.2f, -1f), ElbowL = new(0.3f, -0.2f, -1f),
            FootR = new(0.11f, Ankle, 0f), FootL = new(0.11f, Ankle, 0f),
            KneeR = new(0.15f, 0f, 1f), KneeL = new(0.15f, 0f, 1f),
        };
    }

    private static void Solve(in Body b, Span<Vector3> j)
    {
        var right = new Vector3(Mathf.Cos(b.Twist), 0f, Mathf.Sin(b.Twist));
        var ahead = new Vector3(-right.Z, 0f, right.X);
        var up = Vector3.Up;
        void Bend(ref Vector3 u, ref Vector3 toward, float a)
        {
            var (nu, nt) = (u * Mathf.Cos(a) + toward * Mathf.Sin(a), toward * Mathf.Cos(a) - u * Mathf.Sin(a));
            (u, toward) = (nu, nt);
        }
        Bend(ref up, ref ahead, b.Lean);
        Bend(ref up, ref right, b.Roll);
        var waist = b.Hip + up * 0.125f;
        var chestUp = up;
        var chestAhead = ahead;
        Bend(ref chestUp, ref chestAhead, b.Hunch * 0.5f);
        var chest = waist + chestUp * 0.255f;
        Bend(ref chestUp, ref chestAhead, b.Hunch * 0.5f);
        var neck = chest + chestUp * 0.18f;
        var head = chestUp;
        var headAhead = chestAhead;
        Bend(ref head, ref headAhead, b.Nod - (b.Lean + b.Hunch) * 0.55f);   // the eyes stay up when the back bends
        var headSide = right;
        Bend(ref head, ref headSide, b.Tilt);

        j[0] = neck + head * 0.255f;
        j[1] = neck + head * 0.065f;
        j[2] = neck;
        j[3] = chest;
        j[4] = waist;
        j[5] = b.Hip;
        var shoulderR = chest + chestUp * 0.10f + right * 0.18f;
        var shoulderL = chest + chestUp * 0.10f - right * 0.18f;
        Arm(j, 6, shoulderR, 1f, b.HandR, b.ElbowR, right, chestUp, chestAhead);
        Arm(j, 9, shoulderL, -1f, b.HandL, b.ElbowL, right, chestUp, chestAhead);
        var hips = new Vector3(Mathf.Cos(b.Twist * 0.4f), 0f, Mathf.Sin(b.Twist * 0.4f)) * 0.09f;
        Leg(j, 12, b.Hip + hips - Vector3.Up * 0.03f, 1f, b.FootR, b.KneeR, b.ToeR);
        Leg(j, 16, b.Hip - hips - Vector3.Up * 0.03f, -1f, b.FootL, b.KneeL, b.ToeL);
        for (int i = 0; i < 20; i++) j[i].X = -j[i].X;   // to author space
    }

    private static void Arm(Span<Vector3> j, int at, Vector3 shoulder, float side, Vector3 hand, Vector3 elbow, Vector3 right, Vector3 up, Vector3 ahead)
    {
        var to = right * (side * hand.X) + up * hand.Y + ahead * hand.Z;
        float reach = (UpperArm + Forearm) * 0.995f;
        if (to.Length() > reach) to = to.Normalized() * reach;
        var wrist = shoulder + to;
        var hint = right * (side * elbow.X) + up * elbow.Y + ahead * elbow.Z;
        j[at] = shoulder;
        j[at + 1] = Limb.Solve(shoulder, wrist, UpperArm, Forearm, hint);
        j[at + 2] = wrist;
    }

    private static void Leg(Span<Vector3> j, int at, Vector3 hip, float side, Vector3 foot, Vector3 knee, float toe)
    {
        var ankle = new Vector3(side * foot.X, foot.Y, foot.Z);
        j[at] = hip;
        j[at + 1] = Limb.Solve(hip, ankle, Thigh, Shin, new Vector3(side * knee.X, knee.Y, knee.Z));
        j[at + 2] = ankle;
        // the toes ahead, pointing down by as much as asked (never under the floor when the foot is on it)
        var t = new Vector3(side * 0.012f, -0.045f - toe, Mathf.Sqrt(Mathf.Max(0.0004f, 0.021f - toe * toe)));
        j[at + 3] = ankle + t;
    }

    private static float Smooth(float a, float b, float x)
    {
        float u = Mathf.Clamp((x - a) / (b - a), 0f, 1f);
        return u * u * (3f - 2f * u);
    }

    // ---- blending and proportions ----

    private static void Mix(ReadOnlySpan<Vector3> from, Span<Vector3> to, float e)
    {
        for (int i = 0; i < 20; i++) to[i] = from[i].Lerp(to[i], e);
        // halfway between two poses a limb is shorter than itself: its ends kept, the middle joint solved again
        Relimb(to, 6, UpperArm, Forearm);
        Relimb(to, 9, UpperArm, Forearm);
        Relimb(to, 12, Thigh, Shin);
        Relimb(to, 16, Thigh, Shin);
    }

    private static void Relimb(Span<Vector3> j, int at, float upper, float lower)
    {
        var bend = j[at + 1] - (j[at] + j[at + 2]) * 0.5f;
        j[at + 1] = Limb.Solve(j[at], j[at + 2], upper, lower, bend);
    }

    private void Proportion(Span<Vector3> j)
    {
        if (_legs == 1f && _arms == 1f && _head == 1f) return;
        var hip = j[5];
        float trunk = Mathf.Lerp(1f, _legs, 0.5f);
        var moved = hip with { Y = hip.Y * _legs, Z = hip.Z * _legs };
        for (int i = 0; i < 12; i++) j[i] = moved + (j[i] - hip) * trunk;
        for (int i = 12; i < 20; i++) j[i] = j[i] with { Y = j[i].Y * _legs, Z = j[i].Z * _legs };
        foreach (int s in (ReadOnlySpan<int>)[6, 9])
        {
            var elbow = j[s] + (j[s + 1] - j[s]) * (_arms / trunk);
            j[s + 2] = elbow + (j[s + 2] - j[s + 1]) * (_arms / trunk);
            j[s + 1] = elbow;
        }
        j[0] = j[1] + (j[0] - j[1]) * (_head / trunk);
    }

    // ---- the moves ----

    /// <summary>Beat <paramref name="i"/>'s move at time <paramref name="t"/>, as joints.</summary>
    private void Evaluate(int i, double t, float phase, Span<Vector3> j, out Extra extra)
    {
        // cut and burnt, it stays as it was when the blow landed
        while (i > 0 && _beats[i].Move is Move.Severed or Move.Burn)
        {
            t = _beats[i].T;
            i--;
            phase = _phase[i] + Cycles(_beats[i].Move, _speed[i], (float)(t - _beats[i].T));
        }
        var move = _beats[i].Move;
        float s = (float)Math.Max(0.0, t - _beats[i].T), time = (float)t + _seed * 7f;
        extra = new Extra(Sword: 1f);
        var b = Body.Stand();
        float breath = Mathf.Sin(time * 2.1f);
        if (Part2(move, s, time, j, ref extra) || Part3(move, s, time, phase, _speed[i], j) || Part7(move, s, time, j, ref extra)) return;
        switch (move)
        {
            case Move.Walk or Move.Run or Move.Flee:
                float v = _speed[i] < HumanMeshBuilder.StandingSpeed ? 0f : _speed[i];
                HumanMeshBuilder.FilmGait(v, Mathf.PosMod(phase, 1f), j);
                if (move == Move.Flee) FleeArms(j, phase, ref extra, time);
                return;
            case Move.SwordStrike:
                extra = new Extra(Gaze: 0f, Sword: 1f, Blade: Strike(s, j));
                return;
            case Move.SwordRise:
                Kneeling(ref b, -0.15f);
                b.HandL = new(0.32f, -0.40f, 0.14f);
                float rise = Smooth(0.6f, 1.5f, s);
                Solve(b, j);
                if (rise > 0f)
                {
                    Span<Vector3> low = stackalloc Vector3[20];
                    j.CopyTo(low);
                    Solve(SwordReady(), j);
                    Mix(low, j, rise);
                }
                extra = new Extra(Sword: Smooth(0.15f, 0.7f, s), Blade: new Vector3(-0.6f, -0.8f, 0.5f).Lerp(new Vector3(0.3f, 0.75f, 0.6f), rise));
                return;
            case Move.SwordAfter:
                // the cut ended: deep on the front leg, turned through, the blade out low behind the line of the blow
                b = SwordKey(2);
                b.Hip.Y += 0.004f * breath;
                b.HandL = new(-0.26f, -0.30f, 0.30f);
                Solve(b, j);
                extra = new Extra(Gaze: 0.45f, Blade: new Vector3(0.9f, -0.35f, -0.1f));
                return;
            case Move.Stand:
                b.Hip.Y += 0.004f * breath;
                b.HandR.Z += 0.008f * breath; b.HandL.Z += 0.008f * breath;
                break;
            case Move.LookUp:
                b.Lean = -0.07f; b.Nod = -0.28f;
                b.HandR = new(0.10f, -0.48f, 0.06f); b.HandL = new(0.10f, -0.48f, 0.06f);
                b.FootL.Z = 0.10f; b.FootR.Z = -0.08f;
                extra = new Extra(Lift: 0.20f);
                break;
            case Move.PhoneUp:
                b.HandR = new(-0.04f, 0.20f, 0.38f); b.ElbowR = new(0.5f, -1f, 0f);
                b.Lean = -0.04f; b.Nod = -0.12f;
                b.HandR.Y += 0.008f * breath;
                b.FootL.Z = 0.12f;
                break;
            case Move.HoldPhone:
                b.HandR = new(-0.13f, -0.20f, 0.30f); b.ElbowR = new(0.6f, -1f, -0.2f);
                b.Nod = 0.50f; b.Lean = 0.05f;
                break;
            case Move.HoldOut:
                float out_ = Smooth(0f, 0.45f, s);
                b.HandR = new Vector3(-0.10f, -0.2f, 0.28f).Lerp(new Vector3(-0.03f, -0.01f, 0.51f), out_); b.ElbowR = new(0.5f, -1f, 0f);
                b.Lean = 0.10f * out_; b.Nod = 0.02f; b.Twist = 0.20f * out_;
                b.FootR.Z = 0.20f; b.FootL.Z = -0.12f; b.Hip.Y = 0.93f;
                break;
            case Move.Cower:
                float down = Smooth(0f, 0.35f, s), tremble = Mathf.Sin(time * 34f) * 0.006f * down;
                b.Hip = new(tremble, 0.46f, -0.12f);
                b.Lean = 0.62f; b.Hunch = 0.45f; b.Nod = 0.75f;
                b.FootR = new(0.14f, Ankle, 0.08f); b.FootL = new(0.14f, 0.12f, -0.14f); b.ToeL = 0.04f;
                b.KneeR = new(0.35f, 0f, 1f); b.KneeL = new(0.35f, 0f, 1f);
                // both hands clapped to the sides of the skull, clear of the hair
                b.HandR = new(0.13f, 0.43f, 0.04f); b.HandL = new(0.13f, 0.40f, 0.08f);
                b.ElbowR = new(1f, 0.1f, 0.6f); b.ElbowL = new(1f, 0.1f, 0.6f);
                extra = new Extra(Gaze: 0.25f);
                break;
            case Move.Shield:
                float wide = Smooth(0f, 0.3f, s);
                b.Hip = new(0f, 0.95f - 0.17f * wide, 0f);
                b.Lean = 0.20f; b.Hunch = 0.10f;
                b.FootR = new(0.27f, Ankle, 0.10f); b.FootL = new(0.27f, Ankle, -0.10f);
                b.KneeR = new(0.5f, 0f, 1f); b.KneeL = new(0.5f, 0f, 1f);
                b.HandR = new(0.36f, -0.28f, -0.12f); b.HandL = new(0.36f, -0.28f, -0.12f);
                b.ElbowR = new(0.3f, -0.3f, -1f); b.ElbowL = new(0.3f, -0.3f, -1f);
                b.Nod = 0.05f;
                extra = new Extra(Gaze: 1.0f * wide);
                break;
            case Move.Hit:
                float hit = Smooth(0f, 0.12f, s) * (1f - 0.45f * Smooth(0.3f, 1.0f, s));
                b.Hip = new(0f, 0.95f - 0.12f * hit, -0.16f * hit);
                b.Lean = -0.42f * hit; b.Twist = -0.35f * hit; b.Roll = 0.12f * hit; b.Nod = -0.55f * hit; b.Tilt = 0.25f * hit;
                b.HandR = new(0.34f, -0.50f + 0.62f * hit, 0.05f + 0.22f * hit);
                b.HandL = new(0.40f, -0.50f + 0.45f * hit, 0.05f - 0.15f * hit);
                b.FootR = new(0.13f, Ankle + 0.24f * hit, 0.26f * hit); b.ToeR = -0.05f * hit;
                b.FootL = new(0.16f, Ankle, -0.30f * hit);
                break;
            case Move.Kneel:
                Kneeling(ref b, 0.55f);
                b.Hip.Y += 0.006f * breath;
                break;
            case Move.KneelLookUp:
                Kneeling(ref b, -0.35f);
                b.Lean = 0.10f;
                extra = new Extra(Lift: 0.25f);
                break;
            case Move.Drop:
                // falling: arms trailing up, legs loose under it
                float w = Mathf.Sin(time * 7f);
                b.Lean = 0.22f; b.Hunch = 0.2f; b.Nod = 0.35f; b.Roll = 0.08f * w;
                b.HandR = new(0.30f, 0.36f + 0.04f * w, -0.10f); b.HandL = new(0.36f, 0.28f - 0.04f * w, 0.02f);
                b.ElbowR = new(1f, 0f, -0.3f); b.ElbowL = new(1f, 0f, -0.3f);
                b.FootR = new(0.20f, 0.36f, 0.18f + 0.04f * w); b.FootL = new(0.22f, 0.20f, -0.22f - 0.04f * w);
                b.ToeR = 0.08f; b.ToeL = 0.10f;
                break;
            case Move.Land:
                Landing(ref b, s);
                break;
            case Move.Stalk:
                Stalking(ref b, phase, _speed[i] < 0.05f ? 0f : 1f, time);
                break;
            case Move.Tilt:
                Stalking(ref b, _seed, 0f, time);
                float snap = Smooth(0f, 0.22f, s);
                float over = Mathf.Sin(Mathf.Pi * Mathf.Clamp(s / 0.4f, 0f, 1f)) * 0.12f;
                b.Tilt = 0.55f * snap + over; b.Lean = 0.22f; b.Hunch = 0.2f; b.Nod = 0.12f;
                // a claw held up, ticking down an unseen list
                float line = Mathf.Floor(s * 2.2f) % 4f;
                b.HandR = new Vector3(0.04f, -0.48f, 0.12f).Lerp(new Vector3(-0.05f, 0.04f - 0.05f * line, 0.40f), Smooth(0.2f, 0.7f, s));
                b.ElbowR = new(0.7f, -1f, 0f);
                extra = new Extra(Gaze: 0.12f * snap);
                break;
            case Move.ClawRaise:
                Stalking(ref b, _seed, 0f, time);
                Raised(ref b, Smooth(0f, 0.7f, s));
                b.HandR.X += 0.01f * Mathf.Sin(time * 26f) * Smooth(0.6f, 0.9f, s);
                break;
            case Move.ClawStrike:
                Stalking(ref b, _seed, 0f, time);
                Raised(ref b, 1f);
                float coil = Smooth(0f, 0.28f, s) * (1f - Smooth(0.30f, 0.40f, s));
                b.Twist -= 0.25f * coil; b.Lean -= 0.12f * coil; b.HandR.Z -= 0.12f * coil;
                float cut = Smooth(0.30f, 0.44f, s);
                var low_ = b;
                low_.Hip = new(0f, 0.68f, 0.18f);
                low_.Lean = 0.62f; low_.Twist = 0.60f; low_.Nod = -0.15f; low_.Roll = -0.10f;
                low_.HandR = new(-0.30f, -0.36f, 0.40f); low_.ElbowR = new(1f, 0.2f, 0f);
                low_.HandL = new(0.34f, -0.02f, -0.34f);
                low_.FootR = new(0.16f, Ankle, 0.52f); low_.FootL = new(0.24f, 0.13f, -0.38f); low_.ToeL = 0.04f;
                Span<Vector3> high = stackalloc Vector3[20];
                Solve(b, high);
                Solve(low_, j);
                Mix(high, j, cut);
                return;
        }
        Solve(b, j);
    }

    private static void Kneeling(ref Body b, float nod)
    {
        b.Hip = new(0f, 0.51f, -0.02f);
        b.Lean = 0.22f; b.Hunch = 0.12f; b.Nod = nod;
        b.FootR = new(0.14f, Ankle, 0.38f); b.KneeR = new(0.2f, 0.3f, 1f);
        b.FootL = new(0.12f, 0.12f, -0.42f); b.KneeL = new(0.1f, -1f, 0.5f); b.ToeL = 0.10f;
        // the right hand on the raised knee, the left hanging to the floor
        b.HandR = new(0.01f, -0.33f, 0.30f); b.ElbowR = new(1f, -0.2f, -0.3f);
        b.HandL = new(0.12f, -0.49f, 0.07f);
    }

    private static void Raised(ref Body b, float u)
    {
        b.Lean = Mathf.Lerp(b.Lean, -0.06f, u); b.Hunch = Mathf.Lerp(b.Hunch, 0.12f, u);
        b.Twist = -0.35f * u; b.Nod = 0.22f * u; b.Hip.Y = Mathf.Lerp(b.Hip.Y, 0.90f, u);
        b.HandR = b.HandR.Lerp(new Vector3(0.30f, 0.40f, -0.06f), u); b.ElbowR = new(1f, -0.3f, -0.2f);
        b.HandL = b.HandL.Lerp(new Vector3(0.26f, -0.30f, 0.30f), u);
        b.FootR = new(0.20f, Ankle, 0.22f * u); b.FootL = new(0.22f, Ankle, -0.20f * u);
    }

    private static void Landing(ref Body b, float s)
    {
        float hit = Smooth(0f, 0.10f, s), rise = Smooth(0.75f, 2.0f, s);
        var crouch = Body.Stand();
        crouch.Hip = new(0f, Mathf.Lerp(0.82f, 0.44f, hit) + 0.03f * Mathf.Sin(Mathf.Pi * Smooth(0.1f, 0.45f, s)), -0.06f);
        crouch.Lean = 0.80f; crouch.Hunch = 0.35f; crouch.Nod = Mathf.Lerp(0.55f, -0.10f, Smooth(0.45f, 0.8f, s));
        crouch.FootR = new(0.30f, Ankle, 0.20f); crouch.FootL = new(0.32f, Ankle, -0.14f);
        crouch.KneeR = new(0.7f, 0f, 1f); crouch.KneeL = new(0.7f, 0f, 1f);
        crouch.HandR = new(0.17f, -0.46f, 0.18f); crouch.HandL = new(0.34f, -0.36f, 0.05f);
        crouch.ElbowR = new(1f, 0f, -0.3f); crouch.ElbowL = new(1f, 0f, -0.3f);
        var stand = Body.Stand();
        Stalking(ref stand, 0f, 0f, 0f);
        b = crouch;
        b.Hip = crouch.Hip.Lerp(stand.Hip, rise);
        b.Lean = Mathf.Lerp(crouch.Lean, stand.Lean, rise); b.Hunch = Mathf.Lerp(crouch.Hunch, stand.Hunch, rise);
        b.Nod = Mathf.Lerp(crouch.Nod, stand.Nod, rise);
        b.HandR = crouch.HandR.Lerp(stand.HandR, rise); b.HandL = crouch.HandL.Lerp(stand.HandL, rise);
        b.FootR = crouch.FootR.Lerp(stand.FootR, rise); b.FootL = crouch.FootL.Lerp(stand.FootL, rise);
    }

    // the Collector's slow walk: planted feet carried back at the body's own speed, shoulders rolling, long arms swinging
    private static void Stalking(ref Body b, float phase, float walking, float time)
    {
        const float duty = 0.64f;
        float a = Mathf.Tau * phase;
        float breath = Mathf.Sin(time * 1.6f);
        b.Hip = new(0.05f * Mathf.Sin(a) * walking, 0.88f - 0.045f * Mathf.Abs(Mathf.Cos(a)) * walking + 0.008f * breath, 0f);
        b.Lean = 0.30f; b.Hunch = 0.32f + 0.02f * breath; b.Nod = 0.06f;
        b.Twist = 0.20f * Mathf.Cos(a) * walking;
        b.Roll = 0.09f * Mathf.Sin(a) * walking;
        b.Tilt = -0.06f * Mathf.Sin(a) * walking;
        float swing = 0.32f * Mathf.Cos(a) * walking;
        b.HandR = new(0.13f, -0.47f, 0.10f - swing); b.HandL = new(0.13f, -0.47f, 0.10f + swing);
        b.ElbowR = new(1f, 0f, -0.6f); b.ElbowL = new(1f, 0f, -0.6f);
        for (int side = 0; side < 2; side++)
        {
            float u = Mathf.PosMod(phase + side * 0.5f, 1f), stride = duty * StalkCycle * walking;
            float z, y = Ankle;
            if (u < duty) z = stride * (0.5f - u / duty);
            else
            {
                float w = (u - duty) / (1f - duty);
                z = stride * (-0.5f + Mathf.SmoothStep(0f, 1f, w));
                y += 0.28f * Mathf.Sin(Mathf.Pi * w) * walking;
            }
            var foot = new Vector3(0.17f, y, z + (walking > 0f ? 0f : side == 0 ? 0.10f : -0.10f));
            if (side == 0) b.FootR = foot;
            else b.FootL = foot;
        }
        b.KneeR = new(0.3f, 0f, 1f); b.KneeL = new(0.3f, 0f, 1f);
    }

    // running for it: both hands up by the head, waving out of step, a look back now and then
    private static void FleeArms(Span<Vector3> j, float phase, ref Extra extra, float time)
    {
        for (int side = 0; side < 2; side++)
        {
            int at = side == 0 ? 6 : 9;
            float x = side == 0 ? -1f : 1f, w = Mathf.Sin(Mathf.Tau * (phase * 2f + side * 0.37f));
            var wrist = j[at] + new Vector3(x * (0.22f + 0.05f * w), 0.28f + 0.09f * w, 0.10f - 0.03f * w);
            var elbow = Limb.Solve(j[at], wrist, UpperArm, Forearm, new Vector3(x, -0.5f, 0f));
            j[at + 1] = elbow;
            j[at + 2] = elbow + (wrist - elbow).Normalized() * Forearm;
        }
        extra = new Extra(Gaze: Mathf.Max(0f, Mathf.Sin(time * 2.3f) - 0.7f) * 2.5f);
    }

    // the ready stance (SwordPoses' own numbers for the body, the sword hand the rig's right, the figure's left)
    private static Body SwordReady()
    {
        var p = SwordPoses.Ready;
        var b = Body.Stand();
        b.Hip = new(0f, 0.93f + p.Py, 0f);
        b.Lean = p.Theta; b.Twist = p.Psi; b.Nod = p.Neck;
        b.HandL = new(p.Hx, p.Hy, p.Hz); b.HandR = new(p.Ox, p.Oy, p.Oz);
        b.FootL = new(-p.LeadX, Ankle, p.LeadZ); b.FootR = new(p.RearX, Ankle, p.RearZ);
        return b;
    }

    // the horizontal cut's keys: 0 coiled away to the left, 1 the blow as it lands ahead, 2 carried through to the right
    private static Body SwordKey(int k)
    {
        var b = Body.Stand();
        b.ElbowL = new(0.5f, -0.6f, -0.6f); b.ElbowR = new(1f, -0.3f, -0.5f);
        switch (k)
        {
            case 0:
                b.Hip = new(0f, 0.79f, -0.10f); b.Lean = 0.22f; b.Twist = 1.05f; b.Nod = 0.08f;
                b.HandL = new(0.42f, 0.02f, -0.24f); b.HandR = new(-0.02f, -0.14f, 0.34f);
                b.FootR = new(0.20f, Ankle, 0.34f); b.FootL = new(0.24f, Ankle, -0.26f);
                break;
            case 1:
                b.Hip = new(0f, 0.75f, 0.12f); b.Lean = 0.30f; b.Twist = -0.15f;
                b.HandL = new(0.16f, -0.06f, 0.46f); b.HandR = new(0.34f, -0.22f, -0.08f);
                b.FootR = new(0.18f, Ankle, 0.50f); b.FootL = new(0.22f, 0.11f, -0.40f); b.ToeL = 0.05f;
                break;
            default:
                b.Hip = new(0f, 0.74f, 0.14f); b.Lean = 0.34f; b.Twist = -0.85f; b.Nod = -0.05f;
                b.HandL = new(-0.30f, -0.10f, 0.34f); b.HandR = new(0.32f, -0.18f, -0.26f);
                b.FootR = new(0.18f, Ankle, 0.50f); b.FootL = new(0.22f, 0.11f, -0.40f); b.ToeL = 0.05f;
                break;
        }
        return b;
    }

    // the blade's bearing from dead ahead to the figure's right, degrees
    private static Vector3 Level(float degrees, float up) =>
        new(Mathf.Sin(Mathf.DegToRad(degrees)), up, Mathf.Cos(Mathf.DegToRad(degrees)));

    /// <summary>The cut at <paramref name="s"/> seconds, from the SwordPoses ready stance: the coil held, the blow in a tenth, the follow-through.</summary>
    private static Vector3 Strike(float s, Span<Vector3> j)
    {
        Span<Vector3> a = stackalloc Vector3[20];
        const float live = 0.42f, blow = 0.55f;   // the coil held until, the blow over at
        if (s < live)
        {
            float wind = Smooth(0f, live * 0.7f, s);
            Solve(SwordReady(), a);
            Solve(SwordKey(0), j);
            Mix(a, j, wind);
            return new Vector3(0.3f, 0.75f, 0.6f).Lerp(Level(-140f, 0.15f), wind);
        }
        float u = Smooth(live, blow, s);
        if (u < 0.5f)
        {
            Solve(SwordKey(0), a);
            Solve(SwordKey(1), j);
            Mix(a, j, u * 2f);
        }
        else
        {
            Solve(SwordKey(1), a);
            Solve(SwordKey(2), j);
            Mix(a, j, u * 2f - 1f);
        }
        // past the end of its arc and settling
        float over = 25f * Mathf.Sin(Mathf.Pi * Smooth(blow, blow + 0.45f, s));
        return Level(Mathf.Lerp(-140f, 130f, u) + over, 0.05f);
    }
}
