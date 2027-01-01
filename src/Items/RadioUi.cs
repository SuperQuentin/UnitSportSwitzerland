using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Live;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Items;

/// <summary>
/// The panel of a radio, the music picker (#211), one view down the right edge of the screen (#3126):
/// who hears it; the song (what plays, its seek bar, previous, Play / Stop, next, the volume and the
/// voice/band Mix, and what happens at its end); a search box and "+ Song" to add one from a link or a
/// file; All / Shared / Mine (and Stations in a car) over the list. In the menus' look
/// (<see cref="UiTheme"/>), driven by mouse, keyboard or pad (D-pad, A, B; "/" or pad Y to the
/// search). It closes on the key that opened it, Esc, or a click outside it: the freed cursor comes
/// back in the middle of the screen, which the panel leaves free (#375). Its layout is in
/// <c>RadioUi.Layout.cs</c>; what it does is here.
///
/// <para>
/// Three radios open it: one in the world (E beside it), the one in the hand (Use), and a car's
/// stereo (<see cref="PlayerInput.RadioPanel"/>, at the wheel; a passenger sees what the driver
/// plays but cannot change it). Nothing here plays sound or keeps state of its own: it asks
/// whoever owns the radio's play state — the server for a world radio, the stack's data for the
/// held one, the driver's replicated <see cref="FootPlayer.CarCd"/> / <see cref="FootPlayer.CarRadio"/>
/// for a car — and every speaker follows the shared clock.
/// </para>
///
/// <para>
/// It also runs, open or not, the CD changer of the radios this player owns (held, driven):
/// when one of their CDs ends it puts on what <see cref="RadioQueue"/> says follows.
/// </para>
///
/// <para>
/// While open it registers with <see cref="UiFocus"/>, so typing does not walk the player around
/// (a car coasts, as with chat), and it gives the mouse back; closing re-captures it.
/// </para>
/// </summary>
public partial class RadioUi : CanvasLayer
{
    /// <summary>Farther than this from the radio and the panel closes itself.</summary>
    private const float WalkAway = 4f;

    private enum Target { World, Held, Car, Church }

    /// <summary>The live panel, for <see cref="FootPlayer.TryInteract"/>.</summary>
    public static RadioUi? Instance { get; private set; }

    private Func<FootPlayer?> _local = () => null;
    private Inventory _inventory = new();
    private Target _target;
    private RadioBody? _radio;
    /// <summary>The church whose radio the panel is on (#370), by plan key.</summary>
    private string _churchPlan = "";
    private int _heldSlot = -1;

    // the mode a held or car radio starts its next CD with, when none plays to carry it
    private static RadioMode _pendingMode = RadioMode.Once;
    private readonly Random _random = new();

    private readonly Dictionary<int, Button> _cdRows = new();
    private readonly Dictionary<int, Button> _stationRows = new();
    private double _statusUntil, _sinceNow;
    private bool _burning;

    public bool IsOpen => _panel != null && _panel.Visible;

    /// <summary>The panel is on the radio in the hand rather than one in the world.</summary>
    public bool Held => IsOpen && _target == Target.Held;

    /// <summary>The panel is on a car's stereo. For the probes.</summary>
    public bool OnCar => IsOpen && _target == Target.Car;

    /// <summary>The CD the panel shows as playing and since when; 0 when it shows none or is closed. For the probes (#2126).</summary>
    public (int Cd, double StartedAt) Showing => IsOpen && Now() is var n ? (n.Cd, n.StartedAt) : (0, 0);

    /// <summary>Into the pack, or on the ground when it is full (<see cref="ItemController.Give"/>).</summary>
    public Func<ItemStack, int>? Give { get; set; }

    public static RadioUi Create(Func<FootPlayer?> local, Inventory inventory) =>
        new() { Name = "RadioUi", _local = local, _inventory = inventory };

    public override void _Ready()
    {
        Instance = this;
        Layer = 12;
        Build();
        if (CdLibrary.Instance is { } library)
        {
            library.Changed += OnLibraryChanged;
            library.BurnStatus += OnBurnStatus;
        }
        GetViewport().SizeChanged += Fit;
    }

    public override void _ExitTree()
    {
        if (CdLibrary.Instance is { } library)
        {
            library.Changed -= OnLibraryChanged;
            library.BurnStatus -= OnBurnStatus;
        }
        if (Instance == this) Instance = null;
        if (IsOpen) UiFocus.Set(this, false);
    }

    // ---- opening and closing ----------------------------------------------------------------

