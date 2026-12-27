using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The film's effects in the model viewer (<c>--modelsonly "Seven Gates effects"</c>), each held at a telling moment.</summary>
public static class EffectsShowcase
{
    private static readonly string[] Page =
        ["REGISTRE DES SEPT PORTES", "Débiteur : Kaï R.", "Dette : une âme", "Échéance : ce soir", "Signé de son propre sang."];

    [Showcase("Seven Gates effects")]
    private static IEnumerable<(string, Func<Node3D>)> Effects()
    {
        static Node3D At<T>(T piece, double t) where T : Node3D, IFilmPiece
        {
            piece.Show(t);
            return piece;
        }
        static GateRift Rift() => new(90f, 120f, 0, 10) { LightEnergy = 0f };
        yield return ("Rift opening", () => At(Rift(), 0.26));
        yield return ("Rift tearing", () => At(Rift(), 0.45));
        yield return ("Rift open", () => At(Rift(), 3.0));
        yield return ("Rift open later", () => At(Rift(), 4.3));
        yield return ("Rift cut", () => At(Rift(), 10.12));
        yield return ("Rift split", () => At(Rift(), 10.6));
        yield return ("Rift burning", () => At(Rift(), 11.6));
        yield return ("Jet whole", () => At(new JetDeau(10), 3.0));
        yield return ("Jet cut", () => At(new JetDeau(10), 10.5));
        yield return ("Jet falling", () => At(new JetDeau(10), 12.2));
        yield return ("Page folded", () => At(new LedgerPage(Page, 0), 0.22));
        yield return ("Page half open", () => At(new LedgerPage(Page, 0), 0.45));
        yield return ("Page writing", () => At(new LedgerPage(Page, 0), 1.9));
        yield return ("Page open", () => At(new LedgerPage(Page, 0), 6.0));
        yield return ("Slash sweep", () => At(new StrikeSlash(0), 0.085));
        yield return ("Slash full", () => At(new StrikeSlash(0), 0.17));
        yield return ("Slash line", () => At(new StrikeSlash(0), 0.6));
        yield return ("Slash breaking", () => At(new StrikeSlash(0), 0.92));
        yield return ("Impact", () => At(new ImpactLines(0, 1), 0.3));
        yield return ("Impact inverted", () => At(new ImpactLines(0, 1) { Invert = true }, 0.02));
        yield return ("Ash", () => At(new AshFall(new Vector3(8f, 8f, 4f), 500), 2.0));
        yield return ("Shards burst", () => At(new BurningShards(0), 0.2));
        yield return ("Shards burning", () => At(new BurningShards(0), 0.9));
    }
}
