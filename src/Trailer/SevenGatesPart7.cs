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
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-7.md</c>), part 7, "Le premier pain", the end: the family's bakery in Echallens,
/// before dawn. Inside, metres from the middle of the bakehouse: the oven wall at z = -5, the door to the night at z = 5.
/// </summary>
public static partial class SevenGatesPart7
{
    private static readonly Spot Meadow = new(2538345, 1166035);
    /// <summary>The closed bakehouse stands on a flat floor high over the meadow, so that no slope comes through it.</summary>
    private static readonly FilmStage In = new(7, Meadow, 160f, 4.5) { Deck = 760f, Light = (0.10f, 0.22f) };
    private static readonly FilmStage Night = new(7, Meadow, 160f, 4.8) { Light = (0.20f, 0.5f) };
    private static readonly FilmStage Dawn = new(7, Meadow, 160f, 6.1) { Light = (0.0f, 0.6f) };

    private static Spot I(float x, float y, float z) => In.W(x, y, z);
    private static Spot N(float x, float y, float z) => Night.W(x, y, z);
    private static Spot D(float x, float y, float z) => Dawn.W(x, y, z);

    private const int White = 6;   // the locks Kai has paid by the end of part 6
    private const float GateX = 1.0f, GateZ = -3.3f;

    private static FilmPiece House(double breaks = -20, bool shut = false, bool old = false) =>
        In.On(0f, -BakeHouse.FloorTop, 0f, () => new BakeHouse { BreaksAt = breaks, DoorShut = shut, Old = old });
    private static FilmPiece Gate(double opens = -20, double? cut = null) => In.On(GateX, 1.45f, GateZ, () => new GateRift(1.9f, 2.9f, opens, cut) { LightEnergy = 1.4f });
    private static FilmPiece Kai(int white, params Beat[] beats) => In.All(() => Person("Kai", white, beats));
    private static FilmPiece Mother(params Beat[] beats) => In.Figure("Mother", beats);
    private static FilmPiece Mila(params Beat[] beats) => In.Figure("Mila", beats);
    private static FilmPiece Devil(params Beat[] beats) => In.Figure("CreditorHat", beats);

    private static readonly string[] Contract = ["LE DIABLE REÇOIT", "LE PREMIER PAIN.", "LA DETTE EST PAYÉE.", "SIGNÉ : LE DIABLE"];

    // the door's width closed by Kai's wall of light, the monsters behind it
    private static IReadOnlyList<(Vector2, double)> Crashes => [.. Enumerable.Range(0, 20).Select(i => (new Vector2(Vary(i, 1) * 0.9f, 1.2f + Vary(i, 2) * 0.7f), 0.7 + i * 0.13))];

