using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.World;

namespace UnitSport.Airports.Flights;

/// <summary>
/// <c>--flightsboard</c>, on a server, a client or offline (<c>tools/flightsnetcheck.sh</c>, #2581): every five seconds of the
/// flights' clock, at the same instants in every process, one line for each airport with a hash of its boards then. The script
/// compares the logs.
/// </summary>
public partial class FlightsBoardLog : Node
{
    public static bool Requested => CmdArgs.Has("--flightsboard");

    private const double Step = 5, Late = 2;
    /// <summary>Steps written so far.</summary>
    public int Count { get; private set; }
    private long _last;

    public override void _Process(double delta)
    {
        // two seconds behind, so that what the server sent at that instant is here
        double now = (AirportFlights.Now - DateTime.UnixEpoch).TotalSeconds - Late;
        long step = (long)Math.Floor(now / Step);
        // the server's clock has just come: another time altogether
        if (step < _last - 2) _last = 0;
        if (step <= _last) return;
        bool first = _last == 0;
        _last = step;
        if (first) return;
        var at = DateTime.UnixEpoch.AddSeconds(step * Step);
        foreach (var a in AirportFlights.Airports)
        {
            if (AirportFlights.Book(a.Icao) is not { } book) continue;
            var l = new[] { FlightDirection.Arrival, FlightDirection.Departure }.SelectMany(d => book.Board(d, at, 60)).ToList();
            var text = new StringBuilder();
            foreach (var f in l) text.Append(f.Id).Append(FlightsText.Line(f, at, AirportFlights.Mode)).Append(f.Turn).Append(string.Join(',', f.Desks)).Append('\n');
            foreach (var f in book.OnStands(at)) text.Append(f.Id).Append(f.Stand).Append('\n');
            string source = string.Join('+', l.Select(f => f.Source).Distinct().Order());
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[flightsboard] {at:yyyy-MM-ddTHH:mm:ss} {AirportFlights.Mode} {a.Icao} {FlightRules.Hash(text.ToString()):x8} {l.Count} {source}"));
        }
        Count++;
    }
}

/// <summary>
/// <c>--flightsnet A|B|O</c>: a client (A may log in and move the sky) or an offline world (O) that asks <c>/flights</c> of each
/// airport as a player does and stays for <c>--flightsteps</c> more steps of <see cref="FlightsBoardLog"/>.
/// </summary>
public partial class FlightsNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--flightsnet");

    public FlightsNetProbe(ItemController items) : base(items, "flightsnet", "FN") { }
    public FlightsNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (_role != "O" && !await Joined(150)) { await Finish(0); return; }
        if (!await Until(() => Chat != null && AirportFlights.Instance != null, 60)) { Fail("no chat or no flights"); await Finish(0); return; }
        var log = GetParent().GetNodeOrNull<FlightsBoardLog>("FlightsBoardLog");
        var said = new List<string>();
        Chat!.LineReceived += (line, _) => said.Add(line);
        foreach (var a in AirportFlights.Airports.ToList())
        {
            said.Clear();
            Chat.Send($"/flights {a.Iata}");
            foreach (string line in said) GD.Print($"{Log} {line}");
            Expect(said.Count > 2 && said[0].Contains(a.City), $"/flights {a.Iata} answers with {said.Count} lines");
        }
        said.Clear();
        Chat.Send("/flights nowhere");
        Expect(said.Count == 1 && said[0].Contains("nowhere"), "/flights of an unknown airport says so");

        int steps = CmdArgs.Value("--flightsteps") is { } s && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 6;
        // A stays for B, who joins later: the boards are compared while both are in
        if (_role == "B") Say("in");
        if (_role == "A" && !await Heard("B", "in", 120)) Fail("B never came");
        steps += log?.Count ?? 0;
        if (_role == "A" && CmdArgs.Has("--flightsky"))
        {
            // the server's sky jumps and its day changes length: the flights already picked stay, the next follow the new hour
            if (await LogIn("test"))
            {
                int before = log!.Count;
                await Until(() => log.Count >= before + 2, 60);
                Chat.Send("/time set 6");
                int then = log.Count;
                await Until(() => log.Count >= then + 2, 60);
                Chat.Send("/time speed 2");
            }
        }
        Expect(await Until(() => log?.Count >= steps, 40 + steps * 6), $"{log?.Count ?? 0} instants written");
        await Finish(0);
    }
}
