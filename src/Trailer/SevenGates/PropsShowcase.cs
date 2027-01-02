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
        yield return ("Bakery", () => At(new BakeryFront(), 0));
        yield return ("Bakery breaking", () => At(new BakeryFront { BreaksAt = 0 }, 0.55));
        yield return ("Castle tower", () => At(new CastleTower(), 0));
        yield return ("Castle tower shaking", () => At(new CastleTower { ShakesAt = 0 }, 0.8));
        yield return ("Wheat", () => At(new WheatField(new Vector2(3f, 3f), 1), 0.5));
        yield return ("Wheat flattened", () => At(new WheatField(new Vector2(10f, 10f), 1)
        {
            FlattenAt = [new WheatField.Flattening(0, new Vector2(0f, 0f), new Vector2(2.2f, 3.8f), 90f, 0.6f)],
        }, 1.0));
        yield return ("Wheat pressing", () => At(new WheatField(new Vector2(10f, 10f), 1)
        {
            FlattenAt = [new WheatField.Flattening(0, Vector2.Zero, new Vector2(4f, 4f))],
        }, 0.2));
        static FlyingSword Sword() => new(0, new Vector3(1.2f, 1.3f, 0f), new Vector3(-1.2f, 0f, 0f), apex: 1.2f);
        yield return ("Sword flying", () => At(Sword(), 0.5));
        yield return ("Sword stuck", () => At(Sword(), 3.0));
        yield return ("Arm inked", () => At(new InkedArm(), 0));
        yield return ("Arm writing", () => At(new InkedArm { WritesAt = 0 }, 1.45));
        yield return ("Arm clenching", () => At(new InkedArm { ClenchAt = 0 }, 0.2));
        yield return ("Arm fist", () => At(new InkedArm { ClenchAt = 0 }, 1));
        yield return ("Hands held", () => At(new SlippingHands(1), 0));
        yield return ("Hands slipping 0.05", () => At(new SlippingHands(1), 1.05));
        yield return ("Hands slipping 0.15", () => At(new SlippingHands(1), 1.15));
        yield return ("Hands slipping 0.25", () => At(new SlippingHands(1), 1.25));
        yield return ("Hands slipping 0.35", () => At(new SlippingHands(1), 1.35));
        yield return ("Hands apart", () => At(new SlippingHands(1), 1.6));
        yield return ("Hands gone", () => At(new SlippingHands(1), 1.9));
        yield return ("Phone", () => At(new PhonePhoto(), 1));
        yield return ("Phone off", () => At(new PhonePhoto { LightsAt = 2 }, 0));
        yield return ("Frozen", () => At(new Frozen(new SlippingHands(1), 1.25), 9));
    }
}
