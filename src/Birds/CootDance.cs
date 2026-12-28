namespace UnitSport.Birds;

/// <summary>
/// The coot dance (#3290): who starts it and what each dancer does, as plain numbers (no Godot, tier 0).
/// The authority decides with <see cref="Watch"/>; every peer poses the same dancer from the same
/// <see cref="Pose"/> at the same shared-clock age. Headings are yaws whose direction is
/// (sin yaw, cos yaw) in (x, z), as <c>Bird</c> steers.
/// </summary>
public static class CootDance
{
    public const float Duration = 40f, Cooldown = 180f;
    /// <summary>A person on foot this close (horizontally) and facing the raft sets it off.</summary>
    public const float Range = 45f;
    /// <summary>cos 35°: how far off the look direction the raft may be.</summary>
    public const float FacingCos = 0.819152f;
    public const float WatchSeconds = 0.6f;
    public const int MinRaft = 3;
    /// <summary>Coots further than this from the raft's middle are not part of it.</summary>
    public const float RaftRadius = 15f;
    /// <summary>Dancers are bolder than swimmers (16 m).</summary>
    public const float FlushAt = 5f;
    /// <summary>Seconds to swim into the ring.</summary>
    public const float Gather = 5f;
    /// <summary>One beat of the tune (120 bpm).</summary>
    public const float Beat = 0.5f;

    private const float Tau = MathF.PI * 2f;

    public static bool Faces(float dx, float dz, float lookX, float lookZ)
    {
        float d = MathF.Sqrt(dx * dx + dz * dz), l = MathF.Sqrt(lookX * lookX + lookZ * lookZ);
        return d <= Range && d > 0.01f && l > 0.01f && (dx * lookX + dz * lookZ) >= FacingCos * d * l;
    }

    /// <summary>One raft's trigger and rest.</summary>
    public struct Watch
    {
        public float Seen;
        public double RestUntil;

        /// <summary>True on the step the dance is to start; it then rests until a cooldown after its end.</summary>
        public bool Update(double now, bool faced, float dt)
        {
            if (!faced || now < RestUntil) { Seen = 0f; return false; }
            Seen += dt;
            if (Seen < WatchSeconds - 1e-4f) return false;
            Seen = 0f;
            RestUntil = now + Duration + Cooldown;
            return true;
        }

        /// <summary>The dance was broken off: the rest runs from now.</summary>
        public void Broken(double now) => RestUntil = now + Cooldown;
    }

    /// <summary>A ring with about 0.8 m of water per coot.</summary>
    public static float RingRadius(int count) => MathF.Max(1f, count * 0.8f / Tau);

    /// <summary>
    /// One dancer at one moment. <see cref="Angle"/> is where on the ring it is and <see cref="Yaw"/> where it looks
    /// (both relative to the ring's base yaw); pitch below zero is head down; wings show only when <see cref="Wings"/>,
    /// raised by <see cref="Flap"/> radians.
    /// </summary>
    public readonly record struct Step(float Angle, float Yaw, float Pitch, float Roll, float Hop, bool Wings, float Flap);

    public static Step Pose(float t, int index, int count, float radius)
    {
        t = Math.Clamp(t, 0f, Duration);
        float slot = Tau * index / Math.Max(count, 1);
        // the ring makes one turn in the chase, and is back on its spots after it
        float turn = Tau * Smooth((t - 29f) / 6f);
        float angle = radius > 0f ? slot + turn : slot;
        float inward = angle + MathF.PI;
        float beats = t / Beat;
        float bob = MathF.Abs(MathF.Sin(beats * MathF.PI));
        int parity = index & 1;
        float yaw = inward, pitch = -0.22f * bob, roll = 0f, hop = 0f, flap = 0f;
        bool wings = false;

        if (t < Gather)
        {
            // swim in, looking at the middle
        }
        else if (t < 13f)
        {
            // head low, rocking: neighbours in counter-time
            pitch = -0.45f * MathF.Max(0f, MathF.Sin((beats + parity) * MathF.PI));
            roll = 0.15f * MathF.Sin(beats * MathF.PI * 0.5f);
        }
        else if (t < 21f)
        {
            // a full pivot in the first two beats of every four, neighbours the other way round
            float bar = (t - 13f) / (4f * Beat);
            float spin = Smooth((bar - MathF.Floor(bar)) * 2f);
            yaw = inward + (parity == 0 ? Tau : -Tau) * spin;
            roll = (parity == 0 ? 0.25f : -0.25f) * MathF.Sin(spin * MathF.PI);
        }
        else if (t < 29f)
        {
            // wings arched and beating, every other coot, swapping each bar
            bool mine = (((int)((t - 21f) / (4f * Beat))) & 1) == parity;
            wings = true;
            flap = mine ? 0.55f + 0.55f * MathF.Sin(beats * Tau) : 0.25f;
            pitch = mine ? 0.15f * bob : -0.35f;
            hop = mine ? 0.05f * bob : 0f;
        }
        else if (t < 35f)
        {
            // the chase round the ring, wings arched, head low
            yaw = angle + MathF.PI * 0.5f;
            wings = true;
            flap = 0.45f + 0.15f * MathF.Sin(beats * Tau);
            pitch = -0.25f - 0.1f * bob;
            roll = 0.12f * MathF.Sin(beats * MathF.PI);
        }
        else
        {
            // finale: wings high, a hop on every beat, then settle
            float settle = Smooth((Duration - t) / 1f);
            wings = t < Duration - 0.6f;
            flap = (1f + 0.25f * MathF.Sin(beats * Tau * 2f)) * settle;
            pitch = 0.3f * settle;
            hop = 0.18f * bob * settle;
            yaw = inward + MathF.PI * (1f - settle);   // turns out of the ring, to swim on
        }
        return new Step(angle, yaw, pitch, roll, hop, wings, flap);
    }

    /// <summary>Smoothstep over 0..1.</summary>
    public static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }
}
