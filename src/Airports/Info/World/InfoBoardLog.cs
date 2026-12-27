using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// <c>--infoboardlog</c>, on a server, a client or offline (#2608, <c>tools/terminalnetcheck.sh</c>): every five seconds of the
/// flights' clock, at the same instants in every process, a line for each standing terminal with a hash of what all its boards
/// say and all its speakers will. The script compares the logs. An airport nobody has a schedule for (the test world's) gets one.
/// </summary>
public partial class InfoBoardLog : Node
{
    public static bool Requested => CmdArgs.Has("--infoboardlog");

    private const double Step = 5, Late = 2;
    private readonly HashSet<string> _given = [];
    private long _last;

    public override void _Process(double delta)
    {
        if (AirportTerminals.Instance is not { } terminals || AirportFlights.Instance == null) return;
        long step = (long)Math.Floor(((AirportFlights.Now - DateTime.UnixEpoch).TotalSeconds - Late) / Step);
        if (step < _last - 2) _last = 0;
        if (step <= _last) return;
        bool first = _last == 0;
        _last = step;
        if (first) return;
        var at = DateTime.UnixEpoch.AddSeconds(step * Step);
        foreach (var (key, building) in terminals.Standing)
        {
            if (AirportTerminals.Known.FirstOrDefault(p => p.Key == key) is not { } place) continue;
            var (plan, site) = (building.Shape.Plan, place.Site);
            if (AirportFlights.Book(site.Code) is not { } book)
            {
                if (_given.Add(site.Code))
                    AirportFlights.SetSite(new AirportInfo(site.Code, site.Iata, site.Name, site.Name, "CH", site.Origin.Lat, site.Origin.Lon), "Europe/Zurich", AirportInfoCheck.FacilitiesOf(plan));
                continue;
            }
            var setting = AirportInfoNode.SettingAt(site.Code, GlobalPos.FromEcef(place.Frame.Origin));
            var facts = InfoPlace.Of(plan);
            var text = new StringBuilder();
            int boards = 0, flights = 0;
            foreach (var a in plan.Of(AnchorKind.Board))
            {
                var sheet = InfoBoard.Of(plan, a).Sheet(book, facts, at, AirportFlights.Mode, setting.Languages);
                text.Append(a.Ref).Append(sheet.Key()).Append('\n');
                boards++;
                flights += Math.Max(0, sheet.Rows.Count - 1);
            }
            foreach (var a in new Announcer(setting.Languages, facts).Round(book, at, AirportFlights.Mode)) text.Append(a.Id).Append(a.Start.Ticks).Append(string.Join('|', a.Lines.Select(l => l.Text))).Append('\n');
            var shown = AirportInfoNode.Instance?.Infos.GetValueOrDefault(key);
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[infoboard] {at:yyyy-MM-ddTHH:mm:ss} {key} {FlightRules.Hash(text.ToString()):x8} {boards} boards {flights} lines, drawn {shown?.Drawn ?? 0}, signs {shown?.Ways?.Signs.Count ?? 0}"));
        }
    }
}
