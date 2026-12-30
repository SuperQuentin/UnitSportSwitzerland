using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// What a body rides, as the story's ride step reads it (#2445): <c>category/Name</c> from its replicated state, so the server
/// sees it on a player's proxy. A cable car's cabin (<c>cablecar/&lt;line&gt;</c>), its own ride, or the ride of the player it
/// sits with or stands aboard (a passenger, a deck: a train, a bus, a steamer). Categories: <see cref="StoryRules.Category"/>
/// for the named kinds, the catalogs for the rest (<c>car</c>, <c>bus</c>, <c>truck</c>, <c>tractor</c>, <c>moto</c>,
/// <c>bike</c>, <c>boat</c>). Null on foot.
/// </summary>
public static class StoryRides
{
    /// <param name="peerBody">The body of another player by its peer id (the driver a passenger rides with), or null.</param>
    public static string? Of(FootPlayer body, Func<long, FootPlayer?> peerBody)
    {
        int line = body.LiftLine != 0 ? body.LiftLine : World.Ropeways.CabinHost.Parse(body.DeckOn)?.Line ?? 0;   // on its chair, or stood in its cabin (#2341)
        if (line != 0) return "cablecar/" + line.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var kind = body.Ride;
        if (kind == RideKind.OnFoot && body.RidingWith != 0 && peerBody(body.RidingWith) is { } driver) kind = driver.Ride;
        if (kind == RideKind.OnFoot && body.DeckOn.Length > 0)
        {
            if (long.TryParse(body.DeckOn, out long host) && peerBody(host) is { } owner) kind = owner.Ride;
            else return "aboard/" + body.DeckOn;   // a parked vehicle's deck (v:<name>) or a service's
        }
        return kind == RideKind.OnFoot ? null : Name(kind);
    }

    /// <summary>A ride kind as <c>category/Name</c>.</summary>
    public static string Name(RideKind kind)
    {
        string name = kind.ToString();
        if (StoryRules.Category(name) is { } category) return category + "/" + name;
        if (CarCatalog.For(kind) is { } car) return "car/" + car.Label;
        if (HeavyCatalog.For(kind) is { } heavy)
            return (heavy.Class switch
            {
                HeavyClass.CityBus or HeavyClass.ArticulatedBus or HeavyClass.Coach => "bus",
                HeavyClass.FarmTractor or HeavyClass.Combine => "tractor",
                HeavyClass.Pickup => "car",
                HeavyClass.Airfield when kind == HeavyCatalog.FollowMeCar => "car",
                _ => "truck",
            }) + "/" + heavy.Label;
        if (MotorbikeCatalog.For(kind) != null) return "moto/" + name;
        if (BicycleCatalog.For(kind) != null) return "bike/" + name;
        return "other/" + name;
    }
}
