namespace UnitSport.Core;

/// <summary>Lists that are handed out and read while they may have to change. No engine in here: unit tested.</summary>
public static class SharedLists
{
    /// <summary>
    /// <paramref name="list"/> without what is <paramref name="gone"/>: the list itself while nothing is, else a new one, so whoever
    /// is walking the old one goes on undisturbed.
    /// </summary>
    public static List<T> Without<T>(List<T> list, Predicate<T> gone)
    {
        int first = list.FindIndex(gone);
        if (first < 0) return list;
        var kept = new List<T>(list.Count);
        for (int i = 0; i < list.Count; i++)
            if (i < first || i > first && !gone(list[i])) kept.Add(list[i]);
        return kept;
    }
}
