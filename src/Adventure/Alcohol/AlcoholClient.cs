using UnitSport.Core;

namespace UnitSport.Adventure.Alcohol;

/// <summary>
/// Alcohol (#1271): the owner's level from the synced drink log, its effects on the local body, the readings'
/// screen and the edge blur; offline this client plays the server's part.
/// </summary>
internal static class AlcoholClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var alcohol = AlcoholService.Create(adventure, server: false, networked: w.Networked);
        alcohol.Me = w.ActivePlayer;
        alcohol.BodyOf = peer => peer == w.World.Multiplayer.GetUniqueId() || !w.Networked && peer == AdventureService.LocalPeer
            ? w.Player() : w.BodyOf(peer);
        alcohol.NameOf = peer => Net.Parties.Client?.Members.FirstOrDefault(m => m.Peer == peer).Name is { Length: > 0 } n ? n
            : peer == w.World.Multiplayer.GetUniqueId() || !w.Networked && peer == AdventureService.LocalPeer
                ? GameSettings.Current.PlayerName is { Length: > 0 } me ? me : "You" : $"#{peer}";
        alcohol.Toast = w.Toast;
        w.Add(new AlcoholHud());
        w.Add(AlcoholCheck.Requested, () => new AlcoholCheck(w.Items, w.Player));
        w.Add(AlcoholNetProbe.Role != null, () => new AlcoholNetProbe(w.Items));
    }
}
