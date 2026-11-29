namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The bus lanes an OSM way maps (#1107), in the way's own frame: on its left and right edge, each the way its buses run
/// (+1 with the way's drawing, -1 against it, 0 none). Pure: the overlay (<see cref="OsmOverlay"/>) turns them into TLM's
/// frame. Geneva maps one road's bus lane in up to three schemes at once (<c>busway:right=lane</c> with <c>psv:lanes:forward</c>
/// and <c>lanes:psv:forward</c>, 2026-10 extract), so they are read in order and a side the first fills is kept:
/// <list type="number">
/// <item><c>busway[:left|:right|:both]</c> = <c>lane</c> (with the side's traffic) or <c>opposite_lane</c> (a contraflow lane on a one-way);</item>
/// <item><c>psv:lanes[:forward|:backward]</c>, <c>bus:lanes...</c>: <c>designated</c> as a direction's last lane is at its kerb, as its first lane
/// (of several) on a one-way at the way's other edge; a first lane on a two-way road is a central bus lane, not an edge one (counted);</item>
/// <item><c>lanes:psv[:forward|:backward]</c>, <c>lanes:bus...</c>: a count, taken as the direction's kerb lane.</item>
/// </list>
/// A one-way's plain keys (no <c>:forward</c>) are its one direction's. <c>highway=busway</c> (a road for buses only) is not an edge
/// lane: the overlay keeps its <c>highway</c> value and the reader flags the whole carriageway.
/// </summary>
public static class OsmBusLanes
{
    /// <summary>The OSM keys read; the overlay adds them to its tag set.</summary>
    public static readonly string[] Keys =
    [
        "busway", "busway:left", "busway:right", "busway:both",
        "psv:lanes", "psv:lanes:forward", "psv:lanes:backward", "bus:lanes", "bus:lanes:forward", "bus:lanes:backward",
        "lanes:psv", "lanes:psv:forward", "lanes:psv:backward", "lanes:bus", "lanes:bus:forward", "lanes:bus:backward",
    ];

    /// <summary>
    /// The way's bus lanes (<paramref name="flow"/>: +1 one-way with its drawing, -1 one-way against it, 0 two-way or unknown)
    /// and whether it also maps a central bus lane (a two-way road's lane next to the centre line, not modelled).
    /// </summary>
    public static (sbyte Left, sbyte Right, bool Central) Sides(IReadOnlyDictionary<string, string> t, int flow)
    {
        sbyte left = 0, right = 0;
        bool central = false;
        void Set(bool onRight, int travel)
        {
            if (onRight) { if (right == 0) right = (sbyte)travel; }
            else if (left == 0) left = (sbyte)travel;
        }
        // a direction's kerb (its traveller's right): the way's right going with it, its left against it
        void Kerb(int dir) => Set(dir > 0, dir);

        // 1. busway, per side or for the whole way
        foreach (bool onRight in (ReadOnlySpan<bool>)[false, true])
        {
            string? v = t.GetValueOrDefault(onRight ? "busway:right" : "busway:left") ?? t.GetValueOrDefault("busway:both");
            if (v == "lane") Set(onRight, flow != 0 ? flow : onRight ? 1 : -1);
            else if (v == "opposite_lane") Set(onRight, flow != 0 ? -flow : onRight ? 1 : -1);
        }
        switch (t.GetValueOrDefault("busway"))
        {
            case "lane" when flow == 0: Kerb(1); Kerb(-1); break;
            case "lane": Kerb(flow); break;
            // the contraflow lane on a one-way: at its own traffic's kerb
            case "opposite_lane" when flow != 0: Kerb(-flow); break;
        }

        // 2. the lanes, left to right as each direction's traffic sees them
        foreach (int dir in (ReadOnlySpan<int>)[1, -1])
        {
            string suffix = dir > 0 ? ":forward" : ":backward";
            string? lanes = null;
            foreach (string key in (ReadOnlySpan<string>)["psv:lanes", "bus:lanes"])
                lanes ??= t.GetValueOrDefault(key + suffix) ?? (flow == dir ? t.GetValueOrDefault(key) : null);
            if (lanes is null) continue;
            var each = lanes.Split('|');
            if (each[^1].Trim() == "designated") Kerb(dir);
            if (each.Length > 1 && each[0].Trim() == "designated")
            {
                // its traveller's left: the way's other edge on a one-way, the centre line on a two-way road
                if (flow == dir) Set(dir < 0, dir);
                else central = true;
            }
        }

        // 3. counts: the direction's kerb lane
        foreach (int dir in (ReadOnlySpan<int>)[1, -1])
        {
            string suffix = dir > 0 ? ":forward" : ":backward";
            foreach (string key in (ReadOnlySpan<string>)["lanes:psv", "lanes:bus"])
                if (Count(t.GetValueOrDefault(key + suffix) ?? (flow == dir ? t.GetValueOrDefault(key) : null)) > 0) Kerb(dir);
        }
        return (left, right, central);
    }

    private static int Count(string? v) => int.TryParse(v, out int n) ? n : 0;

    /// <summary>A side's value in the overlay file: <c>+</c> with TLM's drawing, <c>-</c> against it, empty for none.</summary>
    public static string Column(sbyte travel) => travel > 0 ? "+" : travel < 0 ? "-" : "";

    /// <summary>The column back: +1, -1 or 0.</summary>
    public static sbyte Parse(string v) => v == "+" ? (sbyte)1 : v == "-" ? (sbyte)-1 : (sbyte)0;
}
