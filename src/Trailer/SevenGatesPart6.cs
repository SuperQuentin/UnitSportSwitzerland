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
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-6.md</c>), part 6, "Personne ne paie seul": the Quille du Diable, from nightfall
/// to dawn. Metres from the level snow north of the rock: ahead (-z) is the rock, its foot at z = -45 and its top 57 m higher.
/// </summary>
public static partial class SevenGatesPart6
{
    private static readonly Spot Place = new(2583490, 1128745);
    private static readonly FilmStage S = new(6, Place, 157f, 18.8) { Light = (0.34f, 0.66f) };
    private static readonly FilmStage Dawn = new(6, Place, 157f, 6.1) { Light = (0.12f, 0.6f) };

    private static Spot W(float x, float y, float z) => S.W(x, y, z);

    // the Gate stands on the left of the rock
    private const float GateX = -17f, GateY = 19f, GateZ = -40f;
    private static FilmPiece Gate(double opens = -20, double? cut = null) => S.On(GateX, GateY, GateZ, () => new GateRift(24f, 34f, opens, cut));
    private static FilmPiece MilaShade() => S.On(GateX, 0f, GateZ + 1.5f, () => new Shade(new FilmFigure(Role("Mila") with { Scale = 4.6f }) { Beats = [At(-2, 0f, 0f, 180f, Move.Stand, lift: GateY - 4f)] }, new Color("ffe4dc")));
    private static FilmPiece Kai(int white, params Beat[] beats) => S.All(() => Person("Kai", white, beats));

    private static readonly string[] Offer = ["POUR OUVRIR", "LA PORTE,", "TU DOIS SACRIFIER", "TON PROPRE NOM."];

    /// <summary>All those Kai saved, in a half ring behind him; each has paid a share.</summary>
    private static IEnumerable<FilmPiece> Friends(Func<int, Vector2, Beat[]> beats, int white = 1)
    {
        (string Who, float X, float Z)[] close = [("Mother", -1.5f, 1.0f), ("Nora", 1.5f, 0.9f), ("Noe", 1.75f, 1.8f), ("Girl", -0.8f, 1.9f)];
        for (int i = 0; i < close.Length; i++)
        {
            var (who, x, z) = close[i];
            int k = i;
            yield return S.All(() => Person(who, white, beats(k, new Vector2(x, z))));
        }
        for (int i = 0; i < 16; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            var at = new Vector2(side * (2.5f + i / 2 * 0.75f), 1.6f + i / 2 * 0.45f + Vary(i, 6) * 0.3f);
            int k = i;
            yield return S.All(() =>
            {
                var one = k % 4 == 1 ? FilmFigure.Soldiers(1, 60 + k, white)[0] : FilmFigure.Crowd(1, 620 + k, white)[0];
                one.Beats = beats(4 + k, at);
                return one;
            });
        }
    }

    private static FilmPiece Horde(int n, float from, float speed, float stops, double burn = double.PositiveInfinity, int seed = 3) =>
        S.On(GateX * 0.4f, 0f, from, () => new Horde(n, new Vector2(26f, 24f), seed) { From = Vector3.Zero, Speed = speed, StopsAt = stops, BurnFrom = burn }, 180f);

