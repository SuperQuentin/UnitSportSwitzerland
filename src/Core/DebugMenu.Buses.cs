using Godot;

namespace UnitSport.Core;

/// <summary>The timetabled buses' switches in the debug menu's Traffic section (#2064; the views: <c>World/Traffic.Buses.Debug</c>).</summary>
public partial class DebugMenu
{
    private void AddBusSwitches(GridContainer grid)
    {
        Switch(grid, "buslines", "Bus lines", false, on => { if (World.Traffic.Current is { } t) t.ShowBusLines = on; },
            "Every bus line's route in its colour (red: off our roads in the data, orange: across a gap in OSM's route;\n"
            + "magenta dashes: a bus way, where the cars' lanes leave the route), its stops as posts on the side they serve (#2064).");
        Switch(grid, "timetable", "Bus timetable", false, on => { if (World.Traffic.Current is { } t) t.ShowBusTimetable = on; },
            "Over each bus: line, destination, trip, next stop, lateness (green, amber past 30 s, red past 90 s) and what it does;\n"
            + "a white ghost where the schedule puts each running trip, joined to its bus (#2064).");
        Switch(grid, "departures", "Bus departures", false, on => { if (World.Traffic.Current is { } t) t.ShowBusDepartures = on; },
            "The next departures at the stop nearest the camera, in minutes from now, in the readout below (#2064).");
        Switch(grid, "trainlines", "Train lines", false, on => { if (World.Traffic.Current is { } t) t.ShowTrainLines = on; },
            "Each train line's mapped way in its colour, its stop boards named with the stop and track, the route no piece covers red,\n"
            + "and over each timetabled train its line, trip, lateness, speed and the signal ahead (#76).");
    }
}
