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
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-4.md</c>), part 4, "Vous êtes qui ?": the castle of Chillon at nightfall, from the
/// lake. Metres on the water: -z to the castle, whose gate (a film set) stands at z = -10 with its bridge down toward +z,
/// where the Collectors come from, over the lake.
/// </summary>
public static class SevenGatesPart4
{
    private static readonly FilmStage S = new(4, new Spot(2560640, 1140396), 60f, 18.7) { Deck = 372.15f, Light = (0.34f, 0.7f) };

    private const float GateZ = -10f, End = GateZ + Drawbridge.BridgeLength, D = Drawbridge.Deck;

    private static Spot W(float x, float y, float z) => S.W(x, y, z);

    private static FilmPiece Castle() => S.On(0f, 0f, GateZ, () => new Drawbridge(), 180f);
    private static FilmPiece Rift(double opens, double? cut = null) => S.On(-6f, 62f, 190f, () => new GateRift(62f, 84f, opens, cut));
    private static FilmPiece Kai(int white, params Beat[] beats) => S.On(0f, D, 0f, () => Person("Kai", white, beats));
    private static FilmPiece Nora(params Beat[] beats) => S.On(0f, D, 0f, () => new FilmFigure("Nora") { Beats = beats });
    private static FilmPiece NoraShield(bool cracked, params Beat[] beats) => S.On(0f, D, 0f, () => new FilmFigure("Nora") { Shield = true, ShieldCracked = cracked, Beats = beats });
    private static FilmPiece Monster(float x, float z, params Beat[] beats) => S.On(x, D, z, () => new FilmFigure("Collector") { Beats = beats });

    private static FilmPiece Charge(int n, float from, float speed, float stops = float.NegativeInfinity, double burn = double.PositiveInfinity, int seed = 5) =>
        S.All(() => new Horde(n, new Vector2(46f, 70f), seed) { From = new Vector3(0f, 0f, from), Speed = speed, StopsAt = stops, BurnFrom = burn });

    private static readonly string[] Offer = ["POUR UN MUR,", "TU DOIS SACRIFIER", "TES SOUVENIRS", "DE NORA."];

    // the wall stands across the bridge's end
    private const float WallZ = End + 1.2f;
    private static IReadOnlyList<(Vector2, double)> Crashes(double from) => [.. Enumerable.Range(0, 26).Select(i => (new Vector2(Vary(i, 1) * 9f, 1.5f + (Vary(i, 2) + 1f) * 1.6f), from + i * 0.13))];
    private static FilmPiece Wall(double at) => S.On(0f, 0f, WallZ, () => new LightWall(new Vector2(24f, 13f), at) { Hits = Crashes(at + 0.35) });

