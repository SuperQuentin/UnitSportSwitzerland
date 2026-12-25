using UnitSport.Core;

namespace UnitSport.Adventure.Together;

/// <summary>
/// Playing together (#1266): the owner's together count for its own loot, the links drawn on every body, the
/// shared pot's table and panel; offline this client plays the server's part.
/// </summary>
internal static class TogetherClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var together = TogetherService.Create(adventure, server: false, networked: w.Networked);
        together.Me = w.ActivePlayer;
        together.BodyOf = peer => peer == w.World.Multiplayer.GetUniqueId() ? w.Player() : w.BodyOf(peer);
        together.NameOf = peer => Net.Parties.Client?.Members.FirstOrDefault(m => m.Peer == peer).Name is { Length: > 0 } n ? n
            : peer == w.World.Multiplayer.GetUniqueId() || !w.Networked && peer == AdventureService.LocalPeer
                ? GameSettings.Current.PlayerName is { Length: > 0 } me ? me : "You" : $"#{peer}";
        together.Toast = w.Toast;
        // a check's partner body is where it stands, not where the local player is (offline the service asks one body)
        var position = adventure.PositionOf;
        adventure.PositionOf = peer => together.PairPeer != 0 && peer == together.PairPeer ? together.Body(peer)?.Global : position?.Invoke(peer);
        together.GlacierAt = g => w.Ground is { } ground && ground.TryGetCover(w.Origin.ToWorld(g), out var cover)
            ? cover is Terrain.Format.CoverClass.Glacier or Terrain.Format.CoverClass.Snowfield : null;
        w.Add(new TogetherChip());
        w.Add(new FonduePanel());
        TogetherPage.Register();
        w.Add(FondueCheck.Requested, () => new FondueCheck(w.Items, w.Player));
        w.Add(CrevasseCheck.Requested, () => new CrevasseCheck(w.Items, w.Player));
        w.Add(TogetherCheck.Requested, () => new TogetherCheck(w.Items, w.Player));
        w.Add(CrevasseNetProbe.Role != null, () => new CrevasseNetProbe(w.Items));
        w.Add(TogetherNetProbe.Role != null, () => new TogetherNetProbe(w.Items));
    }
}
