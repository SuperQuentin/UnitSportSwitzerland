using Godot;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The check-only room the convention's bots walk in on the flat fixture (#2342, phase 6): a synthetic hotel plan whose ground floor stands round the world's
/// origin (a body at world (x, z) is at plan point (x + <see cref="Ax"/>, z + <see cref="Az"/>), the apron before the main stage at the origin), its rooms'
/// places registered at those spots, and the village, the station square and the terrace 90 m out where a bot may arrive unseen. The dedicated server has
/// no interior manager and the fixture no real hotel; <see cref="FurconInteriors.Override"/> makes the rules read a body standing in a room as inside it.
/// The real hotel's doors are the real-tile run (<c>--furconbotshot</c>).
/// </summary>
public static class FurconBotsRoom
{
    public const float Ring = 90;

    /// <summary>The plan the last <see cref="Install"/> stood up (pictures hang its interior node in a holder).</summary>
    public static InteriorLayout? Hotel { get; private set; }

    public static float Ax { get; private set; }
    public static float Az { get; private set; }

    public static InteriorLayout? Plan() => FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21);

    public static bool Install(FurconService svc, WorldOrigin origin)
    {
        if (Plan() is not { } hotel || ConPlaces.StageOf(hotel) is not { } st) { GD.PushWarning("[furconbots] no synthetic hotel"); return false; }
        Hotel = hotel;
        (Ax, Az) = st.Geo.ToPlan(0, st.Geo.Depth / 2 + 1.5f);
        float ax = Ax, az = Az;
        var ground = hotel.Floors[0];
        FurconBots.Synthetic = new FurconBots.SyntheticRoom(hotel, ax, az);
        FurconInteriors.Override = peer =>
        {
            if (svc.BodyOf?.Invoke(peer) is not { } b || !GodotObject.IsInstanceValid(b)) return null;
            float x = b.GlobalPosition.X + ax, z = b.GlobalPosition.Z + az;
            int room = InteriorNav.RoomAt(ground, new Vector2(x, z));
            return room >= 0 ? new InsideAt(hotel, 0, room, new Vector3(x, hotel.FloorY(0) + 0.9f, z)) : null;
        };
        int n = 0;
        foreach (var s in ConPlaces.Of(hotel))
        {
            if (s.Floor != 0) continue;
            svc.RegisterPlace(s.Place, origin.ToGlobal(new Vector3(s.X - ax, 0, s.Z - az)), null, s.Radius);
            n++;
        }
        // the terrace on the side away from the lobby, where a visitor in the hotel counts as standing: within HideDistance of it, a bot going home there is never freed
        float side = ConPlaces.Of(hotel).Any(s => s.Place == FurconPlace.HotelLobby && s.X > ax) ? -1 : 1;
        svc.RegisterPlace(FurconPlace.Village, origin.ToGlobal(new Vector3(-side * Ring, 0, 0)));
        svc.RegisterPlace(FurconPlace.StationSquare, origin.ToGlobal(new Vector3(0, 0, Ring + 5)));
        svc.RegisterPlace(FurconPlace.Terrace, origin.ToGlobal(new Vector3(side * Ring, 0, 0)));
        svc.RegisterPlace(FurconPlace.Campfire, origin.ToGlobal(new Vector3(side * (Ring + 12), 0, 8)));
        svc.RegisterPlace(FurconPlace.Pool, origin.ToGlobal(new Vector3(side * (Ring + 8), 0, -12)));
        GD.Print($"[furconbots] the synthetic hotel stands round the origin ({n} places on its ground floor, apron at plan {ax:F1}, {az:F1}); village, station and terrace {Ring:F0} m out");
        return true;
    }
}
