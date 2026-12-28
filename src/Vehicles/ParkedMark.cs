using Godot;
using UnitSport.Adventure.Navigation;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Vehicles;

/// <summary>
/// Where this player left the vehicle they drove last, on the map (#3231): the adventure's and the phone's, with Track on its card. For the session,
/// on this client only; gone once one gets into it again, or stands where it was and it is not there. A new one replaces it.
/// </summary>
public sealed class ParkedMark : IMapOverlay
{
    /// <summary>Got into something this near to it: it is the one.</summary>
    private const double SameM = 25;
    /// <summary>From how near one sees that it is gone, and how far it may have rolled.</summary>
    private const double SeenM = 40, RolledM = 15;
    private static readonly Color Body = new(0.96f, 0.62f, 0.14f);

    public static ParkedMark Instance { get; } = new();

    /// <summary>What was left, and where; null for nothing.</summary>
    public static (string Label, GlobalPos At)? Left { get; private set; }

    private Vector2? _drawn;

    /// <summary>Hooks it into the map (the client world, once), with nothing left yet.</summary>
    public static void Register()
    {
        Left = null;
        AdventureMap.RemoveOverlay(Instance);
        AdventureMap.AddOverlay(Instance);
    }

    /// <summary>The local player got out and left it standing there.</summary>
    public static void Leave(string label, GlobalPos at) => Left = ($"Your {label}", at);

    /// <summary>The local player got into a vehicle that stood there.</summary>
    public static void Enter(GlobalPos at)
    {
        if (Left is { } l && l.At.DistanceTo(at) < SameM) Clear();
    }

    private static void Clear()
    {
        if (Left is { } l && AdventureService() is { TrackedPlace: { } t } svc && t.Label == l.Label) svc.UntrackPlace();
        Left = null;
    }

    private static Adventure.AdventureService? AdventureService() => Adventure.AdventureService.Instance;

    /// <summary>Somebody took it: seen by who stands where it was.</summary>
    private static void Look()
    {
        if (Left is not { } l || AdventureCompass.Me?.Invoke() is not { } me || me.DistanceTo(l.At) > SeenM || VehicleManager.Instance is not { } all) return;
        foreach (var child in all.GetChildren())
            if (child is VehicleBody { Wrecked: false } v && v.Global.DistanceTo(l.At) < RolledM) return;
        Clear();
    }

    public void Draw(EarthMapView view, CanvasItem on)
    {
        _drawn = null;
        Look();
        if (Left is not var (label, pos)) return;
        var at = view.ToScreen(pos);
        if (at.X < -20 || at.Y < -20 || at.X > view.Size.X + 20 || at.Y > view.Size.Y + 20) return;
        _drawn = at;
        // a car from the side on a dark disc
        on.DrawCircle(at, 11, new Color(0, 0, 0, 0.65f));
        on.DrawCircle(at, 9.5f, new Color(0.08f, 0.09f, 0.11f));
        on.DrawRect(new Rect2(at + new Vector2(-6.5f, -1.5f), new Vector2(13, 4)), Body);
        on.DrawColoredPolygon([at + new Vector2(-4, -1.5f), at + new Vector2(-2.5f, -5), at + new Vector2(2, -5), at + new Vector2(4, -1.5f)], Body);
        on.DrawCircle(at + new Vector2(-3.5f, 3), 1.8f, Colors.White);
        on.DrawCircle(at + new Vector2(3.5f, 3), 1.8f, Colors.White);
        on.DrawString(UiTheme.Font, at + new Vector2(15, 5), label, HorizontalAlignment.Left, -1, 12, new Color(0, 0, 0, 0.8f));
        on.DrawString(UiTheme.Font, at + new Vector2(14, 4), label, HorizontalAlignment.Left, -1, 12, Colors.White);
    }

    public bool Click(Vector2 lv95, MouseButton button)
    {
        if (button != MouseButton.Left || _drawn is not { } drawn || Left is not var (label, pos) || GameShell.Instance?.Top is not AdventureMap map) return false;
        if (map.View.ToScreen(lv95.X + AdventureMap.LatticeE, lv95.Y + AdventureMap.LatticeN).DistanceTo(drawn) > 14) return false;
        var col = UiKit.VBox(8);
        col.AddChild(UiKit.Text(label, UiTheme.FontHeading, UiTheme.Text, bold: true));
        col.AddChild(UiKit.Text("Where you left it.", UiTheme.FontSmall, UiTheme.TextDim));
        col.AddChild(Track(label, pos));
        map.ShowCard(col);
        return true;
    }

    private static Button Track(string label, GlobalPos pos)
    {
        bool On() => AdventureService()?.TrackedPlace?.Label == label;
        var track = UiKit.Button(On() ? "Untrack" : "Track", primary: !On());
        track.Name = "Track";
        track.Pressed += () =>
        {
            if (AdventureService() is not { } svc) return;
            if (On()) svc.UntrackPlace();
            else svc.TrackPlace(label, pos, 0);
            track.Text = On() ? "Untrack" : "Track";
        };
        return track;
    }

    public void Markers(List<MapMarker> into)
    {
        Look();
        if (Left is var (label, pos)) into.Add(new MapMarker(MapMarkerKind.Pin, pos, label, Body));
    }
}
