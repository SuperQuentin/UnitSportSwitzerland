using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A way on foot from the edge of a station's platform out over the ground (#3383): the queue's lane, the way out, a chairlift's exit.
/// It stays on the ground wherever the ground lets it, and leaves the platform at most at <see cref="Gentle"/>; only where the hill
/// falls away faster than that is it still above it, and once past its lane it goes down by <see cref="Steep"/> steps. Over a drop
/// (<see cref="TooHigh"/>) there is no way at all, and the platform ends at a railing. Pure: the mesh,
/// the data's survey and whoever stands something on the way ask the same one.
/// </summary>
public sealed class LiftWalk
{
    /// <summary>The steepest a lane is (one for skis: <see cref="Snow"/>), and the steps after it where that would take too long: metres down for one along.</summary>
    public const float Gentle = 0.12f, Steep = 0.5f, Snow = 0.2f;
    /// <summary>With the ground this near under it no deck is needed, m.</summary>
    public const float Near = 0.3f;
    /// <summary>A deck higher than this over the ground leads nowhere anybody would build it to, m.</summary>
    public const float TooHigh = 8f;
    private const float Step = 1f;
    /// <summary>How far past the lane a gentle way may still go before it is steps instead, and the furthest any way goes, m.</summary>
    private const float Patience = 8f, Furthest = 45f;

    /// <summary>One place along the way: metres from the edge, the height one walks at, the highest and the lowest ground across it there.</summary>
    public readonly record struct Place(float S, float Y, float High, float Low)
    {
        public float Drop => Y - Low;
    }

    public LiftSpot Start { get; }
    public float Width { get; }
    /// <summary>How long it was asked to be: the lane; what comes after leads down to the ground.</summary>
    public float Lane { get; }
    public IReadOnlyList<Place> Places { get; }
    /// <summary>Whether it leads anywhere: not over a drop.</summary>
    public bool Leads { get; }
    /// <summary>Which stretches (from place i to i + 1) stand on a deck.</summary>
    public IReadOnlyList<bool> Decked { get; }

    /// <param name="start">The middle of its edge at the platform, facing out along it, at the platform's height.</param>
    /// <param name="ground">The terrain at a place of the station's frame (right, up), m above the station's ground.</param>
    /// <param name="gentle">How steep the lane is at most; 0: it lies on the ground whatever that does (a drag lift's, on the snow).</param>
    public LiftWalk(LiftSpot start, float width, float lane, Func<float, float, float> ground, float gentle = Gentle)
    {
        (Start, Width, Lane) = (start, width, lane);
        var places = new List<Place>();
        (float High, float Low) Ground(float s)
        {
            float high = float.MinValue, low = float.MaxValue;
            for (int k = -2; k <= 2; k++)
            {
                var at = At(s, k * width / 4);
                float g = ground(at.Right, at.Up);
                (high, low) = (Math.Max(high, g), Math.Min(low, g));
            }
            return (high, low);
        }
        if (gentle <= 0)
        {
            for (float s = 0; s <= lane; s += Step)
            {
                var (high, low) = Ground(s);
                places.Add(new Place(s, high, high, low));
            }
            if (places.Count < 2) places.Add(places[0] with { S = Step });
            (Places, Decked, Leads) = (places, new bool[places.Count - 1], true);
            return;
        }
        // whether a gentle way comes down to the ground soon after the lane
        float y = start.Y, reached = 0;
        for (float s = Step; s <= lane + Patience; s += Step)
        {
            var (high, _) = Ground(s);
            y = Math.Max(y - gentle * Step, high);
            if (s >= lane && y - high < 0.05f) { reached = s; break; }
        }
        bool steps = reached == 0;
        var first = Ground(0);
        places.Add(new Place(0, start.Y, first.High, first.Low));
        y = start.Y;
        for (float s = Step; s <= Furthest; s += Step)
        {
            var (high, low) = Ground(s);
            y = Math.Max(y - (steps && s > lane ? Steep : gentle) * Step, high);
            places.Add(new Place(s, y, high, low));
            if (s >= lane && y - high < 0.05f) break;
        }
        Places = places;
        // no deck over ground this near, but where it leaves the platform by a step
        var decked = new bool[places.Count - 1];
        for (int i = 0; i < decked.Length;)
        {
            if (!Over(i)) { i++; continue; }
            int k = i;
            float most = 0;
            for (; k < decked.Length && Over(k); k++) most = Math.Max(most, Math.Max(places[k].Y - places[k].High, places[k + 1].Y - places[k + 1].High));
            if (most >= Near || i == 0 && most > 0.12f) Array.Fill(decked, true, i, k - i);
            i = k;
        }
        Decked = decked;
        Leads = Highest <= TooHigh;
        bool Over(int i) => Math.Max(places[i].Y - places[i].High, places[i + 1].Y - places[i + 1].High) > 0.05f;
    }

    /// <summary>The place <paramref name="s"/> m along it and <paramref name="across"/> m to the right of its middle, at the edge's height.</summary>
    public LiftSpot At(float s, float across = 0) =>
        Start.Moved(Start.FaceRight * s + Start.FaceUp * across, Start.FaceUp * s - Start.FaceRight * across);

    /// <summary>The height one walks at <paramref name="s"/> m along it: its deck's, or the ground.</summary>
    public float Height(float s)
    {
        int i = Math.Clamp((int)(s / Step), 0, Places.Count - 2);
        float t = Math.Clamp(s / Step - i, 0, 1);
        return Decked[i] ? Places[i].Y + (Places[i + 1].Y - Places[i].Y) * t : Places[i].High + (Places[i + 1].High - Places[i].High) * t;
    }

    /// <summary>The highest its deck stands over the ground beside it, m; 0 without one.</summary>
    public float Highest
    {
        get
        {
            float most = 0;
            for (int i = 0; i < Decked.Count; i++)
                if (Decked[i]) most = Math.Max(most, Math.Max(Places[i].Drop, Places[i + 1].Drop));
            return most;
        }
    }

    /// <summary>The ground it covers.</summary>
    public LiftRect Area
    {
        get
        {
            LiftSpot a = At(0, -Width / 2), b = At(Places[^1].S, Width / 2);
            return LiftRect.Between(a.Right, a.Up, b.Right, b.Up);
        }
    }
}