    /// <summary>Opens the panel on a radio lying in the world.</summary>
    public void Open(RadioBody radio)
    {
        _radio = radio;
        _heldSlot = -1;
        OpenPanel(Target.World);
    }

    /// <summary>Opens (or, open already, closes) the panel on the radio in hotbar <paramref name="slot"/>, the one in the hand.</summary>
    public void OpenHeld(int slot)
    {
        if (IsOpen) { Close(); return; }
        _radio = null;
        _heldSlot = slot;
        OpenPanel(Target.Held);
    }

    /// <summary>Opens (or, open on it already, closes) the panel on the stereo of the car the local player sits in.</summary>
    public void OpenCar()
    {
        if (IsOpen) { if (_target == Target.Car) Close(); return; }
        if (_local()?.StereoOwner == null) return;
        _radio = null;
        _heldSlot = -1;
        OpenPanel(Target.Car);
    }

    /// <summary>Opens the panel on the radio by the pastor rat of the church the player is in (#370).</summary>
    public void OpenChurch(string plan)
    {
        if (IsOpen) return;
        _radio = null;
        _heldSlot = -1;
        _churchPlan = plan;
        OpenPanel(Target.Church);
    }

    private void OpenPanel(Target target)
    {
        _target = target;
        _title.Text = target switch { Target.Car => "Car radio", Target.Church => "Church radio", _ => "Radio" };
        _pick.Visible = target == Target.World;
        _search.Text = "";
        _search.PlaceholderText = target == Target.Car ? "Search songs and stations" : "Search songs";
        _filters[FilterStations].Visible = target == Target.Car;
        if (_filter == FilterStations && target != Target.Car) _filter = FilterAll;
        _filters[_filter].SetPressedNoSignal(true);
        // the radio's own volume (#734); the church radio's is the church's, not the player's to turn
        float volume = RadioVolume();
        _volume.SetValueNoSignal(volume);
        VolumeTip(volume);
        foreach (var c in new Control[] { _volumeLabel, _volume, _mix }) c.Visible = target != Target.Church;
        _fixedVolume.Visible = target == Target.Church;
        var mix = RadioMix();
        _voice.SetValueNoSignal(mix.X);
        _music.SetValueNoSignal(mix.Y);
        _mix.SetPressedNoSignal(false);
        _add.SetPressedNoSignal(_link.Text.Length > 0);   // a half-typed link is kept over a close
        _addForm.Visible = _add.ButtonPressed;
        if (!_burning) ShowStatus("", UiTheme.TextDim, 0);
        ForgetShown();
        _panel.Visible = true;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
        _outer.ScrollVertical = 0;
        _scroll.ScrollVertical = 0;   // before Rebuild, which puts it back
        Rebuild();
        UpdateNow();
        Fit();
        Callable.From(FocusStart).CallDeferred();   // focusable once laid out
    }

