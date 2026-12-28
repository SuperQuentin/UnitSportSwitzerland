namespace UnitSport.Birds;

/// <summary>
/// The coot dance (#3290): who starts it and what each dancer does, as plain numbers (no Godot, tier 0).
/// The authority decides with <see cref="Watch"/>; every peer poses the same dancer from the same
/// <see cref="Pose"/> at the same shared-clock age. Headings are yaws whose direction is
/// (sin yaw, cos yaw) in (x, z), as <c>Bird</c> steers.
/// </summary>
public static class CootDance
{
    public const float Duration = 48f, Cooldown = 180f;
    /// <summary>Between the wings and the chase one dancer dances alone in the middle: one loop of the tune.</summary>
    public const float SoloStart = 29f, SoloEnd = 37f;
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
    /// raised by <see cref="Flap"/> radians. <see cref="Reach"/> is how far out from the centre it is, in ring radii, and
    /// <see cref="Side"/> a step to its side, metres (the soloist's, across <see cref="SoloFace"/>).
    /// </summary>
    public readonly record struct Step(float Angle, float Yaw, float Pitch, float Roll, float Hop, bool Wings, float Flap,
        float Reach = 1f, float Side = 0f);

    /// <summary>
    /// Which dancer is the soloist, from the dance's start exactly as the snapshot carries it (a float, so every peer
    /// gets the same bits) and the number of dancers: nothing more on the wire.
    /// </summary>
    public static int Soloist(float startKey, int count) =>
        count > 0 ? (int)((unchecked((uint)BitConverter.SingleToInt32Bits(startKey) * 2654435761u) >> 16) % (uint)count) : 0;

    /// <summary>Where the soloist looks (relative to the ring's base yaw): out through the gap between two dancers.</summary>
    public static float SoloFace(int count) => -MathF.PI / Math.Max(count, 1);

    public static Step Pose(float t, int index, int count, float radius, int soloist = -1)
    {
        t = Math.Clamp(t, 0f, Duration);
        float slot = Tau * index / Math.Max(count, 1);
        // the ring makes one turn in the chase, and is back on its spots after it
        float turn = Tau * Smooth((t - SoloEnd) / 6f);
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
        else if (t < SoloEnd)
        {
            if (index == soloist) return Solo(t - SoloStart, angle, inward, SoloFace(count));
            // the audience: looking at it, bobbing softly, wings folded
            pitch = -0.1f * bob;
        }
        else if (t < 43f)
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

    /// <summary>
    /// The soloist, <paramref name="s"/> seconds into its eight: a second to the middle, four figures of three beats
    /// (shuffle, double pirouette, a run on the water, a bow), a second back to its spot.
    /// </summary>
    private static Step Solo(float s, float angle, float inward, float face)
    {
        float yaw = face, pitch = 0f, roll = 0f, hop = 0f, flap = 0f, reach = 0f, side = 0f;
        bool wings = false;
        if (s < 1f)
        {
            float k = Smooth(s);
            reach = 1f - k;
            yaw = inward + MathF.IEEERemainder(face - inward, Tau) * k;
            pitch = -0.2f * k;
        }
        else if (s < 2.5f)
        {
            // side to side, a beat each way, head low, with a sharp look to the side it goes
            float swing = MathF.Sin((s - 1f) / Beat * MathF.PI);
            side = 0.18f * swing;
            yaw = face + 0.9f * Math.Clamp(3f * swing, -1f, 1f);
            pitch = -0.35f;
            roll = -0.2f * swing;
        }
        else if (s < 4f)
        {
            // two full turns, wings held high
            float u = (s - 2.5f) / 1.5f;
            yaw = face + 2f * Tau * Smooth(u);
            wings = true;
            flap = 1.1f;
            pitch = 0.15f * MathF.Sin(u * MathF.PI);
            hop = 0.02f * MathF.Sin(u * MathF.PI);
        }
        else if (s < 5.5f)
        {
            // reared up and pattering across the water, wings racing: a coot's run
            float u = (s - 4f) / 1.5f, up = Smooth(MathF.Min(u, 1f - u) * 5f);
            wings = true;
            flap = 0.55f + 0.7f * MathF.Sin(s * Tau * 5f);
            pitch = 0.95f * up;
            hop = (0.05f + 0.015f * MathF.Abs(MathF.Sin(s * Tau * 4f))) * up;
            roll = 0.14f * MathF.Sin(s * Tau * 4f) * up;
            side = 0.05f * MathF.Sin(s * Tau * 2f) * up;
        }
        else
        {
            // a deep bow with wings spread, held; then back out to its spot, up again on the way
            float down = Smooth((s - 5.5f) / 0.5f), back = Smooth(s - 7f);
            pitch = -0.6f * down * (1f - back);
            hop = 0.03f * down * (1f - back);
            wings = s < 7.4f;
            flap = 0.45f;
            reach = back;
            yaw = face + MathF.IEEERemainder(inward - face, Tau) * back;
        }
        return new Step(angle, yaw, pitch, roll, hop, wings, flap, reach, side);
    }

    /// <summary>Smoothstep over 0..1.</summary>
    public static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }
}
