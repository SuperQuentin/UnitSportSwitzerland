// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Dealers and meets (phase 5)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The meet board's rules (#2342, phase 5): a player opens a meet from <b>fixed lists only</b> (a species or theme, one of the convention's places, a start
/// a few sky hours ahead), others join. No free text ever reaches another player, so no chat filter is needed. At most <see cref="MaxOpen"/> are open at
/// once, one per player, each lapses after <see cref="LifetimeSeconds"/> real seconds, and a meet closes with its owner leaving or the convention ending.
/// </summary>
public static class MeetRules
{
    public const int MaxOpen = 6, MaxJoined = 8;

    /// <summary>The last places of a meet are kept for visitors: a bot joins only while this many places are still free after it (phase 6).</summary>
    public const int BotReserve = 2;

    /// <summary>How long an open meet stays on the board, real seconds (a sky hour is about a minute of real time, so this spans the start and some more).</summary>
    public const double LifetimeSeconds = 900;

    /// <summary>The start choices: now, or this many sky hours ahead.</summary>
    public static readonly int[] StartHours = [0, 1, 2, 3];

    /// <summary>Species and themes a meet may be about. Fixed, in this order (an index is what travels).</summary>
    public static readonly string[] Themes =
    [
        "Foxes", "Wolves and dogs", "Cats and big cats", "Dragons", "Rabbits and mice", "Marmots, goats and mountain animals", "Birds",
        "Any species", "Photo walk", "Board games", "Drawing and crafts", "Chat and chill", "Dancing", "Pool and campfire",
    ];

    /// <summary>The places a meet may be at: the convention's own, in this order.</summary>
    public static readonly string[] Places =
    [
        FurconPlace.HotelLobby, FurconPlace.Dining, FurconPlace.Ballroom, FurconPlace.Bar, FurconPlace.LoungeHotel, FurconPlace.DealersHall,
        FurconPlace.HostelCommon, FurconPlace.Terrace, FurconPlace.Pool, FurconPlace.Campfire, FurconPlace.StationSquare, FurconPlace.Village,
        FurconPlace.HostelCanteen, FurconPlace.Conference, FurconPlace.HostelConference,
    ];

    public static string? OpenProblem(int theme, int place, int startIndex)
    {
        if (theme < 0 || theme >= Themes.Length) return "Pick a theme from the list.";
        if (place < 0 || place >= Places.Length) return "Pick a place from the list.";
        if (startIndex < 0 || startIndex >= StartHours.Length) return "Pick a start from the list.";
        return null;
    }

    /// <summary>The start's sky hour for choice <paramref name="startIndex"/> at sky hour <paramref name="hour"/>, in 0..24.</summary>
    public static double StartAt(double hour, int startIndex) => (Math.Floor(hour) + StartHours[startIndex]) % 24;

    public static string Clock(double hour) => FormattableString.Invariant($"{(int)hour % 24:00}:00");

    /// <summary>How a start choice reads on the form.</summary>
    public static string StartText(int startIndex) => StartHours[startIndex] == 0 ? "Now" : $"In {StartHours[startIndex]} h";

    public static string Title(int theme, int place) => $"{Themes[theme]} · {FurconPlace.Title(Places[place])}";
}

/// <summary>One open meet.</summary>
public sealed class Meet
{
    public int Id { get; init; }
    public long Owner { get; init; }
    public string OwnerName { get; init; } = "";
    public int Theme { get; init; }
    public int Place { get; init; }
    public double StartHour { get; init; }
    public double Expires { get; init; }
    public List<long> Joined { get; } = [];

    public int Attending => 1 + Joined.Count;
}

/// <summary>The open meets as pure state (the server's; every client holds a copy it was told).</summary>
public sealed class MeetBoard
{
    private int _next = 1;
    private readonly List<Meet> _meets = [];

    public IReadOnlyList<Meet> All => _meets;

    public Meet? Find(int id) => _meets.FirstOrDefault(m => m.Id == id);

    public Meet? OwnedBy(long peer) => peer == 0 ? null : _meets.FirstOrDefault(m => m.Owner == peer);

    public bool Has(long peer, int id) => Find(id) is { } m && (m.Owner == peer || m.Joined.Contains(peer));

    /// <summary>Opens a meet: one per player, <see cref="MeetRules.MaxOpen"/> at once, every choice from its list. Null with the reason when refused.</summary>
    public string? Open(long owner, string name, int theme, int place, int startIndex, double hour, double now, out Meet? meet)
    {
        meet = null;
        if (owner <= 0) return "Only a visitor opens a meet.";
        if (MeetRules.OpenProblem(theme, place, startIndex) is { } bad) return bad;
        if (OwnedBy(owner) != null) return "You have a meet open already: cancel it first.";
        if (_meets.Count >= MeetRules.MaxOpen) return $"The board is full ({MeetRules.MaxOpen} meets): wait for one to end.";
        meet = new Meet
        {
            Id = _next++, Owner = owner, OwnerName = name.Length > 24 ? name[..24] : name, Theme = theme, Place = place,
            StartHour = MeetRules.StartAt(hour, startIndex), Expires = now + MeetRules.LifetimeSeconds,
        };
        _meets.Add(meet);
        return null;
    }

    /// <summary>Joins a meet (a human or a bot): not your own, not twice, not a full one; a bot leaves <see cref="MeetRules.BotReserve"/> places for visitors.</summary>
    public string? Join(long peer, int id, bool bot = false)
    {
        if (peer == 0) return "No one there.";
        if (Find(id) is not { } m) return "That meet is over.";
        if (m.Owner == peer) return "That is your own meet.";
        if (m.Joined.Contains(peer)) return "You are on the list already.";
        if (m.Attending >= MeetRules.MaxJoined) return "That meet is full.";
        if (bot && m.Attending + MeetRules.BotReserve >= MeetRules.MaxJoined) return "The last places are for visitors.";
        m.Joined.Add(peer);
        return null;
    }

    public string? Leave(long peer, int id)
    {
        if (Find(id) is not { } m) return "That meet is over.";
        return m.Joined.Remove(peer) ? null : "You are not on that list.";
    }

    /// <summary>The owner cancels theirs.</summary>
    public string? Cancel(long owner)
    {
        if (OwnedBy(owner) is not { } m) return "You have no meet open.";
        _meets.Remove(m);
        return null;
    }

    /// <summary>Removes the lapsed meets; true if any went.</summary>
    public bool Expire(double now) => _meets.RemoveAll(m => now >= m.Expires) > 0;

    /// <summary>A peer left: their meet goes, and they leave the others'. True if anything changed.</summary>
    public bool PeerLeft(long peer)
    {
        bool any = _meets.RemoveAll(m => m.Owner == peer) > 0;
        foreach (var m in _meets) any |= m.Joined.Remove(peer);
        return any;
    }

    public bool Clear()
    {
        bool any = _meets.Count > 0;
        _meets.Clear();
        return any;
    }
}