    public void Close()
    {
        if (!IsOpen) return;
        _panel.Visible = false;
        _radio = null;
        _heldSlot = -1;
        _churchPlan = "";
        _link.ReleaseFocus();
        _search.ReleaseFocus();
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    // ---- what the radio plays ---------------------------------------------------------------

    /// <summary>The world radio being looked at, or null once it is gone.</summary>
    private RadioBody? Live() => _radio != null && IsInstanceValid(_radio) && _radio.IsInsideTree() ? _radio : null;

    /// <summary>The held radio is still in the hand.</summary>
    private bool HeldLive() => _heldSlot >= 0 && _inventory.Selected == _heldSlot && _inventory[_heldSlot].Id == ItemId.Radio;

    /// <summary>The player whose car stereo the panel is on: the driver (maybe this player), or null once out.</summary>
    private FootPlayer? Stereo() => _local() is { } me && IsInstanceValid(me) ? me.StereoOwner : null;

    /// <summary>This player may change what plays: always, except a passenger in someone else's car.</summary>
    private bool MayChange() => !_previewPassenger && (_target != Target.Car || Stereo() is { } owner && owner == _local());

    /// <summary>What plays now: a CD (and since when) or a live station; both 0 when silent.</summary>
    private (int Cd, int Station, double StartedAt, float Length, RadioMode Mode) Now()
    {
        double now = ClockSync.ServerNow;
        switch (_target)
        {
            case Target.World when Live() is { } radio:
                var mode = RadioQueue.Clamp(radio.Mode);
                return radio.NowPlaying is { } w ? (w.CdId, 0, w.StartedAt, w.Length, mode) : (0, 0, 0, 0, mode);
            case Target.Held when HeldLive() && RadioPlay.Decode(_inventory[_heldSlot].Data) is { } h && h.Sounding(now):
                return (h.CdId, 0, h.StartedAt, h.Length, h.Mode);
            case Target.Car when Stereo() is { } owner:
                if (owner.PlayingCarCd is { } c && c.Sounding(now)) return (c.CdId, 0, c.StartedAt, c.Length, c.Mode);
                if (owner.PlayingCarRadio is > 0 and var station) return (0, station, 0, 0, _pendingMode);
                break;
            case Target.Church when Interiors.ChurchRadios.Instance is { } church:
                var cm = church.ModeOf(_churchPlan);
                return church.PlayOf(_churchPlan) is { } c2 ? (c2.CdId, 0, c2.StartedAt, c2.Length, cm) : (0, 0, 0, 0, cm);
        }
        return (0, 0, 0, 0, _target == Target.World ? RadioMode.Once : _pendingMode);
    }

    // ---- actions ----------------------------------------------------------------------------

    private bool Refuse()
    {
        if (MayChange()) return false;
        ShowStatus("Only the driver changes the music.", UiTheme.Warn, 3);
        return true;
    }

    private void PlayCd(int id)
    {
        GD.Print($"[radio] the {_target.ToString().ToLowerInvariant()} radio's panel plays CD {id}");
        if (Refuse() || CdLibrary.Instance?.Find(id) is not { } cd) return;
        var mode = Now().Mode;
        switch (_target)
        {
            case Target.World:
                if (Live() is { } radio && RadioManager.Instance is { } manager) manager.Play(radio, id, cd.Duration);
                break;
            case Target.Held:
                if (HeldLive()) _inventory.SetData(_heldSlot, new RadioPlay(id, ClockSync.ServerNow, cd.Duration, mode).Encode());
                break;
            case Target.Car:
                if (Stereo() is not { } me) return;
                me.CarRadio = 0;
                me.CarCd = new RadioPlay(id, ClockSync.ServerNow, cd.Duration, mode).Encode();
                break;
            case Target.Church:
                Interiors.ChurchRadios.Instance?.Play(_churchPlan, id, cd.Duration);
                break;
        }
        UpdateNow();   // at once, not at the next tick: "At the end" comes with the song
    }

    private void Tune(int station)
    {
        if (_target != Target.Car || Refuse() || Stereo() is not { } me) return;
        me.CarCd = "";
        me.CarRadio = station;
        UpdateNow();
    }

    /// <summary>
    /// Moves the song to <paramref name="fraction"/> of its length (#734): a new start on the shared
    /// clock, which every speaker follows by itself (it seeks back into line). Whoever owns the play
    /// says so: the server for a world or church radio, the holder or driver for theirs.
    /// </summary>
    private void Scrub(float fraction)
    {
        var now = Now();
        if (now.Cd == 0 || now.Length <= 0 || Refuse()) return;
        double at = Math.Clamp(fraction, 0f, 0.995f) * now.Length;
        double start = ClockSync.ServerNow - at;
        switch (_target)
        {
            case Target.World:
                if (Live() is { } radio) RadioManager.Instance?.Seek(radio, at);
                break;
            case Target.Held:
                if (HeldLive() && RadioPlay.Decode(_inventory[_heldSlot].Data) is { } held)
                    _inventory.SetData(_heldSlot, (held with { StartedAt = start }).Encode());
                break;
            case Target.Car:
                if (Stereo() is { } me && RadioPlay.Decode(me.CarCd) is { } car) me.CarCd = (car with { StartedAt = start }).Encode();
                break;
            case Target.Church:
                Interiors.ChurchRadios.Instance?.Seek(_churchPlan, at);
                break;
        }
    }

    private void StopRadio()
    {
        if (Refuse()) return;
        switch (_target)
        {
            case Target.World:
                if (Live() is { } r) RadioManager.Instance?.Stop(r);
                break;
            case Target.Held:
                if (HeldLive()) _inventory.SetData(_heldSlot, RadioPlay.Decode(_inventory[_heldSlot].Data) is { } held ? RadioPlay.Off(held) : null);   // a tap puts it back on (#725)
                break;
            case Target.Car:
                if (Stereo() is { } me) { me.CarCd = ""; me.CarRadio = 0; }
                break;
            case Target.Church:
                Interiors.ChurchRadios.Instance?.Stop(_churchPlan);
                break;
        }
    }

    /// <summary>Play / Stop: stops what plays, or plays the row in focus (else the first one shown).</summary>
    private void PlayStop()
    {
        var now = Now();
        if (now.Cd != 0 || now.Station != 0) { StopRadio(); return; }
        // the church radio has the chess type beat loaded (#370)
        if (_target == Target.Church && CdLibrary.Instance is { RatBeatId: > 0 and var rat }) { PlayCd(rat); return; }
        // the radio stays on the song it last played (#732), not the first of the list
        if (LastCd() is int last && CdLibrary.Instance?.Find(last) != null) { PlayCd(last); return; }
        if (FocusedRow() is { } focused) { focused.EmitSignal(BaseButton.SignalName.Pressed); return; }
        PressFirstRow();
    }

    /// <summary>The CD this radio last played and still holds (switched off, or run out), or null.</summary>
    private int? LastCd()
    {
        int cd = _target switch
        {
            Target.World => Live()?.CdId ?? 0,
            Target.Held => HeldLive() ? RadioPlay.DecodeAny(_inventory[_heldSlot].Data)?.CdId ?? 0 : 0,
            _ => 0,
        };
        return cd != 0 ? cd : null;
    }

    /// <summary>The previous or next CD (or station, when one is on), round the list.</summary>
    private void Skip(int step)
    {
        var now = Now();
        if (now.Station > 0)
        {
            int station = Stations.Step(now.Station, step);
            if (station == 0) station = Stations.Step(station, step);
            Tune(station);
            return;
        }
        int next = RadioQueue.Step(now.Cd, step, RadioQueue.Order(CdLibrary.Instance, withPersonal: true));
        if (next == 0) { ShowStatus("No songs yet: press + Song to add one.", UiTheme.TextDim, 4); return; }
        PlayCd(next);
    }

    private void SetMode(RadioMode mode)
    {
        if (Refuse()) return;
        _pendingMode = mode;
        switch (_target)
        {
            case Target.World:
                if (Live() is { } radio) RadioManager.Instance?.SetMode(radio, mode);
                break;
            case Target.Held:
                if (HeldLive() && RadioPlay.Decode(_inventory[_heldSlot].Data) is { } held)
                    _inventory.SetData(_heldSlot, (held with { Mode = mode }).Encode());
                break;
            case Target.Car:
                if (Stereo() is { } me && RadioPlay.Decode(me.CarCd) is { } car) me.CarCd = (car with { Mode = mode }).Encode();
                break;
            case Target.Church:
                Interiors.ChurchRadios.Instance?.SetMode(_churchPlan, mode);
                break;
        }
        UpdateNow();
    }

    private void RemoveCd(int id)
    {
        if (id >= 0 || CdLibrary.Instance is not { } library) return;
        if (Now().Cd == id && MayChange()) StopRadio();
        library.RemovePersonal(id);
    }

    /// <summary>The volume of the radio the panel is on, 0..1 (#734).</summary>
    private float RadioVolume() => _target switch
    {
        Target.World => Live()?.Volume ?? RadioLoudness.Default,
        Target.Held or Target.Car => _local()?.RadioVolume ?? RadioLoudness.Default,
        _ => RadioLoudness.Default,
    };

    /// <summary>Turns the radio the panel is on, for everyone (#734): the server's for a world radio, the player's own otherwise.</summary>
    private void SetRadioVolume(float volume)
    {
        switch (_target)
        {
            case Target.World:
                if (Live() is { } radio) RadioManager.Instance?.SetVolume(radio, volume);
                break;
            case Target.Held:
                if (_local() is { } me) me.RadioVolume = RadioLoudness.Clamp(volume);
                break;
            case Target.Car:
                if (Stereo() is { } driver && driver == _local()) driver.RadioVolume = RadioLoudness.Clamp(volume);
                break;
        }
    }

    private void PickUp()
    {
        if (Live() is not { } radio || RadioManager.Instance is not { } manager) return;
        if (_local() is { } taker)
        {
            taker.RadioVolume = radio.Volume;   // as loud in the hand (#734)
            taker.RadioMix = radio.Mix;         // and mixed the same (#1153)
        }
        // what it plays carries on in the hand: the stack keeps the CD, its start and its mode (#168)
        string? playing = radio.CarriedData;
        manager.PickUp(radio, () =>
        {
            if (Give != null) Give(new ItemStack(ItemId.Radio, 1, playing));
            else _inventory.Add(new ItemStack(ItemId.Radio, 1, playing));
            Close();
        });
    }

    private FileDialog? _picker;

    /// <summary>The system's file picker on audio files; the chosen one is burnt (#736).</summary>
    private void PickFile()
    {
        if (_picker == null)
        {
            _picker = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = true, Title = "A song to add",
                Filters = new[] { string.Join(", ", System.Array.ConvertAll(CdUpload.Extensions, e => "*" + e)) + " ; Audio" },
            };
            _picker.FileSelected += path =>
            {
                if (CdLibrary.Instance is not { } library) return;
                _burning = true;
                ShowStatus($"Adding {System.IO.Path.GetFileName(path)}…", UiTheme.TextDim, 0, progress: -1);
                library.BurnFile(path, _mine.ButtonPressed);
            };
            AddChild(_picker);
        }
        _picker.PopupCentered(new Vector2I(760, 520));
    }

