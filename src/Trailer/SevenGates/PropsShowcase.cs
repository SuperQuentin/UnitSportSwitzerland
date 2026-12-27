using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The film's close-up props in the model viewer (<c>--modelsonly "Seven Gates props"</c>), each at a telling moment.</summary>
public static class PropsShowcase
{
    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> Props()
    {
        static Node3D At<T>(T piece, double t) where T : Node3D, IFilmPiece
        {
            piece.Show(t);
            return piece;
        }
        yield return ("Arm inked", () => At(new InkedArm(), 0));
        yield return ("Arm writing", () => At(new InkedArm { WritesAt = 0 }, 1.45));
        yield return ("Arm clenching", () => At(new InkedArm { ClenchAt = 0 }, 0.2));
        yield return ("Arm fist", () => At(new InkedArm { ClenchAt = 0 }, 1));
        yield return ("Hands held", () => At(new SlippingHands(1), 0));
        yield return ("Hands slipping", () => At(new SlippingHands(1), 1.3));
        yield return ("Hands apart", () => At(new SlippingHands(1), 1.8));
        yield return ("Phone", () => At(new PhonePhoto(), 1));
        yield return ("Phone off", () => At(new PhonePhoto { LightsAt = 2 }, 0));
        yield return ("Frozen", () => At(new Frozen(new SlippingHands(1), 1.25), 9));
    }
}
