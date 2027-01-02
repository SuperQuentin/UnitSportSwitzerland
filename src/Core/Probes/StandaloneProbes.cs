using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Gpx;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>
/// Probes that are a scene of their own: no terrain, no server. A new one is one row in <see cref="Table"/>
/// (<c>docs/notes/core/chat-probe.md</c>); the first one the command line asks for is started, in this order.
/// </summary>
internal static class StandaloneProbes
{
    /// <summary>The scene when the command line asks for it, else null. A probe in a window leaves the pointer to whoever uses the machine.</summary>
    private readonly record struct Row(Func<Node?> Start, bool FreesPointer = true);

    /// <summary>Adds the scene the command line asks for to <paramref name="host"/>; false when there is none.</summary>
    public static bool Run(ClientWorld host)
    {
        foreach (var row in Table)
            if (row.Start() is { } probe)
            {
                if (row.FreesPointer) MouseCapture.Disabled = true;
                host.AddChild(probe);
                return true;
            }
        return false;
    }

    private static Row[] Table =>
    [
        // a hand-made street to show the door portals: no terrain, no server
        new(() => Interiors.PortalDemo.ParseArgs() is { Requested: true } portalDemo ? new Interiors.PortalDemo(portalDemo.Shot) { Name = "PortalDemo" } : null),
        // venue terraces in front of a hand-made door (#1243)
        new(() => Interiors.TerraceProbe.ParseArgs() ? new Interiors.TerraceProbe { Name = "TerraceProbe" } : null),
        // the venues' tracker modules (#1244)
        new(() => Audio.Tracker.TrackerProbe.ParseArgs() ? new Audio.Tracker.TrackerProbe { Name = "TrackerProbe" } : null),
        // restaurants, cafés, bars and clubs in hand-made buildings (#1242)
        new(() => Interiors.DiningProbe.ParseArgs() ? new Interiors.DiningProbe { Name = "DiningProbe" } : null),
        new(() => Interiors.CommerceProbe.ParseArgs() ? new Interiors.CommerceProbe { Name = "CommerceProbe" } : null),
        // the four pinball tables built and played through their nodes (#1325)
        new(() => Interiors.Pinball.PinballProbe.ParseArgs() ? new Interiors.Pinball.PinballProbe { Name = "PinballProbe" } : null),
        // the arcade's machines with a screen, their small games drawn into it (#1326)
        new(() => Interiors.Games.Cabinet.CabinetProbe.ParseArgs() ? new Interiors.Games.Cabinet.CabinetProbe { Name = "CabinetProbe" } : null),
        // a claw machine played by a bot through its rig (#1326)
        new(() => Interiors.Games.Claw.ClawProbe.ParseArgs() ? new Interiors.Games.Claw.ClawProbe { Name = "ClawProbe" } : null),
        // the arcade's coins, tickets and prize counter (#1326)
        new(() => Interiors.Games.PrizeProbe.ParseArgs() ? new Interiors.Games.PrizeProbe { Name = "PrizeProbe" } : null),
        // an air hockey table played by two bots through its rig (#1326)
        new(() => Interiors.Games.AirHockey.AirHockeyProbe.ParseArgs() ? new Interiors.Games.AirHockey.AirHockeyProbe { Name = "AirHockeyProbe" } : null),
        // a table football table played by two bots through its rig (#1324)
        new(() => Interiors.Games.Foosball.FoosballProbe.ParseArgs() ? new Interiors.Games.Foosball.FoosballProbe { Name = "FoosballProbe" } : null),
        // a dartboard played by two bots through its rig (#1324)
        new(() => Interiors.Games.Darts.DartsProbe.ParseArgs() ? new Interiors.Games.Darts.DartsProbe { Name = "DartsProbe" } : null),
        // a pool table played by two bots through its rig (#1324)
        new(() => Interiors.Games.Pool.PoolProbe.ParseArgs() ? new Interiors.Games.Pool.PoolProbe { Name = "PoolProbe" } : null),
        // arcades planned in hand-made buildings (#1240)
        new(() => Interiors.ArcadeProbe.ParseArgs() ? new Interiors.ArcadeProbe { Name = "ArcadeProbe" } : null),
        // the cinema projection POC's cost in a real hall (#1250), windowed
        new(() => Interiors.ProjectionPerfProbe.ParseArgs() ? new Interiors.ProjectionPerfProbe { Name = "ProjectionPerfProbe" } : null),
        // a video on a cinema hall's screen (#1298), windowed: shots of the picture, the projector light, the booth
        new(() => Interiors.CinemaVideoShot.ParseArgs() is { } videoShot ? new Interiors.CinemaVideoShot(videoShot[0], videoShot[1]) { Name = "CinemaVideoShot" } : null),
        // what this machine can share in a cinema hall (#1298 phase 3), tried for real
        new(() => Interiors.CinemaCaptureCheck.ParseArgs() is { } captureDir ? new Interiors.CinemaCaptureCheck(captureDir) { Name = "CinemaCaptureCheck" } : null, FreesPointer: false),
        // what E's outline draws, interiors planned in hand-made buildings (#1286)
        new(() => Items.InteractOutlineCheck.Requested ? new Items.InteractOutlineCheck { Name = "InteractOutlineCheck" } : null),
        // cinemas planned in hand-made buildings (#1238)
        new(() => Interiors.CinemaProbe.ParseArgs() ? new Interiors.CinemaProbe { Name = "CinemaProbe" } : null),
        // balls rolled into the pins, each deck in its own physics space (#1323)
        new(() => Interiors.BowlingRollProbe.ParseArgs() ? new Interiors.BowlingRollProbe { Name = "BowlingRollProbe" } : null),
        // bowling centres planned in hand-made buildings (#1235)
        new(() => Interiors.BowlingProbe.ParseArgs() ? new Interiors.BowlingProbe { Name = "BowlingProbe" } : null),
        // the venue list, its rules on a hand-made tile, and the real tiles when there are any (#1232)
        new(() => Interiors.VenueProbe.ParseArgs() ? new Interiors.VenueProbe { Name = "VenueProbe" } : null),
        // the nine IKEA stores and one store built in code (#501): no terrain, no server
        new(() => Interiors.IkeaProbe.ParseArgs() ? new Interiors.IkeaProbe { Name = "IkeaProbe" } : null),
        // the street signs' plan on real tiles (#2462): no world, no server
        new(() => Terrain.StreetSignCheck.ParseArgs() ? new Terrain.StreetSignCheck { Name = "StreetSignCheck" } : null),
        // what balconies and regional looks cost on real tiles (#2255): no world, no server
        new(() => Terrain.BalconyCheck.ParseArgs() ? new Terrain.BalconyCheck { Name = "BalconyCheck" } : null),
        // a house drawn on the web is the interior the game plans (#1186)
        new(() => Interiors.HouseLayoutCheck.Requested ? new Interiors.HouseLayoutCheck { Name = "HouseLayoutCheck" } : null),
        // whether a block of flats' stairwells can be climbed, from their collision (#571)
        new(() => Interiors.StairWalkCheck.Requested ? new Interiors.StairWalkCheck { Name = "StairWalkCheck" } : null),
        // an apartment block's inside, hand-made (#557): no terrain, no server
        new(() => Interiors.FlatTour.ParseArgs() is { Requested: true } flatTour ? new Interiors.FlatTour(flatTour.Shot, Interiors.FlatTour.BlockArg()) { Name = "FlatTour" } : null),
        // the five industrial sites, hand-made (#497): no terrain, no server
        new(() => Interiors.SiteProbe.ParseArgs() is { Requested: true } siteCheck ? new Interiors.SiteProbe(siteCheck.Shot) { Name = "SiteProbe" } : null),
        // ramp-first garage survey over real tiles (#694): reads the tile files itself, no terrain system
        new(() => Interiors.RampFirstProbe.ParseArgs() is { Requested: true } rampFirst ? new Interiors.RampFirstProbe(rampFirst.Shot) { Name = "RampFirstProbe" } : null),
        // a hand-made church whose radio plays the chess type beat (#370): no terrain, no server
        new(() => Interiors.ChurchStageProbe.ParseArgs() is { Requested: true } churchStage ? new Interiors.ChurchStageProbe(churchStage.Shot) { Name = "ChurchStageProbe" } : null),
    ];
}
