using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Net;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>
/// The setlist by hand (#994, the desk's Music tab #2127): <c>/concert song</c> says what plays and what comes
/// next, lists the set and the CDs that could join it, skips, goes back, plays a song by number or title, seeks,
/// moves a song up or down or straight after the one playing, adds a CD of the server's library, burns a new one into it (<see cref="ServeNewSong"/>) or takes one out, shuffles, stops and starts the PA
/// and sets its level. The server holds the set (<see cref="HeldSet"/>: the CDs in order, their lengths, the song
/// cue on the shared clock, the PA level) once anyone moves it, and tells every peer and late joiner; every peer
/// plays it from that (<see cref="ConcertMusic.Position"/>), so the song and the second are the same everywhere
/// whatever each peer's copy of the library or its own idea of tonight's seed. Untouched, a venue plays tonight's
/// set from the seed on the clock. The show's operator moves a hosted set; an admin tonight's show; offline,
/// the player. A bot calls <see cref="ServeSong"/> as the chat does.
/// </summary>
public partial class ConcertService
{
    private readonly Dictionary<int, HeldSet> _sets = new();

    /// <summary>The longest set the desk builds.</summary>
    public const int MaxSetSongs = 40;

    /// <summary>The setlist the server holds for a venue, or null: tonight's set from the seed, on the clock.</summary>
    public HeldSet? SetOf(int stadium) => _sets.TryGetValue(stadium, out var s) ? s : null;

    /// <summary>The setlist a venue plays today from its seed, as this peer's CD library makes it (the server's, mirrored).</summary>
    private static CdInfo[] SetlistAt(int stadium) =>
        ConcertDirector.EventFor(StadiumCatalog.All[stadium], stadium) is { } e && CdLibrary.Instance is { } lib
            ? ConcertMusic.SetlistOf(e, lib.All.Values)
            : Array.Empty<CdInfo>();

    /// <summary>The set as the server holds it, or tonight's from the seed made into one at <paramref name="now"/> (the same song and second).</summary>
    private HeldSet SetNow(int stadium, double now)
    {
        if (SetOf(stadium) is { } held) return held;
        var set = SetlistAt(stadium);
        float[] lengths = set.Select(c => c.Duration).ToArray();
        var (index, into, _) = ConcertMusic.At(lengths, ConcertMusic.Position(lengths, now, null));
        return new HeldSet(set.Select(c => c.Id).ToArray(), lengths, new SongCue(set.Length == 0 ? 0 : index, now - into, false));
    }

    /// <summary>A CD of the server's library that a set may play: shared, not the rat beat, with a beat grid, over 30 s.</summary>
    public static bool Playable(CdInfo c) => c.Id > 0 && !CdLibrary.IsRatBeat(c.Id) && c.Duration > 30f && c.Bpm > 0;

    /// <summary>The library's CDs a set could take, by title (the desk's Add picker).</summary>
    public static CdInfo[] Addable(HeldSet? set) =>
        CdLibrary.Instance is { } lib
            ? lib.All.Values.Where(c => Playable(c) && (set == null || Array.IndexOf(set.Ids, c.Id) < 0)).OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<CdInfo>();

    private static string TitleOf(int id) => CdLibrary.Instance?.Find(id)?.Title ?? $"CD {id}";

    private const string SongUsage = "/concert song [list | library | next | prev | restart | seek <m:ss> | <n | title> | up <n> | down <n> | after <n | title | #cd id> | add <cd id | title> | new <link> [set] [track [links]] | remove <n> | shuffle | stop | play | pa <0..1> | auto]";

