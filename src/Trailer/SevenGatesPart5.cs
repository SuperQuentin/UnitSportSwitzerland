using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using static UnitSport.Trailer.FilmStage;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-5.md</c>), part 5, "Pour moi.": Sion in the rain, from the avenue under the old town.
/// Ahead (-z) are the castles on their hills, where a Collector as high as the hills stands over the roofs.
/// </summary>
public static class SevenGatesPart5
{
    private static readonly FilmStage S = new(5, new Spot(2594095, 1120034), 2f, 18.7) { Light = (0.3f, 0.62f) };
    private const float TitanScale = 38f, TitanZ = -150f;

    private static Spot W(float x, float y, float z) => S.W(x, y, z);
    private static FilmPiece Rift(double opens, double? cut = null) => S.On(-6f, 74f, -300f, () => new GateRift(78f, 94f, opens, cut));
    private static FilmPiece Kai(int white, params Beat[] beats) => S.All(() => Person("Kai", white, beats));
    private static FilmPiece Giant(params Beat[] beats) => S.On(0f, 0f, TitanZ, () => new Slowed(Titan(TitanScale, beats), 0.45f));
    private static FilmPiece Shower(float z = 0f, double from = double.PositiveInfinity) => S.On(0f, 0f, z, () => new Rain(new Vector3(14f, 9f, 14f), 900) { FrozenFrom = from });

    /// <summary>A giant whose claw comes down on <paramref name="target"/> at <paramref name="at"/>: posed once at the blow to find where it has to stand.</summary>
    private static FilmPiece Slam(float scale, Vector2 target, double at, float heading, float pace = 0.8f, double frozen = double.PositiveInfinity) => S.All(() =>
    {
        const double impact = 1.0;
        var titan = Titan(scale, At(-9, 0f, 0f, heading, Move.ClawRaise), At(0, 0f, 0f, heading, Move.ClawSlam, blend: 0.1f));
        titan.Show(impact);
        var (a, b) = (titan.HandAt(true), titan.HandAt(false));
        var hand = a.Y < b.Y ? a : b;
        // its own clock: the slam starts so that it lands at `at`
        var timed = new Slowed(titan, pace, impact - at * pace) { Position = new Vector3(target.X - hand.X, 0f, target.Y - hand.Z) };
        return new Frozen(timed, frozen);
    });

    private static readonly string[] Offer = ["POUR UN COUP GÉANT,", "TU DOIS SACRIFIER", "TON SOUVENIR", "DU NOM DE MILA."];

    /// <summary>Kai's forearm held up before the camera, the writing toward +z.</summary>
    private static FilmPiece Arm(float x, float y, float z, Func<InkedArm> make, float roll = 62f) => S.On(x, y, z, () => new Leaned(new Leaned(make(), new Vector3(78f, 0f, 0f)), new Vector3(0f, 0f, roll)));

    private static IEnumerable<FilmPiece> Fleeing(int n, int seed, float z0) => S.People(n, seed, i =>
    {
        float side = i % 2 == 0 ? -1f : 1f, x = side * (0.9f + MathF.Abs(Vary(i, 1)) * 3.6f), z = z0 - i * 0.55f;
        double go = 0.1 + i % 5 * 0.1;
        return [At(-2, x, z, Vary(i, 3) * 40f, Move.LookUp, FaceExpression.Shocked), At(go, x, z, 180f, Move.Flee, FaceExpression.Terrified), At(go + 4.6, x + side * (1f + i % 3), z + 17f, 180f, Move.Stand)];
    });

