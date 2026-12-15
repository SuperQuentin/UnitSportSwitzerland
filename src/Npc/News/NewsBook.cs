using System;
using System.Collections.Generic;

namespace UnitSport.Npc.News;

// Plain C# (linked into the unit tests).

/// <summary>The packs a player holds, read-only: swapped whole when a sync brings new ones, so a reader never sees half of them.</summary>
public sealed class NewsBook
{
    public static readonly NewsBook Empty = new([]);

    private readonly Dictionary<string, NewsPack> _packs = [];

    public NewsBook(IEnumerable<NewsPack> packs)
    {
        foreach (var p in packs)
        {
            _packs[p.Region] = p;
            if (p.Made > Made) Made = p.Made;
        }
    }

    /// <summary>When the newest pack was made (UTC); the default time when there is none.</summary>
    public DateTime Made { get; }

    /// <summary>Every entry of every pack, expired or not.</summary>
    public int Count
    {
        get
        {
            int n = 0;
            foreach (var p in _packs.Values) n += p.Entries.Length;
            return n;
        }
    }

    /// <summary>What can be said in <paramref name="canton"/> at <paramref name="utcNow"/>: its own pack first, then the country's, each fact once. Allocates: ask once per conversation, not per frame.</summary>
    public IReadOnlyList<NewsEntry> For(string canton, DateTime utcNow)
    {
        var list = new List<NewsEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string region in new[] { canton, NewsPack.Country })
        {
            if (!_packs.TryGetValue(region, out var pack)) continue;
            foreach (var e in pack.Entries)
                if (e.Fact.Expires > utcNow && seen.Add(e.Fact.Id)) list.Add(e);
        }
        return list;
    }
}
