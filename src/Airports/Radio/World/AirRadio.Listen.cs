using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Audio;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Radio;

/// <summary>
/// The local player's headset: in the cockpit of an aircraft or the cab of a control tower near an airport with flights, the frequency
/// they are tuned to, its words on the screen. Tuned by itself unless told: the tower's set listens to all, joining each
/// call at its beginning; an aircraft's goes where its own controller sends it.
/// </summary>
public partial class AirRadio
{
    private enum Seat { None, Tower, Own, Crew }

    /// <summary>One exchange as this peer has it.</summary>
    private sealed class Heard
    {
        public required RadioCall Call { get; init; }
        public required RadioLine[] Lines { get; init; }
        public required double[] Times { get; init; }
        public Task<float[]>? Sound;
        /// <summary>Since it is being heard, by the real clock: a change of the flights' clock's speed does not tear it.</summary>
        public double From = double.NaN;
        public double Into(double clock) => double.IsNaN(From) ? (clock - Call.Start) / Call.Rate : RealClock.Now - From;
        public double Seconds => Times[^1];
    }

    private AudioStreamPlayer _headset = null!;
    private RadioCaption _caption = null!;
    private AirRadioPanel _panel = null!;

    // where one listens
    private Seat _seat;
    private AirTraffic.Field? _field;
    private int _number;
    private double _nextPlace;
    // what is on the air here
    private readonly Heard?[] _onAir = new Heard?[4];
    private string _onAirAt = "";
    private readonly Dictionary<(string, int), RadioChannel> _sentTo = [];
    private Heard? _now;
    private int _line = -1;
    private bool _playing;
    /// <summary>The frequency chosen by hand, null: it tunes itself.</summary>
    private RadioChannel? _chosen;
    private RadioChannel _own;
    private RadioKind? _lastOwn;

