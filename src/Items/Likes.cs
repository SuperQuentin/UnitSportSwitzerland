using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Net;

namespace UnitSport.Items;

// Plain C#, no Godot: linked into the unit tests (docs/notes/items/likes.md).

/// <summary>
/// The strand's rules (#3291): a gadget left in the world earns its owner likes, one by itself per user, object and Swiss day
/// for using it, and up to five thumbs-ups beside. The server alone decides (<c>PlacedObjects.Likes</c>).
/// </summary>
public static class LikeRules
{
    public const int UsesPerDay = 1, ThumbsPerDay = 5;

    /// <summary>The day the limits count in: the Swiss calendar date, yyyymmdd.</summary>
    public static int Today() => Adventure.Together.Zurich.DayAndWeek(DateTime.UtcNow).Day;

    /// <summary>The person behind a player id: a second window on one install is <c>KEY:2</c>, still the same person.</summary>
    public static string Person(string id)
    {
        int colon = id.LastIndexOf(':');
        return colon > 0 && id.Length - colon is > 1 and <= 4 && id.AsSpan(colon + 1).IndexOfAnyExceptInRange('0', '9') < 0
            ? id[..colon] : id;
    }

    /// <summary>Both are proven people (no name key, no bot, no match) and not the same one.</summary>
    public static bool CanLike(string owner, string user) =>
        PlayerIds.IsId(owner) && PlayerIds.IsId(user)
        && !owner.StartsWith("bot:", StringComparison.Ordinal) && !user.StartsWith("bot:", StringComparison.Ordinal)
        && Person(owner) != Person(user);
}

/// <summary>One object's likes: the total, and who gave what today (kept with the object, so it survives a restart).</summary>
public sealed class LikeLedger
{
    public int Total { get; set; }
    /// <summary>The Swiss day (yyyymmdd) <see cref="By"/> counts.</summary>
    public int Day { get; set; }
    /// <summary>Person to [used (0/1), thumbs-ups] on <see cref="Day"/>.</summary>
    public Dictionary<string, int[]> By { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Counts one like of <paramref name="person"/> on <paramref name="day"/>; false over the limit.</summary>
    public bool TryLike(string person, int day, bool thumb)
    {
        if (day != Day) { Day = day; By.Clear(); }
        if (!By.TryGetValue(person, out var n) || n.Length != 2) By[person] = n = new int[2];
        int at = thumb ? 1 : 0;
        if (n[at] >= (thumb ? LikeRules.ThumbsPerDay : LikeRules.UsesPerDay)) return false;
        n[at]++;
        Total++;
        return true;
    }
}

/// <summary>A placed object's likes as its file record keeps them; a record from before likes reads as none.</summary>
public class SavedLikes
{
    public int Likes { get; set; }
    public int LikeDay { get; set; }
    public Dictionary<string, int[]>? LikedBy { get; set; }

    public LikeLedger? Ledger() => Likes > 0 ? new LikeLedger { Total = Likes, Day = LikeDay, By = LikedBy ?? new(StringComparer.Ordinal) } : null;

    public void Keep(LikeLedger? ledger)
    {
        Likes = ledger?.Total ?? 0;
        LikeDay = ledger?.Day ?? 0;
        LikedBy = ledger?.By;
    }
}

/// <summary>Likes an online owner has not been told of yet: one toast for all that came together.</summary>
public sealed class LikeBatch
{
    public readonly record struct One(string Who, string Gadget, bool Thumb);
    private readonly List<One> _likes = new();

    public void Add(string who, string gadget, bool thumb) => _likes.Add(new One(who, gadget, thumb));
    public IReadOnlyList<One> Likes => _likes;

    /// <summary>"Lea used your zipline: +1", "Lea and 2 others liked your gadgets: +6".</summary>
    public string Text()
    {
        if (_likes.Count == 0) return "";
        var first = _likes[0];
        int people = _likes.Select(l => l.Who).Distinct(StringComparer.Ordinal).Count();
        string what = _likes.All(l => l.Gadget == first.Gadget) ? first.Gadget : "gadgets";
        if (_likes.Count == 1)
            return first.Thumb ? $"{first.Who} gave your {what} a thumbs-up: +1" : $"{first.Who} used your {what}: +1";
        string who = people == 1 ? first.Who : $"{first.Who} and {people - 1} {(people == 2 ? "other" : "others")}";
        return $"{who} liked your {what}: +{_likes.Count}";
    }
}

/// <summary>Likes an absent owner got, kept in the placed-objects file until told once, at the next join.</summary>
public sealed class AwayLikes
{
    public sealed class Tally
    {
        public int Count { get; set; }
        public string Gadget { get; set; } = "";
        /// <summary>The nearest town, "" when there is none.</summary>
        public string Place { get; set; } = "";
        /// <summary>The object's likes in all, for the Journal's most liked one.</summary>
        public int Total { get; set; }
    }

    /// <summary>Object id to what it got.</summary>
    public Dictionary<string, Tally> Objects { get; set; } = new(StringComparer.Ordinal);

    public int Count => Objects.Values.Sum(t => t.Count);

    public void Add(long id, string gadget, string place, int total)
    {
        string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Objects.TryGetValue(key, out var t)) Objects[key] = t = new Tally();
        t.Count++;
        t.Gadget = gadget;
        t.Place = place;
        t.Total = total;
    }

    /// <summary>"While you were away: 14 likes, most for your zipline at Zermatt".</summary>
    public string Text()
    {
        if (Count == 0) return "";
        var best = Objects.OrderByDescending(o => o.Value.Count).ThenBy(o => o.Key, StringComparer.Ordinal).First().Value;
        string head = $"While you were away: {Count} {(Count == 1 ? "like" : "likes")}";
        string where = $"your {best.Gadget}" + (best.Place.Length > 0 ? $" at {best.Place}" : "");
        return Count == 1 ? $"{head}, for {where}" : $"{head}, most for {where}";
    }
}
