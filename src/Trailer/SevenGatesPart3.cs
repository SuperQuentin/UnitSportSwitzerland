using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using static UnitSport.Trailer.FilmStage;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-3.md</c>), part 3, "Le pont": Fribourg at dusk, on the Zaehringen bridge, 50 m over
/// the Sarine. Metres from the middle of its deck: +x along it to the north-east, +z out over the void, where the coach hangs.
/// </summary>
public static class SevenGatesPart3
{
    private static readonly FilmStage S = new(3, new Spot(2579212.8, 1183936), 318f, 18.4) { Deck = 581.1f, Light = (0.3f, 0.6f) };

    // the outside of the parapet, its top; the coach's anchors; the river
    private const float Edge = 3.5f, Top = 1.0f, CoachX = 4f, CoachZ = 4.9f, River = -49f;

    private static Spot W(float x, float y, float z) => S.W(x, y, z);

    private static HangingCoach Coach(Func<double, float>? tilt = null, Func<double, float>? drop = null, double snaps = double.PositiveInfinity) =>
        new() { Tilt = tilt ?? (_ => 7f), Drop = drop, SnapsAt = snaps };
    private static FilmPiece Hung(Func<double, float>? tilt = null, Func<double, float>? drop = null, double snaps = double.PositiveInfinity, double frozen = double.PositiveInfinity) =>
        S.On(CoachX, 0.6f, CoachZ, () => new Frozen(Coach(tilt, drop, snaps), frozen), 90f);
    /// <summary>The Gate lies in the river, its mouth up.</summary>
    private static FilmPiece Gate(double opens, double? cut = null) => S.On(-9f, River + 0.8f, 18f, () => new Leaned(new GateRift(34f, 46f, opens, cut), new Vector3(-90f, 0f, 0f)));
    private static FilmPiece Kai(int white, params Beat[] beats) => S.On(0f, Top, 0f, () => Person("Kai", white, beats));

    /// <summary>Nora and her soldiers on the deck, on the two ropes.</summary>
    private static IEnumerable<FilmPiece> Team(double lets = double.PositiveInfinity)
    {
        foreach (int side in new[] { -1, 1 })
        {
            float x = CoachX + side * HangingCoach.Span;
            yield return S.All(() =>
            {
                var men = Enumerable.Range(0, 3).Select(i =>
                {
                    var man = side < 0 && i == 0 ? new FilmFigure("Nora") : FilmFigure.Soldiers(1, 40 + side * 7 + i)[0];
                    man.Beats = double.IsInfinity(lets) || side > 0
                        ? [At(-2, x, 1.5f - i * 1.6f, 180f, Move.RopePull, FaceExpression.Determined)]
                        : [At(-2, x, 1.5f - i * 1.6f, 180f, Move.RopePull, FaceExpression.Determined), At(lets, x, 1.5f - i * 1.6f, 180f, Move.Hit, FaceExpression.Shocked)];
                    return man;
                }).ToArray();
                var rope = new Rope(t => t > lets && side < 0
                    ? [new Vector3(x, 0.04f, -3f), new Vector3(x + 0.3f, 0.04f, 0f)]
                    : [new Vector3(x, 0.7f, -3.2f), men[2].HandAt(true), men[1].HandAt(true), men[0].HandAt(true), new Vector3(x, Top + 0.06f, 2.6f), new Vector3(x, Top + 0.06f, Edge), new Vector3(x, 0.6f, CoachZ)], 0.045f, 16f);
                return new Together([.. men, rope]);
            });
        }
    }

    /// <summary>Collectors hanging on under the coach.</summary>
    private static IEnumerable<FilmPiece> Clinging(int n, double? burn = null, double frozen = double.PositiveInfinity, float drop = 0f) => Enumerable.Range(0, n).Select(i =>
        S.On(CoachX - 3.6f + i * 7.2f / Math.Max(1, n - 1), -14.2f - drop - (i % 2) * 0.25f, CoachZ + (i % 2 == 0 ? 0.9f : -0.7f), () => new Frozen(new FilmFigure("Collector")
        {
            Beats = burn is { } b ? [At(-2, 0f, 0f, 180f + Vary(i, 4) * 30f, Move.Cling), At(b + i * 0.05, 0f, 0f, 180f + Vary(i, 4) * 30f, Move.Burn)] : [At(-2 - i * 0.37, 0f, 0f, 180f + Vary(i, 4) * 30f, Move.Cling)],
        }, frozen)));

