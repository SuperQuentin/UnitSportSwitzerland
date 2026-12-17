using UnitSport.Adventure.Errands;
using UnitSport.Player;

namespace UnitSport.Core;

public partial class ClientWorld
{
    /// <summary>
    /// The errands (#1267): the givers as figures, the dialogue, the daily Postkarten and the Journal's Errands tab; offline this client
    /// plays the server's part (it hands the cards out and keeps the reputation).
    /// </summary>
    private void AddErrands(Adventure.AdventureService adventure, Items.ItemController items)
    {
        var start = _fixtureStart ?? (SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);
        GiverHost.Configure(start);
        var errands = ErrandService.Create(adventure, server: false, networked: Launch.Networked);
        errands.Toast = Toast;
        errands.NameOf = peer => Net.Parties.Client?.Members.FirstOrDefault(m => m.Peer == peer).Name is { Length: > 0 } n ? n : $"#{peer}";
        errands.IsBot = peer => _players?.GetNodeOrNull<FootPlayer>(peer.ToString()) is { Bot: true };
        // conversations with the givers (#2345); offline this client plays the server's part
        Npc.Talk.NpcTalk.Create(errands.GetParent(), server: false, networked: Launch.Networked, _ => _onFoot ? LocalPlayer?.Global : null,
            peer => errands.NameOf?.Invoke(peer) ?? $"#{peer}", _ => false);
        var events = WorldEvents.Create(adventure, server: false, networked: Launch.Networked);
        events.Toast = Toast;
        events.Origin = () => _worldOrigin;
        events.Me = () => LocalPlayer;
        // the world's ground, the earth leaves under --frame earth (#1740): the flat streamer's has no tiles there
        events.GroundAt = (e, n) => Ground is { } ground && _worldOrigin is { } o && ground.TryGetHeight(o.ToWorld(e, n, 0), out float h) ? h : null;
        events.ForestAt = (e, n) => Ground is { } ground && _worldOrigin is { } o && events.GroundAt?.Invoke(e, n) is { } g
            && ground.TryGetCover(o.ToWorld(e, n, g), out var cover) ? cover is Terrain.Format.CoverClass.Forest : null;
        AddChild(new ErrandGivers(() => _onFoot ? LocalPlayer : null, () => _worldOrigin,
            p => Ground is { } ground && ground.TryGetHeight(p, out float h) ? h : null));
        AddChild(new ErrandDialog(() => _onFoot ? LocalPlayer : null));
        ErrandsPage.Where = () => _onFoot ? LocalPlayer?.Global : null;
        ErrandsPage.Register();
        if (WorldEventNetProbe.Role != null) AddChild(new WorldEventNetProbe(items));
        if (WorldEventCheck.Requested) AddChild(new WorldEventCheck(items, () => LocalPlayer));
        if (ErrandCheck.Requested) AddChild(new ErrandCheck(items, () => LocalPlayer));
        if (ErrandNetProbe.Role != null) AddChild(new ErrandNetProbe(items));
        if (Npc.Talk.NpcTalkCheck.Requested) AddChild(new Npc.Talk.NpcTalkCheck(items, () => LocalPlayer));
        if (Npc.Talk.NpcTalkNetProbe.Role != null) AddChild(new Npc.Talk.NpcTalkNetProbe(items));
        if (ReliefNetProbe.Role != null) AddChild(new ReliefNetProbe(items));
    }
}
