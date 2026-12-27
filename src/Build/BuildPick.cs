using System.Numerics;

namespace UnitSport.Build;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md). Which slot the
// hammer's ghost takes when the view ray does not end in the cell you mean (#2398): chaining floors
// out over an edge. Everything is in the structure's own space (x, z in cells of BuildGrid.Cell,
// y in storeys of BuildGrid.Storey, as Slot).

/// <summary>A view ray in a structure's space: the eye, the unit direction, how far it runs (to what it hit, else its reach).</summary>
public readonly record struct Sight(Vector3 Eye, Vector3 Dir, float Length);

/// <summary>
/// A slot to aim at. <see cref="Held"/>: the structure itself holds a piece there up; if not, it only
/// touches (the span ends). <see cref="Score"/>: the bigger the better, to choose between structures.
/// </summary>
public readonly record struct SlotPick(Slot Slot, int Dir, float Score, bool Held);

public static class BuildPick
{
    private const float S = BuildGrid.Cell, H = BuildGrid.Storey;

    /// <summary>The direction (0 −Z, 1 +X, 2 +Z, 3 −X) a structure-local vector mostly points.</summary>
    public static int DirOf(Vector3 v) =>
        MathF.Abs(v.X) > MathF.Abs(v.Z) ? (v.X > 0 ? 1 : 3) : (v.Z > 0 ? 2 : 0);

    /// <summary>
    /// The slot of the spot <paramref name="q"/> for a piece of <paramref name="kind"/>: a floor's cell
    /// on the storey nearest, an edge piece's cell edge nearest the spot, a volume's cell. <paramref name="turn"/>
    /// is the player's R turns; <paramref name="view"/> the view (stairs and roofs face it).
    /// </summary>
    public static Slot SlotAt(PieceKind kind, int turn, Vector3 q, Vector3 view, out int dir)
    {
        int cx = (int)MathF.Floor(q.X / S), cz = (int)MathF.Floor(q.Z / S);
        int level = (int)MathF.Floor((q.Y + 0.3f) / H);
        dir = 0;
        switch (BuildGrid.ClassOf(kind))
        {
            case SlotClass.Floor:
                return Slot.Floor(cx, (int)MathF.Round(q.Y / H), cz);
            case SlotClass.Edge:
            {
                // the cell's edge nearest the spot, then turned by R
                float fx = q.X - cx * S, fz = q.Z - cz * S;
                int side = 0;
                float best = fz;
                if (S - fx < best) { best = S - fx; side = 1; }
                if (S - fz < best) { best = S - fz; side = 2; }
                if (fx < best) side = 3;
                return Slot.Edge(cx, level, cz, side + turn);
            }
            default:
                dir = (DirOf(view) + turn) & 3;
                return Slot.Volume(cx, level, cz);
        }
    }

    // ---- the four ways of choosing -------------------------------------------------------------

    /// <summary>
    /// Looking through a gap: the first storey plane the ray crosses before its end, near a piece
    /// (within <paramref name="join"/> metres), where the cell's floor is held. Null if none.
    /// </summary>
    public static SlotPick? Gap(IReadOnlyCollection<Piece> grid, Sight sight, BuildMaterial material, float join)
    {
        float dy = sight.Dir.Y;
        if (MathF.Abs(dy) < 1e-4f) return null;
        float y0 = sight.Eye.Y, y1 = y0 + dy * sight.Length;
        int lo = (int)MathF.Ceiling(MathF.Min(y0, y1) / H), hi = (int)MathF.Floor(MathF.Max(y0, y1) / H);
        int step = dy > 0 ? 1 : -1;
        for (int n = dy > 0 ? lo : hi; n >= lo && n <= hi; n += step)
        {
            float t = (n * H - y0) / dy;   // nearest plane first
            if (t <= 0 || t >= sight.Length - 0.05f) continue;
            var p = sight.Eye + sight.Dir * t;
            if (!NearPiece(grid, p, join)) continue;
            var slot = Slot.Floor((int)MathF.Floor(p.X / S), n, (int)MathF.Floor(p.Z / S));
            if (Hold(grid, new Piece(slot, PieceKind.Floor, 0, material, false)) == Holds.Held)
                return new SlotPick(slot, 0, -t, true);
        }
        return null;
    }

    /// <summary>
    /// Looking at a floor that is already there: from <paramref name="point"/> along the view's
    /// horizontal direction, at most one cell, the first held floor of the same <paramref name="level"/>.
    /// </summary>
    public static SlotPick? Beyond(IReadOnlyCollection<Piece> grid, int level, Vector3 point, Vector3 dir, BuildMaterial material) =>
        Along(grid, level, point.X, point.Z, dir, 0, S, float.MaxValue, material, furthest: false);

