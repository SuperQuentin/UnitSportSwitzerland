using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The film's effects in the model viewer (<c>--modelsonly "Seven Gates effects"</c>), each held at a telling moment.</summary>
public static partial class EffectsShowcase
{
    private static readonly string[] Page =
        ["REGISTRE DES SEPT PORTES", "Débiteur : Kaï R.", "Dette : une âme", "Échéance : ce soir", "Signé de son propre sang."];

    private static readonly Vector3[] Short = [new(-0.6f, 1.3f, 0f), new(-0.2f, 1.05f, 0.1f), new(0.2f, 1.25f, -0.05f), new(0.6f, 1.5f, 0f)];

    private static LedgerPage Margined() => new(Page, 0) { Margin = "N\u2019accepte pas\nle prochain march\u00e9.", MarginAt = 3.0 };

    // from a hand's height, out to a post and round it, the links growing on the way
    private static RedChain TowerChain(int shatters)
    {
        var path = RedChain.Join(new Vector3[] { new(-7f, 1.2f, -3f), new(-4f, 2.2f, -2.8f) },
            RedChain.Coil(new Transform3D(Basis.Identity, new Vector3(0f, 4.2f, 0f)), 2.2f, 3.5f, 3f, 60));
        return new RedChain(220, 0.12f)
        {
            Path = _ => path, Size = s => Mathf.Lerp(1f, 3.5f, Mathf.Clamp(s / 6f, 0f, 1f)),
            Grown = t => Mathf.Clamp((float)t / 1.2f, 0f, 1f), ShattersAt = shatters > 0 ? shatters : double.PositiveInfinity,
        };
    }

    private static Node3D OnAWall()
    {
        var shadow = new GiantShadow(new Vector2(6f, 6.5f), 0, 1.5);
        shadow.Show(2.0);
        shadow.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(6.4f, 6.6f, 0.1f) }, Position = new Vector3(0f, 3.3f, 0.05f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("eadfbf"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
        return shadow;
    }

    private static Pair Shadowed()
    {
        var both = new Node3D();
        var house = new BakeryFront();
        var shadow = new GiantShadow(new Vector2(6f, 5f), 0, 1.5) { Proud = 0.14f, Position = new Vector3(0f, 0f, -3f) };
        both.AddChild(house);
        both.AddChild(shadow);
        return new Pair(both, house, shadow);
    }

    // two pieces shown as one in the viewer
    private sealed partial class Pair(Node3D both, params IFilmPiece[] pieces) : Node3D, IFilmPiece
    {
        public Func<Vector3, float>? Floor { set { } }

        public void Show(double t)
        {
            if (both.GetParent() == null) AddChild(both);
            foreach (var p in pieces) p.Show(t);
        }
    }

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
        yield return ("Page margin writing", () => At(Margined(), 4.0));
        yield return ("Page margin", () => At(Margined(), 6.0));
        foreach (var (name, t) in new[] { ("Dust landing", 0.12), ("Dust billowing", 0.6), ("Dust settling", 1.8) })
            yield return (name, () => At(new DustBurst(0, 6f), t));
        yield return ("Chain coiled", () => At(TowerChain(0), 3));
        yield return ("Chain shooting", () => At(TowerChain(0), 0.45));
        yield return ("Chain shattering", () => At(TowerChain(2), 2.25));
        yield return ("Chain links", () => At(new RedChain(40, 0.1f) { Path = _ => Short }, 0));
        yield return ("Giant shadow rising", () => At(Shadowed(), 0.55));
        yield return ("Giant shadow", () => At(Shadowed(), 2.0));
        yield return ("Giant shadow on a wall", () => OnAWall());
        yield return ("Impact", () => At(new ImpactLines(0, 1), 0.3));
        yield return ("Impact inverted", () => At(new ImpactLines(0, 1) { Invert = true }, 0.02));
        yield return ("Ash", () => At(new AshFall(new Vector3(8f, 8f, 4f), 500), 2.0));
        yield return ("Shards burst", () => At(new BurningShards(0), 0.2));
        yield return ("Shards burning", () => At(new BurningShards(0), 0.9));
    }
}
