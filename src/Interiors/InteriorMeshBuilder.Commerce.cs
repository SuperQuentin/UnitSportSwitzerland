using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A bank's and a shop's pieces (#3301): cash machine, deposit boxes, gondola, chilled cabinet, produce table,
/// clothes rail, fitting cabin, display table, glass case, salon chair, bike or ski stand, mannequin, magazine rack,
/// and the served counter and teller desk with their staff strip. Authored back to −Z like every piece; what a
/// shop's piece carries follows the room's kind (<see cref="_shop"/>). No brands, no logos.
/// </summary>
public static partial class InteriorMeshBuilder
{
    /// <summary>A counter this deep has its staff strip inside it (<c>InteriorGenerator.ServedDepth</c>).</summary>
    private const float ServedPieceDepth = 1.3f;

    private static bool IsCommercePiece(FurniturePlan p) => p.Type is >= FurnitureType.CashMachine and <= FurnitureType.MagazineRack
        || p.Type is FurnitureType.TreatmentBed or FurnitureType.FoldingScreen
        || p.Type == FurnitureType.ShoeRack && _shop != ShopFrontKind.None
        || p.Type is FurnitureType.ShopCounter or FurnitureType.TellerDesk && p.D >= ServedPieceDepth;

    /// <summary>The kind of the shop room the piece being built stands in (#3301). Per thread.</summary>
    [ThreadStatic] private static ShopFrontKind _shop;

    private static ShopFrontKind ShopKindOf(InteriorLayout l, FurniturePlan p)
    {
        if (p.Floor < 0 || p.Floor >= l.Floors.Count) return ShopFrontKind.None;
        foreach (var r in l.Floors[p.Floor].Rooms)
            if (p.X >= r.X0 && p.X <= r.X1 && p.Z >= r.Z0 && p.Z <= r.Z1) return r.Front;
        return ShopFrontKind.None;
    }

    // As the dining pieces: a part stacked on another sinks 1.2 cm into it and keeps 1.5 cm in from the faces
    // it would share (`zfight`). The piece's one collision box is already made.
    private static void CommercePiece(Scratch s, FurniturePlan p, Vector3 at, Basis basis)
    {
        float w = p.W / 2, d = p.D / 2, H = p.H;
        void B(float xa, float ya, float za, float xb, float yb, float zb, Color col) =>
            s.Box(at + new Vector3(xa, FloorStart(ya), za), at + new Vector3(xb, yb, zb), col, false, basis, at);
        const float sink = 0.012f, inset = 0.015f;

        var wood = C(0.52f, 0.36f, 0.22f);
        var white = C(0.92f, 0.92f, 0.90f);
        var steel = C(0.70f, 0.72f, 0.74f);
        var dark = C(0.11f, 0.11f, 0.13f);
        var screen = C(0.20f, 0.45f, 0.62f);
        Color Goods(int i, float sat = 0.55f, float val = 0.75f) => Color.FromHsv(Hash(p, i), sat, val).SrgbToLinear();

        // a row of small things from x0 to x1, standing on y
        void Row(float x0, float x1, float y, float za, float zb, float high, int seed, float each = 0.16f, float sat = 0.55f)
        {
            int n = Math.Max(1, (int)((x1 - x0) / each));
            float step = (x1 - x0) / n;
            for (int i = 0; i < n; i++)
                B(x0 + i * step + 0.012f, y - sink, za, x0 + (i + 1) * step - 0.012f, y + high * (0.7f + 0.3f * Hash(p, seed + i)), zb, Goods(seed + i, sat));
        }
        // shelves between two uprights, goods on each
        void Shelves(float za, float zb, float low, float top, int boards, int seed, float sat = 0.55f)
        {
            for (int i = 0; i < boards; i++)
            {
                float y = low + (top - low) * i / boards;
                B(-w + inset, y, za, w - inset, y + 0.03f, zb, white);
                Row(-w + 0.05f, w - 0.05f, y + 0.03f, za + 0.03f, zb - 0.03f, Math.Min(0.26f, (top - low) / boards - 0.08f), seed + i * 17, 0.18f, sat);
            }
        }

        switch (p.Type)
        {
            case FurnitureType.TellerDesk:
            {
                // the counter at the front, the staff strip behind it; glass above where the desk is high
                float back = d - 0.6f;
                B(-w, 0, back, w, H, d - 0.04f, C(0.84f, 0.82f, 0.78f));
                B(-w - 0.02f, H - sink, back - 0.02f, w + 0.02f, H + 0.05f, d, C(0.34f, 0.22f, 0.14f));
                int places = Math.Max(1, (int)MathF.Round(p.W / 1.2f));
                for (int i = 0; i < places; i++)
                {
                    float x = -w + p.W * (i + 0.5f) / places;
                    B(x - 0.22f, H + 0.05f - sink, back + 0.05f, x + 0.22f, H + 0.34f, back + 0.09f, dark);   // the clerk's screen
                    B(x - 0.20f, H + 0.09f, back + 0.04f, x + 0.20f, H + 0.31f, back + 0.06f, screen);
                }
                if (H <= 1.12f) break;
                for (int i = 0; i <= places; i++)
                {
                    float x = Math.Clamp(-w + p.W * i / places, -w + 0.03f, w - 0.03f);
                    B(x - 0.03f, H + 0.05f - sink, d - 0.09f, x + 0.03f, H + 0.8f, d - 0.03f, steel);
                }
                B(-w + inset, H + 0.05f - sink, d - 0.07f, w - inset, H + 0.78f, d - 0.055f, Glass);
                B(-w, H + 0.78f - sink, d - 0.1f, w, H + 0.83f, d - 0.02f, steel);
                break;
            }
            case FurnitureType.ShopCounter:
            {
                float back = d - 0.6f;
                bool food = _shop is ShopFrontKind.Bakery or ShopFrontKind.Butcher or ShopFrontKind.Deli;
                bool pharmacy = _shop == ShopFrontKind.Pharmacy;
                float top = food ? 0.8f : Math.Min(1.0f, H);
                B(-w, 0, back, w, top, d - 0.04f, pharmacy ? white : C(0.62f, 0.44f, 0.30f));
                B(-w - 0.02f, top - sink, back - 0.02f, w + 0.02f, top + 0.04f, d, food || pharmacy ? steel : dark);
                if (food)
                {
                    // the glass case on the counter: what is sold under it, a till at its end
                    float x1 = w - 0.45f;
                    var item = _shop == ShopFrontKind.Butcher ? C(0.62f, 0.16f, 0.14f) : _shop == ShopFrontKind.Bakery ? C(0.76f, 0.52f, 0.24f) : C(0.86f, 0.72f, 0.36f);
                    for (float x = -w + 0.08f; x < x1 - 0.14f; x += 0.2f)
                        B(x, top + 0.04f - sink, back + 0.16f, x + 0.14f, top + 0.12f + 0.06f * Hash(p, (int)(x * 40)), d - 0.16f, item);
                    B(-w + inset, top + 0.34f, back + 0.06f, x1, top + 0.355f, d - 0.06f, Glass);
                    B(-w + inset, top + 0.04f - sink, d - 0.075f, x1, top + 0.34f + sink, d - 0.06f, Glass);
                    B(x1, top + 0.04f - sink, back + 0.14f, w - 0.08f, top + 0.3f, back + 0.42f, dark);
                }
                else
                {
                    B(w - 0.5f, top + 0.04f - sink, back + 0.1f, w - 0.1f, top + 0.16f, back + 0.4f, dark);
                    B(w - 0.46f, top + 0.16f - sink, back + 0.12f, w - 0.14f, top + 0.4f, back + 0.17f, dark);
                    B(w - 0.43f, top + 0.2f, back + 0.11f, w - 0.17f, top + 0.37f, back + 0.13f, screen);
                }
                // behind the staff: the bread shelves, the meat rail, or the Sichtwahl drawers and boxes
                if (H < 1.5f) break;
                float z0 = -d, z1 = -d + 0.26f;
                B(-w + inset, 0, z0, w - inset, H, z0 + 0.04f, pharmacy ? white : wood * 0.8f);
                foreach (float x in new[] { -w, w - 0.04f }) B(x, 0, z0 + inset, x + 0.04f, H - inset, z1, pharmacy ? white : wood);
                if (_shop == ShopFrontKind.Butcher)
                {
                    B(-w + inset, H - 0.18f, z1 - 0.06f, w - inset, H - 0.15f, z1 - 0.03f, steel);
                    for (float x = -w + 0.12f; x < w - 0.18f; x += 0.22f)
                        B(x, H - 0.55f - 0.2f * Hash(p, (int)(x * 40)), z1 - 0.085f, x + 0.09f, H - 0.15f - sink, z1 - 0.01f, C(0.55f, 0.18f, 0.14f));
                }
                else
                {
                    if (pharmacy)
                        for (float x = -w + 0.06f; x < w - 0.3f; x += 0.34f)
                        {
                            B(x, 0.08f, z1 - 0.04f, x + 0.3f, 0.42f, z1 - inset, steel);
                            B(x, 0.46f, z1 - 0.04f, x + 0.3f, 0.80f, z1 - inset, steel);
                        }
                    Shelves(z0 + 0.04f - sink, z1, 0.9f, H - 0.05f, 3, 3, pharmacy ? 0.18f : 0.55f);
                    if (_shop == ShopFrontKind.Bakery)
                        for (int i = 0; i < 2; i++)
                            Row(-w + 0.05f, w - 0.05f, 0.25f + i * 0.3f, z0 + 0.06f, z1 - 0.04f, 0.14f, 90 + i, 0.3f, 0.6f);
                }
                if (pharmacy)
                {
                    var green = C(0.10f, 0.55f, 0.25f);
                    B(-0.05f, H, z0 + 0.02f, 0.05f, H + 0.3f, z0 + 0.06f, green);
                    B(-0.15f, H + 0.10f, z0 + 0.035f, 0.15f, H + 0.20f, z0 + 0.075f, green);
                }
                break;
            }
            case FurnitureType.CashMachine:
                B(-w, 0, -d, w, H, d - 0.12f, C(0.30f, 0.33f, 0.38f));
                B(-w + inset, 0, d - 0.12f - sink, w - inset, 0.95f, d - 0.02f, steel * 0.8f);
                B(-w + 0.08f, 0.95f - sink, d - 0.14f, w - 0.08f, 1.02f, d, steel);              // the keypad shelf
                B(-0.12f, 1.02f - sink, d - 0.10f, 0.12f, 1.035f, d - 0.02f, dark);
                B(-w + 0.10f, 1.10f, d - 0.12f - sink, w - 0.10f, 1.48f, d - 0.095f, dark);
                B(-w + 0.13f, 1.13f, d - 0.10f, w - 0.13f, 1.45f, d - 0.08f, screen);
                B(-w + inset, H - 0.16f, d - 0.12f - sink, w - inset, H - inset, d - 0.09f, C(0.10f, 0.40f, 0.55f));
                B(w - 0.22f, 0.82f, d - 0.03f, w - 0.08f, 0.85f, d - 0.008f, dark);             // the note slot
                break;
            case FurnitureType.DepositBoxes:
            {
                B(-w, 0, -d, w, H, d - 0.03f, C(0.55f, 0.57f, 0.60f));
                int cols = Math.Max(2, (int)(p.W / 0.3f)), rows = 5;
                float cw = (p.W - 0.08f) / cols, rh = (H - 0.3f) / rows;
                for (int i = 0; i < cols; i++)
                    for (int k = 0; k < rows; k++)
                    {
                        float x = -w + 0.04f + i * cw, y = 0.2f + k * rh;
                        B(x + 0.012f, y + 0.012f, d - 0.03f - sink, x + cw - 0.012f, y + rh - 0.012f, d - 0.012f, steel);
                        B(x + cw / 2 - 0.015f, y + rh / 2 - 0.015f, d - 0.02f, x + cw / 2 + 0.015f, y + rh / 2 + 0.015f, d, dark);
                    }
                break;
            }
            case FurnitureType.Gondola:
                // a spine with shelves of goods on both sides
                B(-w + 0.04f, 0, -0.025f, w - 0.04f, H, 0.025f, steel);
                B(-w, 0, -d, w, 0.12f, d, dark);
                Shelves(-d + inset, -0.025f + sink, 0.12f - sink, H, H > 1.6f ? 4 : 3, 11);
                Shelves(0.025f - sink, d - inset, 0.12f - sink, H, H > 1.6f ? 4 : 3, 61);
                break;
            case FurnitureType.ChilledCabinet:
                if (H < 1.5f)
                {
                    // a served cheese counter: wheels and pieces under glass
                    B(-w, 0, -d, w, 0.8f, d - 0.04f, white);
                    for (float x = -w + 0.1f; x < w - 0.28f; x += 0.3f)
                        B(x, 0.8f - sink, -d + 0.14f, x + 0.22f, 0.88f + 0.07f * Hash(p, (int)(x * 40)), d - 0.18f, C(0.92f, 0.74f, 0.28f));
                    B(-w + inset, H - 0.04f, -d + inset, w - inset, H - 0.025f, d - 0.06f, Glass);
                    B(-w + inset, 0.8f - sink, d - 0.075f, w - inset, H - 0.04f + sink, d - 0.06f, Glass);
                    break;
                }
                B(-w, 0, -d, w, H, -d + 0.05f, steel);
                B(-w + 0.03f, 0, -d + 0.05f - sink, w - 0.03f, 0.35f, d - 0.02f, white);
                B(-w + 0.06f, H - 0.18f, -d + 0.05f - sink, w - 0.06f, H - inset, d - 0.02f, white);
                B(-w + 0.1f, H - 0.2f, d - 0.1f, w - 0.1f, H - 0.18f + sink, d - 0.04f, Lit(0.85f, 0.95f, 1.0f));
                foreach (float x in new[] { -w + 0.045f, w - 0.085f }) B(x, 0.35f - 2 * sink, -d + 0.05f - sink, x + 0.04f, H - 0.18f + sink, d - 0.035f, steel);
                Shelves(-d + 0.05f - sink, d - 0.08f, 0.35f - sink, H - 0.2f, 4, 23, 0.45f);
                break;
            case FurnitureType.ProduceTable:
            {
                float top = H - 0.25f;
                foreach (float x in new[] { -w + 0.04f, w - 0.1f })
                    foreach (float z in new[] { -d + 0.04f, d - 0.1f })
                        B(x, 0, z, x + 0.06f, top + sink, z + 0.06f, wood * 0.7f);
                B(-w, top, -d, w, top + 0.06f, d, wood);
                bool flowers = _shop == ShopFrontKind.Florist;
                int nx = Math.Max(2, (int)(p.W / 0.38f)), nz = 2;
                float cw = (p.W - 0.06f) / nx, cd = (p.D - 0.06f) / nz;
                for (int i = 0; i < nx; i++)
                    for (int k = 0; k < nz; k++)
                    {
                        float x = -w + 0.03f + i * cw, z = -d + 0.03f + k * cd;
                        var col = Goods(i * 3 + k + 5, 0.75f, 0.8f);
                        // the back row stands higher, a step for buckets
                        float y = top + 0.06f - sink + (k == 0 ? 0.08f : 0);
                        if (flowers)
                        {
                            float cx = x + cw / 2, cz = z + cd / 2;
                            B(cx - 0.09f, y, cz - 0.09f, cx + 0.09f, y + 0.2f, cz + 0.09f, steel);
                            B(cx - 0.05f, y + 0.2f - sink, cz - 0.05f, cx + 0.05f, y + 0.34f, cz + 0.05f, C(0.18f, 0.42f, 0.16f));
                            B(cx - 0.11f, y + 0.34f - sink, cz - 0.11f, cx + 0.11f, y + 0.46f, cz + 0.11f, col);
                        }
                        else
                        {
                            B(x + 0.015f, y, z + 0.015f, x + cw - 0.015f, y + 0.07f, z + cd - 0.015f, wood * 0.85f);
                            B(x + 0.04f, y + 0.07f - sink, z + 0.04f, x + cw - 0.04f, y + 0.15f, z + cd - 0.04f, col);
                        }
                    }
                break;
            }
            case FurnitureType.ClothesRail:
                foreach (float x in new[] { -w, w - 0.04f })
                {
                    B(x, 0, -d, x + 0.04f, 0.04f, d, steel);
                    B(x + 0.008f, 0.04f - sink, -0.015f, x + 0.032f, H, 0.015f, steel);
                }
                B(-w + 0.02f, H - 0.05f, -0.012f, w - 0.02f, H - 0.025f, 0.012f, steel);
                for (float x = -w + 0.1f; x < w - 0.12f; x += 0.11f)
                {
                    int n = (int)((x + w) * 30);
                    B(x, H - 0.75f - 0.2f * Hash(p, n), -d * 0.75f, x + 0.06f, H - 0.08f, d * 0.75f, Goods(n, 0.5f, 0.65f));
                }
                break;
            case FurnitureType.FittingCabin:
            {
                var panel = C(0.80f, 0.76f, 0.68f);
                var curtain = C(0.45f, 0.12f, 0.18f);
                B(-w, 0, -d, w, H, -d + 0.05f, panel);
                B(-w, 0, -d + 0.05f - sink, -w + 0.05f, H - inset, d, panel);
                B(w - 0.05f, 0, -d + 0.05f - sink, w, H - inset, d, panel);
                B(-w + 0.04f, H - 0.08f, d - 0.075f, w - 0.04f, H - 0.04f, d - 0.045f, steel);
                for (float x = -w + 0.06f; x < w * 0.45f; x += 0.14f)
                    B(x, 0.15f, d - 0.055f + 0.012f * ((int)((x + w) * 20) % 2), x + 0.135f, H - 0.07f, d - 0.025f, curtain);
                break;
            }
            case FurnitureType.DisplayTable:
            {
                var top = _shop == ShopFrontKind.Electronics ? white : wood;
                B(-w, H - 0.06f, -d, w, H, d, top);
                foreach (float x in new[] { -w + 0.05f, w - 0.11f })
                    B(x, 0, -d + 0.05f, x + 0.06f, H - 0.06f + sink, d - 0.05f, _shop == ShopFrontKind.Electronics ? steel : wood * 0.7f);
                int nx = Math.Max(2, (int)(p.W / 0.4f));
                float cw = (p.W - 0.1f) / nx;
                for (int i = 0; i < nx; i++)
                {
                    float x = -w + 0.05f + i * cw;
                    for (int k = 0; k < 2; k++)
                    {
                        float z = k == 0 ? -d + 0.08f : 0.04f, z1 = k == 0 ? -0.04f : d - 0.08f;
                        if (_shop == ShopFrontKind.Electronics)
                        {
                            B(x + 0.06f, H - sink, z + 0.04f, x + cw - 0.06f, H + 0.02f, z1 - 0.04f, dark);
                            B(x + 0.08f, H + 0.02f - sink, z + 0.06f, x + cw - 0.08f, H + 0.026f, z1 - 0.06f, screen);
                        }
                        else
                        {
                            // folded clothes, stacks of books, boxes: a stack per place
                            float high = 0.05f + 0.14f * Hash(p, i * 2 + k + 31);
                            B(x + 0.04f, H - sink, z + 0.02f, x + cw - 0.04f, H + high, z1 - 0.02f, Goods(i * 2 + k + 7, 0.45f, 0.7f));
                        }
                    }
                }
                break;
            }
            case FurnitureType.GlassCase:
            {
                // a low case (jewels, goods) or a tall lit one (frames) against the wall
                bool tall = H > 1.4f;
                float basis0 = tall ? 0.7f : H - 0.25f;
                B(-w, 0, -d, w, basis0, d, C(0.28f, 0.22f, 0.18f));
                if (tall) B(-w + inset, basis0 - sink, -d + inset, w - inset, H, -d + 0.05f, white);
                int boards = tall ? 3 : 1;
                float step = (H - basis0) / boards;
                for (int i = 0; i < boards; i++)
                {
                    float y = basis0 + i * step;
                    if (i > 0) B(-w + inset, y, -d + 0.05f - sink, w - inset, y + 0.015f, d - 0.05f, Glass);
                    for (float x = -w + 0.1f; x < w - 0.16f; x += 0.22f)
                        B(x, y + (i > 0 ? 0.015f : 0) - sink, -0.05f, x + 0.12f, y + 0.06f + (tall ? 0.01f : 0.04f), 0.07f,
                            _shop == ShopFrontKind.Optician ? dark : _shop == ShopFrontKind.Jeweller ? C(0.95f, 0.78f, 0.28f) : Goods((int)((x + w) * 20) + i));
                }
                B(-w + inset, H - 0.02f, -d + 0.05f - sink, w - inset, H - 0.005f, d - inset, Glass);
                B(-w + inset, basis0 - sink, d - 0.03f, w - inset, H - 0.02f + sink, d - inset, Glass);
                break;
            }
            case FurnitureType.SalonChair:
            {
                var pad = C(0.14f, 0.14f, 0.16f);
                B(-0.22f, 0, -0.22f, 0.22f, 0.05f, 0.22f, steel);
                B(-0.05f, 0.05f - sink, -0.05f, 0.05f, 0.42f + sink, 0.05f, steel);
                B(-0.27f, 0.42f, -0.25f, 0.27f, 0.52f, 0.27f, pad);
                B(-0.24f, 0.52f - sink, -d + 0.04f, 0.24f, H, -0.2f, pad);
                foreach (float x in new[] { -w + 0.04f, w - 0.1f })
                {
                    B(x + 0.015f, 0.52f - sink, -0.165f, x + 0.045f, 0.66f, -0.135f, steel);
                    B(x, 0.66f - sink, -0.22f, x + 0.06f, 0.70f, 0.22f, pad);
                }
                B(-0.15f, 0.18f, d - 0.1f, 0.15f, 0.21f, d - 0.02f, steel);
                B(-0.02f, 0.18f + sink, 0.04f, 0.02f, 0.2f, d - 0.09f, steel);
                break;
            }
            case FurnitureType.BikeStand:
            {
                if (_shop is ShopFrontKind.Sport or ShopFrontKind.SportRental)
                {
                    // a rack of skis standing in pairs
                    B(-w, 0, -d, w, 0.1f, d, wood * 0.8f);
                    B(-w, H * 0.6f, -d, w, H * 0.6f + 0.06f, -d + 0.05f, wood * 0.8f);
                    foreach (float x in new[] { -w, w - 0.05f }) B(x, 0.1f - sink, -d + inset, x + 0.05f, H * 0.6f + sink, -d + 0.04f, wood);
                    for (float x = -w + 0.09f; x < w - 0.18f; x += 0.22f)
                    {
                        int n = (int)((x + w) * 20);
                        var col = Goods(n, 0.7f, 0.75f);
                        for (int k = 0; k < 2; k++)
                        {
                            float a = x + k * 0.07f;
                            B(a, 0.1f - sink, -d + 0.07f, a + 0.055f, H - 0.12f * Hash(p, n), -d + 0.10f, col);
                            B(a + 0.008f, 0.75f, -d + 0.09f, a + 0.047f, 1.0f, -d + 0.14f, dark);
                        }
                    }
                    break;
                }
                // a bicycle in its stand, side on
                var paint = Goods(3, 0.7f, 0.7f);
                float r = 0.33f, axle = 0.36f, wx = w - r - 0.02f;
                foreach (float cx in new[] { -wx, wx })
                {
                    // a wheel as an eight-sided ring of bars
                    B(cx - 0.14f, axle + r - 0.04f, -0.02f, cx + 0.14f, axle + r, 0.02f, dark);
                    B(cx - 0.14f, axle - r, -0.02f, cx + 0.14f, axle - r + 0.04f, 0.02f, dark);
                    B(cx - r, axle - 0.14f, -0.02f, cx - r + 0.04f, axle + 0.14f, 0.02f, dark);
                    B(cx + r - 0.04f, axle - 0.14f, -0.02f, cx + r, axle + 0.14f, 0.02f, dark);
                    foreach (int sx in new[] { -1, 1 })
                        foreach (int sy in new[] { -1, 1 })
                        {
                            float x = cx + sx * 0.22f, y = axle + sy * 0.22f;
                            B(x - 0.07f, y - 0.07f, -0.007f, x + 0.07f, y + 0.07f, 0.007f, dark);
                        }
                    B(cx - 0.035f, axle - 0.035f, -0.092f, cx + 0.035f, axle + 0.035f, 0.092f, steel);
                    B(cx - 0.02f, axle, -0.033f, cx + 0.02f, 0.79f, 0.033f, paint);                 // fork and seat stay
                }
                B(-wx, 0.72f, -0.048f, wx, 0.765f, 0.048f, paint);                                   // the top tube
                B(-wx, axle - 0.025f, -0.062f, 0.05f, axle + 0.025f, 0.062f, paint);                 // the chain stay
                B(-0.03f, axle - 0.05f, -0.076f, 0.03f, 0.74f, 0.076f, paint);                       // the seat tube
                B(-0.13f, 0.86f, -0.05f, 0.07f, 0.9f, 0.05f, dark);                                  // the saddle
                B(-0.02f, 0.74f, -0.012f, 0.02f, 0.87f, 0.012f, steel);
                B(wx - 0.008f, 0.74f, -0.014f, wx + 0.008f, H - 0.08f, 0.014f, steel);
                B(wx - 0.03f, H - 0.1f, -d + 0.08f, wx + 0.03f, H - 0.06f, d - 0.08f, dark);         // the handlebar
                B(-wx - 0.06f, 0, -d + 0.08f, -wx + 0.06f, 0.05f, d - 0.08f, steel);                 // the stand's foot
                break;
            }
            case FurnitureType.Mannequin:
            {
                var skin = C(0.86f, 0.84f, 0.80f);
                var cloth = Goods(4, 0.5f, 0.6f);
                B(-0.2f, 0, -0.2f, 0.2f, 0.04f, 0.2f, dark);
                B(-0.12f, 0.04f - sink, -0.06f, -0.02f, 0.9f, 0.06f, skin);
                B(0.02f, 0.04f - sink, -0.06f, 0.12f, 0.9f, 0.06f, skin);
                B(-0.15f, 0.86f, -0.08f, 0.15f, 1.0f, 0.08f, dark);
                B(-0.19f, 1.0f - sink, -0.1f, 0.19f, 1.5f, 0.1f, cloth);
                foreach (float x in new[] { -0.26f, 0.19f })
                    B(x, 0.9f, -0.045f, x + 0.07f, 1.47f, 0.045f, cloth * 0.85f);
                B(-0.04f, 1.5f - sink, -0.04f, 0.04f, 1.58f, 0.04f, skin);
                B(-0.1f, 1.58f - sink, -0.11f, 0.1f, H, 0.11f, skin);
                break;
            }
            case FurnitureType.TreatmentBed:
            {
                var cover = C(0.78f, 0.86f, 0.84f);
                foreach (float x in new[] { -w + 0.04f, w - 0.1f })
                    foreach (float z in new[] { -d + 0.08f, d - 0.14f })
                        B(x, 0, z, x + 0.06f, H - 0.14f, z + 0.06f, steel);
                B(-w, H - 0.14f - sink, -d, w, H - 0.04f, d, white);
                B(-w + inset, H - 0.04f - sink, -d + 0.45f, w - inset, H, d - inset, cover);
                B(-w + 0.1f, H - 0.04f - sink, -d + 0.08f, w - 0.1f, H + 0.05f, -d + 0.38f, white);   // the pillow
                break;
            }
            case FurnitureType.FoldingScreen:
            {
                // three leaves, each a little before or behind the next
                var cloth = C(0.82f, 0.76f, 0.66f);
                float leaf = p.W / 3;
                for (int i = 0; i < 3; i++)
                {
                    float x = -w + i * leaf, z = i == 1 ? 0.06f : -0.06f;
                    B(x, 0, z - 0.02f, x + 0.03f, H, z + 0.02f, wood);
                    B(x + leaf - 0.03f, 0, z - 0.02f, x + leaf, H, z + 0.02f, wood);
                    B(x + 0.03f - sink, 0.2f, z - 0.008f, x + leaf - 0.03f + sink, H - inset, z + 0.008f, cloth);
                }
                break;
            }
            case FurnitureType.ShoeRack:
            {
                // a shoe wall: sloped-looking ledges with pairs on them
                B(-w, 0, -d, w, H, -d + 0.03f, wood * 0.8f);
                foreach (float x in new[] { -w, w - 0.03f }) B(x, 0, -d + 0.03f - sink, x + 0.03f, H - inset, d, wood);
                for (int i = 0; i < 4; i++)
                {
                    float y = 0.12f + (H - 0.3f) * i / 4;
                    B(-w + 0.03f - sink, y, -d + 0.03f - sink, w - 0.03f + sink, y + 0.025f, d - inset, white);
                    for (float x = -w + 0.08f; x < w - 0.22f; x += 0.25f)
                        foreach (float pair in new[] { 0f, 0.09f })
                            B(x + pair, y + 0.025f - sink, -d + 0.1f, x + pair + 0.07f, y + 0.115f, d - 0.06f, Goods((int)((x + w) * 30) + i * 11, 0.6f, 0.7f));
                }
                break;
            }
            case FurnitureType.MagazineRack:
            {
                // stepped ledges of covers
                B(-w, 0, -d, w, H, -d + 0.04f, wood * 0.8f);
                foreach (float x in new[] { -w + 0.03f, w - 0.06f }) B(x, 0, -d + 0.04f - sink, x + 0.03f, H - inset, -d + 0.14f, wood);
                const int tiers = 4;
                for (int i = 0; i < tiers; i++)
                {
                    float y = 0.25f + (H - 0.55f) * i / tiers, front = d - (p.D - 0.14f) * i / tiers;
                    B(-w + inset, y, -d + 0.04f - sink, w - inset, y + 0.03f, front, wood);
                    for (float x = -w + 0.05f; x < w - 0.2f; x += 0.22f)
                        B(x, y + 0.03f - sink, front - 0.05f, x + 0.18f, y + 0.29f, front - 0.02f, Goods((int)((x + w) * 20) + i * 13, 0.6f, 0.85f));
                }
                break;
            }
        }
    }
}
