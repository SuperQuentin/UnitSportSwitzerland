using Godot;

namespace UnitSport.World.Coasters;

/// <summary>One support: a column from the ground at <see cref="Foot"/> to <see cref="Head"/>, an arm on to the track's spine at <see cref="Spine"/>, a raking leg when it is tall.</summary>
public readonly record struct CoasterSupport(Vector3 Foot, Vector3 Head, Vector3 Spine, float Radius, Vector3? Brace);

/// <summary>
/// Where a coaster's supports stand (#2585): every few metres of track a column under the spine, or beside it when the
/// track is on its side or upside down, none through the riders' envelope (their reach round the heartline) nor through other
/// track. Pure: the layout's metres, the ground at 0.
/// </summary>
public static class CoasterSupports
{
    /// <summary>From the rails down to the spine's middle, m.</summary>
    public const float SpineDrop = 0.55f;

    /// <summary>The riders' reach in the track's own frame, m from the heartline: to each side, down (their feet) and up (raised hands).</summary>
    public const float ReachSide = 1.45f, ReachDown = 0.95f, ReachUp = 1.55f;

    private const double Every = 9, Low = 0.8;

    private static readonly float[] Offsets = [0, 1.8f, 2.6f, 3.4f, 4.4f, 5.6f, 7f];

    public static Vector3 SpineAt(in CoasterTrack.Frame f, float heart) => f.At - f.Up * (heart + SpineDrop);

    public static List<CoasterSupport> Place(CoasterTrack track, Func<Vector3, bool>? keepOut = null)
    {
        var frames = new CoasterTrack.Frame[(int)(track.Length / 0.5)];
        for (int i = 0; i < frames.Length; i++) frames[i] = track.At(i * track.Length / frames.Length);
        var list = new List<CoasterSupport>();
        int count = (int)(track.Length / Every);
        for (int i = 0; i < count; i++)
        {
            // a place that will not do is tried again a little further on
            for (int nudge = 0; nudge < 3; nudge++)
                if (At(track, frames, (i + nudge * 0.33) * track.Length / count, keepOut) is { } support) { list.Add(support); break; }
        }
        return list;
    }

    private static CoasterSupport? At(CoasterTrack track, CoasterTrack.Frame[] frames, double s, Func<Vector3, bool>? keepOut)
    {
        var f = track.At(s);
        var spine = SpineAt(f, track.Heart);
        if (spine.Y < Low) return null;
        // out to the side the spine is on when the track is banked or over, either side when it is upright
        var lean = new Vector3(-f.Up.X, 0, -f.Up.Z);
        var side = lean.LengthSquared() > 0.09f ? lean.Normalized() : new Vector3(f.Right.X, 0, f.Right.Z).Normalized();
        float radius = Mathf.Clamp(0.12f + spine.Y * 0.0085f, 0.14f, 0.42f);
        foreach (float offset in Offsets)
            foreach (float sign in offset == 0 ? new[] { 1f } : new[] { 1f, -1f })
            {
                var head = spine + side * (offset * sign);
                if (offset > 0) head.Y = Mathf.Max(spine.Y - offset * 0.35f, 0.6f);
                var foot = head with { Y = 0 };
                if (keepOut?.Invoke(foot) == true) continue;
                if (!Clear(frames, foot, head, radius, s, track) || !Clear(frames, head, spine, radius, s, track)) continue;
                Vector3? brace = null;
                if (head.Y > 14)
                    foreach (float way in new[] { 1f, -1f })
                    {
                        var from = foot + side * (head.Y * 0.24f * way * (offset == 0 ? 1 : sign));
                        var to = foot with { Y = head.Y * 0.82f };
                        if (keepOut?.Invoke(from) == true || !Clear(frames, from, to, radius * 0.7f, s, track)) continue;
                        brace = from;
                        break;
                    }
                return new CoasterSupport(foot, head, spine, radius, brace);
            }
        return null;
    }

    /// <summary>A beam that stays out of every rider's reach, and out of the track except where it holds it up.</summary>
    private static bool Clear(CoasterTrack.Frame[] frames, Vector3 a, Vector3 b, float radius, double s, CoasterTrack track)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / 0.4f));
        for (int i = 0; i < frames.Length; i++)
        {
            ref readonly var f = ref frames[i];
            // nothing of the track reaches further than this from its heartline
            var near = a + (b - a) * Mathf.Clamp((f.At - a).Dot(b - a) / Mathf.Max((b - a).LengthSquared(), 1e-6f), 0f, 1f);
            if (near.DistanceSquaredTo(f.At) > 2.6f * 2.6f) continue;
            double apart = Math.Abs(track.Wrap(i * track.Length / frames.Length - s + track.Length / 2) - track.Length / 2);
            for (int k = 0; k <= steps; k++)
            {
                var d = a.Lerp(b, k / (float)steps) - f.At;
                if (Mathf.Abs(d.Dot(f.Forward)) > 0.4f + radius) continue;
                float x = Mathf.Abs(d.Dot(f.Right)) - radius, y = d.Dot(f.Up);
                if (x < ReachSide && y > -ReachDown - radius && y < ReachUp + radius) return false;
                if (apart > 3 && x < 0.75f && y <= -ReachDown && y > -(track.Heart + SpineDrop + 0.35f + radius)) return false;
            }
        }
        return true;
    }

    /// <summary>Whether a point is where a rider could reach it on the way round, for the tests.</summary>
    public static bool InReach(CoasterTrack track, Vector3 p)
    {
        for (double s = 0; s < track.Length; s += 0.25)
        {
            var f = track.At(s);
            var d = p - f.At;
            if (d.LengthSquared() > 9 || Mathf.Abs(d.Dot(f.Forward)) > 0.2f) continue;
            float y = d.Dot(f.Up);
            if (Mathf.Abs(d.Dot(f.Right)) < ReachSide - 0.05f && y > -ReachDown + 0.05f && y < ReachUp - 0.05f) return true;
        }
        return false;
    }
}
