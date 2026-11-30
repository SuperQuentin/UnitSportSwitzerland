using Godot;

namespace UnitSport.World.Rail;

/// <summary>What a track is, for a train choosing whether it may run there (#71).</summary>
public enum TrackKind : byte
{
    Standard,
    Metre,
    /// <summary>A rack railway (Abt, Strub, Riggenbach): only rack-capable stock climbs it.</summary>
    Rack,
    Funicular,
    Tram,
}

/// <summary>How a move off a node continues: no switch there, the straight route of a switch, or its diverging route.</summary>
public enum SwitchRole : byte { Plain, Straight, Diverging }

/// <summary>
/// One track between two nodes, as a driven train sees it (#71, agreed with #2063): today a rail <c>LaneEdge</c>, later one
/// <c>RATR</c> segment of the rail network. Positions are world space in its network's <see cref="ITrackNetwork.Frame"/>.
/// </summary>
public interface ITrackPiece
{
    /// <summary>
    /// The piece: stable across rebuilds, tiles and peers (a hash of its end keys and its middle's, <see cref="TrackIds.Piece"/>). What a
    /// driven train's route and its replicated pose name.
    /// </summary>
    long Id { get; }

    /// <summary>
    /// The physical track it is part of, 0 until #2063 phase 3 fills it (TLM uuid and part; a generated track from its line key):
    /// for "same track" questions, such as a timetable's platform track. Several pieces share one.
    /// </summary>
    long TrackId { get; }

    float Length { get; }

    /// <summary>The point and the unit tangent (along the drawing) <paramref name="s"/> metres from the drawn start.</summary>
    (Vector3 Pos, Vector3 Dir) Sample(float s);

    /// <summary>The line's speed limit at <paramref name="s"/> (km/h); 0 none known (the train then goes by class and curvature).</summary>
    float LimitKmh(float s);

    TrackKind Kind { get; }

    /// <summary>
    /// The preferred direction of running: +1 along the drawing, -1 against it, 0 none. A preference, never a ban: Swiss lines
    /// are mostly signalled both ways, so a driven train may take the other track.
    /// </summary>
    int Running { get; }
}

/// <summary>A piece taken one way: <see cref="Forward"/> along its drawing.</summary>
public readonly record struct TrackLeg(ITrackPiece Piece, bool Forward);

/// <summary>
/// A legal move off a leg's far end: the next leg, the switch it goes through (0 and <see cref="SwitchRole.Plain"/> where there
/// is none) and that switch's diverging speed (km/h; 0 on the straight route and where unknown).
/// </summary>
public readonly record struct TrackMove(TrackLeg Leg, SwitchRole Role, long SwitchId, float DivergingKmh);

/// <summary>A place on a track: <see cref="S"/> metres from the leg's start, as the leg runs.</summary>
public readonly record struct TrackSpot(TrackLeg Leg, float S);

/// <summary>
/// The tracks a driven train routes on (#71). Fed from today's rail <c>LaneGraph</c> (the 45° straight-on rule), a fixture
/// course for the checks, and later #2063's <c>World/RailNetwork</c> (<c>RNOD</c> moves, <c>RATR</c> limits and running).
/// </summary>
public interface ITrackNetwork
{
    /// <summary>The origin frame the pieces' points are in; the network shifts with it.</summary>
    Core.OriginFrame Frame { get; }

    /// <summary>The nearest place on any track to <paramref name="world"/>, within <paramref name="within"/> m; null if none.</summary>
    TrackSpot? Nearest(Vector3 world, float within);

    /// <summary>
    /// The legal moves off <paramref name="leg"/>'s far end, into <paramref name="into"/> (cleared first), the straight route first.
    /// At a switch: trunk to straight and trunk to diverging, both ways, never straight to diverging; a diamond its straight pairs only.
    /// </summary>
    void Next(TrackLeg leg, List<TrackMove> into);

    /// <summary>The piece with <paramref name="id"/> in the loaded network (after a rebuild or a shift too); false where it is not loaded.</summary>
    bool Resolve(long id, out ITrackPiece piece);

    /// <summary>Raised once the network was rebuilt (new tiles) or shifted: a route holding pieces resolves them again by id.</summary>
    event Action? Rebuilt;
}

/// <summary>The ids of the seam (#71): pieces and switches named the same on every peer.</summary>
public static class TrackIds
{
    /// <summary>
    /// A piece's id from its two end keys and the key of its middle point (snap cells), the same whichever way it was drawn. The
    /// middle tells apart two tracks between the same two switches (a passing loop's), which share both ends.
    /// </summary>
    public static long Piece(long keyStart, long keyEnd, long keyMiddle)
    {
        ulong a = (ulong)Math.Min(keyStart, keyEnd), b = (ulong)Math.Max(keyStart, keyEnd);
        // even: the lowest bit carries a leg's direction on the wire (TrackPath.WriteIds)
        return (long)Mix(a * 0x9E3779B97F4A7C15UL ^ Mix(b) ^ Mix((ulong)keyMiddle + 0x632BE59BD9B4E019UL)) & ~1L;
    }

    /// <summary>A switch's id from its node's key (today the end key the legs meet at; #2063 phase 4 the <c>RNOD</c> node's).</summary>
    public static long Switch(long nodeKey) => (long)Mix((ulong)nodeKey ^ 0x5157_4954_4348UL) | 1L;

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
