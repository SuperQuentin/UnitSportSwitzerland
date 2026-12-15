using Godot;
using UnitSport.Audio.Live;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.Interiors;

/// <summary>
/// What each venue plays (#1244, part 6 of #1232): a live station on the server's relay, chosen by
/// the venue's kind (research in <c>docs/notes/terrain/venue-*.md</c>, the rules in
/// <c>docs/notes/audio/venue-music.md</c>). Sources: one in each venue room, heard as the room's music,
/// and a quiet one just inside each venue's door, the music the street hears through the wall.
/// The tracker-module fallback (offline, or without the relay) is still to come.
/// </summary>
public static class VenueMusic
{
    /// <summary>A room's speaker, and the one behind the door that the street hears.</summary>
    public const float RoomVolume = 0.5f, DoorVolume = 0.2f;

    /// <summary>How far out from the door's wall the street's source stands, m (#1386).</summary>
    public const float DoorOut = 0.25f;

    /// <summary>What a cinema hall plays while its screen is on (#1279): Radio Swiss Classic, the nearest the relay has to film music.</summary>
    public const int FilmStation = 10;

    /// <summary>
    /// A venue's station by its kind (0: none). A Beiz plays the first channel in its place's language (#2403, the place's
    /// rules profile through <see cref="PlaceRules.LanguageAt"/>): SRF 1, La 1ère, Rete Uno in Switzerland's regions, Radio
    /// Paradise where the street speaks English (Ontario), the relay's one English station.
    /// </summary>
    public static int StationFor(VenueType type, string cuisine, StreetLanguage language)
    {
        string c = cuisine.ToLowerInvariant();
        return type switch
        {
            VenueType.Bowling => 12,                                     // One FM: pop and dance
            VenueType.Arcade => 3,                                       // SRF Virus
            VenueType.Cinema => 8,                                       // Radio Swiss Pop, in the lobby
            VenueType.Restaurant when c.Contains("pizz") || c.Contains("italian") => 6,   // RSI Rete Uno
            VenueType.Restaurant => language switch
            {
                StreetLanguage.French => 4, StreetLanguage.Italian => 6, StreetLanguage.English => 14, _ => 1,
            },
            VenueType.Cafe => 9,                                         // Radio Swiss Jazz
            VenueType.FastFood => 11,                                    // Energy Bern
            VenueType.Bar => 14,                                         // Radio Paradise
            VenueType.Pub or VenueType.Biergarten => 2,                  // SRF 3: rock and pop
            VenueType.Nightclub => 5,                                    // Couleur 3
            _ => 0,
        };
    }

    /// <summary>A room's station by its kind (0: a room that plays nothing, an auditorium or a kitchen).</summary>
    public static int StationFor(RoomType room, StreetLanguage region) => room switch
    {
        RoomType.BowlingLanes or RoomType.Concourse or RoomType.Mezzanine => StationFor(VenueType.Bowling, "", region),
        RoomType.ArcadeHall => StationFor(VenueType.Arcade, "", region),
        RoomType.BilliardHall => StationFor(VenueType.Bar, "", region),
        RoomType.CinemaLobby => StationFor(VenueType.Cinema, "", region),
        RoomType.Gaststube => StationFor(VenueType.Restaurant, "", region),
        RoomType.Pizzeria => StationFor(VenueType.Restaurant, "pizza", region),
        RoomType.CafeRoom => StationFor(VenueType.Cafe, "", region),
        RoomType.FastFoodRoom or RoomType.KebabRoom => StationFor(VenueType.FastFood, "", region),
        RoomType.BarRoom => StationFor(VenueType.Bar, "", region),
        RoomType.PubRoom => StationFor(VenueType.Pub, "", region),
        RoomType.ClubRoom => StationFor(VenueType.Nightclub, "", region),
        _ => 0,
    };

    /// <summary>What a venue plays when the relay is silent (#1244), by its kind.</summary>
    public static Audio.Tracker.VenueMood MoodFor(VenueType type, string cuisine)
    {
        string c = cuisine.ToLowerInvariant();
        return type switch
        {
            VenueType.Bowling => Audio.Tracker.VenueMood.Bowling,
            VenueType.Arcade => Audio.Tracker.VenueMood.Arcade,
            VenueType.Cinema => Audio.Tracker.VenueMood.Cinema,
            VenueType.Restaurant when c.Contains("pizz") || c.Contains("italian") => Audio.Tracker.VenueMood.Pizzeria,
            VenueType.Restaurant => Audio.Tracker.VenueMood.Beiz,
            VenueType.Cafe => Audio.Tracker.VenueMood.Cafe,
            VenueType.FastFood => Audio.Tracker.VenueMood.FastFood,
            VenueType.Bar => Audio.Tracker.VenueMood.Bar,
            VenueType.Pub or VenueType.Biergarten => Audio.Tracker.VenueMood.Pub,
            VenueType.Nightclub => Audio.Tracker.VenueMood.Club,
            _ => Audio.Tracker.VenueMood.None,
        };
    }