    /// <summary>
    /// Looking out level over an edge: the held floor of the storey <paramref name="level"/> the player stands on,
    /// the furthest along the view's horizontal direction whose middle is within <paramref name="reach"/> of the eye.
    /// If none is held, the furthest that only touches (the span's end), so the ghost can say why not.
    /// </summary>
    public static SlotPick? Level(IReadOnlyCollection<Piece> grid, Sight sight, int level, float reach, BuildMaterial material) =>
        Along(grid, level, sight.Eye.X, sight.Eye.Z, sight.Dir, 0, reach, reach, material, furthest: true);

    /// <summary>
    /// Looking at nothing: from the ray's end back toward the eye, the first slot for a piece of
    /// <paramref name="kind"/> that the structure holds. Null if none.
    /// </summary>
    public static SlotPick? Back(IReadOnlyCollection<Piece> grid, Sight sight, PieceKind kind, BuildMaterial material, int turn)
    {
        var last = default(Slot);
        for (float t = sight.Length; t > 0; t -= S / 2)
        {
            var slot = SlotAt(kind, turn, sight.Eye + sight.Dir * t, sight.Dir, out int dir);
            if (slot == last) continue;
            last = slot;
            if (Hold(grid, new Piece(slot, kind, dir, material, false)) == Holds.Held) return new SlotPick(slot, dir, t, true);
        }
        return null;
    }

    /// <summary>Floor cells of <paramref name="level"/> along a horizontal line, a quarter cell at a time, each cell once.</summary>
    private static SlotPick? Along(IReadOnlyCollection<Piece> grid, int level, float x, float z, Vector3 dir,
        float from, float to, float within, BuildMaterial material, bool furthest)
    {
        float hx = dir.X, hz = dir.Z, len = MathF.Sqrt(hx * hx + hz * hz);
        if (len < 0.2f) return null;   // looking up or down: no way along
        hx /= len; hz /= len;
        SlotPick? held = null, touching = null;
        int px = int.MinValue, pz = int.MinValue;
        for (float d = from; d <= to; d += S / 4)
        {
            float sx = x + hx * d, sz = z + hz * d;
            int cx = (int)MathF.Floor(sx / S), cz = (int)MathF.Floor(sz / S);
            if (cx == px && cz == pz) continue;
            (px, pz) = (cx, cz);
            float mx = (cx + 0.5f) * S - x, mz = (cz + 0.5f) * S - z;
            if (mx * mx + mz * mz > within * within) continue;
            var slot = Slot.Floor(cx, level, cz);
            switch (Hold(grid, new Piece(slot, PieceKind.Floor, 0, material, false)))
            {
                case Holds.Held:
                    held = new SlotPick(slot, 0, d, true);
                    if (!furthest) return held;
                    break;
                case Holds.Touches:
                    touching = new SlotPick(slot, 0, d, false);
                    break;
            }
        }
        return held ?? (furthest ? touching : null);
    }

    // ---- is a slot attached --------------------------------------------------------------------

    private enum Holds { No, Touches, Held }

    /// <summary>
    /// A free slot is attached when the structure holds a piece there up on its own
    /// (<see cref="BuildGrid.CannotPlace"/> with it not grounded). Taken or not touching anything is
    /// settled with no support pass; only a piece that shares a point with the candidate runs it.
    /// </summary>
    private static Holds Hold(IReadOnlyCollection<Piece> grid, Piece cand)
    {
        Span<BuildGrid.Point> mine = stackalloc BuildGrid.Point[8];
        int n = 0;
        foreach (var (p, _) in BuildGrid.Touches(cand)) mine[n++] = p;
        bool touches = false;
        foreach (var other in grid)
        {
            if (BuildGrid.Overlaps(other, cand)) return Holds.No;   // taken
            // two corner stairs can touch three cells apart, anchor to anchor
            if (touches || Math.Abs(other.Slot.X - cand.Slot.X) > 3 || Math.Abs(other.Slot.Y - cand.Slot.Y) > 1
                || Math.Abs(other.Slot.Z - cand.Slot.Z) > 3) continue;
            foreach (var (p, _) in BuildGrid.Touches(other))
                if (mine[..n].Contains(p)) { touches = true; break; }
        }
        if (!touches) return Holds.No;
        return BuildGrid.CannotPlace(grid, cand) == null ? Holds.Held : Holds.Touches;
    }

    /// <summary>Whether some piece's middle is within <paramref name="join"/> metres of <paramref name="p"/>.</summary>
    private static bool NearPiece(IReadOnlyCollection<Piece> grid, Vector3 p, float join)
    {
        Span<Slot> slots = stackalloc Slot[BuildGrid.MaxSlots];
        foreach (var piece in grid)
        {
            int n = BuildGrid.Slots(piece, slots);
            foreach (var at in slots[..n])
            {
                if (at.Class != piece.Slot.Class) continue;   // corner stairs: each of their cells, not the edges between
                float dx = (at.X + 0.5f) * S - p.X, dy = (at.Y + 0.5f) * H - p.Y, dz = (at.Z + 0.5f) * S - p.Z;
                if (dx * dx + dy * dy + dz * dz < join * join) return true;
            }
        }
        return false;
    }
}