    /// <summary>There is a radio before the local player, and an airport on it.</summary>
    public bool Listening => _seat != Seat.None && _field != null;
    /// <summary>The airport listened to.</summary>
    public string Code => _field?.Code ?? "";
    /// <summary>For the prompt bar: "Radio: Geneva Tower 118.7".</summary>
    public string TunedText { get; private set; } = "";
    /// <summary>What <see cref="PlayerInput.AirRadioAsk"/> asks now, null for one who does not fly.</summary>
    public string? AskText { get; private set; }
    /// <summary>The exchange heard now, and the words on the screen: for the checks.</summary>
    public RadioCall? On => _now?.Call;
    public string Caption => _caption?.Said ?? "";
    /// <summary>Whether the words run under the key hints (a check's).</summary>
    public bool CaptionCovered => _caption.Covered;
    /// <summary>The panel reaches past the screen (a check's).</summary>
    public bool PanelCut => _panel.Cut;
    public bool Sounding => _headset is { Playing: true };
    /// <summary>The loudest sample of what plays, 0 to 1 (a check's: it goes through all of it).</summary>
    public float Loudest => _headset.Stream is AudioStreamWav { Data: var d } ? Enumerable.Range(0, d.Length / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(d, i * 2))) / 32768f : 0;
    public int Played { get; private set; }

    private void ReadyToListen()
    {
        SfxBus.Ensure();
        // the body's own sounds: a headset is not behind the cabin's glass
        AddChild(_headset = new AudioStreamPlayer { Name = "Headset", Bus = SfxBus.Player, VolumeDb = -4 });
        AddChild(_caption = new RadioCaption());
        AddChild(_panel = new AirRadioPanel(this));
    }

    /// <summary>An exchange has come: kept until it is over, its sound made ahead when it may be heard here.</summary>
    private void Keep(AirTraffic.Field f, RadioCall call)
    {
        _sentTo[(f.Code, call.Number)] = Station(f).At(call.Next ?? call.Channel);
        if (_sentTo.Count > 600) _sentTo.Clear();
        if (_field != f || Forced && !_forcing) return;
        var lines = RadioWords.Lines(call, Station(f));
        _onAir[(int)call.Channel] = new Heard { Call = call, Lines = lines, Times = RadioWords.Times(call, lines), Sound = TerminalBuilding.Aside(() => RadioSounds.Render(call, lines)) };
    }

    /// <summary>A check's: only what it puts on the air is heard (<see cref="Force"/>).</summary>
    public bool Forced { get; set; }
    private bool _forcing;

    /// <summary>A check's: this exchange now, in place of the one being heard.</summary>
    public void Force(RadioCall call)
    {
        Stop();
        Array.Clear(_onAir);
        (Forced, _forcing) = (true, true);
        Keep(_field!, call);
        _forcing = false;
    }

    // ---- where one listens -----------------------------------------------------------------------------

    private static bool InCockpit(FootPlayer me, out int number)
    {
        number = 0;
        if (me.Aboard)
        {
            // walking about in an airliner: ahead of the cockpit's wall; where that is shut (an airline's), before its door, ahead of the seats
            string name = me.DeckOn[2..];
            var kind = me.DeckOn[0] == 'v' ? VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(name)?.Kind : me.GetParent()?.GetNodeOrNull<FootPlayer>(name)?.Ride;
            if (kind == RideKind.A320) return -me.DeckPos.Z >= A320Layout.CockpitWallZ;
            return kind is { } k && Airliner.TypeOf(k) is { Walkable: true } type && -me.DeckPos.Z >= FleetCabin.Of(type).FirstRow
                && name.StartsWith(VehicleBody.RailPrefix, StringComparison.Ordinal)
                && name[VehicleBody.RailPrefix.Length..].Split('_') is { Length: 3 } p && int.TryParse(p[1], out number);
        }
        if (me.Host is { } host) return HasRadio(host.Ride) && (!Airliner.IsAirliner(host.Ride) || me.SeatIndex <= 1);
        return HasRadio(me.Ride) && me.SeatIndex <= 1;
    }

    private void Place()
    {
        var (seat, field, number) = (Seat.None, (AirTraffic.Field?)null, 0);
        if (_local() is { } me && IsInstanceValid(me) && me.Global.Body == BodyId.Earth)
        {
            if (InCockpit(me, out number))
            {
                double near = AirTraffic.Wake;
                foreach (var f in _air.Fields)
                    if (f.Epoch > 0 && me.Global.HorizontalDistanceTo(f.At) is var d && d < near) (near, field) = (d, f);
                seat = number > 0 ? Seat.Crew : Seat.Own;
                if (seat == Seat.Own) number = NumberOf(Who(me.Host ?? me));
            }
            else if (me is { Ride: RideKind.OnFoot, RidingWith: 0, Aboard: false } && TowerCabs.In(me) is { } site) (seat, field) = (Seat.Tower, Field(site.Code));
            if (field == null) seat = Seat.None;
        }
        if (seat != _seat || field != _field || number != _number)
        {
            bool elsewhere = field != _field;
            (_seat, _field, _number, _chosen, _lastOwn) = (seat, field, number, null, null);
            if (elsewhere) Array.Clear(_onAir);
            Stop();
            if (Listening) { _own = FirstGuess(); Tell(); }
            else { _caption.Clear(); _panel.Close(); }
        }
        if (!Listening) return;
        if (_seat != Seat.Tower && _now == null && !_sentTo.ContainsKey((_field!.Code, _number))) _own = FirstGuess();
        Texts();
    }

    /// <summary>Before it was spoken to: from where it is.</summary>
    private RadioChannel FirstGuess()
    {
        if (_field is not { } f || _seat == Seat.Tower) return RadioChannel.Tower;
        if (_sentTo.TryGetValue((f.Code, _number), out var sent)) return sent;
        double h, vz, speed;
        if (_seat == Seat.Crew && f.Craft.TryGetValue((ushort)_number, out var c) && c.Track.Any)
        {
            var s = c.Track.At(AirTraffic.Clock);
            (h, vz, speed) = (s.H, s.Vz, s.Speed);
        }
        else if (_local() is { } me) (h, vz, speed) = (Over(me), me.Velocity.Y, me.Velocity.Length());
        else return RadioChannel.Tower;
        return h < 5 ? speed > 20 ? RadioChannel.Tower : RadioChannel.Ground : h > 600 || vz > 3 ? RadioChannel.Approach : RadioChannel.Tower;
    }

    private float Over(FootPlayer me) => _air.GroundUnder(me.GlobalPosition) is { } g ? me.GlobalPosition.Y - g : 100;

    // ---- tuning ----------------------------------------------------------------------------------------

    /// <summary>The frequencies here, for the panel.</summary>
    public RadioStation? Tunable => _field is { } f ? Station(f) : null;
    public RadioChannel? Chosen => _chosen;
    public string AutoText => _seat == Seat.Tower ? "All frequencies" : "Follow this aircraft";

    /// <summary>By hand; null: by itself again.</summary>
    public void Tune(RadioChannel? to)
    {
        if (!Listening || to == _chosen) return;
        _chosen = to;
        if (_now is { } on && !Tuned(on.Call)) Stop();
        Tell();
    }

    private void Next()
    {
        var all = Station(_field!).Channels.ToList();
        int i = _chosen is { } c ? all.IndexOf(c) : -1;
        Tune(i + 1 < all.Count ? all[i + 1] : null);
    }

    private bool Tuned(RadioCall c) => _chosen is { } by ? c.Channel == by : _seat == Seat.Tower || c.Channel == _own || c.Number == _number;

    private (RadioChannel? Chosen, RadioChannel Own, Seat Seat, string Code) _textsFor;
    private VisitorAsk? _askFor;

    private void Texts()
    {
        var now = (_chosen, _own, _seat, Code);
        if (now != _textsFor || TunedText.Length == 0)
        {
            _textsFor = now;
            TunedText = _chosen == null && _seat == Seat.Tower ? "Radio: all frequencies" : "Radio: " + Named(_chosen ?? _own);
        }
        var ask = _local() is { } me && Flies(me) ? What(me) : (VisitorAsk?)null;
        if (ask == _askFor) return;
        _askFor = ask;
        AskText = ask is { } a ? "Ask for " + AskName(a) : null;
    }

    private string Named(RadioChannel c) => _field is { } f && Station(f) is var s ? $"{s.Name(s.At(c))} {s.Frequency(c)}" : "";

    /// <summary>Says for a few seconds where the set is tuned.</summary>
    private void Tell()
    {
        Texts();
        _caption.Tuned(TunedText);
    }

    // ---- asking ----------------------------------------------------------------------------------------

    public static string AskName(VisitorAsk a) => a switch
    {
        VisitorAsk.Start => "start-up", VisitorAsk.Taxi => "taxi", VisitorAsk.TakeOff => "take-off", _ => "landing",
    };

    /// <summary>What comes next for one who flies: up in the air a landing, on the ground one after the other.</summary>
    private VisitorAsk What(FootPlayer me) => Over(me) > 15 ? VisitorAsk.Land : _lastOwn switch
    {
        RadioKind.OwnStart => VisitorAsk.Taxi,
        RadioKind.OwnTaxi or RadioKind.OwnFirst or RadioKind.OwnHold or RadioKind.OwnCancel or RadioKind.TakeOff => VisitorAsk.TakeOff,
        _ => VisitorAsk.Start,
    };

    /// <summary>Why something cannot be asked now, null when it can.</summary>
    public string? Refusal(VisitorAsk a)
    {
        if (_local() is not { } me || !Listening || !Flies(me)) return "Only at the controls of an aircraft";
        bool up = Over(me) > 15;
        return a == VisitorAsk.Land ? up ? null : "On the ground" : up ? "In the air" : null;
    }

    /// <summary>Asks, and says so until the controller answers.</summary>
    public void AskNow(VisitorAsk a)
    {
        if (Refusal(a) != null || !Ask(a)) return;
        _caption.Tuned($"Asked for {AskName(a)}");
    }

    public void OpenPanel()
    {
        if (Listening) _panel.Open();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Listening || _panel.IsOpen || e.IsEcho() || UiFocus.TextEntryActive) return;
        if (e.IsActionPressed(PlayerInput.AirRadioPanel, exactMatch: true)) OpenPanel();
        else if (e.IsActionPressed(PlayerInput.RadioNext)) Next();
        else if (e.IsActionPressed(PlayerInput.AirRadioAsk) && _askFor is { } ask) AskNow(ask);
        else return;
        GetViewport().SetInputAsHandled();
    }

    // ---- listening -------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_server) return;
        double clock = RealClock.Now;
        if (clock >= _nextPlace) { _nextPlace = clock + 0.2; Place(); }
        if (!Listening) return;
        double t = AirTraffic.Clock;
        if (_now is { } on)
        {
            double into = on.Into(t);
            if (into >= on.Seconds + 0.1) Over(on);
            else Follow(on, into);
        }
        if (_now == null || _chosen == null && _seat != Seat.Tower && _now.Call.Number != _number) Pick(t);
    }

    /// <summary>What begins on a frequency this set listens to: its own aircraft's before any other's.</summary>
    private void Pick(double t)
    {
        Heard? best = null;
        foreach (var h in _onAir)
        {
            if (h == null || h == _now || !Tuned(h.Call)) continue;
            double into = h.Into(t);
            bool own = _seat != Seat.Tower && h.Call.Number == _number;
            // a set that goes from one to the other comes in at the beginning of a call, never in the middle of one
            if (into < 0 || into > (_chosen == null && _seat == Seat.Tower ? 1.5 : h.Seconds - 0.8) || _now != null && !own) continue;
            if (best == null || own || h.Call.Start < best.Call.Start) best = h;
        }
        if (best == null) return;
        if (_now != null) Stop();
        (_now, _line) = (best, -1);
        best.From = RealClock.Now - best.Into(t);
        if (_seat != Seat.Tower && best.Call.Number == _number) { _own = best.Call.Channel; _lastOwn = best.Call.Kind; Texts(); }
        Follow(best, best.Into(t));
    }

    private void Follow(Heard h, double into)
    {
        if (!_playing && h.Sound is { IsCompleted: true })
        {
            _playing = true;
            if (h.Sound.IsCompletedSuccessfully && h.Seconds - into > 0.5)
            {
                _headset.Stream = Dsp.Encode(h.Sound.Result);
                _headset.Play((float)Math.Max(0, into));
                Played++;
            }
            h.Sound = null;
        }
        int line = RadioWords.LineAt(h.Times, into);
        // (between two transmissions the last words stand on)
        if (line < 0 || line == _line) return;
        _line = line;
        var said = h.Lines[line];
        _caption.Say(Named(h.Call.Channel), said.Pilot ? h.Call.Callsign : h.Call.Channel.ToString(), said.Text, said.Pilot);
    }

    private void Over(Heard h)
    {
        if (_seat != Seat.Tower && h.Call.Number == _number && h.Call.Next is { } next)
        {
            _own = Station(_field!).At(next);
            Texts();
        }
        for (int i = 0; i < _onAir.Length; i++) if (_onAir[i] == h) _onAir[i] = null;
        (_now, _line, _playing) = (null, -1, false);
        _caption.Quiet();
    }

    private void Stop()
    {
        if (_now == null) return;
        (_now, _line, _playing) = (null, -1, false);
        _headset.Stop();
        _caption.Quiet();
    }
}
