using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The convention's two own pieces (#2342): the con desk (the hotel's front desk and a dealers' stall, a counter in the convention's teal with
/// a rose top and a cream sign board) and the lounge's standing fan: a round base, a pole and an empty cage ring. The fan's blades are not here:
/// a mesh built once never turns, so <see cref="InteriorNode"/> adds them as a node (<see cref="FurconModels.FanBlades"/>) and the wind they make is a
/// child spun by the engine, never rebuilt. Authored back to -Z like every piece.
/// </summary>
public static partial class InteriorMeshBuilder
{
    private static bool IsConPiece(FurnitureType t) => t is FurnitureType.ConDesk or FurnitureType.StandingFan;

    /// <summary>Where a standing fan's blades turn, from its foot, and the blades' radius (m): the node and the cage agree on them.</summary>
    public const float ConFanHubHeight = 1.25f, ConFanBladeRadius = 0.2f;

    private static void ConPiece(Scratch s, FurniturePlan p, Vector3 at, Basis basis)
    {
        float w = p.W / 2, d = p.D / 2, H = p.H;
        void B(float xa, float ya, float za, float xb, float yb, float zb, Color col) =>
            s.Box(at + new Vector3(xa, FloorStart(ya), za), at + new Vector3(xb, yb, zb), col, false, basis, at);
        var teal = C(0.16f, 0.52f, 0.56f);
        var rose = C(0.90f, 0.46f, 0.52f);
        var cream = C(0.96f, 0.92f, 0.82f);
        var steel = C(0.78f, 0.80f, 0.82f);
        switch (p.Type)
        {
            case FurnitureType.ConDesk:
            {
                // the counter's body in teal, a rose top with a lip, a cream board on a post behind it with a paw-print dot
                B(-w, 0, -d, w, H - 0.05f, d, teal);
                B(-w - 0.03f, H - 0.05f, -d - 0.03f, w + 0.03f, H, d + 0.03f, rose);
                B(-w + 0.06f, 0.08f, d - 0.012f, w - 0.06f, H - 0.2f, d + 0.012f, cream);
                B(-w * 0.5f, H, -d + 0.02f, -w * 0.5f + 0.05f, H + 0.55f, -d + 0.07f, steel);
                B(-w * 0.5f - 0.35f, H + 0.35f, -d + 0.06f, -w * 0.5f + 0.4f, H + 0.6f, -d + 0.1f, cream);
                B(-w * 0.5f - 0.05f, H + 0.42f, -d + 0.1f, -w * 0.5f + 0.1f, H + 0.52f, -d + 0.12f, rose);
                break;
            }
            case FurnitureType.StandingFan:
            {
                // a round (octagonal-ish: two crossed boxes) base, a pole to the hub height, the cage as a ring of four bars round the blades
                B(-0.18f, 0, -0.18f, 0.18f, 0.04f, 0.18f, teal);
                B(-0.18f, 0, -0.06f, 0.18f, 0.04f, 0.06f, teal);
                B(-0.025f, 0.04f, -0.025f, 0.025f, ConFanHubHeight - 0.05f, 0.025f, steel);
                float r = ConFanBladeRadius + 0.06f, h = ConFanHubHeight;
                B(-r, h - r, 0.09f, r, h - r + 0.012f, 0.1f, steel);
                B(-r, h + r - 0.012f, 0.09f, r, h + r, 0.1f, steel);
                B(-r, h - r, 0.09f, -r + 0.012f, h + r, 0.1f, steel);
                B(r - 0.012f, h - r, 0.09f, r, h + r, 0.1f, steel);
                B(-0.04f, h - 0.04f, -0.06f, 0.04f, h + 0.04f, 0.1f, rose);
                break;
            }
        }
    }
}
