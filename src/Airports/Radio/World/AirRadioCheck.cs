using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Radio;

/// <summary>
/// The airports' radio in the running game (#2642).
/// <list type="bullet">
/// <item><c>--airradiocheck server|a|b</c> (<c>tools/airradiocheck.sh</c>): every peer writes each exchange as it comes (<c>call</c>) and as it is
/// heard (<c>heard</c>), the server each decision (<c>event</c>); <c>tools/airradiocheck.py</c> compares them. <b>a</b> goes up the tower by its door,
/// follows a landing and a departure there, comes down and asks for its own take-off from an aeroplane; <b>b</b>, who comes late, does it from
/// the cockpit of an aircraft that leaves.</item>
/// <item><c>--airradiocheck shots [--airradiodir dir]</c>, windowed and offline: the same way with pictures of the words on the screen.</item>
/// <item><c>--airradiocheck stress [--airradiostress on|made|off] [--airradiofor seconds]</c>, headless and offline: hundreds of exchanges, one cut
/// off by the next, to provoke a crash; <c>made</c>: the sounds are made and never given to the engine, <c>off</c>: the same scene without any.</item>
/// </list>
/// </summary>
public partial class AirRadioCheck : Node
{
    public static string? Role => CmdArgs.Value("--airradiocheck", notFlag: true);

    private readonly string _role;
    private readonly Func<FootPlayer?> _local;
    private bool _done, _on, _shooting, _told, _panelSeen, _sounded;
    private double _paceFrom, _quietFrom, _wait, _pressed, _stageAt, _nextTry;
    private int _stage, _calls, _pictures;
    private string _dir = "";
    private RadioCall? _heard;
    private readonly HashSet<RadioKind> _kinds = [], _mine = [];
    private readonly HashSet<string> _taken = [];
    private AirTraffic.Craft? _ride;
    private readonly HashSet<int> _left = [];

    public AirRadioCheck(string role, Func<FootPlayer?> local)
    {
        Name = "AirRadioCheck";
        (_role, _local) = (role, local);
        ProcessPriority = 1500;
    }

    private void Log(FormattableString s) => GD.Print($"[airradiocheck {_role}] {FormattableString.Invariant(s)}");

    private void Finish(bool ok, FormattableString why)
    {
        if (_done) return;
        _done = true;
        Log($"RESULT: {(ok ? "ok" : "FAILED")} ({FormattableString.Invariant(why)})");
        if (_role != "server") GetTree().Quit(ok ? 0 : 1);
    }

    private void Go(int stage, FormattableString what)
    {
        (_stage, _stageAt, _nextTry) = (stage, _wait, 0);
        Log($"stage {stage}: {FormattableString.Invariant(what)}");
    }

    private static void Speed(double x)
    {
        if (Math.Abs(SimClock.Scale - x) > 1e-6 && !SimClock.HasPending) SimClock.Schedule(x, ClockSync.ServerNow);
    }

