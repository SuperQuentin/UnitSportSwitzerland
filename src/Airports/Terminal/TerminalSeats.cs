using System.Runtime.InteropServices;
using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>One seat of a terminal's benches: where one sits and the floor before it, points of the plan, and the way one faces.</summary>
/// <param name="Bench">Which bench, and which of its two sides: seats of one number are side by side, <paramref name="Along"/> after each other.</param>
public readonly record struct TerminalSeat(int Level, Vector2 Hip, Vector2 Stand, float Yaw, int Bench, int Along);

/// <summary>
/// The seats of a terminal (#2609, #3255): one description for the crowd that sits on them, for players and for bots. Those one cannot get to
/// are left out: a bench at a wall has its back row in the room behind, or right in its door.
/// </summary>
public sealed class TerminalSeats
{
    /// <summary>Of a seat over the floor, metres: where a player's hip goes.</summary>
    public const float Height = 0.46f;
    private const float Cell = 3;

    private readonly Dictionary<(int Level, int X, int Y), List<TerminalSeat>> _cells = [];
    private readonly TerminalWalk _walk;

    public int Count { get; }

    public TerminalSeats(TerminalPlan plan, TerminalWalk walk)
    {
        _walk = walk;
        int bench = 0;
        foreach (var a in plan.Of(AnchorKind.Seat))
        {
            foreach (var s in Of(a, walk, bench))
            {
                CollectionsMarshal.GetValueRefOrAddDefault(_cells, At(s.Level, s.Hip), out _) ??= [];
                _cells[At(s.Level, s.Hip)].Add(s);
                Count++;
            }
            bench += 2;
        }
    }

    private static (int, int, int) At(int level, Vector2 p) => (level, (int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));

    /// <summary>A bench's seats, one side after the other.</summary>
    public static IEnumerable<TerminalSeat> Of(TerminalAnchor a, TerminalWalk walk, int bench = 0)
    {
        int n = Math.Max(1, (int)MathF.Round(a.W / TerminalNorms.SeatPitch));
        for (int side = 1; side >= (a.D > 1 ? -1 : 1); side -= 2)
            for (int i = 0; i < n; i++)
            {
                float x = (i - (n - 1) / 2f) * a.W / n;
                // (a row at a wall has room before it: so far off that no cell of the walk's map there is still the bench's)
                var at = a.Frame.Out(new Vector2(x, side * (a.D / 2 + (a.D > 1 ? 0.42f : 0.59f))));
                if (!walk.Free(a.Level, at) || walk.AtWall(a.Level, at) || walk.Walled(a.Level, a.Frame.Out(new Vector2(a.Frame.In(at).X, 0)), at)) continue;
                yield return new(a.Level, a.Frame.Out(new Vector2(x, side * (a.D > 1 ? 0.31f : 0))), at, a.Yaw + (side > 0 ? 0 : MathF.PI), bench + (side > 0 ? 0 : 1), i);
            }
    }

    /// <summary>The nearest seat within some metres of a point that <paramref name="may"/> be had, with no wall between.</summary>
    public TerminalSeat? Nearest(int level, Vector2 at, float within, Func<TerminalSeat, bool> may)
    {
        TerminalSeat? best = null;
        float least = within * within;
        int r = (int)MathF.Ceiling(within / Cell);
        var (_, cx, cy) = At(level, at);
        for (int x = cx - r; x <= cx + r; x++)
            for (int y = cy - r; y <= cy + r; y++)
            {
                if (!_cells.TryGetValue((level, x, y), out var here)) continue;
                foreach (var s in here)
                    if (s.Hip.DistanceSquaredTo(at) is var d && d < least && may(s) && !_walk.Walled(level, at, s.Stand)) (best, least) = (s, d);
            }
        return best;
    }
}