    private void Burn()
    {
        string text = _link.Text.Trim();
        if (text.Length == 0 || CdLibrary.Instance is not { } library) return;
        _link.Text = "";
        _burning = true;
        ShowStatus("Sending the link…", UiTheme.TextDim, 0, progress: -1);
        library.RequestBurn(text, _mine.ButtonPressed);
    }

    /// <summary>A burn reports a line per stage; the bar shows which of the three it is at.</summary>
    private void OnBurnStatus(string line)
    {
        // deferred: it may come from a worker
        Callable.From(() =>
        {
            if (!IsInstanceValid(this)) return;
            var (kind, at) = BurnProgress.Of(line);
            switch (kind)
            {
                case BurnProgress.Kind.Working:
                    _burning = true;
                    ShowStatus($"Adding your song: {line}", UiTheme.Text, 0, progress: at);
                    break;
                case BurnProgress.Kind.Done:
                    _burning = false;
                    ShowStatus(line, UiTheme.Good, 8, progress: 1f);
                    break;
                case BurnProgress.Kind.Tracking or BurnProgress.Kind.Tracked:
                    break;   // a video being tracked is the concert desk's to show (#3000)
                default:
                    _burning = false;
                    ShowStatus(line, UiTheme.Warn, 10);
                    break;
            }
        }).CallDeferred();
    }

