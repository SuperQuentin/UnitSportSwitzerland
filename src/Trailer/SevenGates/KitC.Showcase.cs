using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The close-ups with hands and writing in the model viewer (<c>--modelsonly "Seven Gates props/Kit C"</c>).</summary>
public static class KitCShowcase
{
    private static readonly string[] Alphabet =
        ["abcdefghijklm", "nopqrstuvwxyz", "ABCDEFGHIJKLM", "NOPQRSTUVWXYZ", "éèêàâçîôûùœ ÉÈÀÇ", "0123456789", ".,!?'’:;-/ «oui»"];

    private static readonly string[] Margins =
        ["N’écoute pas\nle Diable !", "Ne perds pas\nNora.", "Ne fais pas ça.", "Ils arrivent !", "Pour moi."];

    private static readonly string[] Printed = ["REGISTRE DES SEPT PORTES", "Débiteur : Kaï R.", "Dette : une âme", "Signé : Kaï"];

    private static Node3D At<T>(T piece, double t) where T : Node3D, IFilmPiece
    {
        piece.Show(t);
        return piece;
    }

    // the letters as the film writes them, on a light card
    private static Node3D Card(string[] lines, bool fair)
    {
        var card = new Node3D();
        var ink = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ink.gdshader") };
        ink.SetShaderParameter("drawn", 1e9f);
        card.AddChild(new MeshInstance3D
        {
            Mesh = ChildHand.Write(lines, 0.05f, 0.9f, 0.15f, out _, fair: fair), MaterialOverride = ink, Position = new Vector3(0f, 0f, -0.012f),
        });
        card.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1f, 0.15f * lines.Length + 0.08f, 0.002f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("f4eee0"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
        return card;
    }

    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> KitC()
    {
        yield return ("Kit C alphabet", () => Card(Alphabet, false));
        yield return ("Kit C margins", () => Card(string.Join('\n', Margins).Split('\n'), false));
        yield return ("Kit C fair hand", () => Card(["Pour moi.", "Abcdefghij", "klmnopqrst"], true));
        yield return ("Kit C page margin long", () => At(new LedgerPage(Printed, 0) { Margin = Margins[0], MarginAt = -20 }, 6));
        yield return ("Kit C page margin line", () => At(new LedgerPage(Printed, 0) { Margin = "Ne perds pas Nora.", MarginAt = -20 }, 6));
        yield return ("Kit C page devil", () => At(new LedgerPage([], 0) { DevilWrites = "Pour moi.", DevilAt = 1 }, 6));
        yield return ("Kit C page devil writing", () => At(new LedgerPage([], 0) { DevilWrites = "Pour moi.", DevilAt = 1 }, 1.9));
        yield return ("Kit C page letters fly", () => At(new LedgerPage(Printed, 0) { LettersFly = 3 }, 3.7));
        yield return ("Kit C notebook writing", () => At(new NotebookPage(["Kai oublie.", "Moi, j’écris tout."], 0), 1.4));
        yield return ("Kit C arm rubbed", () => At(new InkedArm { Rubbed = 0.7f, Wet = true }, 0));
        yield return ("Kit C arm wet", () => At(new InkedArm { WashedFrom = 1 }, 0.9));
        yield return ("Kit C arm washing", () => At(new InkedArm { WashedFrom = 0 }, 0.9));
        yield return ("Kit C arm washed", () => At(new InkedArm { WashedFrom = 0 }, 2.5));
        yield return ("Kit C arm sleeve", () => At(new InkedArm { SleeveAt = 0 }, 1));
        yield return ("Kit C arm lengthwise", () => At(new InkedArm(lengthwise: 1), 0));
        yield return ("Kit C chocolate whole", () => At(new ChocolateShare(1), 0.85));
        yield return ("Kit C chocolate broken", () => At(new ChocolateShare(1), 1.9));
        yield return ("Kit C chocolate half", () => new HalfChocolate());
        yield return ("Kit C reaching hands", () => At(new ReachingHands(), 0));
        yield return ("Kit C held hands coming", () => At(new HeldHands(0), 0.25));
        yield return ("Kit C held hands closing", () => At(new HeldHands(0), 0.5));
        yield return ("Kit C held hands", () => At(new HeldHands(0), 2));
        yield return ("Kit C notebook list", () => At(new NotebookPage(["Mila : sa sœur", "Maman : la", "boulangère", "Nora : son amie"], -20), 0));
    }
}