    public override void _Process(double delta)
    {
        if (_done || AirRadio.Instance is not { } radio || AirTraffic.Instance is not { } air) return;
        _wait += delta / Math.Max(0.05, Engine.TimeScale);
        if (!_on)
        {
            _on = true;
            radio.Came += (code, c) =>
            {
                _calls++;
                _quietFrom = Math.Max(_quietFrom, RealClock.Now + RadioWords.Times(c, RadioWords.Lines(c, radio.Station(air.Fields.First(f => f.Code == code))))[^1] + 2);
                Log($"call {c.Start:F2} {code} {c.Channel} {c.Kind} {c.Number} takes {RadioWords.Times(c, RadioWords.Lines(c, radio.Station(air.Fields.First(f => f.Code == code))))[^1] * c.Rate:F2} at {AirTraffic.Clock:F2} rate {c.Rate:F0} {c.Callsign}");
            };
            if (_role == "server") air.Said += (_, e) => Log($"event {(e.At - DateTime.UnixEpoch).TotalSeconds:F2} {e.Kind} {e.Aircraft} after {(AirTraffic.Clock - (e.At - DateTime.UnixEpoch).TotalSeconds) / SimClock.Scale:F2}");
            if ((CmdArgs.Double("--airradioscale") ?? 1) is var larger && larger > 1) GetTree().Root.ContentScaleFactor = (float)larger;
            _dir = ProjectSettings.GlobalizePath(CmdArgs.Value("--airradiodir", notFlag: true) ?? "res://test_output/airradio");
        }
        if (_role == "server") { Pace(air); return; }
        if (Shots || Stress) AirTrafficCheck.OnFoot(_local(), _wait, ref _pressed);
        var field = air.Fields.FirstOrDefault(f => f.Epoch > 0);
        if (_local() is not { Placed: true } me || field == null)
        {
            if (_stage == 0 && _wait > (Stress ? 150 : 500)) Finish(false, $"never began: no airport with aircraft after {_wait:0} s: {air.Fields.Count} known, player {_local() != null}");
            if (_stage == 0) return;
            if (_local() == null || field == null) return;
            me = _local()!;
        }
        if (!_told && field != null && AirportFlights.Book(field.Code) is { } book)
        {
            _told = true;
            var now = AirTraffic.At(AirTraffic.Clock);
            Log($"flights: {string.Join(", ", book.Between(now.AddMinutes(-30), now.AddMinutes(150)).Where(x => x.Stand != null).OrderBy(x => x.Blocks).Select(x => $"{x.Blocks:HH:mm} {x.Direction} {x.Callsign}"))} UTC");
        }
        Notice(radio);
        double since = _wait - _stageAt;
        if (since > (CmdArgs.Double("--airradiowait") ?? 1500)) { Finish(false, $"stage {_stage} never ended; heard {string.Join(' ', _kinds)}"); return; }
        if (_role == "b") Cockpit(radio, air, field!, me, since, _stage);
        else Tower(radio, air, field!, me, since);
    }

    /// <summary>
    /// What is followed: its words on the screen (<c>read</c>) and its sound (<c>heard</c>), each as it begins. The sound is made aside at a low
    /// priority: a machine with nothing left for it shows the words alone, and says so here (<c>silent</c>).
    /// </summary>
    private void Notice(AirRadio radio)
    {
        if (_heard is { } was && !_sounded && radio.On != was) { _sounded = true; Log($"silent {was.Start:F2} {was.Channel} {was.Kind} {was.Number}"); }
        if (radio.On is not { } c || radio.Caption.Length == 0) return;
        // (the first frames of new words are not laid out yet)
        if (!radio.CaptionCovered) _covered = 0;
        else if (++_covered > 20) { Finish(false, $"the words run under the key hints or off the screen: \"{radio.Caption}\""); return; }
        if (c == _heard)
        {
            if (_sounded || !radio.Sounding) return;
            _sounded = true;
            if (radio.Loudest is var loud && !(loud > 0.3f)) { Finish(false, $"{c.Kind} plays, but is silent (peak {loud:F3})"); return; }
            Log($"heard {c.Start:F2} {c.Channel} {c.Kind} {c.Number} late {(AirTraffic.Clock - c.Start) / c.Rate:F2}");
            return;
        }
        (_heard, _sounded) = (c, false);
        _kinds.Add(c.Kind);
        if (c.Number == Mine) _mine.Add(c.Kind);
        Log($"read {c.Start:F2} {c.Channel} {c.Kind} {c.Number} late {(AirTraffic.Clock - c.Start) / c.Rate:F2} \"{radio.Caption}\"");
    }

    private int _covered;

    private int Mine => _local() is { } me ? AirRadio.NumberOf(me.Name) : 0;

    /// <summary>The server: the empty minutes go four times as fast once both listen, everything said at the clock's own pace.</summary>
    private void Pace(AirTraffic air)
    {
        if (!_told)
        {
            if (Multiplayer.GetPeers().Length < 2) return;
            (_told, _paceFrom) = (true, _wait + 75);
        }
        double want = _wait > _paceFrom && RealClock.Now > _quietFrom && !air.Fields.Any(f => Soon(air, f)) ? 4 : 1;
        if (SimClock.HasPending || Math.Abs(SimClock.Scale - want) < 1e-6) return;
        GetParent().GetNodeOrNull<ChatManager>(ChatManager.NodeName)?.SetWorldSpeed(want);
    }

    // ---- the tower, then an aeroplane of one's own -------------------------------------------------------

    private bool Shots => _role == "shots";