    /// <summary>A line under the search; <paramref name="seconds"/> 0 keeps it, <paramref name="progress"/> &lt; 0 animates the bar, NaN hides it.</summary>
    private void ShowStatus(string text, Color color, double seconds, float progress = float.NaN)
    {
        _status.Text = text;
        _status.AddThemeColorOverride("font_color", color);
        _statusUntil = seconds > 0 ? Time.GetTicksMsec() / 1000.0 + seconds : 0;
        _burnBar.Visible = !float.IsNaN(progress);
        _burnBar.Indeterminate = progress < 0;
        if (progress >= 0) _burnBar.Value = progress;
        _statusBox.Visible = text.Length > 0 || _burnBar.Visible;
    }

    // ---- every frame ------------------------------------------------------------------------

    /// <summary>The mix of the radio the panel is on (#1153): X the voice, Y the music.</summary>
    private Vector2 RadioMix() => _target switch
    {
        Target.World => Live()?.Mix ?? Vector2.One,
        Target.Held or Target.Car => _local()?.RadioMix ?? Vector2.One,
        _ => Vector2.One,
    };

    /// <summary>
    /// Whether this player sets the mix: a world radio's owner (anyone's when nobody owns it), the
    /// hand's own radio, the car's driver; never the church's.
    /// </summary>
    private bool MayMix() => _target switch
    {
        Target.World => Live() is { } radio && (!NetLink.Online(this) || RadioManager.MayMix(radio, Multiplayer.GetUniqueId())),
        Target.Held => true,
        Target.Car => MayChange(),
        _ => false,
    };

    /// <summary>Sets the mix of the radio the panel is on, for everyone (#1153).</summary>
    private void SetMix()
    {
        if (!MayMix()) return;
        var mix = new Vector2((float)_voice.Value, (float)_music.Value);
        switch (_target)
        {
            case Target.World:
                if (Live() is { } radio) RadioManager.Instance?.SetMix(radio, mix);
                break;
            case Target.Held:
            case Target.Car:
                if (_local() is { } me) me.RadioMix = mix;
                break;
        }
    }

