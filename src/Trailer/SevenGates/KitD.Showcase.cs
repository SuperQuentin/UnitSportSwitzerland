using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The bakehouse of part 7 and what is in it, in the model viewer.</summary>
public static class KitDShowcase
{
    private static Node3D At<T>(T piece, double t) where T : Node3D, IFilmPiece
    {
        piece.Show(t);
        return piece;
    }

    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> Bakehouse()
    {
        yield return ("Bakehouse", () => At(new BakeHouse { Open = true }, 1.0));
        yield return ("Bakehouse broken", () => At(new BakeHouse { Open = true, BreaksAt = 0.0 }, 2.0));
        yield return ("Bakehouse old", () => At(new BakeHouse { Open = true, Old = true }, 1.0));
        yield return ("Goat", () => At(new FilmGoat(), 1.0));
        yield return ("Goat eating", () => At(new FilmGoat { EatsFrom = 0.0 }, 1.92));
        yield return ("Torn page", () => At(new TornPage(10.0), 1.0));
        yield return ("Torn page torn", () => At(new TornPage(0.0), 0.75));
    }
}
