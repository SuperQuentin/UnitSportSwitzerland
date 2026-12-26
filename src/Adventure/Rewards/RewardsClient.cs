using UnitSport.Core;

namespace UnitSport.Adventure.Rewards;

/// <summary>
/// Rewards (#1227) on the client: chests, edelweiss and cairns, seals, guides, trials, photo spots; offline this client
/// checks its own claims.
/// </summary>
internal static class RewardsClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var rewards = RewardService.Create(adventure, server: false, networked: w.Networked, () => w.TileFiles, w.Start);
        rewards.Occupied = (e, n, radius, except) => RewardWorld.DroppedOn(e, n, radius);
        w.Add(new RewardWorld(w.ActivePlayer, () => w.Origin, w.GroundAt));
        w.Add(new GuideNode(() => w.Origin, w.GroundAt));
        w.Add(new TrialRunner(w.Player, () => w.Origin, () => w.Ground));
        w.Add(new ChestRevealUi());
        w.Add(new RewardHud(w.Player));
        CollectionPage.Register();
        FaunaPage.Register();
        w.Add(RewardCheck.Requested, () => new RewardCheck(w.Items, w.Player));
        w.Add(RewardNetProbe.Role != null, () => new RewardNetProbe(w.Items));
        w.Add(RewardStats.Requested, () => new RewardStats());
    }
}