    /// <summary>A room's mood by its kind.</summary>
    public static Audio.Tracker.VenueMood MoodFor(RoomType room) => room switch
    {
        RoomType.BowlingLanes or RoomType.Concourse or RoomType.Mezzanine => Audio.Tracker.VenueMood.Bowling,
        RoomType.ArcadeHall => Audio.Tracker.VenueMood.Arcade,
        RoomType.BilliardHall => Audio.Tracker.VenueMood.Bar,
        RoomType.CinemaLobby => Audio.Tracker.VenueMood.Cinema,
        RoomType.Gaststube => Audio.Tracker.VenueMood.Beiz,
        RoomType.Pizzeria => Audio.Tracker.VenueMood.Pizzeria,
        RoomType.CafeRoom => Audio.Tracker.VenueMood.Cafe,
        RoomType.FastFoodRoom or RoomType.KebabRoom => Audio.Tracker.VenueMood.FastFood,
        RoomType.BarRoom => Audio.Tracker.VenueMood.Bar,
        RoomType.PubRoom => Audio.Tracker.VenueMood.Pub,
        RoomType.ClubRoom => Audio.Tracker.VenueMood.Club,
        _ => Audio.Tracker.VenueMood.None,
    };

    /// <summary>
    /// The language of a plan's place, from its key's tile (<c>E_N_index</c>), read at the tile's middle on the Earth so a
    /// leaf's stand-in name is not taken for Swiss kilometres (#2403).
    /// </summary>
    public static StreetLanguage LanguageOf(InteriorLayout l)
    {
        var parts = l.Key.Split('_');
        return parts.Length >= 2 && int.TryParse(parts[0], out int e) && int.TryParse(parts[1], out int n)
            ? PlaceRules.LanguageAt(GlobalPos.OfTile(new TileId(e, n), 500, 0, 500)) : StreetLanguage.German;
    }

    /// <summary>
    /// The language at a venue: its place on the Earth where the record has one (a region's venues carry E = N = 0 and their
    /// <see cref="VenueRecord.Geo"/>), else its E/N through <see cref="GlobalPos.FromLv95"/> (an LV95 tile's or a leaf stand-in's).
    /// </summary>
    public static StreetLanguage LanguageOf(VenueRecord v) =>
        PlaceRules.LanguageAt(v.Geo is { } g ? GlobalPos.FromEcef(g.ToEcef()) : GlobalPos.FromLv95(v.E, v.N, 0));

    private static int _told;

    /// <summary>A source in every venue room of a built interior, at its centre, under the ceiling.</summary>
    public static void AddTo(InteriorNode node)
    {
        var l = node.Layout;
        var region = LanguageOf(l);
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                int station = StationFor(r.Type, region);
                if (station == 0) continue;
                node.AddChild(new VenueMusicSource
                {
                    Name = $"Music_{r.Type}_{f}",
                    Station = station,
                    Volume = RoomVolume,
                    Mood = MoodFor(r.Type),
                    Salt = (uint)Core.Fnv.Hash(l.Key),
                    Position = new Vector3((r.X0 + r.X1) / 2, l.FloorY(f) + Math.Min(2.3f, l.ClearOf(r) - 0.3f), (r.Z0 + r.Z1) / 2),
                    // the whole room at full level, not only its middle (#1279)
                    Spread = Math.Max(3f, new Vector2(r.Width, r.Depth).Length() / 2),
                });
            }
    }

    /// <summary>The quiet source just inside a venue's door, for the street; null for a venue that plays nothing.</summary>
    /// <param name="building">The building's key (<see cref="BuildingKey"/>), the same salt as its rooms' sources, so the street hears the bar the room plays.</param>
    public static VenueMusicSource? AtDoor(DoorSpot d, VenueRecord v, BuildingKey building)
    {
        var outward = d.Outward with { Y = 0 };
        var language = LanguageOf(v);
        int station = StationFor(v.Type, v.Cuisine, language);
        // the first venues a session places, so a log says which language their radio speaks (a handful of lines)
        if (_told < 8 && station != 0)
        {
            _told++;
            GD.Print($"[venuemusic] {(v.Name.Length > 0 ? v.Name : v.Type.ToString())} ({v.Type}): {language}, {Stations.Name(station)}");
        }
        if (station == 0 || outward.LengthSquared() < 1e-4f) return null;
        return new VenueMusicSource
        {
            Name = "Music",
            Station = station,
            Volume = DoorVolume,
            Mood = MoodFor(v.Type, v.Cuisine),
            Salt = (uint)Core.Fnv.Hash(building.ToString()),
            // over the door, a hand out from the wall: from the pavement nothing stands between (inside it, Hearing
            // took the building's wall: 10 dB and the highs, on top of its low level, #1386); distance still dulls it
            Position = d.Position + outward.Normalized() * DoorOut + Vector3.Up * 1.8f,
        };
    }
}
