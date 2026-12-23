using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The solid parts of the things a plan places, in each one's own frame (front +z): what the walk map keeps people off and
/// what the furniture is built on, one table for both.
/// </summary>
public static class TerminalFootprint
{
    public static IEnumerable<Rect> Solids(TerminalAnchor a)
    {
        float w = a.W / 2, d = a.D / 2;
        switch (a.Kind)
        {
            case AnchorKind.Lane:
                // the belt with its X-ray tunnel on one side, the arch beside it: the walk goes along +z
                yield return new Rect(-w + 0.2f, -d, -w + 1.5f, d);
                yield return new Rect(-w + 1.5f, -0.15f, ArchX(a) - ArchHalf, 0.15f);
                yield return new Rect(ArchX(a) + ArchHalf, -0.15f, w, 0.15f);
                break;
            case AnchorKind.PassportBooth:
                yield return new Rect(-w, -d, w - 0.95f, d);
                break;
            case AnchorKind.EGate:
                yield return new Rect(-w, -d, -w + 0.3f, d);
                yield return new Rect(w - 0.3f, -d, w, d);
                break;
            default:
                if (a.Solid) yield return new Rect(-w, -d, w, d);
                break;
        }
    }

    /// <summary>Half the way through a security arch, metres.</summary>
    public const float ArchHalf = 0.5f;
    /// <summary>The middle of a lane's arch, in its frame.</summary>
    public static float ArchX(TerminalAnchor lane) => -lane.W / 2 + 1.5f + (lane.W - 1.5f) / 2;
}