    public static readonly IReadOnlyList<Shot> Shots =
    [
        S.Cut(1, "Le chapeau", 1, 2,
            [Gate(), S.All(() => Person("CreditorHat", 0, At(-0.2, 0f, 0f, 180f, Move.Greet, FaceExpression.Happy)))],
            new Key(0, W(0.35f, 1.95f, 2.1f), W(0.06f, 1.8f, 0f), 27), new Key(3, W(0.2f, 1.95f, 1.8f), W(0.05f, 1.85f, 0f), 27))
            with { Captions = [new(0.3, 2.6, "« Bonsoir, Kai. Je suis le Diable. »")] },

        S.Cut(2, "La Quille du Diable", 3, 4,
            [Gate(0.0), MilaShade(), Kai(5, At(-2, 0f, -2f, 0f, Move.SwordAfter, FaceExpression.Determined)), S.Ash(60, -6f)],
            new Key(0, W(1.6f, 1.2f, 4.2f), W(-7f, -13f, -40f), 22), new Key(6, W(3.4f, 3.0f, 10f), W(-7f, -9f, -40f), 22))
            with
            {
                Supers = [new(0.1, 2.7, "QUILLE DU DIABLE · 2 900 M")],
                Captions = [new(0.2, 2.8, "Il garde ma petite sœur derrière cette Porte."), new(3.2, 2.7, "Mais j’ai oublié comment elle s’appelle.")],
            },

        S.Cut(3, "Ils montent", 7, 2,
            [
                Gate(), Horde(150, -16f, 4.5f, 11.5f),
                S.All(() =>
                {
                    var kai = Person("Kai", 5, At(-2, 0f, 0f, 0f, Move.SwordRise, FaceExpression.Furious), At(0.4, 0f, 0f, 0f, Move.ChainThrow, FaceExpression.Furious));
                    var chain = new RedChain(260, 0.16f) { Size = _ => 1.6f, Grown = t => Mathf.Clamp((float)(t - 0.5) / 0.5f, 0f, 1f) };
                    chain.Path = t =>
                    {
                        var hand = kai.HandAt(true);
                        float turn = -2.2f + (float)t * 1.5f;
                        return [.. Enumerable.Range(0, 15).Select(i => hand + new Vector3(Mathf.Sin(turn - i * 0.10f) * i * 0.55f, Mathf.Sin(i * 0.22f) * 0.5f, -Mathf.Cos(turn - i * 0.10f) * i * 0.55f))];
                    };
                    return new Together(kai, chain);
                }),
                .. Enumerable.Range(0, 5).Select(i => S.On(-3.6f + i * 1.8f, 0f, -4.6f - Math.Abs(i - 2) * -0.7f, () => new FilmFigure("Collector") { Beats = [At(-2, 0f, 0f, 180f, Move.ClawRaise), At(0.9 + i * 0.25, 0f, 0f, 180f, Move.Severed, blend: 0.05f), At(1.3 + i * 0.25, 0f, 0f, 180f, Move.Burn)] })),
            ],
            new Key(0, W(1.5f, 0.7f, 3.8f), W(-0.6f, 2.0f, -5f), 25), new Key(3, W(1.2f, 0.7f, 3.4f), W(-0.6f, 2.1f, -5f), 25))
            with { Captions = [new(0.3, 2.5, "Ses monstres me barrent la route.")], Shake = 0.9f },

        S.Cut(4, "Au corps à corps", 9, 2,
            [
                Gate(), Horde(120, -14f, 4f, 9.5f, seed: 8),
                Kai(5, At(-2, 0f, 0f, 0f, Move.SwordRise, FaceExpression.Furious), At(0.15, 0f, 0f, 0f, Move.SwordStrike, FaceExpression.Furious, 0.08f), At(1.4, 0f, -0.6f, 0f, Move.SwordRise, FaceExpression.Furious, 0.2f), At(1.7, 0f, -0.8f, 0f, Move.SwordStrike, FaceExpression.Furious, 0.08f)),
                S.On(0f, 1.3f, -1.4f, () => new Leaned(new StrikeSlash(0.6) { Radius = 2.8f }, new Vector3(-68f, 0f, 14f))), S.On(0f, 1.3f, -2.0f, () => new Leaned(new StrikeSlash(2.15) { Radius = 3.1f }, new Vector3(-68f, 0f, -20f))),
                .. Enumerable.Range(0, 4).Select(i => S.On(-2.4f + i * 1.6f, 0f, -3.0f - i % 2 * 0.6f, () => new FilmFigure("Collector") { Beats = [At(-2, 0f, 0f, 180f, Move.ClawRaise), At(i % 2 == 0 ? 0.6 : 2.15, 0f, 0f, 180f, Move.Severed, blend: 0.05f), At(i % 2 == 0 ? 1.0 : 2.5, 0f, 0f, 180f, Move.Burn)] })),
            ],
            new Key(0, W(-3.4f, 0.9f, 1.9f), W(0.2f, 1.7f, -2.4f), 25), new Key(3, W(-2.9f, 0.9f, 2.2f), W(0.2f, 1.7f, -2.6f), 25))
            with { Shake = 1.0f },

        S.Cut(5, "Le cahier de Noé", 11, 2,
            [S.On(0f, 1.3f, 0f, () => new NotebookPage(["Tu t’appelles Kai.", "Ta sœur : Mila.", "Ta maman est", "à Echallens.", "Ton amie : Nora."], -9), 180f)],
            new Key(0, W(0.04f, 1.40f, 0.66f), W(0f, 1.3f, 0f), 30), new Key(3, W(0.02f, 1.38f, 0.60f), W(0f, 1.3f, 0f), 30))
            with { Captions = [new(0.2, 2.7, "Noé, le garçon que j’ai sauvé, note tout ce que j’oublie.")] },

        S.Cut(6, "Les lampes", 13, 2,
            [
                S.Figure("Noe", At(-1, 0f, 0.6f, 180f, Move.Walk, FaceExpression.Determined), At(4, 0f, 5.0f, 180f, Move.Stand)),
                S.Figure("Mother", At(-1, -1.1f, -0.8f, 180f, Move.Walk, FaceExpression.Determined), At(4, -1.1f, 3.6f, 180f, Move.Stand)),
                S.Figure("Nora", At(-1, 1.1f, -1.0f, 180f, Move.Walk, FaceExpression.Determined), At(4, 1.1f, 3.4f, 180f, Move.Stand)),
                .. S.People(16, 700, i => [At(-1, (i % 2 == 0 ? -1f : 1f) * (0.6f + i * 0.16f), -2.6f - i * 0.6f, 180f, Move.Walk, FaceExpression.Determined), At(4, (i % 2 == 0 ? -1f : 1f) * (0.6f + i * 0.16f), 1.8f - i * 0.6f, 180f, Move.Stand)]),
                S.All(() => new StepLights(_ => [.. Enumerable.Range(0, 14).Select(i => (new Vector3((i % 2 == 0 ? -1f : 1f) * (1.0f + i * 0.2f), 1.0f, -1f - i * 0.7f), -9.0))], 0.16f)),
            ],
            new Key(0, W(0.5f, 1.2f, 7.4f), W(0f, 1.15f, 0f), 27), new Key(3, W(0.4f, 1.3f, 8.2f), W(0f, 1.2f, 2f), 27))
            with { Captions = [new(0.2, 2.7, "Il l’a lu à tous les autres. Et ils sont venus.")] },

        S.Cut(7, "Tout seul", 15, 4,
            [
                Gate(),
                S.On(0f, 0f, -1.2f, () => new Frozen(new Dropping(new Leaned(new DevilHand(5.2f, DevilPose.Crush) { Close = t => Mathf.SmoothStep(1.2f, 1.8f, (float)t) }, new Vector3(-62f, 0f, 0f)), new Vector3(0f, 13f, -1.5f), new Vector3(0f, 4.6f, -1.5f), 1.0, 1.5), 4.5)),
                S.All(() => new Frozen(Person("Kai", 5, At(-2, 0f, 0f, 0f, Move.SwordAfter, FaceExpression.Furious), At(0.9, 0f, 0f, 0f, Move.Shield, FaceExpression.Shocked), At(1.5, 0f, 0f, 180f, Move.Kneel, FaceExpression.Pain, 0.08f), At(2.6, 0f, 0f, 180f, Move.KneelFrozen, FaceExpression.Crying, 0.4f)), 4.5)),
                S.On(0f, 0f, 0f, () => new Frozen(new DustBurst(1.5, 1.6f, straw: false), 4.5)), S.All(() => new ImpactLines(1.5, 1.6) { Invert = true }),
            ],
            new Key(0, W(2.6f, 0.8f, 5.8f), W(0f, 3.4f, -1f), 24), new Key(2.2, W(2.4f, 0.8f, 5.4f), W(0f, 3.0f, -1f), 24),
            new Key(3.2, W(1.0f, 1.0f, 3.4f), W(0f, 1.3f, 0f), 26), new Key(4.5, W(0.8f, 1.0f, 3.0f), W(0f, 1.15f, 0f), 27), new Key(6, W(0.8f, 1.0f, 3.0f), W(0f, 1.15f, 0f), 27))
            with { Captions = [new(1.9, 2.55, "« Tu es tout seul. Il ne te reste que ton nom. »")], Shake = 1.1f },

        S.Cut(8, "Le contrat", 19, 3,
            [
                Gate(), Kai(5, At(-2, 0f, 0f, 0f, Move.KneelLookUp, FaceExpression.Crying)),
                S.On(0.3f, 1.8f, -1.5f, () => new LedgerPage(Offer, 0.2) { WritesAt = 1.2, Margin = "Ils arrivent !", MarginAt = 2.9 }, 180f),
            ],
            new Key(0, W(-0.8f, 1.5f, 2.3f), W(0.15f, 1.55f, -1.5f), 26), new Key(2, W(-0.65f, 1.6f, 1.8f), W(0.2f, 1.65f, -1.5f), 27),
            new Key(4.5, W(-0.2f, 1.75f, 0.8f), W(0.25f, 1.75f, -1.5f), 28))
            with { Captions = [new(0.05, 2.5, "Le Diable me vend son dernier pouvoir.")] },

        S.Cut(9, "J’accepte", 22, 1,
            [Kai(5, At(-2, 0f, 0f, 180f, Move.KneelLookUp, FaceExpression.Crying), At(0.5, 0f, 0f, 180f, Move.KneelLookUp, FaceExpression.Determined))],
            new Key(0, W(-0.1f, 1.42f, 1.3f), W(0f, 1.12f, 0f), 38), new Key(1.5, W(-0.05f, 1.42f, 1.1f), W(0f, 1.14f, 0f), 38))
            with { Captions = [new(0.4, 1.1, "« J’acc… »")] },

        S.Cut(10, "Tu t’appelles Kai", 23, 1,
            [.. Friends((i, at) => [At(-1, at.X * 0.62f, 0.4f - at.Y, 180f, Move.Run, FaceExpression.Determined), At(0.45, at.X * 0.62f, 2.8f - at.Y, 180f, Move.Point, FaceExpression.Furious)], 0), Gate(), S.All(() => new ImpactLines(0, 0.14))],
            new Key(0, W(0.2f, 1.4f, 7.4f), W(0f, 1.45f, 0f), 27), new Key(1.5, W(0.15f, 1.4f, 6.6f), W(0f, 1.5f, 0f), 27))
            with { Captions = [new(0.1, 1.35, "« NON ! TU T’APPELLES KAI ! »")], Shake = 0.9f },

        S.Cut(11, "La croix", 24, 3,
            [
                Gate(-20, 1.6),
                .. Friends((i, at) => [At(-2, at.X, at.Y, 0f, Move.ShoutBack, FaceExpression.Furious)]),
                Kai(6, At(-2, -0.2f, -1.4f, 0f, Move.SwordRise, FaceExpression.Furious), At(0.05, -0.2f, -1.4f, 0f, Move.SwordStrike, FaceExpression.Furious, 0.08f), At(1.8, -0.2f, -1.4f, 0f, Move.SwordAfter, FaceExpression.Determined)),
                S.On(GateX, GateY, GateZ + 3f, () => new SwissCross(0.5, 24f)), S.All(() => new ImpactLines(0.5, 0.6)),
            ],
            new Key(0, W(3.4f, 1.2f, 8.6f), W(-6.5f, 3f, -34f), 22), new Key(4.5, W(3.7f, 1.6f, 9.6f), W(-6.8f, 4f, -34f), 22))
            with { Captions = [new(0.8, 3.4, "« On paie tous avec toi ! »")], Shake = 1.1f },

        S.Cut(12, "Une part chacun", 27, 2,
            [
                Gate(-20, -0.2), S.Ash(260, -4f),
                .. Friends((i, at) => [At(-2, at.X * 0.6f, -0.5f - at.Y * 0.6f, 180f, Move.Stand, i % 3 == 0 ? FaceExpression.Crying : FaceExpression.Happy)]),
                Kai(6, At(-2, 0f, -0.2f, 180f, Move.Stand, FaceExpression.Crying)),
            ],
            new Key(0, W(0.5f, 1.6f, 3.9f), W(0f, 1.35f, 0f), 26), new Key(3, W(0.3f, 1.55f, 3.4f), W(0f, 1.48f, 0f), 27))
            with { Captions = [new(0.2, 2.75, "Chacun a donné un petit souvenir. Je garde mon nom.")] },

        Dawn.Cut(13, "Mila", 29, 2,
            [
                Dawn.Ash(60, -2f),
                Dawn.All(() => new Together(
                    Person("Kai", 6, At(-2, 0.31f, 0f, 180f, Move.TakeHand, FaceExpression.Crying)),
                    Person("Mila", 0, At(0.1, -0.31f, 0f, 180f, Move.HandHeld, FaceExpression.Happy))) { LevelAt = new(-0.31f, 0f, 0f) }),
            ],
            new Key(0, W(0.1f, 1.2f, 4.2f), W(0f, 1.05f, 0f), 28), new Key(3, W(0.05f, 1.2f, 3.8f), W(0f, 1.07f, 0f), 28))
            with { Captions = [new(0.2, 1.1, "« Mila ? »"), new(1.45, 1.5, "« C’est moi, Kai. »")] },

        Dawn.Cut(14, "Dans la marge", 31, 1,
            [Dawn.Figure("Mila", At(-2, 0f, 0f, 180f, Move.Write, FaceExpression.Happy))],
            new Key(0, W(0.3f, 1.1f, 1.9f), W(0f, 1.02f, 0f), 30), new Key(1.5, W(0.2f, 1.1f, 1.7f), W(0f, 1.04f, 0f), 31))
            with { Captions = [new(0.05, 1.4, "« C’est moi qui écrivais dans la marge. »")] },

        Dawn.Cut(15, "La septième", 32, 3,
            [Dawn.On(0f, 0f, 0f, () => new BakeryCut(1.0), 180f)],
            new Key(0, W(0.2f, BakeryCut.Ground + 1.8f, 11.5f), W(0f, BakeryCut.Ground + 2.6f, 3f), 26), new Key(1.0, W(0.2f, BakeryCut.Ground + 1.4f, 12f), W(0f, BakeryCut.Ground + 2.0f, 3f), 26),
            new Key(4.5, W(0f, 7.6f, 18.5f), W(0f, 7.4f, 3f), 27))
            with
            {
                Supers = [new(0.1, 1.9, "ECHALLENS · CHEZ NOUS")],
                Captions = [new(0.1, 1.7, "Six Portes sont fermées."), new(2.0, 2.45, "La septième est sous notre boulangerie.")], Shake = 0.4f,
            },
    ];

    /// <summary>A piece brought from one place to another between two times, faster and faster.</summary>
    private sealed partial class Dropping : Node3D, IFilmPiece
    {
        private readonly IFilmPiece _piece;
        private readonly Vector3 _a, _b;
        private readonly double _from, _to;
        public Func<Vector3, float>? Floor { set => _piece.Floor = value; }
        public Dropping(Node3D piece, Vector3 a, Vector3 b, double from, double to)
        {
            (_piece, _a, _b, _from, _to) = ((IFilmPiece)piece, a, b, from, to);
            AddChild(piece);
        }
        public void Show(double t)
        {
            float k = Mathf.Clamp((float)((t - _from) / (_to - _from)), 0f, 1f);
            Position = _a.Lerp(_b, k * k);
            _piece.Show(t);
        }
    }
}
