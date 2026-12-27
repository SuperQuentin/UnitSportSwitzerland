using Godot;
using UnitSport.Airports.Passenger;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The Flights page (#2935), opened from Activities: a ticket from the nearest airport's board, check-in and the boarding pass,
/// and what to do next. What it shows and does is a counter's (<see cref="PassengerSheet"/>); a bag needs the counter.
/// </summary>
public partial class PhoneScreens
{
    private static readonly Color FlightBlue = new(0.16f, 0.35f, 0.62f), FlightGrey = new(0.45f, 0.45f, 0.5f);

    private Control _flightsPage = null!;
    private Label _flName = null!, _flHolds = null!, _flNext = null!;
    private VBoxContainer _flRows = null!;
    private string _flShown = "";
    private bool _flChoosing;
    private double _flAt;

    private Control BuildFlights()
    {
        var col = UiKit.VBox(10);
        col.AddChild(Title("Flights"));
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = UiKit.VBox(10);
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        list.AddChild(_flName = Big("", 26, InkDim));
        list.AddChild(_flHolds = Big("", 32));
        list.AddChild(_flNext = Big("", 24));
        foreach (var l in new[] { _flName, _flHolds, _flNext }) l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        list.AddChild(_flRows = UiKit.VBox(8));
        scroll.AddChild(list);
        col.AddChild(scroll);
        col.AddChild(Hint("choose", "back"));
        return col;
    }

    private void RefreshFlights(bool force)
    {
        if (!force && Core.RealClock.Now < _flAt) return;
        _flAt = Core.RealClock.Now + 0.5;
        if (AirPassengers.Instance is not { } me || Here?.Invoke() is not { } here || PassengerSheet.Nearest(here) is not var (code, name))
        {
            SetText(_flName, "No airport in this world.");
            SetText(_flHolds, "");
            SetText(_flNext, "");
            Clear(_flRows);
            _flShown = "";
            return;
        }
        if (me.Record.Travels && !_flChoosing) (code, name) = (me.Record.Airport, code == me.Record.Airport ? name : me.Record.Airport);
        var sheet = PassengerSheet.Of(me, code, name, CounterService.Tickets | CounterService.CheckIn, counter: false, _flChoosing, c => { _flChoosing = c; _flAt = 0; });
        if (sheet.Shape == _flShown && !force) return;
        _flShown = sheet.Shape;
        SetText(_flName, sheet.Title);
        SetText(_flHolds, sheet.Holds);
        _flHolds.Visible = sheet.Holds.Length > 0;
        SetText(_flNext, sheet.Next);
        Clear(_flRows);
        if (sheet.Presses.Count > 0)
        {
            var row = new HFlowContainer();
            row.AddThemeConstantOverride("h_separation", 10);
            row.AddThemeConstantOverride("v_separation", 10);
            foreach (var p in sheet.Presses) row.AddChild(Small(p.Text, p.Primary ? FlightBlue : FlightGrey, p.Do));
            _flRows.AddChild(row);
        }
        foreach (var f in sheet.Flights)
        {
            var b = Row($"{f.Time}   {f.Number}   {f.City}   ·   {f.Note}");
            b.Disabled = f.Do == null;
            if (f.Do != null) b.Pressed += f.Do;
            _flRows.AddChild(b);
        }
        if (_touch) GrowTargets(_flRows);
        if (Inner.GuiGetFocusOwner() is not { } had || !_flightsPage.IsAncestorOf(had)) Callable.From(() => FocusFirst(_flightsPage)).CallDeferred();
    }
}