    private void Tower(AirRadio radio, AirTraffic air, AirTraffic.Field f, FootPlayer me, double since)
    {
        switch (_stage)
        {
            case 0 when Shots && CmdArgs.Has("--airradioown"):
                // the tower's pictures are there already
                me.PlaceAt((TowerCabs.Door(f.Code)?.At ?? me.GlobalPosition) + Vector3.Up * 0.3f, 0);
                Key(PlayerInput.Holster);
                Go(6, $"straight to an aeroplane");
                break;
            case 0:
                if (TowerCabs.Door(f.Code) is not { } door) { if (_wait > 500) Finish(false, $"no tower stands at {f.Code}"); return; }
                me.PlaceAt(door.At + Vector3.Up * 0.3f, door.Yaw);
                if (Shots) Key(PlayerInput.Holster);   // hands free, for the pictures
                Go(1, $"at the tower's door");
                break;
            case 1:
                if (!me.Placed || since < 3) return;
                if (Shots && !Take("door")) return;
                if (TowerCabs.InteractionFor(me)?.Text != "Go up the tower") { if (since > 60) Finish(false, $"no way up at the door ({me.GlobalPosition})"); return; }
                if (!me.TryInteract()) { Finish(false, $"E does nothing at the door"); return; }
                Go(2, $"up the tower");
                break;
            case 2:
                // stood there a moment: on its floor, with its radio
                if (since < 4) return;
                if (TowerCabs.In(me)?.Code != f.Code) { Finish(false, $"not in the cab after going up: {me.GlobalPosition}"); return; }
                if (!me.IsOnFloor()) { if (since > 10) Finish(false, $"nothing to stand on in the cab"); return; }
                if (!radio.Listening) { if (since > 10) Finish(false, $"no radio in the cab"); return; }
                Log($"in the cab {me.GlobalPosition.Y - (TowerCabs.Door(f.Code)?.At.Y ?? 0):F1} m up, {radio.TunedText}");
                if (Shots && !Take("cab")) return;
                if (Stress) { radio.Forced = true; Go(9, $"stress, radio {StressHow}"); break; }
                Go(3, $"listening in the tower");
                break;
            case 3:
                if (Shots) Speed(radio.On == null && !Soon(air, f) ? 3 : 1);
                if (Shots && radio.On is { } c && f.Craft.TryGetValue(c.Number, out var craft) && craft.Position != default)
                {
                    // the words with who they are about, once each
                    if (c.Kind is RadioKind.Land or RadioKind.LineUp or RadioKind.TakeOff or RadioKind.Taxi or RadioKind.StartPush or RadioKind.TaxiIn) Look(me, craft.Position);
                    string name = $"tower-{c.Kind}".ToLowerInvariant();
                    if (_kinds.Contains(c.Kind) && !radio.Caption.EndsWith(c.Callsign + ".", StringComparison.Ordinal)) Take(name, after: 1.6);
                }
                if (!_kinds.IsSupersetOf([RadioKind.Land, RadioKind.TaxiIn, RadioKind.StartPush, RadioKind.Taxi, RadioKind.TakeOff]) || radio.On != null) return;
                Speed(1);
                if (Shots) { Go(4, $"tuning by hand"); break; }
                Go(5, $"down again");
                break;
            case 4:
                if (since < 0.5) return;
                if (_nextTry == 0) { _nextTry = 1; radio.Tune(RadioChannel.Ground); radio.OpenPanel(); return; }
                if (since < 2 || !Take("tower-panel")) return;
                GetViewport().GuiReleaseFocus();
                Key(PlayerInput.Menu);
                Go(5, $"down again");
                break;
            case 5:
                if (since < 2) return;
                if (TowerCabs.InteractionFor(me)?.Text != "Go down")
                {
                    // back to the lift, if a look round moved us
                    Finish(false, $"no way down at the lift ({TowerCabs.InteractionFor(me)?.Text})");
                    return;
                }
                me.TryInteract();
                Go(6, $"down");
                break;
            case 6:
                if (since < 4) return;
                if (TowerCabs.In(me) != null || radio.Listening) { Finish(false, $"still in the cab"); return; }
                _heard = null;
                me.SetRide(RideKind.Plane);
                Go(7, $"in an aeroplane");
                break;
            case 7:
                if (since < 4) return;
                if (!radio.Listening) { if (since > 20) Finish(false, $"no radio in the aeroplane"); return; }
                Pilot(radio, since);
                break;
            case 9:
                Hammer(radio, f, since);
                break;
            case 8 when Shots:
                Cockpit(radio, air, f, me, since, 0);
                break;
            case > 20:
                Cockpit(radio, air, f, me, since, _stage - 20);
                break;
        }
    }