    private static readonly string[] Offer = ["POUR MARCHER", "SUR LE VIDE,", "TU DOIS SACRIFIER", "TA PEUR."];

    private const float KaiX = -3.2f, KaiZ = Edge - 0.45f;
    private static FilmPiece Page(double opens, double writes) => S.On(KaiX + 0.3f, Top + 1.75f, KaiZ + 1.5f, () => new LedgerPage(Offer, opens) { WritesAt = writes });

    public static readonly IReadOnlyList<Shot> Shots =
    [
        S.Cut(1, "Trop courte", 1, 2,
            [
                Hung(), .. Clinging(3), Gate(-20),
                S.On(0f, Top, 0f, () =>
                {
                    var kai = Person("Kai", 2, At(-2, KaiX, KaiZ, 165f, Move.KneelReach, FaceExpression.Terrified));
                    var chain = new RedChain(160, 0.16f) { Grown = t => Mathf.Clamp((float)(t - 0.05) / 0.45f, 0f, 1f), Size = m => 1.1f + m * 0.12f };
                    chain.Path = t =>
                    {
                        var hand = kai.HandAt(true);
                        float sway = 0.3f * Mathf.Sin((float)t * 2.2f);
                        return [hand, hand + new Vector3(0.35f, -0.4f, 0.4f), hand + new Vector3(0.8f, -1.3f, 0.8f), hand + new Vector3(1.1f + sway * 0.5f, -2.6f, 1f), hand + new Vector3(1.2f + sway, -4.1f, 1.05f)];
                    };
                    return new Together(kai, chain);
                }),
            ],
            new Key(0, W(-6.2f, 2.0f, 11.6f), W(-2.3f, -1.5f, 3.6f), 23), new Key(3, W(-5.8f, 1.7f, 11.0f), W(-2.1f, -1.9f, 3.6f), 23))
            with { Captions = [new(0.1, 2.85, "J’ai peur du vide. Et ma chaîne est trop courte.")], Shake = 0.5f },

        S.Cut(2, "Fribourg", 3, 4,
            [Hung(), .. Clinging(3), .. Team(), Gate(0.0), Kai(2, At(-2, KaiX, KaiZ, 165f, Move.KneelReach))],
            new Key(0, W(44f, 5f, 48f), W(-1f, -9f, 0f), 24), new Key(6, W(54f, 13f, 60f), W(-2f, -14f, 0f), 24))
            with
            {
                Supers = [new(0.2, 2.6, "FRIBOURG · 20 H 05")],
                Captions = [new(0.2, 2.9, "Je suis Kai. Le Diable a pris ma sœur Mila."), new(3.2, 2.7, "Maintenant, ses monstres veulent emporter ce car.")],
            },

        S.Cut(3, "Ils tirent", 7, 2,
            [Hung(t => 7f + 3f * Mathf.Sin((float)t * 3f)), .. Clinging(5), .. Team(), Gate(-20)],
            new Key(0, W(-2.5f, -17.5f, 16.5f), W(3.6f, -8.6f, 3.5f), 24), new Key(3, W(-1.8f, -16.5f, 15.5f), W(3.6f, -8.0f, 3.5f), 24))
            with { Captions = [new(0.3, 2.5, "Ils tirent le car vers leur Porte, dans la rivière.")], Shake = 0.9f },

        S.Cut(4, "Capitaine Nora", 9, 2,
            [Hung(), .. Team()],
            new Key(0, W(-1.6f, 1.75f, 4.9f), W(1.1f, 1.25f, 0.4f), 28), new Key(3, W(-1.3f, 1.75f, 4.3f), W(1.05f, 1.3f, 0.5f), 28))
            with { Supers = [new(0.1, 2.7, "NORA, CAPITAINE DE L’ARMÉE")], Captions = [new(0.3, 2.6, "« Moi aussi, j’ai peur. Tenez bon quand même ! »")], Shake = 0.5f },

        S.Cut(5, "La petite fille", 11, 1,
            [S.On(CoachX, 0.6f, CoachZ, () => new HangingCoach { Tilt = _ => 7f, Swing = 0f }, 90f), S.On(CoachX - 0.55f, -8.75f, CoachZ + 1.45f, () => new FilmFigure("Girl") { Beats = [At(-2, 0f, 0f, 200f, Move.HoldOut, FaceExpression.Crying)] })],
            new Key(0, W(2.7f, -7.0f, CoachZ + 3.6f), W(3.43f, -7.85f, CoachZ + 1.4f), 44), new Key(1.5, W(2.75f, -7.05f, CoachZ + 3.45f), W(3.43f, -7.85f, CoachZ + 1.4f), 45))
            with { Captions = [new(0.1, 1.35, "« Aidez-moi ! »")], Shake = 0.4f },

        S.Cut(6, "Les deux mains", 12, 3,
            [S.On(0f, 0f, 12f, () => new ReachingHands(), 180f), Gate(-20)],
            new Key(0, W(0f, 0.05f, 13.2f), W(0f, 0f, 12f), 30), new Key(4.5, W(0f, 0.02f, 13.0f), W(0f, 0f, 12f), 31))
            with { Captions = [new(0.3, 3.9, "J’ai déjà lâché une main : celle de ma sœur.")], Shake = 0.3f },

        S.Cut(7, "Mes jambes refusent", 15, 4,
            [
                Hung(t => 7f + 48f * Mathf.SmoothStep(1.5f, 2.3f, (float)t), snaps: 1.5, frozen: 4.5), .. Clinging(3, frozen: 4.5, drop: 1.4f), .. Team(1.5), Gate(-20),
                S.On(0f, Top, 0f, () => new Frozen(Person("Kai", 2, At(-2, KaiX, KaiZ, 150f, Move.KneelReach, FaceExpression.Terrified), At(1.7, KaiX, KaiZ, 150f, Move.KneelFrozen, FaceExpression.Terrified)), 4.5)),
                S.All(() => new ImpactLines(1.5, 1.6)),
            ],
            new Key(0, W(-7.4f, 2.4f, 10.5f), W(-0.6f, -2.4f, 3.5f), 25), new Key(2.2, W(-7.2f, 2.3f, 10f), W(-0.4f, -2.8f, 3.5f), 25),
            new Key(3.0, W(-1.4f, Top + 1.0f, 7.2f), W(KaiX, Top + 0.55f, KaiZ), 28), new Key(4.5, W(-1.5f, Top + 1.0f, 6.6f), W(KaiX, Top + 0.6f, KaiZ), 30), new Key(6, W(-1.5f, Top + 1.0f, 6.6f), W(KaiX, Top + 0.6f, KaiZ), 30))
            with { Captions = [new(2.3, 2.2, "Je dois sauter. Mais j’ai trop peur !")], Shake = 0.7f },

        S.Cut(8, "Le contrat", 19, 3,
            [Kai(2, At(-2, KaiX, KaiZ, 180f, Move.KneelLookUp, FaceExpression.Terrified)), Page(0.2, 1.4), Gate(-20)],
            new Key(0, W(KaiX + 1.1f, Top + 1.45f, KaiZ - 2.3f), W(KaiX + 0.15f, Top + 1.5f, KaiZ + 1.4f), 26), new Key(2, W(KaiX + 0.95f, Top + 1.55f, KaiZ - 1.8f), W(KaiX + 0.2f, Top + 1.6f, KaiZ + 1.4f), 27),
            new Key(4.5, W(KaiX + 0.5f, Top + 1.7f, KaiZ - 0.8f), W(KaiX + 0.25f, Top + 1.7f, KaiZ + 1.4f), 28))
            with { Captions = [new(0.05, 2.35, "Le Diable me propose un nouveau pouvoir.")] },

        S.Cut(9, "J’accepte", 22, 1,
            [Kai(2, At(-2, KaiX, KaiZ, 180f, Move.KneelLookUp, FaceExpression.Terrified), At(0.55, KaiX, KaiZ, 180f, Move.KneelLookUp, FaceExpression.Determined))],
            new Key(0, W(KaiX - 0.1f, Top + 1.42f, KaiZ + 1.3f), W(KaiX, Top + 1.12f, KaiZ), 38), new Key(1.5, W(KaiX - 0.05f, Top + 1.42f, KaiZ + 1.1f), W(KaiX, Top + 1.14f, KaiZ), 38))
            with { Captions = [new(0.55, 0.95, "J’accepte.")] },

        S.Cut(10, "Le premier pas", 23, 1,
            [Walk(0.0, new Vector2(KaiX, Edge - 0.4f), new Vector2(KaiX + 0.4f, Edge + 2.8f), 1.5), Gate(-20), S.All(() => new ImpactLines(0, 0.14))],
            new Key(0, W(KaiX + 1.9f, 0.0f, Edge + 5.2f), W(KaiX, 1.75f, Edge + 0.6f), 27), new Key(1.5, W(KaiX + 2.0f, -0.2f, Edge + 5.8f), W(KaiX + 0.2f, 1.75f, Edge + 1.6f), 27))
            with { Shake = 0.4f },

        S.Cut(11, "Je ne lâche pas", 24, 3,
            [
                S.On(CoachX, 0.6f, CoachZ, () => Coach(_ => 55f, snaps: -9), 90f), Gate(-20),
                .. new[] { (-3.4f, 0.0f), (-1.2f, 1.6f), (1.6f, 0.6f), (3.6f, 1.9f) }.Select((p, i) => S.On(CoachX - 3.5f + p.Item1, -8f, CoachZ + 4.2f + p.Item2, () => new FilmFigure("Collector")
                {
                    Beats = [At(-2, 0f, 0f, 180f, Move.ClawRaise, lift: 0.4f), At(0.5, 0f, 0f, 180f, Move.Severed, blend: 0.05f, lift: 0.4f), At(0.9 + i * 0.12, 0f, 0f, 180f, Move.Burn, lift: 0.4f)],
                })),
                S.On(0f, -8f, 0f, () => new Together(Person("Kai", 3, At(-2, 0.2f, CoachZ + 7.6f, 0f, Move.SwordRise, FaceExpression.Furious), At(0.05, 0.2f, CoachZ + 7.2f, 0f, Move.SwordStrike, FaceExpression.Furious, 0.08f), At(1.4, 0.2f, CoachZ + 7.2f, 0f, Move.SwordAfter, FaceExpression.Determined)),
                    new StepLights(_ => [(new Vector3(0.05f, 0f, CoachZ + 7.3f), -0.1), (new Vector3(0.4f, 0f, CoachZ + 7.0f), 0.4), (new Vector3(0.1f, 0f, CoachZ + 7.2f), 1.3), (new Vector3(0.35f, 0f, CoachZ + 7.2f), 2.3)]))),
                S.On(0.2f, -6.6f, CoachZ + 5.4f, () => new Leaned(new StrikeSlash(0.5) { Radius = 4.2f }, new Vector3(-68f, 0f, 14f))),
                S.All(() => new ImpactLines(0.5, 0.6)), S.On(0f, -9f, CoachZ + 4f, () => new AshFall(new Vector3(12f, 9f, 10f), 160)),
            ],
            new Key(0, W(2.0f, -8.2f, CoachZ + 12.6f), W(0.1f, -6.2f, CoachZ + 4f), 25), new Key(4.5, W(2.4f, -7.8f, CoachZ + 12f), W(0.1f, -6.0f, CoachZ + 4f), 26))
            with { Captions = [new(0.75, 3.4, "Cette fois, je ne lâche pas !")], Shake = 0.8f },

        S.Cut(12, "Il retient le car", 27, 2,
            [
                Gate(-20, 0.4), S.On(0f, -9f, 10f, () => new AshFall(new Vector3(16f, 14f, 12f), 200)),
                S.All(() =>
                {
                    var kai = Person("Kai", 3, At(-3, -2.4f, CoachZ + 0.6f, 60f, Move.ChainPull, FaceExpression.Furious, lift: 0.6f));
                    var coach = Coach(t => Mathf.Lerp(55f, 6f, Mathf.SmoothStep(0.2f, 1.7f, (float)t)), snaps: -9);
                    var holder = new Leaned(coach, new Vector3(0f, -90f, 0f)) { Position = new Vector3(CoachX, 0.6f, CoachZ) };
                    var chain = new RedChain(420, 0.16f) { Size = m => Mathf.Lerp(1.2f, 3f, Mathf.Clamp(m / 6f, 0f, 1f)) };
                    chain.Path = _ =>
                    {
                        var (hand, nose) = (kai.HandAt(true), holder.Transform * coach.RoofAt(0.06f));
                        return [.. Enumerable.Range(0, 13).Select(i => hand.Lerp(nose, i / 12f))];
                    };
                    return new Together(kai, holder, chain, new StepLights(_ => [(new Vector3(-2.5f, 0.6f, CoachZ + 0.6f), -0.2), (new Vector3(-2.3f, 0.6f, CoachZ + 0.8f), 0.7), (new Vector3(-2.5f, 0.6f, CoachZ + 0.5f), 1.6)]));
                }),
                .. Team(-9),
            ],
            new Key(0, W(-2.4f, 0.4f, CoachZ + 16f), W(0.9f, -2.8f, CoachZ), 23), new Key(3, W(-2.2f, 0.5f, CoachZ + 15f), W(0.9f, -2.5f, CoachZ), 23))
            with { Captions = [new(0.4, 2.4, "Tout le monde est sauvé.")], Shake = 0.6f },

        S.Cut(13, "Et alors ?", 29, 2,
            [
                S.Ash(70, 4f),
                Kai(3, At(-1, KaiX, KaiZ - 1.4f, 180f, Move.Walk, FaceExpression.Happy), At(0.75, KaiX, Edge + 0.25f, 180f, Move.GrabbedBack, FaceExpression.Happy, 0.12f)),
                S.On(0f, Top, 0f, () => Person("Nora", 0, At(-1, KaiX + 0.2f, KaiZ - 2.6f, 180f, Move.Run, FaceExpression.Shocked), At(0.55, KaiX, Edge - 0.75f, 180f, Move.GrabScarf, FaceExpression.Shocked, 0.12f))),
            ],
            new Key(0, W(KaiX + 4.4f, Top + 0.7f, Edge + 3.4f), W(KaiX, Top + 0.75f, Edge - 0.6f), 27), new Key(3, W(KaiX + 3.8f, Top + 0.9f, Edge + 3.0f), W(KaiX, Top + 0.9f, Edge - 0.3f), 28))
            with { Captions = [new(0.75, 1.15, "« Tu allais tomber ! »"), new(1.95, 1.0, "« Et alors ? »")] },

        S.Cut(14, "Sans peur", 31, 2,
            [
                S.Ash(70, 4f),
                S.All(() => Person("Kai", 3, At(-2, KaiX + 0.42f, 0f, 245f, Move.Stand, FaceExpression.Happy))),
                S.Figure("Nora", At(-2, KaiX - 0.42f, 0.1f, 112f, Move.Stand, FaceExpression.Sad)),
            ],
            new Key(0, W(KaiX, 1.6f, 2.5f), W(KaiX, 1.42f, 0f), 27), new Key(3, W(KaiX, 1.6f, 2.25f), W(KaiX, 1.44f, 0f), 27))
            with { Captions = [new(0.4, 2.45, "« Sans peur, tu vas mourir. »")] },

        S.Cut(15, "Dans la marge", 33, 2,
            [S.On(0f, 1.5f, 0f, () => new LedgerPage(Offer, -9) { WritesAt = -9, Margin = "Ne perds pas\nNora.", MarginAt = 0.1 }), Gate(-20)],
            new Key(0, W(0.02f, 1.3f, -2.5f), W(0f, 1.2f, 0f), 30), new Key(3, W(0f, 1.3f, -2.3f), W(0f, 1.2f, 0f), 30))
            with { Captions = [new(0.9, 2.05, "Quelqu’un m’écrit encore. Mais qui ?")] },
    ];

    /// <summary>Kai walking out on the air from <paramref name="a"/> to <paramref name="b"/>, a light under every step.</summary>
    private static FilmPiece Walk(double from, Vector2 a, Vector2 b, double seconds) => S.On(0f, Top, 0f, () =>
    {
        float heading = Mathf.RadToDeg(Mathf.Atan2(b.X - a.X, -(b.Y - a.Y)));
        var steps = Enumerable.Range(0, (int)(seconds / 0.5) + 1).Select(i =>
        {
            var p = a.Lerp(b, (float)(i * 0.5 / seconds));
            var side = new Vector2(-(b - a).Y, (b - a).X).Normalized() * (i % 2 == 0 ? 0.12f : -0.12f);
            return (new Vector3(p.X + side.X, 0.02f, p.Y + side.Y), from + i * 0.5);
        }).Where(s => s.Item1.Z > Edge).ToArray();
        return new Together(Person("Kai", 3, At(from, a.X, a.Y, heading, Move.VoidWalk, FaceExpression.Calm), At(from + seconds, b.X, b.Y, heading, Move.Stand, FaceExpression.Calm)), new StepLights(_ => steps));
    });
}