    public override void _Process(double delta)
    {
        Changer();
        if (!IsOpen) return;
        bool gone = _target switch
        {
            Target.Held => !HeldLive(),
            Target.Car => Stereo() == null,
            Target.Church => _local() is not { } me || !IsInstanceValid(me) || !me.Indoors
                || Interiors.InteriorManager.Instance?.Current?.Key != _churchPlan,
            _ => Live() is not { } radio || _local() is { } player && IsInstanceValid(player)
                && player.GlobalPosition.DistanceTo(radio.GlobalPosition) > WalkAway,
        };
        if (gone && !_preview) { Close(); return; }
        if (_statusUntil > 0 && Time.GetTicksMsec() / 1000.0 > _statusUntil)
        {
            _statusUntil = 0;
            ShowStatus("", UiTheme.TextDim, 0);
        }
        _sinceNow += delta;
        if (_sinceNow >= 0.1)
        {
            _sinceNow = 0;
            UpdateNow();
        }
    }

    /// <summary>
    /// The CD changer of the radios this player owns, open or not: the one in the hand and the
    /// stereo of the car it drives. A CD that ran out is followed by what its mode says; a car's
    /// CD played once is taken out, so a parked car does not carry a finished one.
    /// </summary>
    private void Changer()
    {
        double now = ClockSync.ServerNow;
        // the carried radio, in the hand or on the back (#261): it plays on either way
        int slot = _inventory.RadioSlot();
        if (slot >= 0 && RadioPlay.Decode(_inventory[slot].Data) is { Mode: not RadioMode.Once } held && !held.Sounding(now))
        {
            var next = RadioQueue.Continue(held, now, CdLibrary.Instance, _random);
            _inventory.SetData(slot, next?.Encode());
        }
        if (_local() is { RidingWith: 0 } me && IsInstanceValid(me) && NetLink.Ready(me) && me.IsMultiplayerAuthority()
            && me.PlayingCarCd is { } car && !car.Sounding(now))
        {
            var next = car.Mode == RadioMode.Once ? null : RadioQueue.Continue(car, now, CdLibrary.Instance, _random);
            me.CarCd = next?.Encode() ?? "";
            if (next is { } n) GD.Print($"[radio] car stereo goes on with CD {n.CdId} ({n.Mode})");
        }
    }

    /// <summary>The key of an action as printed on it: "." rather than "Period".</summary>
    private static string KeyName(string action) => InputHints.Label(action) switch
    {
        "Period" => ".",
        "Comma" => ",",
        var label => label,
    };

    private static string Clock(double seconds)
    {
        int s = (int)Math.Max(0, seconds);
        return $"{s / 60}:{s % 60:D2}";
    }

    /// <summary>
    /// What would be taken before <see cref="_UnhandledInput"/>: "/" (the chat opens on it) goes to the
    /// search, and Esc / B close from a text box too, which would otherwise only leave the box.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!IsOpen || !e.IsPressed() || e.IsEcho()) return;
        var focus = GetViewport().GuiGetFocusOwner();
        if (focus is LineEdit && _panel.IsAncestorOf(focus) && e.IsActionPressed("ui_cancel")) Close();
        else if (focus is not LineEdit && e is InputEventKey { Keycode: Key.Slash } or InputEventKey { Keycode: Key.F, CtrlPressed: true }) FocusSearch();
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsPressed() || e.IsEcho()) return;
        if (!IsOpen)
        {
            if (e.IsActionPressed(PlayerInput.RadioPanel) && !UiFocus.TextEntryActive && _local()?.StereoOwner != null)
            {
                OpenCar();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        // a text box has the keys: E is a letter in the link, Esc there still closes
        bool typing = GetViewport().GuiGetFocusOwner() is LineEdit;
        // pad Y goes to the search; on the pad it is also interact, so it comes first
        if (e is InputEventJoypadButton { ButtonIndex: JoyButton.Y })
        {
            FocusSearch();
            GetViewport().SetInputAsHandled();
            return;
        }
        // the key that opened it closes it (#392): R the car, Use the one in the hand, E one in the world or church
        bool openingKey = _target switch
        {
            Target.Car => e.IsActionPressed(PlayerInput.RadioPanel),
            Target.Held => e is not InputEventMouseButton && e.IsActionPressed(PlayerInput.UseItem),
            _ => e is InputEventKey && e.IsActionPressed(PlayerInput.InteractMount),
        };
        // a click outside the panel: back to the world (the GUI took every click on the panel)
        bool outside = e is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } click
                       && !_panel.GetGlobalRect().HasPoint(click.Position);
        if (e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu) || outside || openingKey && !typing)
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