    private static bool Stress => Role == "stress";
    private static string StressHow => CmdArgs.Value("--airradiostress", notFlag: true) ?? "on";
    private int _put, _hammered;
    private double _tellAt;
    private Task<float[]>? _made;

    /// <summary>One exchange after the other, each cut off a tenth of a second into its sound; the aircraft fly on at four times the speed.</summary>
    private void Hammer(AirRadio radio, AirTraffic.Field f, double since)
    {
        Speed(4);
        if (since > _tellAt) { _tellAt += 30; Log($"{since:F0} s, {_put} exchanges, {radio.Played} played, collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, memory {System.Environment.WorkingSet >> 20} MB, of it managed {GC.GetTotalMemory(false) >> 20} MB"); }
        if (since > (CmdArgs.Double("--airradiofor") ?? 420)) { Finish(StressHow != "on" || radio.Played > 50, $"radio {StressHow}: {_put} exchanges, {radio.Played} played in {since:F0} s"); return; }
        if (StressHow == "on" && radio.Played != _hammered) { (_hammered, _nextTry) = (radio.Played, _wait + 0.1); return; }
        if (StressHow == "off" || _wait < _nextTry) return;
        if (StressHow == "made" ? _made is { IsCompleted: false } : _put > radio.Played && since < _pressed + 5) return;
        (_nextTry, _pressed) = (_wait + 0.1, since);
        var kinds = Enum.GetValues<RadioKind>();
        var call = new RadioCall((RadioChannel)(_put % 4), kinds[_put % kinds.Length], AirTraffic.Clock, (float)SimClock.Scale, (ushort)(1 + _put % 9), $"Swiss {100 + _put % 800}",
            Runway: "27", Stand: "4", Via: "A A3", Other: "Porto", Hold: "A3", WindFrom: 220, WindKnots: 9);
        _put++;
        if (StressHow == "made") { var lines = RadioWords.Lines(call, radio.Station(f)); _made = Terminal.TerminalBuilding.Aside(() => RadioSounds.Render(call, lines)); }
        else radio.Force(call);
    }

    /// <summary>Start-up, taxi, take-off, each asked by the key once the one before is answered.</summary>
    private void Pilot(AirRadio radio, double since)
    {
        if (Shots) Speed(1);
        if (_mine.Contains(RadioKind.TakeOff))
        {
            if (Shots && !_taken.Contains("own-takeoff")) { if (radio.On != null) { Take("own-takeoff", after: 1.6); return; } }
            if (radio.On != null) return;
            if (!_mine.Contains(RadioKind.OwnFirst)) { Finish(false, $"cleared for take-off away from the runway"); return; }
            if (Shots) { _mine.Clear(); Go(8, $"to a cockpit of the airport's"); return; }
            Finish(true, $"{_calls} exchanges came, {radio.Played} heard, its own: {string.Join(' ', _mine)}");
            return;
        }
        if (Shots && radio.On is { } on && on.Number == Mine) Take($"own-{on.Kind}".ToLowerInvariant(), after: 1.6);
        if (_wait < _nextTry || radio.On != null) return;
        if (_mine.Contains(RadioKind.OwnFirst) && !_moved)
        {
            // the tower has sent it to the holding point: there it is (a check's way), out of the way of the flights
            if (!ToHold(radio.Code)) { Finish(false, $"no holding point at {radio.Code}"); return; }
            _moved = true;
            _nextTry = _wait + 5;
            return;
        }
        if (_mine.Contains(RadioKind.OwnTaxi) && Shots && !_panelSeen)
        {
            if (!_taken.Contains("own-panel"))
            {
                radio.OpenPanel();
                if (_taking == "own-panel" && _wait >= _takeAt && radio.PanelCut) { Finish(false, $"the radio's panel reaches past the screen"); return; }
                Take("own-panel", after: 1);
                return;
            }
            _panelSeen = true;
            Key(PlayerInput.Menu);
            _nextTry = _wait + 1;
            return;
        }
        var want = _mine.Contains(RadioKind.OwnTaxi) ? "take-off" : _mine.Contains(RadioKind.OwnStart) ? "taxi" : "start-up";
        if (radio.AskText != "Ask for " + want) { if (since > 300) Finish(false, $"offers \"{radio.AskText}\", not {want}"); return; }
        // told to hold short: the clearance comes by itself
        if (_mine.Contains(RadioKind.OwnHold)) return;
        Key(PlayerInput.AirRadioAsk);
        Log($"asks for {want}");
        _nextTry = _wait + 12;
    }