    public static readonly IReadOnlyList<Shot> Shots =
    [
        S.Cut(1, "Un nom", 1, 2,
            [Arm(0f, 1.6f, 0f, () => new InkedArm(-1) { Wet = true }), S.On(3f, 0f, TitanZ - 65f, () => Titan(TitanScale, At(-9, 0f, 0f, 180f, Move.Stand))), Shower(-3f)],
            new Key(0, W(0.02f, 1.52f, 0.92f), W(0.0f, 1.6f, 0f), 27), new Key(3, W(0f, 1.5f, 1.06f), W(0f, 1.62f, 0f), 27))
            with { Captions = [new(0.15, 2.75, "De ma sœur, je me rappelle seulement le nom : Mila.")] },

        S.Cut(2, "Aussi haut que les collines", 3, 4,
            [Rift(0.0), Giant(At(-9, 0f, 0f, 180f, Move.Stand), At(0.8, 0f, 0f, 180f, Move.ClawRaise, blend: 1.6f)), Kai(4, At(-2, 0f, -3f, 0f, Move.LookUp)), Shower(-2f)],
            new Key(0, W(0.7f, 1.3f, 2.4f), W(0f, 30f, TitanZ), 23), new Key(6, W(0.5f, 3.2f, 5.5f), W(0f, 38f, TitanZ), 22))
            with
            {
                Supers = [new(0.2, 2.6, "SION · 21 H 40")],
                Captions = [new(0.2, 2.7, "Le Diable retient ma sœur prisonnière."), new(3.1, 2.8, "Son géant vient prendre les gens de la ville.")],
            },

        S.Cut(3, "La main s’abat", 7, 2,
            [
                Slam(22f, new Vector2(3f, -34f), 0.05, 180f), S.On(3f, 0f, -34f, () => new DustBurst(0.05, 13f, straw: false)), S.On(-2f, 0f, -28f, () => new DustBurst(0.12, 7f, straw: false)),
                .. Fleeing(22, 500, -7f), Rift(-20), Shower(-4f),
            ],
            new Key(0, W(0.2f, 1.0f, 2.4f), W(1.5f, 9f, -34f), 24), new Key(3, W(0f, 0.9f, 1.6f), W(1.5f, 10.5f, -34f), 24))
            with { Shake = 1.5f },

        S.Cut(4, "Courez", 9, 2,
            [
                Giant(At(-9, 0f, 0f, 180f, Move.ClawRaise)), Rift(-20), .. Fleeing(26, 540, -5f), Shower(-2f),
                Kai(4, At(-1, 0.3f, 1.5f, 0f, Move.Run, FaceExpression.Furious), At(3.2, 0.1f, -15f, 0f, Move.Stand)),
            ],
            new Key(0, W(0.9f, 1.5f, 5.5f), W(0f, 3.4f, -20f), 26), new Key(3, W(0.8f, 1.5f, 1.8f), W(0f, 4.4f, -24f), 26))
            with { Captions = [new(0.3, 2.4, "« Courez ! Je m’occupe du géant ! »")], Shake = 0.8f },

        S.Cut(5, "La manche", 11, 2,
            [Arm(0f, 1.6f, 0f, () => new InkedArm(-1) { Wet = true, SleeveAt = 1.0 }), Shower(-3f)],
            new Key(0, W(0.02f, 1.55f, 0.98f), W(0.0f, 1.6f, 0f), 27), new Key(3, W(0f, 1.55f, 0.9f), W(0f, 1.6f, 0f), 27))
            with { Captions = [new(0.3, 2.6, "Je protège son nom de la pluie.")] },

        S.Cut(6, "Pour qui", 13, 2,
            [Kai(4, At(-2, 0f, 0f, 180f, Move.Stand, FaceExpression.Sad), At(1.6, 0f, 0f, 180f, Move.Stand, FaceExpression.Determined)), Shower(0f), Rift(-20)],
            new Key(0, W(0.35f, 1.55f, 1.75f), W(0f, 1.5f, 0f), 33), new Key(3, W(0.2f, 1.55f, 1.5f), W(0f, 1.52f, 0f), 35))
            with { Captions = [new(0.2, 2.75, "Si j’oublie son nom, je ne sais plus pour qui je me bats.")] },

        S.Cut(7, "Écrasé", 15, 4,
            [
                Slam(14f, new Vector2(0.4f, -9.6f), 1.5, 180f, 0.9f, 4.5), S.On(0.4f, 0f, -9.6f, () => new Frozen(new DustBurst(1.5, 4.5f, straw: false), 4.5)),
                S.All(() => new Frozen(Person("Kai", 4, At(-2, -0.4f, -7f, 0f, Move.SwordAfter, FaceExpression.Furious), At(0.7, -0.4f, -7f, 0f, Move.SwordRise, FaceExpression.Furious), At(1.5, -0.6f, -6.2f, 0f, Move.Hit, FaceExpression.Pain, 0.06f), At(2.2, -0.8f, -4.6f, 160f, Move.Kneel, FaceExpression.Pain)), 4.5)),
                Shower(-3f, 4.5), S.All(() => new ImpactLines(1.5, 1.6) { Invert = true }), Rift(-20),
            ],
            new Key(0, W(3.6f, 0.9f, 1.6f), W(0f, 5.5f, -13f), 23), new Key(2.2, W(3.4f, 0.9f, 1.4f), W(0f, 4.5f, -12f), 23),
            new Key(3.2, W(1.4f, 1.1f, 0f), W(-0.6f, 1.5f, -5f), 25), new Key(4.5, W(1.2f, 1.1f, -0.6f), W(-0.7f, 1.2f, -5f), 26), new Key(6, W(1.2f, 1.1f, -0.6f), W(-0.7f, 1.2f, -5f), 26))
            with { Captions = [new(2.4, 2.1, "Mes trois pouvoirs ne suffisent pas.")], Shake = 1.0f },

        S.Cut(8, "Le contrat", 19, 2,
            [
                Kai(4, At(-2, -0.2f, 0f, 0f, Move.KneelLookUp, FaceExpression.Surprised)), Shower(-2f, -9), Rift(-20),
                S.On(0.12f, 1.8f, -1.4f, () => new LedgerPage(Offer, 0.1) { WritesAt = 0.9 }, 180f),
                S.On(0.95f, 2.2f, -1.62f, () => new Leaned(new DevilHand(0.55f, DevilPose.Point), new Vector3(8f, 72f, 90f))),
            ],
            new Key(0, W(-0.95f, 1.5f, 2.3f), W(0.05f, 1.6f, -1.4f), 26), new Key(3, W(-0.5f, 1.7f, 1.3f), W(0.15f, 1.78f, -1.4f), 27))
            with { Captions = [new(0.05, 1.9, "Le Diable me propose un nouveau pouvoir.")] },

        S.Cut(9, "J’accepte", 21, 2,
            [Kai(4, At(-2, 0f, 0f, 180f, Move.RubArm, FaceExpression.Sad), At(1.7, 0f, 0f, 180f, Move.Stand, FaceExpression.Determined, 0.4f)), Shower(0f)],
            new Key(0, W(0.5f, 1.6f, 1.75f), W(0f, 1.28f, 0f), 28), new Key(1.6, W(0.4f, 1.6f, 1.6f), W(0f, 1.3f, 0f), 29), new Key(3, W(0.1f, 1.58f, 1.3f), W(0f, 1.5f, 0f), 35))
            with { Captions = [new(0.1, 1.85, "Son nom est aussi écrit sur mon bras."), new(2.1, 0.88, "J’accepte.")] },

        S.Cut(10, "Le poing", 23, 1,
            [Kai(5, At(-2, 0f, 0f, 180f, Move.Stand, FaceExpression.Furious), At(0.15, 0f, 0f, 180f, Move.PunchGround, FaceExpression.Furious, 0.08f)), S.On(0f, 0f, 0.4f, () => new DustBurst(0.6, 0.7f, straw: false)), S.All(() => new ImpactLines(0.6, 0.7) { Invert = true }), Shower(0f)],
            new Key(0, W(1.6f, 0.7f, 2.9f), W(0f, 1.2f, 0f), 27), new Key(1.5, W(1.4f, 0.6f, 2.7f), W(0f, 0.95f, 0f), 27))
            with { Captions = [new(0.05, 1.4, "« Lâche cette ville ! »")], Shake = 1.4f },

        S.Cut(11, "La montagne", 24, 3,
            [
                Rift(-20), Giant(At(-9, 0f, 0f, 180f, Move.ClawRaise), At(0.9, 0f, 0f, 180f, Move.Hit, blend: 0.2f), At(1.2, 0f, 0f, 180f, Move.Burn, blend: 0.3f)),
                S.On(0f, 0f, TitanZ + 8f, () => new RockSlide(0.6, new Vector3(-50f, 130f, -20f), new Vector3(0f, 14f, 0f), 44f)),
                S.All(() => new ImpactLines(2.05, 0.6)), Kai(5, At(-2, 0f, -3f, 0f, Move.Stand)), Shower(-2f),
            ],
            new Key(0, W(0.9f, 1.2f, 2.6f), W(-3f, 40f, TitanZ), 22), new Key(4.5, W(0.8f, 1.6f, 3.6f), W(-2f, 34f, TitanZ), 22))
            with { Captions = [new(0.7, 3.4, "La montagne tombe sur le géant !")], Shake = 1.6f },

        S.Cut(12, "La cendre", 27, 2,
            [
                Rift(-20, 0.5), S.On(0f, 0f, TitanZ + 8f, () => new RockSlide(-20, new Vector3(-50f, 130f, -20f), new Vector3(0f, 14f, 0f), 44f)), S.Ash(260, -6f), Shower(-3f),
                Kai(5, At(-2, 0f, -4f, 0f, Move.Stand)), .. S.People(12, 560, i => [At(-2, (i % 2 == 0 ? -1f : 1f) * (1.6f + i * 0.35f), -7f - Vary(i, 2) * 3f, Vary(i, 3) * 60f, Move.PhoneUp, FaceExpression.Happy)]),
            ],
            new Key(0, W(-0.6f, 1.4f, 1.6f), W(0f, 20f, TitanZ), 24), new Key(3, W(-0.6f, 2.6f, 3.2f), W(0f, 22f, TitanZ), 24))
            with { Captions = [new(0.5, 2.3, "La ville est sauvée.")] },

        S.Cut(13, "L’encre coule", 29, 2,
            [Arm(0f, 1.6f, 0f, () => new InkedArm(-1) { Wet = true, WashedFrom = 0.5 }), Shower(-3f)],
            new Key(0, W(0.02f, 1.55f, 0.98f), W(0.0f, 1.6f, 0f), 27), new Key(3, W(0f, 1.55f, 0.9f), W(0f, 1.6f, 0f), 27))
            with { Captions = [new(0.2, 2.6, "Mais la pluie efface le nom sur mon bras.")] },

        S.Cut(14, "Un mot, ici", 31, 2,
            [Kai(5, At(-2, 0f, 0f, 180f, Move.RubArm, FaceExpression.Sad)), Shower(0f), S.Ash(50, -3f)],
            new Key(0, W(0.6f, 1.6f, 2.0f), W(0f, 1.3f, 0f), 28), new Key(3, W(0.35f, 1.58f, 1.6f), W(0f, 1.38f, 0f), 31))
            with { Captions = [new(0.2, 2.75, "Il y avait un nom, ici… Pour qui est-ce que je me bats ?")] },

        S.Cut(15, "Pour moi", 33, 2,
            [
                S.On(0f, 1.6f, 0f, () => new LedgerPage([], -9) { DevilWrites = "Pour moi.", DevilAt = 0.3 }, 180f), Shower(-3f), Rift(-20),
                S.On(0.42f, 1.28f, 0.16f, () => new Leaned(new DevilHand(0.42f, DevilPose.Write), new Vector3(18f, 40f, 60f))),
            ],
            new Key(0, W(0.05f, 1.5f, 2.35f), W(0.02f, 1.48f, 0f), 30), new Key(3, W(0.02f, 1.5f, 2.1f), W(0.02f, 1.5f, 0f), 30))
            with { Captions = [new(1.2, 1.75, "Et le Diable me répond.")] },
    ];
}
