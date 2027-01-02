using System;
using Godot;
using UnitSport.Cinema;

namespace UnitSport.Trailer;

/// <summary>
/// Something made for one film and moved by it (#3121): a Gate, a monster, a character with a script of its own. It is
/// posed by the shot's time alone, so every render, and every still taken out of order, shows the same thing.
/// </summary>
public interface IFilmPiece
{
    /// <summary>
    /// As it is at <paramref name="t"/> seconds of the shot (negative in the pre-roll): a pure function of
    /// <paramref name="t"/>. No clock, no chance, nothing kept from the last call, no mesh built.
    /// </summary>
    void Show(double t);

    /// <summary>
    /// How high the floor is over the piece's own origin at a point of its frame (x, z metres; y ignored); set by the
    /// director before the first <see cref="Show"/>. Null (the model viewer): flat.
    /// </summary>
    Func<Vector3, float>? Floor { set; }
}

/// <summary>
/// A <see cref="IFilmPiece"/> in a shot: made by <paramref name="Make"/> (a <see cref="Node3D"/>), its origin on the floor
/// at <paramref name="At"/> (<see cref="Spot.H"/> over it), its −Z to the compass <paramref name="Bearing"/>, +X to the right of it.
/// </summary>
public sealed record FilmPiece(Spot At, float Bearing, Func<Node3D> Make);
