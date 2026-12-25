using Godot;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>The pieces the realistic styles draw their own way (#2885): same place, same size, same collision (the collision pass has no
/// <see cref="Geo.Real"/>). Everything not here is drawn as Cartoon's.</summary>
public static partial class VillagePieces
{
    /// <summary>Draws a piece's realistic version; false: it has none.</summary>
    private static bool EmitReal(Geo g, RealGeo r, DressItem it)
    {
        switch (it.Kind)
        {
            case DressKind.Hedge: RealHedge(g.T, r, it.Length, it.Variant); return true;
            case DressKind.StoneWall: RealWall(g.T, r, it.Length, it.Variant); return true;
            case DressKind.RetainingWall: RealRetainingWall(g.T, r, it.Length, (it.Variant & 4095) / 100f, ((it.Variant >> 12) - 2048) / 100f); return true;
            case DressKind.VegetablePatch: RealPatch(g, r, it.Variant); return true;
            // among the tile's trees instead (RealTree): the 3D ones near, their pictures far
            case DressKind.FruitTree or DressKind.Linden: return true;
            default: return false;
        }
    }

    /// <summary>The tree a planned fruit tree or linden is, for the tile's own trees: as tall as its Cartoon piece; null for the other pieces.</summary>
    public static TreeInstance? RealTree(DressItem it) => it.Kind switch
    {
        DressKind.FruitTree => new TreeInstance(it.At.X, it.Y, it.At.Y, 3.8f + (it.Variant & 3) * 0.3f, 2),
        DressKind.Linden => new TreeInstance(it.At.X, it.Y, it.At.Y, 13f, StreetTreeLayout.KindLime),
        _ => null,
    };

    private static void RealHedge(Transform3D t, RealGeo r, float len, int variant)
    {
        if (RealPlants.Hedge is not { } piece || RealPlants.HedgeEnd is not { } end) return;
        const float pieceM = 1.2f;
        float h = 1.2f + (variant & 3) * 0.12f;
        // hornbeam, or the darker yew and thuja
        var tint = (variant & 4) == 0 ? new Color(1f, 1f, 1f) : new Color(0.66f, 0.76f, 0.72f);
        int n = Math.Max(1, (int)MathF.Round(len / pieceM));
        float k = (len + 0.05f) / (n * pieceM), x0 = -len * 0.5f - 0.025f;
        for (int i = 0; i < n; i++)
        {
            // every other piece turned round, so a long hedge does not repeat every metre
            bool turned = (i + variant + (int)MathF.Abs(t.Origin.X) & 1) != 0;
            var at = turned
                ? new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(x0 + (i + 1) * pieceM * k, 0, 0))
                : new Transform3D(Basis.Identity, new Vector3(x0 + i * pieceM * k, 0, 0));
            r.Model(piece, t * at, new Vector3(k, h, 1f), tint);
        }
        r.Model(end, t * new Transform3D(Basis.Identity, new Vector3(x0, 0, 0)), new Vector3(1f, h, 1f), tint);
        r.Model(end, t * new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(-x0, 0, 0)), new Vector3(1f, h, 1f), tint);
    }

    private static void RealWall(Transform3D t, RealGeo r, float len, int variant)
    {
        var col = (variant & 1) == 0 ? RealGeo.Jura : RealGeo.Schist;
        float h = 0.8f + (variant >> 1 & 3) * 0.08f;
        r.Box(t, new Vector3(0, (h - Sink) * 0.5f, 0), new Vector3(len + 0.02f, h + Sink, 0.5f), col, RealGeo.Kind.Laid);
        r.Box(t, new Vector3(0, h + 0.05f, 0), new Vector3(len + 0.02f, 0.10f, 0.54f), RealGeo.Coping, RealGeo.Kind.Slab);
    }

    private static void RealRetainingWall(Transform3D t, RealGeo r, float len, float h, float rise)
    {
        const float thick = 0.25f, cap = 0.1f;
        float half = len * 0.5f;
        float a = -rise * 0.5f, b = rise * 0.5f;   // the grade at its two ends
        foreach (float z in (ReadOnlySpan<float>)[thick, -thick])
            r.Quad(t, new Vector3(-half, a - Sink, z), new Vector3(half, b - Sink, z), new Vector3(half, b + h, z), new Vector3(-half, a + h, z), RealGeo.Schist, RealGeo.Kind.Laid);
        foreach (var (x, y) in (ReadOnlySpan<(float, float)>)[(-half, a), (half, b)])
            r.Quad(t, new Vector3(x, y - Sink, -thick), new Vector3(x, y - Sink, thick), new Vector3(x, y + h, thick), new Vector3(x, y + h, -thick), RealGeo.Schist, RealGeo.Kind.Laid);
        const float cz = thick + 0.03f;
        r.Quad(t, new Vector3(-half, a + h + cap, -cz), new Vector3(half, b + h + cap, -cz), new Vector3(half, b + h + cap, cz), new Vector3(-half, a + h + cap, cz), RealGeo.Coping, RealGeo.Kind.Slab);
        foreach (float z in (ReadOnlySpan<float>)[cz, -cz])
            r.Quad(t, new Vector3(-half, a + h, z), new Vector3(half, b + h, z), new Vector3(half, b + h + cap, z), new Vector3(-half, a + h + cap, z), RealGeo.Coping, RealGeo.Kind.Slab);
    }

    /// <summary>The patch's board edge and dug soil, its rows of greens as leaf cards, beans as vines up their sticks.</summary>
    private static void RealPatch(Geo g, RealGeo r, int variant)
    {
        const float w = 3.0f, d = 4.5f;
        g.Box(new Vector3(0, -0.05f, 0), new Vector3(w + 0.1f, 0.30f + Sink * 0.4f, d + 0.1f), Board);
        g.Box(new Vector3(0, 0.0f, 0), new Vector3(w, 0.22f + Sink * 0.4f, d), Soil);
        const float px = 1f / 2048f;
        const int rows = 4;
        for (int row = 0; row < rows; row++)
        {
            float x = -w * 0.5f + (row + 0.5f) * w / rows;
            bool beans = (variant + row) % 4 == 3;
            int n = beans ? 5 : 9;
            for (int k = 0; k < n; k++)
            {
                int hash = (k * 73 + row * 31 + variant * 17) & 0xffff;
                float z = -d * 0.5f + (k + 0.5f) * d / n, yaw = hash % 31 * 0.1f, number = hash % 97 / 97f;
                if (beans)
                {
                    int shoot = hash % 4;
                    r.Card(g.T, new Vector3(x, 0.1f, z), new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw)) * 0.55f, new Vector3(0, 1.7f, 0),
                        new Rect2((shoot * 512 + 6) * px, 4 * px, 500 * px, 696 * px), 0.9f, number, new Color(1f, 1.05f, 0.9f));
                    continue;
                }
                int sprig = hash % 6;
                var cell = new Rect2((sprig * 192 + 3) * px, 1859 * px, 186 * px, 187 * px);
                var tint = (row + variant) % 2 == 0 ? new Color(1.5f, 1.7f, 1.1f) : new Color(1.9f, 1.8f, 1.3f);
                float size = 0.36f + number * 0.12f;
                foreach (float turn in (ReadOnlySpan<float>)[yaw, yaw + 1.5f])
                    r.Card(g.T, new Vector3(x, 0.08f, z), new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)) * size, new Vector3(0.05f, size * 0.8f, 0.05f), cell, 0.9f, number, tint);
            }
        }
    }
}
