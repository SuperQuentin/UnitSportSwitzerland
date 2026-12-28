using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.World;

/// <summary>
/// Tells a player on a server whose map is not this copy's (#3187), once a join for each thing, and only where it matters: standing on
/// a leaf the server does not have or has from another build, or at an airport whose network only this copy has. This copy reads its
/// own leaves first, so without a word the others seemed to float or to walk through walls, and the airport stood there without a flight.
/// The other way round needs no word: what this copy lacks comes from the server.
/// </summary>
public partial class MapNotice : Node
{
    private const double CheckSeconds = 2;

    /// <summary>How near an airport's middle it is told, m.</summary>
    private const double AirportM = 3000;

    private readonly LeafStore _store;
    private readonly LeafIndex? _server;
    private readonly Func<FootPlayer?> _me;
    private readonly Action<string> _say;
    private readonly HashSet<string> _said = [];
    // the airports whose network only this copy has
    private List<(AirportSite Site, EcefPos At)> _ownAirports = [];
    private double _wait;

    public static MapNotice? Instance { get; private set; }

    /// <summary>The two maps were held against each other.</summary>
    public bool Compared { get; private set; }

    /// <summary>What was told last: "only", "other", "airport"; null, nothing (the check's).</summary>
    public string? Told { get; private set; }

    /// <summary>How often the player's place was looked at (the check's).</summary>
    public int Looks { get; private set; }

    /// <param name="server">The server's leaves; null: it holds none.</param>
    public MapNotice(LeafStore store, LeafIndex? server, Func<FootPlayer?> me, Action<string> say)
    {
        Name = "MapNotice";
        (_store, _server, _me, _say) = (store, server, me, say);
    }

    public MapNotice() : this(LeafStore.Empty, null, () => null, _ => { }) { }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override async void _Ready()
    {
        var served = AirportSites.Served.Select(s => s.Code).ToHashSet(StringComparer.Ordinal);
        var all = await AirportSites.LoadAsync(null);
        if (!IsInsideTree()) return;
        _ownAirports = [.. all.Where(s => !served.Contains(s.Code)).Select(s => (s, s.Origin.ToEcef()))];
        int only = 0, other = 0;
        foreach (var key in _store.LocalKeys)
            switch (_store.DifferenceFrom(_server, key))
            {
                case MapDifference.OnlyHere: only++; break;
                case MapDifference.OtherBuild: other++; break;
            }
        GD.Print($"[mapnotice] this copy's {_store.LocalKeys.Count} leaves against the server's {_server?.Count ?? 0}: {only} only here, {other} of another build; "
            + $"airports only here: {(_ownAirports.Count == 0 ? "none" : string.Join(", ", _ownAirports.Select(a => a.Site.Code)))}");
        Compared = true;
    }

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0) return;
        _wait = CheckSeconds;
        if (_me() is not { } me || me.Global.Body != BodyId.Earth) return;
        var at = me.Global.Ecef;
        if (Compared) Looks++;
        switch (_store.DifferenceFrom(_server, CubeKey.FromEcef(at, LeafFrames.LeafLevel)))
        {
            case MapDifference.OnlyHere: Say("only", "This server does not have this part of your map: others see different ground here."); return;
            case MapDifference.OtherBuild: Say("other", "This server has another version of the map here: others may seem to float or walk through walls."); return;
        }
        foreach (var (site, middle) in _ownAirports)
            if (Distance(at, middle) < AirportM) { Say("airport", $"This server has no flights at {(site.Name.Length > 0 ? site.Name : site.Code)}: its map lacks this airport."); return; }
    }

    private static double Distance(EcefPos a, EcefPos b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

    private void Say(string kind, string text)
    {
        Told = kind;
        if (!_said.Add(text)) return;
        GD.Print($"[mapnotice] {text}");
        _say(text);
    }
}