    /// <summary>
    /// Server (and offline): <c>/concert song ...</c> at a venue from <paramref name="sender"/>; returns the reply. The
    /// server method a bot calls for every Music tab control (<c>bots/bot-capability-map</c>).
    /// </summary>
    public string ServeSong(long sender, int stadium, string[] args, bool admin)
    {
        if (stadium < 0 || stadium >= StadiumCatalog.All.Length) return "No such venue.";
        var venue = StadiumCatalog.All[stadium];
        if (ConcertDirector.EventFor(venue, stadium) is not { } e) return "Concerts are off on this server.";
        string verb = args.Length == 0 ? "" : args[0].ToLowerInvariant();
        if (verb == "new") return ServeNewSong(sender, stadium, string.Join(' ', args.Skip(1)), admin);
        double now = ClockSync.ServerNow;
        var set = SetNow(stadium, now);
        if (verb == "library") return LibraryText(set);
        if (set.Count == 0 && verb is not ("add" or "auto" or "pa" or "level" or "volume"))
            return SetOf(stadium) == null
                ? $"{venue.Name}: no CDs to play, the desk makes its songs up. Upload some from the phone's CD app."
                : $"{venue.Name}: the set is empty; '/concert song add <cd>' puts a CD in it, '/concert song auto' brings tonight's back.";

        var (index, into, gap) = set.Now(now);
        if (verb is "" or "status" or "now") return NowPlaying(venue, e, set, SetOf(stadium) != null, index, into, gap);
        if (verb == "list") return SetlistText(venue, set, set.Cue.Off ? -1 : index);

        if (!MayMoveSongs(sender, stadium, admin))
            return "Only the show's operator or an admin changes the songs ('/concert host' takes a show).";

        string rest = string.Join(' ', args.Skip(1));
        int n = set.Count;
        HeldSet next;
        switch (verb)
        {
            case "next" or "skip": next = set with { Cue = new SongCue((index + 1) % n, now, false) }; break;
            // back to the start of this song when it has played a while, as a player's previous button
            case "prev" or "previous" or "back": next = set with { Cue = new SongCue(!gap && into > 5 ? index : (index + n - 1) % n, now, false) }; break;
            case "restart": next = set with { Cue = new SongCue(index, now, false) }; break;
            case "stop" or "off": next = set with { Cue = new SongCue(index, now, true) }; break;
            case "play" or "on": next = set with { Cue = new SongCue(index, now, false) }; break;
            case "seek":
                if (!TryTime(rest, out double t) || t < 0 || t >= set.Lengths[index]) return $"'/concert song seek <m:ss>' within the song (0:00-{Time(set.Lengths[index])}).";
                next = set with { Cue = new SongCue(index, now - t, set.Cue.Off) };
                break;
            case "up" or "down":
            {
                if (!TryNumber(rest, n, out int at)) return $"'/concert song {verb} <n>': a song's number in the set, 1-{n}.";
                int to = verb == "up" ? at - 1 : at + 1;
                if (to < 0 || to >= n) return $"\"{TitleOf(set.Ids[at])}\" is already {(verb == "up" ? "first" : "last")}.";
                SetSongs(stadium, set.Swap(at, to, now));
                return $"{venue.Name}: \"{TitleOf(set.Ids[at])}\" is now {to + 1}/{n}.";
            }
            case "remove" or "rm" or "drop":
            {
                if (!TryNumber(rest, n, out int at)) return $"'/concert song remove <n>': a song's number in the set, 1-{n}.";
                SetSongs(stadium, set.Remove(at, now));
                return $"{venue.Name}: \"{TitleOf(set.Ids[at])}\" left the set ({n - 1} songs).";
            }
            // #3126: straight after the one playing, moved there or added
            case "after":
            {
                int at = SongInSet(set, rest);
                CdInfo? pick = at < 0 ? FindCd(Addable(set), rest) : null;
                if (at < 0 && pick == null) return $"'/concert song after <n | title | #cd id>': no song '{rest}' in the set or the server's library to add.";
                if (at == index) return $"\"{TitleOf(set.Ids[at])}\" is the song playing: it cannot come after itself.";
                if (at < 0 && n >= MaxSetSongs) return $"The set is full ({MaxSetSongs} songs); remove one first.";
                int id = pick?.Id ?? set.Ids[at];
                var moved = set.PlayNext(id, pick?.Duration ?? set.Lengths[at], now);
                SetSongs(stadium, moved);
                return $"{venue.Name}: \"{TitleOf(id)}\" plays next, {Array.IndexOf(moved.Ids, id) + 1}/{moved.Count}.";
            }
            case "add":
            {
                if (n >= MaxSetSongs) return $"The set is full ({MaxSetSongs} songs); remove one first.";
                var pick = FindCd(Addable(set), rest);
                if (pick == null) return $"No CD '{rest}' in the server's library to add ('/concert song library' lists them).";
                SetSongs(stadium, set.Add(pick.Id, pick.Duration, now));
                return $"{venue.Name}: \"{pick.Title}\" joins the set as {n + 1}/{n + 1}.";
            }
            case "shuffle":
                SetSongs(stadium, set.Shuffle(new Random(), now));
                return $"{venue.Name}: the set shuffled; \"{TitleOf(set.Ids[index])}\" plays on.";
            case "pa" or "level" or "volume":
            {
                if (!float.TryParse(rest.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || !float.IsFinite(v))
                    return $"'/concert song pa <0..1>': the PA's level for everyone (now {set.Pa * 100:F0} %).";
                if (v > 1f || rest.EndsWith('%')) v /= 100f;
                v = Math.Clamp(v, 0f, 1f);
                SetSongs(stadium, set with { Pa = v });
                return $"{venue.Name}: the PA at {v * 100:F0} %.";
            }
            case "auto":
                SetSongs(stadium, null);
                return $"{venue.Name}: tonight's set runs on the clock again.";
            default:
                int song = FindSong(set, string.Join(' ', args));
                if (song < 0) return $"No song '{string.Join(' ', args)}' in the set. {SongUsage}";
                next = set with { Cue = new SongCue(song, now, false) };
                break;
        }
        SetSongs(stadium, next);
        string live = ShowLive(stadium, e) ? "" : $" (the PA plays {Clock(e.StartHour)}-{Clock(e.EndHour)}, or on a hosted set)";
        return next.Cue.Off
            ? $"{venue.Name}: the PA stops; the lights run on their own. '/concert song play' starts it again."
            : $"{venue.Name}: now {next.Cue.Index + 1}/{n} \"{TitleOf(next.Ids[next.Cue.Index])}\"{live}.";
    }

    /// <summary>A song's number in a set of <paramref name="n"/> as typed (1-based), as an index.</summary>
    private static bool TryNumber(string text, int n, out int index)
    {
        index = int.TryParse(text.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k - 1 : -1;
        return index >= 0 && index < n;
    }

    /// <summary>"83", "1:23" or "1:23.5": seconds.</summary>
    private static bool TryTime(string text, out double seconds)
    {
        seconds = 0;
        var parts = text.Trim().Split(':');
        if (parts.Length is < 1 or > 2) return false;
        if (!double.TryParse(parts[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double s)) return false;
        int m = 0;
        if (parts.Length == 2 && !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
        seconds = m * 60 + s;
        return double.IsFinite(seconds);
    }

    /// <summary>The song a typed word names: its number in the set, else the title holding every word (case and accents ignored); -1 none.</summary>
    private static int FindSong(HeldSet set, string query)
    {
        if (TryNumber(query, set.Count, out int n)) return n;
        if (int.TryParse(query.Trim().TrimStart('#'), out _)) return -1;
        string[] words = Words(query);
        if (words.Length == 0) return -1;
        for (int i = 0; i < set.Count; i++)
            if (words.All(StadiumLookup.Fold(TitleOf(set.Ids[i])).Contains)) return i;
        return -1;
    }

    /// <summary>
    /// A song of the set as <c>after</c> and <c>/concert track</c> take it; -1 none. <c>#id</c> is the CD's id and nothing else (what a button sends);
    /// a bare number its number in the set, or past the set's end a CD's id; else the words of its title.
    /// </summary>
    private static int SongInSet(HeldSet set, string query)
    {
        bool byId = query.Trim().StartsWith('#');
        int at = byId ? -1 : FindSong(set, query);
        return at < 0 && int.TryParse(query.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? Array.IndexOf(set.Ids, id) : at;
    }

    /// <summary>A CD of <paramref name="from"/> by its id, else by the words of its title.</summary>
    private static CdInfo? FindCd(CdInfo[] from, string query)
    {
        string q = query.Trim().TrimStart('#');
        if (int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return from.FirstOrDefault(c => c.Id == id);
        string[] words = Words(q);
        return words.Length == 0 ? null : from.FirstOrDefault(c => words.All(StadiumLookup.Fold(c.Title).Contains));
    }

    private static string[] Words(string q) => q.Trim().TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(StadiumLookup.Fold).Where(w => w.Length > 0).ToArray();

    private string NowPlaying(StadiumSpec venue, ConcertEvent e, HeldSet set, bool held, int index, double into, bool gap)
    {
        string by = held ? "held by the desk" : "tonight's, on the clock";
        if (set.Cue.Off) return $"{venue.Name}: the PA is stopped; '/concert song play' starts it.";
        string when = ShowLive(Array.IndexOf(StadiumCatalog.All, venue), e) ? "" : $"; the PA plays {Clock(e.StartHour)}-{Clock(e.EndHour)}";
        string now = gap
            ? $"between songs, after {index + 1}/{set.Count} \"{TitleOf(set.Ids[index])}\""
            : $"{index + 1}/{set.Count} \"{TitleOf(set.Ids[index])}\" {Time(into)} of {Time(set.Lengths[index])}";
        int after = (index + 1) % set.Count;
        string pa = set.Pa < 0.995f ? $", PA {set.Pa * 100:F0} %" : "";
        return $"{venue.Name}, {e.Artist}: {now}; next \"{TitleOf(set.Ids[after])}\" (set {by}{pa}{when}).";
    }

    private static string SetlistText(StadiumSpec venue, HeldSet set, int playing)
    {
        var sb = new StringBuilder($"{venue.Name} setlist:");
        for (int i = 0; i < set.Count; i++)
            sb.Append(i == playing ? $"  >{i + 1} {TitleOf(set.Ids[i])} ({Time(set.Lengths[i])})" : $"  {i + 1} {TitleOf(set.Ids[i])} ({Time(set.Lengths[i])})");
        return sb.ToString();
    }

    private static string LibraryText(HeldSet set)
    {
        var cds = Addable(set);
        if (cds.Length == 0) return "Every CD of the server's library that a set can play is in it already (or there are none).";
        var sb = new StringBuilder("CDs to add ('/concert song add <id>'):");
        foreach (var c in cds) sb.Append($"  #{c.Id} {c.Title} ({Time(c.Duration)})");
        return sb.ToString();
    }

    /// <summary>Whether the PA plays now: in the show's hours, or on a hosted set at any hour.</summary>
    private bool ShowLive(int stadium, ConcertEvent e)
    {
        double hour = World.WorldClock.CurrentHour;
        return SeedFor(stadium) != null || (hour >= e.StartHour && hour < e.EndHour);
    }

    private static string Time(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
    private static string Clock(float hour) => $"{(int)hour:00}:{(int)Math.Round(hour % 1 * 60):00}";

    /// <summary>Server (and offline): a venue's set changed (null: back to tonight's), told to everyone.</summary>
    private void SetSongs(int stadium, HeldSet? set)
    {
        foreach (int peer in Peers()) SendSongs(peer, stadium, set);
        Songs(stadium, set);
    }

    private void SendSongs(long peer, int stadium, HeldSet? set)
    {
        if (set == null) RpcId(peer, MethodName.SongState, stadium, Array.Empty<int>(), Array.Empty<float>(), -1, 0.0, false, 1f);
        else RpcId(peer, MethodName.SongState, stadium, set.Ids, set.Lengths, set.Cue.Index, set.Cue.At, set.Cue.Off, set.Pa);
    }

    /// <summary>Server: the sets a joining player must know.</summary>
    private void SendSongsTo(long peer)
    {
        foreach (var (stadium, s) in _sets) SendSongs(peer, stadium, s);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SongState(int stadium, int[] ids, float[] lengths, int index, double at, bool off, float pa)
    {
        if (stadium < 0 || stadium >= StadiumCatalog.All.Length) return;
        if (index < 0) { Songs(stadium, null); return; }
        // what the wire brought, checked: as many lengths as CDs, real lengths, the cue in the set
        if (ids == null || lengths == null || ids.Length != lengths.Length || ids.Length > MaxSetSongs || !double.IsFinite(at) || !float.IsFinite(pa)) return;
        if (lengths.Any(l => !float.IsFinite(l) || l <= 0f || l > 3600f)) return;
        Songs(stadium, new HeldSet(ids, lengths, new SongCue(ids.Length == 0 ? 0 : Math.Clamp(index, 0, ids.Length - 1), at, off), Math.Clamp(pa, 0f, 1f)));
    }

    private void Songs(int stadium, HeldSet? set)
    {
        if (set == null) _sets.Remove(stadium);
        else _sets[stadium] = set;
        SongsChanged++;
        if (RigOf(stadium) is { } rig) rig.Music.Held = set;
    }

    /// <summary>How many set changes this peer has had (the desk rebuilds its list on one; the probes wait on it).</summary>
    public int SongsChanged { get; private set; }
}
