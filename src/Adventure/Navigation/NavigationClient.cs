using UnitSport.Core;

namespace UnitSport.Adventure.Navigation;

/// <summary>
/// The adventure's navigation (#1226) on the client: the travel network and pins (the server's, offline this client's), the
/// compass, the target marker, the guiding gust, the travel signs, the departure board, the map's pins and points.
/// </summary>
internal static class NavigationClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var travel = AdventureTravel.Create(adventure, server: false, networked: w.Networked);
        travel.GroundAt = w.GroundAt;
        travel.UnlockedPoint += poi => Places.StampToast.Instance?.Post("Travel point unlocked",
            $"{poi.Name} · {TravelNetwork.LineName(TravelNetwork.KindOf(poi.Kind))}");
        travel.Refused += why => w.Toast(why);
        NavTarget.GroundAt = w.GroundAt;
        AdventureCompass.Me = () => w.ActivePlayer() is { } me ? me.Global : null;
        AdventureCompass.PeerAt = peer => w.BodyOf(peer) is { } body ? body.Global : null;
        TargetMarker.Origin = () => w.Origin;
        Avatar.AircraftCockpit.Origin = () => w.Origin;
        GuidingWind.Body = w.ActivePlayer;
        GuidingWind.Hint = w.Toast;
        DepartureBoard.BodyState = () => w.Player() is { } me
            ? (me.Down != 0 || me.KnockedOut, me.RidingWith != 0 || !TravelNetwork.MayTravelAs(me.RideKindId)) : (false, false);
        w.Add(new AdventureCompass());
        w.Add(new TargetMarker());
        w.Add(new GuidingWind());
        w.Add(new TravelCurtain());
        w.Add(new TravelSigns(w.ActivePlayer, () => w.Origin, w.GroundAt));
        DepartureBoard.Register();
        NavMapOverlay.Register();
        Vehicles.ParkedMark.Register();   // #3231
        // the point the chat's Map button shows (#1277)
        World.Locate.LocateMapPin.Register();
        w.Add(NavCheck.Requested, () => new NavCheck(w.Items, w.Player));
        w.Add(TravelCheck.Requested, () => new TravelCheck(w.Items, w.Player));
        w.Add(NavNetProbe.Role != null, () => new NavNetProbe(w.Items));
    }
}
