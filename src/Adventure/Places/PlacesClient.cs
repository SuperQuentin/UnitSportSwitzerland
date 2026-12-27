using UnitSport.Core;

namespace UnitSport.Adventure.Places;

/// <summary>Places (#1224) on the client: stamps, fog, viewpoints; offline this client finds its own places.</summary>
internal static class PlacesClient
{
    public static void Start(ClientContext w, AdventureService adventure)
    {
        var places = PlacesService.Create(adventure, server: false, networked: w.Networked);
        places.BodyOf = _ => w.Player() is { } me ? PlacesBodies.Of(me, me.Global, _ => null, w.GroundAt) : null;
        w.Add(new StampToast());
        w.Add(new PoiMarkers(w.ActivePlayer, () => w.Origin, w.GroundAt));
        AtlasPage.Register();
        AdventureMap.Me = () => w.Player() is { } me ? (me.Global, w.Origin.TrueYaw(me.GlobalPosition, me.GlobalRotation.Y)) : null;
        AdventureMap.PlaceSearch = w.OpenPlaceSearch;
        w.Add(PlacesCheck.Requested, () => new PlacesCheck(w.Items, w.Player));
        w.Add(PlacesNetProbe.Role != null, () => new PlacesNetProbe(w.Items));
    }
}
