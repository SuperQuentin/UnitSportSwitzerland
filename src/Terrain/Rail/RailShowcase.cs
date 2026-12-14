using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Rail;

/// <summary>The rail infrastructure in the model viewer (#2087): <c>Railway / ...</c>.</summary>
public static class RailShowcase
{
    [Showcase("Railway")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        yield return ("Turnout R300 left", () => RailSwitch.Node(RailSwitch.Turnout(300f, SwitchHand.Left), "TurnoutLeft"));
        yield return ("Turnout R300 right", () => RailSwitch.Node(RailSwitch.Turnout(300f, SwitchHand.Right), "TurnoutRight"));
        yield return ("Turnout R190 metre gauge", () => RailSwitch.Node(RailSwitch.Turnout(190f, SwitchHand.Left, metre: true), "TurnoutMetre"));
        yield return ("Turnout thrown", () =>
        {
            var n = RailSwitch.Node(RailSwitch.Turnout(300f, SwitchHand.Right), "TurnoutThrown");
            n.GetNode<RailSwitchBlades>("Blades").Throw(0, true);
            return n;
        });
        yield return ("Diamond crossing", () => RailSwitch.Node(RailSwitch.Diamond(Mathf.Atan(1f / 4.8f)), "Diamond"));
        yield return ("Double slip", () => RailSwitch.Node(RailSwitch.DoubleSlip(Mathf.Atan(1f / 9f)), "DoubleSlip"));
        yield return ("Buffer stop", () => RailStation.BufferStop().Node("BufferStop"));
        yield return ("Buffer stop metre gauge", () => RailStation.BufferStop(metre: true).Node("BufferStopMetre"));
        foreach (var (kind, aspect) in new[]
                 {
                     (RailSignalKind.MainL, RailAspect.Stop), (RailSignalKind.MainL, RailAspect.Speed40),
                     (RailSignalKind.MainL, RailAspect.Speed90), (RailSignalKind.DistantL, RailAspect.Warning),
                     (RailSignalKind.CombinedL, RailAspect.Clear), (RailSignalKind.CombinedN, RailAspect.Speed60),
                     (RailSignalKind.CombinedN, RailAspect.Stop), (RailSignalKind.Dwarf, RailAspect.Stop),
                     (RailSignalKind.Dwarf, RailAspect.Clear),
                 })
            yield return ($"Signal {kind} {aspect}", () => RailSignal.Create(kind, aspect));
        foreach (var board in Enum.GetValues<TracksideBoard>())
            yield return ($"Board {board}", () => RailTrackside.Board(board, 60).Node(board.ToString()));
        yield return ("Kilometre post", () => RailTrackside.KilometrePost(12_500).Node("KilometrePost"));
        yield return ("Platform P55", Platform);
        yield return ("Station clock", () =>
        {
            var root = new Node3D { Name = "StationClock" };
            var clock = RailClock.Create();
            clock.Position = new Vector3(0, 1.6f, 0);
            root.AddChild(clock);
            return root;
        });
    }

    /// <summary>A 60 m side platform with its canopy, name board, track number, clock and benches, beside a track.</summary>
    private static Node3D Platform()
    {
        var root = new Node3D { Name = "Platform" };
        var p = new RailParts();
        RailGeometry.Bed(p, RailGeometry.Line(new Vector3(-RailStation.EdgeOffset, 0, -4), new Vector3(-RailStation.EdgeOffset, 0, 64), 4f), 1.435f);
        foreach (float x in (ReadOnlySpan<float>)[-RailStation.EdgeOffset - 0.7175f, -RailStation.EdgeOffset + 0.7175f])
            p.Rail(RailGeometry.Line(new Vector3(x, RailGeometry.RailTop, -4), new Vector3(x, RailGeometry.RailTop, 64), 4f), RailGeometry.Steel);
        float w = 6f, top = RailStation.Top(false);
        p.AddRange(RailStation.Platform(60f, w));
        p.AddRange(RailStation.Canopy(w, 14f, 46f));
        p.AddRange(RailStation.NameBoard(new Vector3(w * 0.5f, top, 10f)));
        p.AddRange(RailStation.TrackBoard(new Vector3(w * 0.5f, top, 50f), 3));
        root.AddChild(p.Node("Body"));
        var clock = RailClock.Create();
        clock.Position = new Vector3(w * 0.5f, top + 3.3f - 0.9f, 30f);
        root.AddChild(clock);
        foreach (float z in (ReadOnlySpan<float>)[20f, 40f])
        {
            var bench = StopFurniture.Node(StopPiece.Bench);
            bench.Position = new Vector3(w * 0.5f + 0.8f, top, z);
            bench.RotationDegrees = new Vector3(0, -90, 0);
            root.AddChild(bench);
        }
        return root;
    }
}