    public static readonly IReadOnlyList<Shot> Shots =
    [
        S.Cut(1, "La moitié", 1, 2,
            [S.On(0f, 1.5f, 0f, () => new ChocolateShare(1.0)), Rift(1.5)],
            new Key(0, W(0.02f, 1.52f, -0.95f), W(0f, 1.5f, 0f), 30), new Key(3, W(0f, 1.5f, -1.05f), W(0f, 1.53f, 0f), 29))
            with { Captions = [new(0.15, 2.7, "« Tiens, ta moitié. Entre amis, on partage. »")] },

        S.Cut(2, "Chillon", 3, 2,
            [
                Castle(), Rift(-20),
                Kai(3, At(-2, -0.55f, End - 1.2f, 180f, Move.Stand, FaceExpression.Determined)), Nora(At(-2, 0.55f, End - 1.2f, 180f, Move.Stand, FaceExpression.Happy)),
            ],
            new Key(0, W(-3f, 1.2f, 7.5f), W(0f, 5.0f, GateZ), 24), new Key(3, W(-9f, 5f, 24f), W(0.5f, 7.5f, GateZ - 6f), 26))
            with { Supers = [new(0.1, 2.6, "CHÂTEAU DE CHILLON · 21 H 10")], Captions = [new(0.2, 2.7, "Des familles se cachent ici. Nora et moi, on les protège.")] },

        S.Cut(3, "Par le lac", 5, 2,
            [
                Rift(-20), Charge(300, 48f, 5f), Castle(),
                Kai(3, At(-2, -0.75f, End - 1.2f, 180f, Move.Stand)), Nora(At(-2, 0.75f, End - 1.2f, 180f, Move.Stand)),
            ],
            new Key(0, W(0.1f, 2.6f, End - 6.2f), W(-1.2f, 9f, 60f), 24), new Key(3, W(0.1f, 2.3f, End - 5.2f), W(-1.2f, 9f, 60f), 24))
            with { Captions = [new(0.15, 2.75, "Le Diable envoie ses monstres. Ils arrivent par le lac !")], Shake = 0.4f },

        S.Cut(4, "La charge", 7, 2,
            [Rift(-20), Charge(320, 26f, 6.5f, seed: 9)],
            new Key(0, W(0.6f, 0.9f, 0f), W(0f, 2.6f, 20f), 28), new Key(3, W(0.4f, 0.8f, -4f), W(0f, 2.7f, 16f), 28))
            with { Shake = 1.2f },

        S.Cut(5, "Côte à côte", 9, 2,
            [
                Castle(), Rift(-20), Charge(160, 20f, 3f, End + 5f),
                Kai(3, At(-2, -0.9f, End - 0.9f, 180f, Move.SwordAfter, FaceExpression.Furious), At(0.2, -0.9f, End - 0.9f, 180f, Move.SwordStrike, FaceExpression.Furious, 0.1f), At(1.5, -0.9f, End - 0.9f, 180f, Move.SwordRise, blend: 0.3f)),
                NoraShield(false, At(-2, 0.8f, End - 0.8f, 180f, Move.ShieldHold, FaceExpression.Shocked)),
                S.On(-0.9f, D + 1.3f, End + 0.2f, () => new Leaned(new StrikeSlash(0.62) { Radius = 2.6f }, new Vector3(-68f, 180f, 14f))),
                Monster(-1.6f, End + 1.8f, At(-2, 0f, 0f, 10f, Move.ClawRaise), At(0.62, 0f, 0f, 10f, Move.Severed, blend: 0.05f), At(1.1, 0f, 0f, 10f, Move.Burn)),
                Monster(1.3f, End + 1.5f, At(-2, 0f, 0f, 350f, Move.ClawRaise), At(1.0, 0f, 0f, 350f, Move.ClawStrike, blend: 0.1f)),
            ],
            new Key(0, W(0.15f, 1.75f, End - 5.8f), W(-0.05f, 1.9f, End + 1.4f), 24), new Key(3, W(0.1f, 1.7f, End - 5.3f), W(-0.05f, 1.95f, End + 1.4f), 24))
            with { Captions = [new(0.4, 2.5, "« Ils sont trop nombreux ! Demande un pouvoir ! »")], Shake = 0.9f },

        S.Cut(6, "Non", 11, 4,
            [
                Castle(), Rift(-20),
                Kai(3, At(-2, 0f, End - 2f, 180f, Move.Stand, FaceExpression.Shocked), At(0.7, 0f, End - 2f, 180f, Move.PushAway, FaceExpression.Furious, 0.2f), At(3.2, 0f, End - 2f, 180f, Move.Stand, FaceExpression.Sad, 0.6f)),
                S.On(0.85f, D + 1.5f, End - 1.75f, () => new Leaned(new LedgerPage(Offer, 0.0) { WritesAt = 99 }, new Vector3(0f, 0f, -8f)), 215f),
            ],
            new Key(0, W(-0.5f, D + 1.5f, End + 1.0f), W(0.42f, D + 1.4f, End - 2f), 23), new Key(3.0, W(-0.45f, D + 1.5f, End + 0.7f), W(0.38f, D + 1.42f, End - 2f), 23),
            new Key(6, W(-0.55f, D + 1.5f, End - 0.5f), W(0f, D + 1.44f, End - 2f), 32))
            with { Captions = [new(0.7, 2.6, "« Non ! Chaque pouvoir efface un de mes souvenirs. »"), new(3.5, 2.4, "« J’ai déjà oublié ma mère. »")] },

        S.Cut(7, "Derrière moi", 15, 4,
            [
                Castle(), Rift(-20), S.All(() => new Frozen(new Horde(160, new Vector2(46f, 60f), 5) { From = new Vector3(0f, 0f, End + 8f), Speed = 1f, StopsAt = End + 6f }, 4.5)),
                S.On(0f, D, 0f, () => new Frozen(Person("Kai", 3, At(-2, -0.8f, End - 1.6f, 180f, Move.SwordAfter, FaceExpression.Pain), At(0.2, -0.8f, End - 2.1f, 180f, Move.Kneel, FaceExpression.Pain), At(2.2, -0.8f, End - 2.1f, 180f, Move.KneelLookUp, FaceExpression.Terrified)), 4.5)),
                S.On(0f, D, 0f, () => new Frozen(new FilmFigure("Nora") { Shield = true, ShieldCracked = true, Beats =
                    [At(-2, 2.0f, End - 2.4f, 200f, Move.ShieldHold, FaceExpression.Shocked), At(0.4, 2.0f, End - 2.4f, 200f, Move.Run, FaceExpression.Determined), At(1.1, 0.1f, End - 0.7f, 180f, Move.ShieldHold, FaceExpression.Determined, 0.15f), At(1.5, 0.1f, End - 0.8f, 180f, Move.HitFall, FaceExpression.Pain, 0.06f)] }, 4.5)),
                S.On(0.3f, D, End + 1.5f, () => new Frozen(new FilmFigure(Role("Collector") with { Scale = 1.9f }) { Beats = [At(-2, 0f, 0f, 0f, Move.ClawRaise), At(1.05, 0f, 0f, 0f, Move.ClawStrike, blend: 0.1f), At(2.8, 0f, 0f, 0f, Move.Stand)] }, 4.5)),
                S.All(() => new ImpactLines(1.5, 1.6) { Invert = true }),
            ],
            new Key(0, W(0.9f, 1.4f, End - 6.6f), W(-0.1f, 1.9f, End), 24), new Key(2.2, W(0.9f, 1.4f, End - 6.4f), W(-0.1f, 1.8f, End), 24),
            new Key(3.4, W(0.8f, 1.5f, End - 5.6f), W(-0.35f, 1.0f, End - 1.0f), 25), new Key(4.5, W(0.8f, 1.5f, End - 5.2f), W(-0.35f, 0.9f, End - 1.0f), 25), new Key(6, W(0.8f, 1.5f, End - 5.2f), W(-0.35f, 0.9f, End - 1.0f), 25))
            with { Captions = [new(0.3, 1.15, "« Reste derrière moi ! »")], Shake = 0.8f },

        S.Cut(8, "Le contrat", 19, 3,
            [
                Castle(), Rift(-20), Kai(3, At(-2, 0f, End - 2.2f, 180f, Move.KneelLookUp, FaceExpression.Sad)),
                S.On(0.3f, D + 1.75f, End - 0.7f, () => new LedgerPage(Offer, 0.2) { WritesAt = 1.2, Margin = "Ne fais pas ça.", MarginAt = 2.4 }),
            ],
            new Key(0, W(1.1f, D + 1.45f, End - 4.5f), W(0.15f, D + 1.5f, End - 0.8f), 26), new Key(2, W(0.95f, D + 1.55f, End - 4.0f), W(0.2f, D + 1.6f, End - 0.8f), 27),
            new Key(4.5, W(0.5f, D + 1.7f, End - 3.0f), W(0.25f, D + 1.7f, End - 0.8f), 28))
            with { Captions = [new(0.05, 2.4, "Nora est blessée. Le Diable me propose un mur.")] },

        S.Cut(9, "J’accepte", 22, 1,
            [Castle(), Kai(3, At(-2, 0f, End - 2.2f, 180f, Move.KneelLookUp, FaceExpression.Crying), At(0.5, 0f, End - 2.2f, 180f, Move.KneelLookUp, FaceExpression.Determined))],
            new Key(0, W(-0.1f, D + 1.42f, End - 0.9f), W(0f, D + 1.12f, End - 2.2f), 38), new Key(1.5, W(-0.05f, D + 1.42f, End - 1.1f), W(0f, D + 1.14f, End - 2.2f), 38))
            with { Captions = [new(0.15, 1.3, "« J’accepte. Elle doit vivre. »")] },

        S.Cut(10, "Les deux mains", 23, 1,
            [Castle(), S.All(() => new ImpactLines(0, 0.14)), Kai(4, At(-2, 0f, End - 1.4f, 180f, Move.Stand, FaceExpression.Determined), At(0.35, 0f, End - 1.4f, 180f, Move.WallHold, FaceExpression.Furious, 0.15f)), S.Ash(80, 0f)],
            new Key(0, W(1.5f, 0.9f, End + 1.4f), W(0f, D + 1.25f, End - 1.4f), 28), new Key(1.5, W(1.3f, 0.8f, End + 1.1f), W(0f, D + 1.3f, End - 1.4f), 28))
            with { Shake = 0.9f },

        S.Cut(11, "Personne ne passe", 24, 3,
            [
                Castle(), Rift(-20), Wall(0.5), Charge(300, End + 8f, 8f, WallZ + 1.2f, 1.6),
                Kai(4, At(-2, 0f, End - 1.0f, 180f, Move.WallHold, FaceExpression.Furious)),
                S.All(() => new ImpactLines(0.5, 0.6)),
            ],
            new Key(0, W(-1.5f, 1.5f, End - 6.4f), W(0.1f, 3.3f, WallZ + 1f), 25), new Key(0.7, W(-1.5f, 1.5f, End - 6.9f), W(0.1f, 3.6f, WallZ + 1f), 24), new Key(4.5, W(-1.7f, 1.7f, End - 7.6f), W(0.1f, 3.9f, WallZ + 1f), 24))
            with { Captions = [new(0.8, 3.3, "« Personne ne passe ! »")], Shake = 1.0f },

        S.Cut(12, "Comme du papier", 27, 2,
            [
                Castle(), Rift(-20, 0.9), Wall(-9), Charge(300, WallZ + 2f, 0.1f, WallZ + 1.2f, -0.4), S.On(0f, 0f, 14f, () => new AshFall(new Vector3(40f, 16f, 30f), 320)),
                Kai(4, At(-2, 0f, End - 1.0f, 180f, Move.WallHold, FaceExpression.Furious)),
            ],
            new Key(0, W(11f, 5f, 26f), W(-1f, 4.5f, End), 25), new Key(3, W(13f, 7f, 30f), W(-1f, 5.5f, End), 25))
            with { Shake = 0.6f },

        S.Cut(13, "Debout", 29, 2,
            [
                Castle(), S.Ash(110, 0f),
                S.On(0f, D, 0f, () => new Together(
                    Person("Kai", 4, At(-2, -0.75f, End - 2.6f, 90f, Move.HelpUp, FaceExpression.Neutral)),
                    new FilmFigure("Nora") { Beats = [At(0.2, 0.35f, End - 2.6f, 270f, Move.HelpedUp, FaceExpression.Happy)] })),
            ],
            new Key(0, W(-0.1f, 1.2f, End + 1.9f), W(-0.2f, D + 0.85f, End - 2.6f), 27), new Key(3, W(-0.1f, 1.45f, End + 1.1f), W(-0.2f, D + 1.2f, End - 2.6f), 28))
            with { Captions = [new(0.5, 2.3, "« Kai… Tu nous as tous sauvés. »")] },

        S.Cut(14, "Vous êtes qui ?", 31, 2,
            [
                Castle(), S.Ash(90, 0f),
                Kai(4, At(-2, 0f, End - 2.6f, 118f, Move.Stand, FaceExpression.Neutral)), Nora(At(-2, 0.95f, End - 2.6f, 244f, Move.Stand, FaceExpression.Happy)),
            ],
            new Key(0, W(0.45f, D + 1.55f, End + 0.35f), W(0.46f, D + 1.42f, End - 2.6f), 25), new Key(3, W(0.44f, D + 1.55f, End + 0.1f), W(0.44f, D + 1.44f, End - 2.6f), 25))
            with { Captions = [new(0.4, 2.4, "« Merci, madame. Vous êtes qui ? »")] },

        S.Cut(15, "L’autre moitié", 33, 2,
            [
                Castle(), S.Ash(90, 0f),
                S.On(0f, D, 0f, () =>
                {
                    var nora = new FilmFigure("Nora") { Beats = [At(-2, 0f, End - 2.6f, 180f, Move.ShareOut, FaceExpression.Shocked), At(0.8, 0f, End - 2.6f, 180f, Move.ShareOut, FaceExpression.Crying)] };
                    return new Together(nora, new InHand(new HalfChocolate { Scale = Vector3.One * 1.6f }, nora, left: false));
                }),
            ],
            new Key(0, W(0.25f, D + 1.45f, End - 0.75f), W(0f, D + 1.24f, End - 2.6f), 26), new Key(3, W(0.15f, D + 1.48f, End - 1.05f), W(0f, D + 1.26f, End - 2.6f), 27))
            with { Captions = [new(0.4, 2.4, "« Kai, c’est moi… Ton amie Nora. »")] },
    ];
}
