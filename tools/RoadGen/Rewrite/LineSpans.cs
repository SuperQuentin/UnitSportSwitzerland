namespace UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// How a source line is shared out among the network links cut from it (#2725), for reading an OSM crossing's distance along
/// the line from the junction an arm's link ends at. An OSM way runs on through its junctions, one line under several links; a
/// swissTLM3D line ends at its junctions, one line under one link.
/// </summary>
public static class LineSpans
{
    /// <summary>
    /// Between two links of one line, a gap up to this long (m) is a junction's (its network nodes lie a few metres apart, Geneva up
    /// to 7 m) and shared between them; so is a line's end this close to its first or last link.
    /// </summary>
    public const double GapM = 15.0;

    /// <summary>
    /// Each link's stretch of a line <paramref name="lineEnd"/> m long, from its two ends' distances along the line
    /// (<paramref name="links"/>: id, start's along, end's along), and whether it runs the line's way.
    /// <list type="bullet">
    /// <item>A line under one link is that link's whole, its ends however far off.</item>
    /// <item>Between two links, the cut lies midway in the gap between their ends where it is at most <see cref="GapM"/>; across a
    /// longer hole, where the line has no link (dropped, merged into a dual carriageway), each keeps its own end.</item>
    /// <item>The first link reaches back to the line's start, the last on to its end, where that is at most <see cref="GapM"/> away.</item>
    /// </list>
    /// </summary>
    public static IEnumerable<(int Id, (double Lo, double Hi, bool Forward) Span)> Of(double lineEnd, IEnumerable<(int Id, double A, double B)> links)
    {
        var sorted = links.OrderBy(x => Math.Min(x.A, x.B) + Math.Max(x.A, x.B)).ToList();
        if (sorted.Count == 1)
        {
            yield return (sorted[0].Id, (0, lineEnd, sorted[0].B >= sorted[0].A));
            yield break;
        }
        for (int k = 0; k < sorted.Count; k++)
        {
            double lo = Math.Min(sorted[k].A, sorted[k].B), hi = Math.Max(sorted[k].A, sorted[k].B);
            double from = k == 0 ? (lo <= GapM ? 0 : lo) : Cut(Math.Max(sorted[k - 1].A, sorted[k - 1].B), lo, lo);
            double to = k == sorted.Count - 1 ? (lineEnd - hi <= GapM ? lineEnd : hi) : Cut(hi, Math.Min(sorted[k + 1].A, sorted[k + 1].B), hi);
            yield return (sorted[k].Id, (from, to, sorted[k].B >= sorted[k].A));
        }
    }

    /// <summary>The cut in the gap from <paramref name="before"/> to <paramref name="after"/>: its middle, or <paramref name="own"/> across a hole.</summary>
    private static double Cut(double before, double after, double own) => after - before <= GapM ? (before + after) * 0.5 : own;
}
