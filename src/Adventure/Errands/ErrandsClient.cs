using UnitSport.Core;

namespace UnitSport.Adventure.Errands;

/// <summary>
/// The errands (#1267): the givers as figures, the dialogue, the daily Postkarten and the Journal's Errands tab; offline this client
/// plays the server's part (it hands the cards out and keeps the reputation).
/// </summary>
internal static class ErrandsClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        GiverHost.Configure(w.Start);
        var errands = ErrandService.Create(adventure, server: false, networked: w.Networked);
        errands.Toast = w.Toast;
        errands.NameOf = peer => Net.Parties.Client?.Members.FirstOrDefault(m => m.Peer == peer).Name is { Length: > 0 } n ? n : $"#{peer}";
        errands.IsBot = peer => w.BodyOf(peer) is { Bot: true };
        // conversations with the givers (#2345); offline this client plays the server's part
        Npc.Talk.NpcTalk.Create(errands.GetParent(), server: false, networked: w.Networked, _ => w.ActivePlayer()?.Global,
            peer => errands.NameOf?.Invoke(peer) ?? $"#{peer}", _ => false);
        var events = WorldEvents.Create(adventure, server: false, networked: w.Networked);
        events.Toast = w.Toast;
        events.Origin = () => w.Origin;
        events.Me = w.Player;
        // the world's ground, the earth leaves under --frame earth (#1740): the flat streamer's has no tiles there
        events.GroundAt = w.GroundAt;
        events.ForestAt = (e, n) => w.Ground is { } ground && events.GroundAt?.Invoke(e, n) is { } g
            && ground.TryGetCover(w.Origin.ToWorld(e, n, g), out var cover) ? cover is Terrain.Format.CoverClass.Forest : null;
        w.Add(new ErrandGivers(w.ActivePlayer, () => w.Origin, w.GroundAt));
        w.Add(new ErrandDialog(w.ActivePlayer));
        ErrandsPage.Where = () => w.ActivePlayer()?.Global;
        ErrandsPage.Register();
        w.Add(WorldEventNetProbe.Role != null, () => new WorldEventNetProbe(w.Items));
        w.Add(WorldEventCheck.Requested, () => new WorldEventCheck(w.Items, w.Player));
        w.Add(ErrandCheck.Requested, () => new ErrandCheck(w.Items, w.Player));
        w.Add(ErrandNetProbe.Role != null, () => new ErrandNetProbe(w.Items));
        w.Add(Npc.Talk.NpcTalkCheck.Requested, () => new Npc.Talk.NpcTalkCheck(w.Items, w.Player));
        w.Add(Npc.Talk.NpcTalkNetProbe.Role != null, () => new Npc.Talk.NpcTalkNetProbe(w.Items));
        w.Add(ReliefNetProbe.Role != null, () => new ReliefNetProbe(w.Items));
    }
}
