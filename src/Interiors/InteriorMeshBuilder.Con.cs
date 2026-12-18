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
    private static bool IsConPiece(FurnitureType t) => t is FurnitureType.ConDesk or FurnitureType.StandingFan or FurnitureType.ConChair or FurnitureType.ServingCounter;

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
                B(-w, 0, -d, w, H - 0.03f, d, teal);   // into the top, so no two faces share a plane
                B(-w - 0.03f, H - 0.05f, -d - 0.03f, w + 0.03f, H, d + 0.03f, rose);
                B(-w + 0.06f, 0.08f, d - 0.012f, w - 0.06f, H - 0.2f, d + 0.012f, cream);
                B(-w * 0.5f, H, -d + 0.02f, -w * 0.5f + 0.05f, H + 0.55f, -d + 0.07f, steel);
                B(-w * 0.5f - 0.35f, H + 0.35f, -d + 0.06f, -w * 0.5f + 0.4f, H + 0.6f, -d + 0.1f, cream);
                B(-w * 0.5f - 0.05f, H + 0.42f, -d + 0.1f, -w * 0.5f + 0.1f, H + 0.52f, -d + 0.12f, rose);
                break;
            }
            case FurnitureType.ConChair:
            {
                // a chair with its four legs: a teal frame and seat board, a cream pad at 0.46 m (where the one sitting is, ChairSeats), a back on the -Z side
                const float sink = 0.012f;
                foreach (var (lx, lz) in new[] { (-w + 0.02f, -d + 0.02f), (w - 0.06f, -d + 0.02f), (-w + 0.02f, d - 0.06f), (w - 0.06f, d - 0.06f) })
                    B(lx, 0, lz, lx + 0.04f, 0.40f + sink, lz + 0.04f, steel);
                B(-w, 0.40f, -d, w, 0.44f, d, teal);
                B(-w + 0.015f, 0.44f - sink, -d + 0.06f, w - 0.015f, 0.46f, d - 0.015f, cream);
                B(-w + 0.015f, 0.44f - sink, -d, w - 0.015f, InteriorGenerator.ChairH, -d + 0.04f, teal);
                B(-w + 0.06f, 0.56f, -d + 0.04f - sink, w - 0.06f, 0.82f, -d + 0.06f, cream);
                break;
            }
            case FurnitureType.ServingCounter:
            {
                // a pass-through counter at a hatch: a teal body with a rose lip, a cream front panel, and a stack of trays at one end
                B(-w, 0, -d + 0.012f, w, H - 0.03f, d, teal);   // behind the lip's back, so no two faces share a plane
                B(-w - 0.02f, H - 0.05f, -d, w + 0.02f, H, d + 0.03f, rose);
                B(-w + 0.06f, 0.08f, d - 0.012f, w - 0.06f, H - 0.2f, d + 0.012f, cream);
                for (int i = 0; i < 3; i++) B(w - 0.55f, H + i * 0.025f, -0.15f, w - 0.1f, H + 0.025f + i * 0.025f - 0.003f, 0.2f, cream);
                break;
            }
            case FurnitureType.StandingFan:
            {
                // a square base, a pole to the hub height, the cage as a ring of four bars round the blades
                B(-0.18f, 0, -0.18f, 0.18f, 0.04f, 0.18f, teal);
                B(-0.025f, 0.03f, -0.025f, 0.025f, ConFanHubHeight - 0.05f, 0.025f, steel);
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

    /// <summary>The lamp's body, m: the shade is this wide and tall; the rod and canopy are fixed.</summary>
    private const float LampShade = 0.5f, LampDrop = 0.3f;

    /// <summary>
    /// The convention's ceiling lamps, drawn where <see cref="RoomLights"/> puts each light (#2342, step 4): a canopy on the ceiling, a rod, a cream shade with its bulb under it. Every
    /// light of a room is a lamp hung from a ceiling that is there (a stairwell's hole is kept clear of them), so none floats.
    /// </summary>
    private static void ConLamps(Scratch s, InteriorLayout l, int f, RoomPlan room)
    {
        if (room.Type == RoomType.ToiletStall) return;
        var cream = C(0.96f, 0.92f, 0.82f);
        var steel = C(0.78f, 0.80f, 0.82f);
        var bulb = Lit(1.0f, 0.86f, 0.52f);
        const float sink = 0.012f, h = LampShade / 2;
        foreach (var at in RoomLights.LampsOf(l, f, room, out _, out _))
        {
            float top = at.Y + LampDrop;   // the ceiling
            s.Box(new Vector3(at.X - 0.07f, top - 0.03f, at.Z - 0.07f), new Vector3(at.X + 0.07f, top + sink, at.Z + 0.07f), steel, false);
            s.Box(new Vector3(at.X - 0.012f, at.Y + 0.08f - sink, at.Z - 0.012f), new Vector3(at.X + 0.012f, top - 0.03f + sink, at.Z + 0.012f), steel, false);
            s.Box(new Vector3(at.X - h, at.Y + 0.01f, at.Z - h), new Vector3(at.X + h, at.Y + 0.08f, at.Z + h), cream, false);
            s.Box(new Vector3(at.X - h + 0.03f, at.Y - 0.002f, at.Z - h + 0.03f), new Vector3(at.X + h - 0.03f, at.Y + 0.01f + sink, at.Z + h - 0.03f), bulb, false);
        }
    }
}