    private bool _moved;

    private bool ToHold(string code)
    {
        if (AirfieldLook.Instance?.SiteOf(code) is not { } site || AirTraffic.Instance is not { } air || air.Fields.FirstOrDefault(f => f.Code == code) is not { } field) return false;
        foreach (var n in site.Taxi.Nodes)
        {
            if (n.Kind != TaxiNodeKind.Hold || site.Runways.FirstOrDefault(r => r.Id == n.Runway) is not { } r) continue;
            var (along, side) = AirfieldMap.On(r.A, r.B, n.At);
            double ux = (r.B.At.X - r.A.At.X) / r.Length, uy = (r.B.At.Y - r.A.At.Y) / r.Length;
            // for the pictures on the point itself; else beside it, where no flight taxies
            double off = Shots ? 0 : along < r.Length / 2 ? -38 : 38;
            if (air.OnField(field, n.At.X + ux * off, n.At.Y + uy * off) is not { } at || air.OnField(field, r.A.At.X + ux * along, r.A.At.Y + uy * along) is not { } runway) return false;
            _local()!.PlaceAt(at + Vector3.Up * 0.5f, Mathf.Atan2(at.X - runway.X, at.Z - runway.Z));
            Log($"at holding point {n.Ref}, {Math.Abs(side):F0} m from the middle of the runway");
            return true;
        }
        return false;
    }

    private static void Key(string action) => XR.XrPad.Tap(action);

    /// <summary>When an aircraft leaves its stand by the timetable; the end of time for one that does not soon.</summary>
    private static DateTime Leaves(AirTraffic.Field f, AirTraffic.Craft c)
    {
        var now = AirTraffic.At(AirTraffic.Clock);
        return AirportFlights.Book(f.Code)?.Between(now.AddMinutes(-10), now.AddHours(3)).Where(x => x.Direction == FlightDirection.Departure && x.Callsign == c.Card.Callsign)
            .Select(x => x.Blocks).DefaultIfEmpty(DateTime.MaxValue).Min() ?? DateTime.MaxValue;
    }

    // ---- the cockpit of one that leaves ----------------------------------------------------------------

