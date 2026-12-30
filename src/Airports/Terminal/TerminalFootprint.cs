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
                yield return new Rect(-w, -d, w - 2 * ArchHalf, d);
                break;
            case AnchorKind.EGate:
                yield return new Rect(-w, -d, -ArchHalf, d);
                yield return new Rect(ArchHalf, -d, w, d);
                break;
            case AnchorKind.Queue:
                // posts and tapes in lanes along the way people go, open at both ends
                int lanes = Math.Max(1, (int)(a.W / 1.8f));
                for (int i = 0; i <= lanes; i++) yield return new Rect(-w + a.W * i / lanes - 0.25f, -d, -w + a.W * i / lanes + 0.25f, d);
                break;
            default:
                if (a.Solid) yield return new Rect(-w, -d, w, d);
                break;
        }
    }

    /// <summary>
    /// The same as a walk on cells sees them: what is thinner than a cell is grown, or it would fall between two middles and
    /// a way would lead through it. What stands between two lanes stays as it is, for the lanes' sake: a way keeps a body's width
    /// off it anyway (<see cref="TerminalWalk"/>).
    /// </summary>
    public static IEnumerable<Rect> Walked(TerminalAnchor a, float cell)
    {
        // (a slanted wall has to be a cell's diagonal thick to have no gap)
        float thick = cell * 1.45f;
        foreach (var r in Solids(a))
        {
            float x = Math.Max(0, thick - r.W) / 2, z = Math.Max(0, thick - r.D) / 2;
            yield return a.Kind switch
            {
                AnchorKind.Queue or AnchorKind.GateReader or AnchorKind.EGate => r,
                AnchorKind.Lane => new Rect(r.X0, r.Z0 - z, r.X1, r.Z1 + z),
                _ => new Rect(r.X0 - x, r.Z0 - z, r.X1 + x, r.Z1 + z),
            };
        }
    }

    /// <summary>How high it stops a body, metres.</summary>
    public static float High(AnchorKind kind) => kind switch
    {
        AnchorKind.Lane => 1.6f, AnchorKind.PassportBooth => 2.3f, AnchorKind.EGate => 1.3f, AnchorKind.Kiosk => 1.5f, AnchorKind.Seat or AnchorKind.Planter => 0.9f, AnchorKind.Belt => 0.72f,
        AnchorKind.Sign => 2f, AnchorKind.Shuttle => 3f, AnchorKind.Queue or AnchorKind.CustomsBench => 0.95f, _ => 1.1f,
    };

    /// <summary>A board's picture is this high over its <see cref="TerminalAnchor.Y"/>, by its width; a sign's face is <see cref="SignHeight"/>.</summary>
    public static float BoardHeight(float w) => Math.Clamp(w * 0.36f, 0.5f, 1.7f);
    public const float SignHeight = 0.34f;

    /// <summary>
    /// Half the way through a control (an arch, an e-gate, past a booth), metres: 1.2 m, a wheelchair's gate, and wide enough
    /// that a way on half-metre cells always has one a body clears both sides from.
    /// </summary>
    public const float ArchHalf = 0.6f;
    /// <summary>The middle of the way past a passport booth or through an e-gate, in its frame.</summary>
    public static float PassX(TerminalAnchor booth) => booth.Kind == AnchorKind.EGate ? 0 : booth.W / 2 - ArchHalf;
    /// <summary>The middle of a lane's arch, in its frame.</summary>
    public static float ArchX(TerminalAnchor lane) => -lane.W / 2 + 1.5f + (lane.W - 1.5f) / 2;
}
