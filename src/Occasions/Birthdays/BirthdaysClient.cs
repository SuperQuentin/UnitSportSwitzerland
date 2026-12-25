using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Birthdays;

/// <summary>
/// Player birthdays (#1423) on the client: the gift, the wishes, the cake's slices, the birthday fireworks; offline this
/// client plays the server.
/// </summary>
internal static class BirthdaysClient
{
    public static void Start(ClientContext w)
    {
        var birthdays = BirthdayService.Create(w.World, w.Origin, server: false, networked: w.Networked);
        birthdays.Me = w.ActivePlayer;
        birthdays.BodyOf = peer => peer == w.World.Multiplayer.GetUniqueId() || !w.Networked && peer == 1
            ? w.Player() : w.Players()?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer));
        birthdays.NameOf = _ => GameSettings.Current.PlayerName;
        birthdays.Toast = w.Toast;
        birthdays.Give = stack => w.Items.Give(stack);
        w.Add(BirthdayCheck.Requested, () => new BirthdayCheck(w.Items, w.Player));
        w.Add(BirthdayNetProbe.Role != null, () => new BirthdayNetProbe(w.Items));
    }
}