    private void Cockpit(AirRadio radio, AirTraffic air, AirTraffic.Field f, FootPlayer me, double since, int stage)
    {
        void To(int next, FormattableString what) => Go(Shots ? next + 20 : next, what);
        double now = AirTraffic.Clock;
        switch (stage)
        {
            case 0:
                if (_ride == null)
                {
                    if (Shots && _nextTry == 0) { me.SetRide(RideKind.OnFoot); _nextTry = 1; }
                    if (Shots) Speed(4);
                    // the first due to leave of those with open doors: no waiting for a whole turnaround
                    _ride = f.Craft.Values.Where(c => c.Track.Any && c.Dress.Type.Walkable && !_left.Contains(c.Card.Number) && (c.Track.At(now).Look & TrafficLook.DoorsOpen) != 0).MinBy(c => (Leaves(f, c), c.Card.Number));
                    if (_ride == null || VehicleManager.Instance?.Origin is not { } origin) { _ride = null; return; }
                    Speed(Shots ? 1 : SimClock.Scale);
                    var s = _ride.Track.At(now);
                    var at = air.PlaceNow(f, _ride, now);
                    var left = origin.Frame.WorldOfEnu(at, new Vector3(-Mathf.Cos(s.Heading), 0f, -Mathf.Sin(s.Heading)));
                    me.PlaceAt(at + left * 32f + Vector3.Up, 0f);
                    Log($"goes to {_ride.Card.Callsign} (#{_ride.Card.Number})");
                }
                if (!f.Craft.ContainsValue(_ride) || (_ride.Track.At(now).Look & TrafficLook.DoorsOpen) == 0) { _ride = null; return; }
                if (_ride.Body is { DoorsOpen: not 0, Posed: true } b && FootPlayer.SeatStandSpot(b, 40) is { } spot) { me.StepAboardAt(spot); To(1, $"steps aboard {b.Name}"); }
                break;
            case 1:
                if (since < 2) return;
                if (!me.Aboard || me.Decks.Frame is not { } deck) { if (since > 15) Finish(false, $"not aboard"); return; }
                // before the flight deck's door
                me.RideLiftTo(deck * new Vector3(0, me.DeckPos.Y + 0.05f, -FleetCabin.Of(_ride!.Dress.Type).Front + 0.6f), me.GlobalRotation.Y);
                To(2, $"to the cockpit");
                break;
            case 2:
                if (since < 2) return;
                if (!radio.Listening) { if (since > 10) Finish(false, $"no radio in the cockpit (deck {me.DeckOn}, {me.DeckPos})"); return; }
                Log($"in the cockpit, {radio.TunedText}");
                To(3, $"listening in the cockpit");
                break;
            case 3:
                if (!me.Aboard) { Finish(false, $"fell off the aircraft"); return; }
                if (Shots)
                {
                    Speed(radio.On == null && !Soon(air, f) ? 3 : 1);
                    if (radio.On is { } c && c.Number == _ride!.Card.Number)
                    {
                        if (me.Decks.Frame is { } frame) { me.TurnView(Mathf.Wrap(Mathf.Atan2(frame.Basis.Z.X, frame.Basis.Z.Z) - me.GlobalRotation.Y, -Mathf.Pi, Mathf.Pi)); me.LookPitch = -0.12f; }
                        if (_kinds.Contains(c.Kind)) Take($"cockpit-{c.Kind}".ToLowerInvariant(), after: 1.6);
                    }
                }
                if (_heard is { } h && h.Number == _ride!.Card.Number) _mine.Add(h.Kind);
                if (!_mine.Contains(RadioKind.TakeOff) || radio.On != null) return;
                bool all = _mine.IsSupersetOf([RadioKind.StartPush, RadioKind.Taxi, RadioKind.LineUp]);
                if (!all && !Shots && _left.Count < 2 && TowerCabs.Door(f.Code) is { } door)
                {
                    // a machine that stood still for seconds missed some: the rest from the next one that leaves
                    Log($"{_ride!.Card.Callsign} is gone, heard of it: {string.Join(' ', _mine)}; to the next");
                    _left.Add(_ride.Card.Number);
                    _ride = null;
                    me.PlaceAt(door.At + Vector3.Up * 0.3f, door.Yaw);
                    To(0, $"off, at the tower's door");
                    return;
                }
                if (Shots && all)
                {
                    // as after a machine that stood still: the aircraft must not be taken from under its passenger
                    SimClock.Set(SimClock.SimAt(ClockSync.ServerNow) + 90, ClockSync.ServerNow, SimClock.Scale);
                    To(4, $"the clock goes 90 s ahead at once");
                    return;
                }
                Finish(all, $"{_calls} exchanges came, {radio.Played} heard, {_left.Count + 1} aircraft's: {string.Join(' ', _mine)}");
                break;
            case 4:
                if (since < 6) return;
                bool kept = f.Craft.ContainsValue(_ride!) && me.Aboard;
                Finish(kept && _pictures >= 6, $"{(kept ? "still aboard" : "not aboard any more")} after the clock's jump; heard of it: {string.Join(' ', _mine)}; {_pictures} pictures in {_dir}");
                break;
        }
    }

    // ---- pictures --------------------------------------------------------------------------------------

    /// <summary>Whether something is about to be said that a picture is wanted of: the clock goes at its own pace then.</summary>
    private static bool Soon(AirTraffic air, AirTraffic.Field f) => f.Host is { } h && h.Said.Count > 0;

    private static void Look(FootPlayer me, Vector3 at)
    {
        var to = at - me.GlobalPosition - Vector3.Up * 1.6f;
        me.TurnView(Mathf.Wrap(Mathf.Atan2(-to.X, -to.Z) - me.GlobalRotation.Y, -Mathf.Pi, Mathf.Pi));
        me.LookPitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length());
    }

    private double _takeAt;
    private string _taking = "";

    /// <summary>A picture of the screen as it is, once; true when it is there.</summary>
    private bool Take(string name, double after = 0.8)
    {
        if (_taken.Contains(name)) return true;
        if (_shooting) return false;
        if (_taking != name) { (_taking, _takeAt) = (name, _wait + after); return false; }
        if (_wait < _takeAt) return false;
        _shooting = true;
        Save(name);
        return false;
    }

    private async void Save(string name)
    {
        System.IO.Directory.CreateDirectory(_dir);
        for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}.png");
        Log($"wrote {name}.png: {AirRadio.Instance?.Caption}");
        _taken.Add(name);
        _pictures++;
        _shooting = false;
    }
}
