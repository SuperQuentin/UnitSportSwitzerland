using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>
/// Whether something that hangs hides a board from those who read it (#3007): a table of flights from where one comes to it, the
/// board over a cabin's doors also from a slant, as one walks past.
/// </summary>
public sealed class BoardSight
{
    /// <summary>The part of a board that may be hidden from any place it is read from: its frame, no letters.</summary>
    public const float Least = 0.03f;
    private const float Eye = 1.65f;

    private sealed record Seen(TerminalAnchor Board, float Reach, List<Vector2> From);
    private readonly List<Seen> _boards = [];

    public BoardSight(TerminalPlan plan, TerminalWalk walk)
    {
        foreach (var b in plan.Of(AnchorKind.Board))
        {
            bool cabin = b.Ref?.StartsWith("cabin", StringComparison.Ordinal) == true;
            if (!cabin && b.Ref is not ("departures" or "arrivals")) continue;
            var from = new List<Vector2>();
            var before = b.At + b.Frame.AxisZ * 0.5f;
            foreach (float d in cabin ? new[] { 3f, 5, 8, 11 } : [3f, 4.5f, 6, 9])
                foreach (float turn in cabin ? new[] { 0f, 0.35f, -0.35f, 0.7f, -0.7f, 0.95f, -0.95f } : [0f, 0.25f, -0.25f, 0.5f, -0.5f])
                {
                    var p = b.Frame.Out(new Vector2(PlanMath.Sin(turn), PlanMath.Cos(turn)) * d);
                    if (walk.Open(b.Level, p) && walk.Sees(b.Level, p, before)) from.Add(p);
                }
            if (from.Count > 0) _boards.Add(new Seen(b, cabin ? 11 : 9, from));
        }
    }

    /// <summary>The largest part of a board that a panel hides from somebody who reads it, 0..1. Heights over the floor.</summary>
    public float Hidden(int level, Vector2 at, Vector2 faces, float w, float y0, float y1) => Worst(level, at, faces, w, y0, y1).Part;

    public (float Part, string Board, Vector2 From) Worst(int level, Vector2 at, Vector2 faces, float w, float y0, float y1)
    {
        var across = new Vector2(-faces.Y, faces.X);
        (float Part, string Board, Vector2 From) worst = default;
        foreach (var (b, reach, from) in _boards)
        {
            if (b.Level != level || b.Frame.In(at) is not { Y: > -0.3f } near || near.Length() > reach + w / 2) continue;
            float high = TerminalFootprint.BoardHeight(b.W);
            foreach (var eye in from)
            {
                int hit = 0;
                float a = (eye - at).Dot(faces);
                for (int i = 0; i < 12; i++)
                {
                    var p = b.At + b.Frame.AxisX * ((i + 0.5f) / 12 - 0.5f) * b.W;
                    float o = (p - at).Dot(faces);
                    if (a * o >= 0) continue;
                    float t = a / (a - o);
                    if (Math.Abs((eye + (p - eye) * t - at).Dot(across)) > w / 2) continue;
                    for (int k = 0; k < 6; k++)
                    {
                        float y = Eye + (b.Y + (k + 0.5f) / 6 * high - Eye) * t;
                        if (y > y0 && y < y1) hit++;
                    }
                }
                if (hit / 72f > worst.Part) worst = (hit / 72f, b.Ref!, eye);
            }
        }
        return worst;
    }
}
