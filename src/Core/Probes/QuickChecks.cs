using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Gpx;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>Self-checks that build no world. A new one is one row in <see cref="Table"/> (<c>docs/notes/core/chat-probe.md</c>).</summary>
internal static class QuickChecks
{
    private static bool Has(string flag) => Array.IndexOf(OS.GetCmdlineUserArgs(), flag) >= 0;

    /// <summary>Runs the first check the command line asks for and quits the game with its exit code; false when there is none.</summary>
    public static bool Run(ClientWorld host)
    {
        foreach (var (requested, run) in Table(host))
            if (requested())
            {
                // a check that throws fails and quits, rather than leaving the game running headless
                int code;
                try { code = run(); }
                catch (Exception ex)
                {
                    GD.PrintErr(ex.ToString());
                    GD.Print("RESULT: FAILED (the check threw)");
                    code = 1;
                }
                host.GetTree().Quit(code);
                return true;
            }
        return false;
    }

    /// <summary>The value after <c>--soundcheck</c> (its output directory), or null.</summary>
    private static string? SoundcheckDir
    {
        get
        {
            var args = OS.GetCmdlineUserArgs();
            int i = Array.IndexOf(args, "--soundcheck");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }

    private static int Verdict(string tag, bool ok)
    {
        GD.Print(ok ? $"[{tag}] RESULT: ok" : $"[{tag}] RESULT: FAILED");
        return ok ? 0 : 1;
    }

    /// <summary>Self-checks that build no world: the first one requested runs, and the game quits with its exit code.</summary>
    private static (Func<bool> Requested, Func<int> Run)[] Table(ClientWorld host) => new (Func<bool>, Func<int>)[]
    {
        (() => SoundcheckDir != null, () => Audio.Soundcheck.Run(SoundcheckDir!)),
        (() => Has("--driftcheck"), Player.DriftCheck.Run),
        (() => Has("--tuningcheck"), Player.GarageProbe.Check),
        (() => Has("--meshcheck"), Avatar.MeshScratch.Check),
        (() => Has("--skincheck"), Avatar.HumanMeshBuilder.SkinCheck),
        (() => Has("--gripcheck"), Avatar.HumanMeshBuilder.GripCheck),
        (() => Has("--stagegaitcheck"), Concert.StageGaitCheck.Run),
        (() => Avatar.ZFightCheck.Requested, () => Avatar.ZFightCheck.Run(host)),
        (() => Airports.Ramp.RampCheck.Requested, () => Airports.Ramp.RampCheck.Run(host)),
        (() => Has("--outfitcheck"), Avatar.OutfitCheck.Run),
        (() => Has("--emotecheck"), Avatar.EmoteCheck.Run),
        (() => Has("--cockpitcheck"), Player.CockpitCheck.Run),
        (() => Has("--kartcheck"), Player.KartCheck.Run),
        (() => Has("--spincheck"), Player.DriftCheck.Spin),
        (() => Has("--setupcheck"), Player.CarSetups.Check),
        (() => Has("--motocheck"), Player.Motorbike.Check),
        (() => Has("--truckcheck"), Player.HeavyCheck.Run),
        (() => Has("--cargearcheck"), Player.CarGearboxCheck.Run),
        (() => Items.IconSheet.Requested, Items.IconSheet.Run),
        (() => Loot.LootChanceCheck.Requested, Loot.LootChanceCheck.Run),
        (() => Loot.ShopCheck.Requested, Loot.ShopCheck.Run),
        (() => Interiors.DoorCheck.Requested, Interiors.DoorCheck.Run),
        (() => Interiors.GarageLeafCheck.Requested, Interiors.GarageLeafCheck.Run),
        (() => Terrain.Leaves.LeafLiftCheck.Requested, Terrain.Leaves.LeafLiftCheck.Run),
        (() => Terrain.Leaves.PavingDoorCheck.Requested, Terrain.Leaves.PavingDoorCheck.Run),
        (() => Terrain.Leaves.BankCoverCheck.Requested, Terrain.Leaves.BankCoverCheck.Run),
        (() => Terrain.Leaves.RoadsideCheck.Requested, Terrain.Leaves.RoadsideCheck.Run),
        (() => Terrain.Leaves.KerbRoadCheck.Requested, Terrain.Leaves.KerbRoadCheck.Run),
        (() => Terrain.Leaves.StrayCheck.Requested, Terrain.Leaves.StrayCheck.Run),
        (() => Terrain.Leaves.MouthCheck.Requested, Terrain.Leaves.MouthCheck.Run),
        (() => Airports.Terminal.TerminalGroundCheck.Requested, Airports.Terminal.TerminalGroundCheck.Run),
        (() => Airports.Landside.LandsideCheck.Requested, Airports.Landside.LandsideCheck.Run),
        (() => Interiors.FlatCheck.Requested, Interiors.FlatCheck.Run),
        (() => Interiors.ShapedCheck.Requested, Interiors.ShapedCheck.Run),
        (() => Interiors.OutlineSurvey.Requested, Interiors.OutlineSurvey.Run),
        (() => Interiors.ShopSurvey.Requested, Interiors.ShopSurvey.Run),
        (() => Interiors.ShopFrontSurvey.Requested, Interiors.ShopFrontSurvey.Run),
        (() => Terrain.WallWhy.Requested, Terrain.WallWhy.Run),
        (() => World.LaneQuery.Requested, World.LaneQuery.Run),
        (() => World.BusMemoryCheck.Requested, () => World.BusMemoryCheck.Run(host)),
        (() => Terrain.Construction.ConstructionCheck.Requested, Terrain.Construction.ConstructionCheck.Run),
        (() => Terrain.Construction.PitSurvey.Requested, Terrain.Construction.PitSurvey.Run),
        (() => Terrain.Village.VillageSurvey.Requested, Terrain.Village.VillageSurvey.Run),
        (() => Terrain.BareWallAudit.Requested, Terrain.BareWallAudit.Run),
        (() => Terrain.StoreyFootBench.Requested, Terrain.StoreyFootBench.Run),
        (() => Terrain.HouseRowBench.Requested, Terrain.HouseRowBench.Run),
        (() => Terrain.RoofCornerSurvey.Requested, Terrain.RoofCornerSurvey.Run),
        (() => Terrain.BuildingCellBench.Requested, Terrain.BuildingCellBench.Run),
        (() => Terrain.GroundCheck.Requested, Terrain.GroundCheck.Run),
        (() => Terrain.Stadiums.StadiumCheck.Requested, Terrain.Stadiums.StadiumCheck.Run),
        (() => Terrain.Stadiums.StadiumCheck.GroundRequested, Terrain.Stadiums.StadiumCheck.RunGround),
        (() => Has("--concertmotioncheck"), Concert.ConcertMotionCheck.Run),
        (() => Concert.ConcertCheck.Requested, Concert.ConcertCheck.Run),
        (() => Items.InventoryCheck.Requested, Items.InventoryCheck.Run),
        (() => ChatCheck.Requested, () => ChatCheck.Run(host)),
        (() => StyleKit.ReportRequested, StyleKit.Report),
        (() => BattleRoyale.BrCheck.Requested, BattleRoyale.BrCheck.Run),
        (() => Occasions.OccasionProbe.Requested, Occasions.OccasionProbe.Run),
        (() => Player.WheelProbe.CheckRequested, () => Player.WheelProbe.Check(host.GetParent())),
        // the news packs synced from a loopback server into a scratch folder (#2347)
        (() => Npc.News.NewsCheck.Requested, Npc.News.NewsCheck.Run),
        // one request to the model the settings name; needs the real llama-server and model, so tools/npc-local-check.sh, never the quick tier (#2377)
        (() => Npc.Check.NpcModelCheck.Requested, Npc.Check.NpcModelCheck.Run),
        // the network rules' own self-checks: vision interest and remote interpolation
        (() => Has("--interestcheck"), () => Verdict("interestcheck", Interest.SelfCheck() & RemoteInterpolator.SelfCheck())),
        // --frame earth's line of sight on the real cube pyramid (#1513): Mont Blanc from La Dôle, valley floors hidden
        (() => Has("--earthsightcheck"), () => Verdict("earthsightcheck", EarthSight.RealCheck(World.Globe.DataSource))),
        // the CD beat analyser's self-test: synthetic clicks at known tempos
        (() => Has("--beatcheck"), () => Verdict("beatcheck", Audio.Cd.BeatAnalyzer.SelfCheck() & Audio.Cd.HardDance.SelfCheck() & Audio.Cd.VocalSeparator.SelfCheck() & Audio.Cd.SongMoodReader.SelfCheck())),
        // a copy of a CD library read: tempo, hard verdict and mood per section (#2501)
        (() => Has("--cdtable"), () => Verdict("cdtable", Audio.Cd.CdTable.Run(CmdArgs.Value("--cdtable")))),
        // a real song's vocal separated both ways, written to test_output/vocal (#1153)
        (() => Has("--vocalstem"), () => Verdict("vocalstem", Audio.Cd.CdBurner.VocalStemProbe(CmdArgs.Value("--vocalstem")))),
        // a song's words transcribed and scored into test_output/lyrics, or fixed sentences scored (#2552)
        (() => Has("--lyrictable"), () => Verdict("lyrictable", Audio.Cd.Lyrics.LyricTable.Run(CmdArgs.Value("--lyrictable")))),
        // a VR player's hands packed into the pose and back (#439)
        (() => Has("--vrposecheck"), () => Verdict("vrposecheck", Player.FootPlayer.VrPoseSelfCheck())),
#if PLAYTEST
        // the playtest suite's scenarios, MCP endpoint and ledger (#751)
        (() => Playtest.PlaytestCheck.Requested, Playtest.PlaytestCheck.Run),
        (() => Playtest.PlaytestCheck.ListRequested, Playtest.PlaytestCheck.List),
        // the playtest recorder's offline top view and report (#844)
        (() => Playtest.TopView.TopViewCli.Requested, Playtest.TopView.TopViewCli.Run),
        (() => Playtest.TopView.TopViewCli.ReportRequested, Playtest.TopView.TopViewCli.Report),
#endif
    };
}
