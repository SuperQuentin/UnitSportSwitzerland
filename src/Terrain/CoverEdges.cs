using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// How a cover edge is drawn on an earth leaf's vertex colours (#3454): a vertex's colour is its cover's, averaged with
/// each 4-neighbour of another class (a soft step over about two cells), except across a <see cref="Hard"/> pair, where
/// each side keeps its own colour and the mesh's interpolation alone fades them over one cell (~1.2 m), as a lawn meets a
/// kerb or a path.
/// </summary>
public static class CoverEdges
{
    /// <summary>
    /// <c>--soft-paving-edge</c>: every edge averaged, as before #3454 (for comparing pictures in one launch).
    /// </summary>
    public static readonly bool Soft = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--soft-paving-edge") >= 0;

    /// <summary>A town's paved ground: the classes <see cref="VillageGround.IsPaved"/> turns on a bank, and a bay-less car park.</summary>
    public static bool IsPaving(byte c) => c is (byte)CoverClass.TownPaving or (byte)CoverClass.PavedArea
        or (byte)CoverClass.ParkingPublic or (byte)CoverClass.ParkingPrivate or (byte)CoverClass.ParkingPaved or (byte)CoverClass.RestArea;

    /// <summary>Mown green ground: grass, a park, a garden (allotments), a cemetery's lawns.</summary>
    public static bool IsLawn(byte c) => c is (byte)CoverClass.Open or (byte)CoverClass.Park
        or (byte)CoverClass.Allotment or (byte)CoverClass.Cemetery;

    /// <summary>
    /// Whether the edge between two covers is a line (paving against a lawn) rather than today's fade (paving against gravel,
    /// a field, forest floor, rock or water; any two other covers).
    /// </summary>
    public static bool Hard(byte a, byte b) => IsPaving(a) && IsLawn(b) || IsPaving(b) && IsLawn(a);

    /// <summary>
    /// A lattice vertex's ground colour (sRGB), as <see cref="TerrainMeshBuilder"/>'s boundary blend at stride 1: its cover's,
    /// averaged with each 4-neighbour's of another class but a <see cref="Hard"/> one. On a leaf's edge only the neighbours
    /// along it count, which the leaf beside it has too, so both draw the same colour there (the seam; the jitter is the
    /// leaf's own, so only the styles without it, <paramref name="even"/>, are equal to the bit).
    /// <paramref name="even"/>: without the palette's jitter. <paramref name="soft"/>: the rule before #3454 (null: <see cref="Soft"/>).
    /// </summary>
    public static Color ColourAt(byte[]? cover, int n, int i, int j, float alt, bool even = false, bool? soft = null)
    {
        bool old = soft ?? Soft;
        float Jitter(int x, int y) => even ? 0.5f : CoverPalette.Hash(x, y);
        if (cover == null) return CoverPalette.ColorFor(CoverClass.Open, alt, Jitter(i, j));
        byte centre = cover[j * n + i];
        var sum = CoverPalette.ColorFor((CoverClass)centre, alt, Jitter(i, j));
        int count = 1;
        bool rimI = i == 0 || i == n - 1, rimJ = j == 0 || j == n - 1;
        for (int q = 0; q < 4; q++)
        {
            int ni = i + (q == 0 ? 1 : q == 1 ? -1 : 0), nj = j + (q == 2 ? 1 : q == 3 ? -1 : 0);
            if (old ? (uint)ni >= n || (uint)nj >= n : q < 2 ? rimI : rimJ) continue;   // across the leaf's edge: the leaf beside it sees another
            byte other = cover[nj * n + ni];
            if (other == centre || !old && Hard(centre, other)) continue;
            sum += CoverPalette.ColorFor((CoverClass)other, alt, Jitter(ni, nj));
            count++;
        }
        return count == 1 ? sum : sum / count;
    }
}