    public static readonly IReadOnlyList<Shot> Shots =
    [
        Night.Cut(1, "La maison", 1, 2,
            [
                Night.On(0f, 0f, -8f, () => new BakeryFront(), 180f),
                Night.All(() => Person("Kai", White, At(-2, 1.2f, -0.4f, 350f, Move.Stand, FaceExpression.Sad))),
                Night.Figure("Mila", At(-0.6, -0.1f, -0.2f, 0f, Move.Run, FaceExpression.Happy), At(0.9, -0.15f, -2.3f, 0f, Move.Stand)),
                Night.Figure("Mother", At(-2, 0f, -3.0f, 170f, Move.Stand, FaceExpression.Happy)),
            ],
            new Key(0, N(1.3f, 1.75f, 2.0f), N(-0.1f, 1.5f, -4.4f), 28), new Key(3, N(1.2f, 1.7f, 1.5f), N(-0.05f, 1.45f, -4.4f), 28))
            with { Supers = [new(0.1, 2.6, "ECHALLENS · CHEZ NOUS")], Captions = [new(0.15, 2.75, "Cette femme est ma mère. Je l’ai oubliée.")] },

        Night.Cut(2, "La septième", 3, 2,
            [Night.On(0f, 0f, 0f, () => new BakeryCut(0.0), 180f)],
            new Key(0, N(0.1f, 4.6f, 17f), N(0f, 4.3f, 3f), 27), new Key(3, N(0f, 5.2f, 20f), N(0f, 5.2f, 3f), 27))
            with { Captions = [new(0.15, 2.75, "La dernière Porte s’ouvre sous notre boulangerie.")], Shake = 0.7f },

        In.Cut(3, "Il vient", 5, 2,
            [
                House(0.2), Gate(0.35), Devil(At(-2, GateX, -3.05f, 180f, Move.Stand, FaceExpression.Smug, lift: -2.6f), At(1.2, GateX, -3.05f, 180f, Move.Stand, lift: -2.6f), At(2.2, GateX, -2.95f, 180f, Move.Stand)),
                Kai(White, At(-2, 1.2f, 0.2f, 0f, Move.Stand, FaceExpression.Shocked), At(0.3, 1.25f, 0.4f, 0f, Move.Shield, blend: 0.15f), At(1.6, 1.25f, 0.4f, 0f, Move.Stand)),
                Mother(At(-2, -0.75f, 0.2f, 0f, Move.Stand, FaceExpression.Shocked), At(0.35, -0.8f, 0.5f, 0f, Move.Cower, blend: 0.15f)),
                Mila(At(-2, -0.25f, 0.4f, 0f, Move.Stand, FaceExpression.Shocked), At(0.35, -0.3f, 0.7f, 0f, Move.LookUp, blend: 0.15f)),
            ],
            new Key(0, I(0.1f, 1.7f, 4.5f), I(0.5f, 1.5f, -3f), 24), new Key(3, I(0.2f, 1.6f, 3.8f), I(0.55f, 1.5f, -3f), 25))
            with { Captions = [new(0.6, 2.3, "Et cette fois, c’est le Diable en personne.")], Shake = 1.1f },

        In.Cut(4, "La dette", 7, 2,
            [House(), Gate(), Devil(At(-0.6, 0.95f, -2.3f, 180f, Move.Walk, FaceExpression.Smug), At(0.4, 0.8f, -1.6f, 222f, Move.Point))],
            new Key(0, I(0.35f, 1.55f, 0.9f), I(0.8f, 1.65f, -1.7f), 28), new Key(3, I(0.45f, 1.55f, 0.5f), I(0.8f, 1.7f, -1.7f), 29))
            with { Captions = [new(0.1, 2.8, "« Ta famille me doit une âme depuis 200 ans. »")], Shake = 0.3f },

        In.Cut(5, "Le marché", 9, 3,
            [
                House(double.PositiveInfinity, old: true),
                In.Figure("CreditorHat", At(-2, 0.95f, 0f, 270f, Move.Greet, FaceExpression.Happy), At(2.1, 0.95f, 0f, 270f, Move.Point, FaceExpression.Smug)),
                In.Figure("OldBaker", At(-2, -0.45f, 0f, 90f, Move.HoldLoaf, FaceExpression.Nervous)),
            ],
            new Key(0, I(0.25f, 1.6f, 3.9f), I(0.25f, 1.35f, 0f), 26), new Key(4.5, I(0.25f, 1.55f, 3.6f), I(0.25f, 1.37f, 0f), 26))
            with { Supers = [new(0.1, 2.0, "IL Y A 200 ANS")], Captions = [new(0.1, 2.0, "Il avait sauvé notre village de la faim."), new(2.15, 2.3, "Son prix : l’âme du premier qui mangerait le pain.")] },

        In.Cut(6, "La chèvre", 12, 2,
            [
                House(double.PositiveInfinity, old: true),
                In.On(0.15f, 0f, 0.3f, () => new FilmGoat { EatsFrom = 0.1 }, 215f),
                In.Figure("OldBaker", At(-2, -0.45f, -0.9f, 165f, Move.Stand, FaceExpression.Laughing)),
                In.Figure("CreditorHat", At(-2, 0.95f, -0.9f, 200f, Move.Stand, FaceExpression.Shocked), At(1.0, 0.95f, -0.9f, 200f, Move.Stand, FaceExpression.Furious)),
            ],
            new Key(0, I(0.1f, 1.05f, 3.2f), I(0.2f, 1.05f, 0f), 25), new Key(3, I(0.1f, 1.05f, 2.9f), I(0.2f, 1.08f, 0f), 25))
            with { Captions = [new(0.1, 2.8, "Mon ancêtre a donné le pain à une chèvre !")] },

        In.Cut(7, "Je vous prends tous", 14, 1,
            [House(), Gate(), Devil(At(-2, 0.8f, -1.6f, 285f, Move.Stand, FaceExpression.Furious), At(0.05, 0.8f, -1.6f, 285f, Move.ShoutBack, FaceExpression.Furious, 0.1f)), In.All(() => new ImpactLines(0, 0.14))],
            new Key(0, I(0.55f, 1.5f, 0.1f), I(0.8f, 1.75f, -1.6f), 32), new Key(1.5, I(0.6f, 1.5f, -0.2f), I(0.8f, 1.78f, -1.6f), 32))
            with { Captions = [new(0.05, 1.4, "« Cette nuit, je vous prends tous ! »")], Shake = 0.8f },

        In.Cut(8, "Le mur", 15, 2,
            [
                House(), In.On(0f, 0f, 4.75f, () => new LightWall(new Vector2(2.6f, 2.7f), 0.3) { Hits = Crashes }),
                Kai(White, At(-2, 0f, 2.6f, 180f, Move.Stand, FaceExpression.Determined), At(0.1, 0f, 2.6f, 180f, Move.WallHold, FaceExpression.Furious, 0.15f)),
                .. Enumerable.Range(0, 4).Select(i => In.Figure("Collector", At(-1, -0.9f + i * 0.6f, 8.0f + i % 2 * 0.5f, 0f, Move.Stalk), At(0.6 + i * 0.1, -0.6f + i * 0.4f, 6.0f + i % 2 * 0.3f, 0f, Move.ClawRaise), At(1.2 + i * 0.25, -0.6f + i * 0.4f, i % 3 == 0 ? 5.45f : 6.0f, 0f, Move.ClawStrike, blend: 0.1f))),
            ],
            new Key(0, I(0.9f, 1.3f, -1.4f), I(0f, 1.5f, 4.5f), 26), new Key(3, I(0.75f, 1.3f, -0.8f), I(0f, 1.5f, 4.5f), 26))
            with { Captions = [new(0.5, 2.4, "Mon mur de lumière ne tiendra pas longtemps.")], Shake = 1.0f },

        // the page is torn on bar 18, where the song is silent
        In.Cut(9, "Non", 17, 2,
            [
                House(), Gate(),
                Kai(White, At(-2, 0.3f, 0.6f, 0f, Move.LookUp, FaceExpression.Sad), At(0.9, 0.3f, 0.6f, 0f, Move.Stand, FaceExpression.Determined), At(1.4, 0.3f, 0.6f, 0f, Move.TearPage, FaceExpression.Furious, 0.1f)),
                In.On(0.3f, 1.5f, -0.15f, () => new TornPage(1.5), 180f),
            ],
            new Key(0, I(-1.6f, 1.5f, -1.0f), I(0.25f, 1.45f, 0.3f), 26), new Key(3, I(-1.35f, 1.5f, -0.85f), I(0.28f, 1.47f, 0.35f), 27))
            with { Captions = [new(0.1, 1.3, "Il me tend encore un contrat."), new(1.55, 1.4, "« Non. Plus jamais. »")] },

        In.Cut(10, "Du pain", 19, 2,
            [
                House(), In.On(BakeHouse.Table.X, BakeHouse.Table.Y, -0.42f - FilmFigure.KneadDough.Z, () => new Loaf { Dough = true }),
                Mother(At(-2, BakeHouse.Table.X, -0.42f, 0f, Move.Knead, FaceExpression.Determined)),
                Mila(At(-2, -0.88f, -0.25f, 325f, Move.Stand, FaceExpression.Happy)), Kai(White, At(-2, -2.12f, -0.2f, 30f, Move.Stand, FaceExpression.Calm)),
            ],
            new Key(0, I(-1.2f, 1.7f, -4.0f), I(-1.5f, 1.05f, -0.6f), 25), new Key(3, I(-1.4f, 1.65f, -3.7f), I(-1.5f, 1.08f, -0.6f), 25))
            with { Captions = [new(0.1, 2.8, "Je n’ai plus de pouvoir. Mais ma famille fait du pain.")] },

        In.Cut(11, "La greffière", 21, 2,
            [House(), Mila(At(-2, 0.2f, 0.4f, 180f, Move.Write, FaceExpression.Mischievous)), Mother(At(-2, -0.42f, -0.4f, 165f, Move.Stand, FaceExpression.Happy))],
            new Key(0, I(0.4f, 1.25f, 2.5f), I(0.02f, 0.9f, 0.3f), 29), new Key(3, I(0.35f, 1.25f, 2.25f), I(0.04f, 0.9f, 0.3f), 29))
            with { Captions = [new(0.1, 2.8, "Mila écrivait les contrats du Diable. Elle écrit le dernier.")] },

        In.Cut(12, "Voilà ton pain", 23, 1,
            [House(), Kai(White, At(-2, 0.4f, 0.8f, 0f, Move.HoldLoaf, FaceExpression.Determined), At(0.05, 0.4f, 0.8f, 0f, Move.OfferLoaf, FaceExpression.Determined, 0f)), In.All(() => new ImpactLines(0.4, 0.14))],
            new Key(0, I(0.75f, 1.2f, -1.3f), I(0.4f, 1.35f, 0.7f), 27), new Key(1.5, I(0.7f, 1.2f, -1.1f), I(0.4f, 1.38f, 0.7f), 27))
            with { Captions = [new(0.05, 1.4, "« Voilà le pain qu’on te doit ! »")], Shake = 0.5f },

        In.Cut(13, "Il signe", 24, 2,
            [
                House(), Gate(), Devil(At(-2, 1.4f, 0.35f, 240f, Move.Stand, FaceExpression.Smug), At(0.2, 1.4f, 0.35f, 272f, Move.Point)),
                In.On(0.25f, 1.45f, 0.1f, () => new LedgerPage(Contract, -9) { WritesAt = 0.5 }, 180f),
            ],
            new Key(0, I(0.66f, 1.5f, 4.0f), I(0.68f, 1.4f, 0f), 27), new Key(3, I(0.66f, 1.5f, 3.8f), I(0.68f, 1.4f, 0f), 27))
            with { Captions = [new(0.3, 2.5, "« Enfin ! Je signe. »")] },

        In.Cut(14, "Il mord", 26, 1,
            [House(), Gate(), Devil(At(-2, 0.8f, -1.6f, 180f, Move.HoldLoaf, FaceExpression.Happy), At(0.05, 0.8f, -1.6f, 180f, Move.BiteLoaf, FaceExpression.Happy, 0f)), In.All(() => new ImpactLines(0.65, 0.12))],
            new Key(0, I(0.45f, 1.55f, 0.35f), I(0.8f, 1.6f, -1.6f), 32), new Key(1.5, I(0.5f, 1.55f, 0.1f), I(0.8f, 1.65f, -1.6f), 33)),

        In.Cut(15, "Dans la marge", 27, 2,
            [House(), In.On(0.25f, 1.45f, 0.1f, () => new LedgerPage(Contract, -9) { WritesAt = -9, Margin = "Qui mange ce pain\ndoit tout rendre.", MarginAt = 0.0, MarginLettersPerSecond = 30f }, 180f)],
            new Key(0, I(0.25f, 1.35f, 2.3f), I(0.25f, 1.3f, 0f), 30), new Key(1.0, I(0.25f, 1.15f, 1.95f), I(0.25f, 0.98f, 0f), 30), new Key(3, I(0.25f, 1.12f, 1.85f), I(0.25f, 0.95f, 0f), 30))
            with { Captions = [new(0.7, 2.2, "Il n’a pas lu la petite ligne.")] },

        In.Cut(16, "Roulé", 29, 2,
            [
                House(), Gate(-20, 1.2),
                In.All(() => new FilmFigure("CreditorHat") { BurnsAt = 0.9, Beats = [At(-2, 0.8f, -1.6f, 180f, Move.Stand, FaceExpression.Shocked), At(0.1, 0.8f, -1.6f, 180f, Move.Writhe, FaceExpression.Furious, 0.15f)] }),
                In.All(() => new Memories(new Vector3(0.8f, 1.3f, -1.6f), new Vector3(0.1f, 1.6f, 3.6f), 0.9, 1.2)),
            ],
            new Key(0, I(0.3f, 1.4f, 1.7f), I(0.85f, 1.45f, -1.8f), 26), new Key(3, I(0.35f, 1.4f, 2.2f), I(0.85f, 1.45f, -1.8f), 26))
            with { Captions = [new(0.15, 2.3, "« Encore roulé par un boulanger ! »")], Shake = 0.9f },

        In.Cut(17, "Tout revient", 31, 1,
            [
                House(), In.All(() => new Memories(new Vector3(0.6f, 1.6f, -2.6f), new Vector3(0.2f, 1.35f, 0.9f), -0.9, 1.3)),
                In.All(() => new Turning(Person("Kai", White, At(-2, 0.2f, 1.0f, 0f, Move.LookUp, FaceExpression.Surprised)), Person("Kai", 0, At(-2, 0.2f, 1.0f, 0f, Move.LookUp, FaceExpression.Crying)), 0.7)),
            ],
            new Key(0, I(0.35f, 1.6f, -0.7f), I(0.2f, 1.5f, 1.0f), 34), new Key(1.5, I(0.3f, 1.6f, -0.45f), I(0.2f, 1.53f, 1.0f), 34))
            with { Captions = [new(0.05, 1.4, "Mes souvenirs reviennent.")] },

        Dawn.Cut(18, "Maman", 32, 2,
            [
                Dawn.On(0.5f, 0f, -10f, () => new BakeryFront(), 180f),
                Dawn.All(() => Person("Kai", 0, At(-2, 0f, 0f, 278f, Move.Embrace, FaceExpression.Crying))),
                Dawn.Figure("Mother", At(-2, -0.337f, -0.047f, 98f, Move.Embrace, FaceExpression.Happy)),
                Dawn.Figure("Mila", At(-2, 0.7f, -1.3f, 195f, Move.Stand, FaceExpression.Laughing)), Dawn.Figure("Noe", At(-2, -0.95f, -1.3f, 165f, Move.Stand, FaceExpression.Happy)),
                Dawn.Figure("Nora", At(-2, 1.3f, -2.0f, 195f, Move.Stand, FaceExpression.Proud)), Dawn.Figure("Girl", At(-2, -1.6f, -2.2f, 165f, Move.Stand, FaceExpression.Happy)),
            ],
            new Key(0, D(0f, 1.55f, 2.6f), D(-0.15f, 1.3f, 0f), 27), new Key(3, D(0.05f, 1.6f, 3.7f), D(-0.1f, 1.25f, 0f), 26))
            with { Captions = [new(0.1, 1.2, "« Maman. »"), new(1.5, 1.45, "« Bienvenue à la maison. »")] },

        Dawn.Cut(19, "Sa main", 34, 1,
            [Dawn.On(0f, 1.4f, 0f, () => new HeldHands(-9) { Pencil = false }, 180f)],
            new Key(0, D(0f, 1.42f, 0.85f), D(0f, 1.39f, 0f), 30), new Key(1.5, D(0f, 1.42f, 0.75f), D(0f, 1.39f, 0f), 30))
            with { Supers = [new(0.1, 1.4, "FIN")], Captions = [new(0.05, 1.45, "Cette fois, je n’ai pas lâché sa main.")] },
    ];

    /// <summary>One figure until a time, the other from then on: Kai's hair gets its colour back.</summary>
    private sealed partial class Turning : Node3D, IFilmPiece
    {
        private readonly FilmFigure _before, _after;
        private readonly double _at;
        public Func<Vector3, float>? Floor { set => _before.Floor = _after.Floor = value; }
        public Turning(FilmFigure before, FilmFigure after, double at)
        {
            (_before, _after, _at) = (before, after, at);
            AddChild(before);
            AddChild(after);
        }
        public void Show(double t)
        {
            (_before.Visible, _after.Visible) = (t < _at, t >= _at);
            (t < _at ? _before : _after).Show(t);
        }
    }
}
