using UnitSport.Items;

namespace UnitSport.Build;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md). What the hammer's take-back mode
// (#2434) says about the piece looked at: whose it is, what comes back, what falls with it. The rules are the
// server's (Structures.ServeRemove: yours, within reach) and BuildGrid's (what a piece holds up); this only reads them.

public static class TakeBackLogic
{
    /// <summary>The owner every piece has offline (<c>Structures.OwnerId</c>).</summary>
    public const string LocalOwner = "local";

    /// <summary>
    /// Whether a piece's owner as the client sees it (the name the server calls its builder, "local" offline) is <paramref name="me"/>,
    /// the same for this player (<c>Structures.MyName</c>). Not known yet (null or empty) counts as yours: the server decides,
    /// this only spares a wasted press.
    /// </summary>
    public static bool Mine(string owner, string? me) =>
        string.IsNullOrEmpty(me) || owner.Equals(me, StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the piece cannot be taken back, in the server's words (<c>Structures.ServeRemove</c>), or null.</summary>
    public static string? Refusal(bool mine, bool inReach) =>
        !mine ? "That is not yours." : !inReach ? "Too far away." : null;

    /// <summary>What comes back, e.g. "+5 Wood planks" (the server refunds the piece's full cost).</summary>
    public static string RefundText(PieceKind kind, BuildMaterial material, Func<ItemId, string> name) =>
        string.Join(", ", BuildGrid.Cost(kind, material).Select(c => $"+{c.Count} {name(c.Id)}"));

    /// <summary>The pieces that would fall if <paramref name="taken"/> went: what <see cref="BuildGrid.Fallen"/> says without it.</summary>
    public static List<Piece> Falling(IReadOnlyCollection<Piece> grid, Slot taken) =>
        BuildGrid.Fallen(grid.Where(p => p.Slot != taken).ToList());

    /// <summary>
    /// "3 pieces will fall", and what becomes of them, truthfully: the server refunds only the piece taken back; what falls is
    /// lost, except in a match, where a share of its materials is left as rubble to loot (<paramref name="rubblePercent"/>).
    /// Empty when nothing falls.
    /// </summary>
    public static string FallText(int count, bool match, int rubblePercent) =>
        count <= 0 ? ""
        : (count == 1 ? "1 piece will fall" : $"{count} pieces will fall") + (match ? $", {rubblePercent}% left as rubble" : ", lost");
}
