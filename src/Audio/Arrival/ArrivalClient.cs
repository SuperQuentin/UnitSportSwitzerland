using UnitSport.Core;

namespace UnitSport.Audio.Arrival;

/// <summary>Music on arrival (#3295) on the client.</summary>
internal static class ArrivalClient
{
    public static void Start(ClientContext w, Teleporter teleporter)
    {
        var music = new ArrivalMusic(w.ActivePlayer, () => w.Ground);
        teleporter.Teleported += _ => music.Teleported();
        w.Add(music);
        w.Add(ArrivalCheck.Requested, () => new ArrivalCheck(w.Items, w.Player, w.GroundAt, teleporter));
    }
}
