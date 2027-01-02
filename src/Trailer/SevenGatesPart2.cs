using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// "Sept Portes" (#3150, <c>docs/trailer/sept-portes-2.md</c>), part 2, "On se connaît ?": Echallens at dawn, on part 1's bars.
/// Every shot plays in the meadow in the Talent's bend, north of the town: metres in the stage's own frame (<see cref="W"/>),
/// the castle and the church straight ahead (−Z), x to the right. The bakery and the tower are film sets on the grass.
/// </summary>
public static class SevenGatesPart2
{
    private static readonly Song Beat160 = new("Sept Portes 2", 160.0, 0.0, 51.0, "", "");

    private static readonly Spot Meadow = new(2538345, 1166035);
    private const float Townward = 160f;
    private const double Hour = 6.1;

    private static Spot W(float x, float y, float z) => Meadow.Toward(Townward + 90f, x).Toward(Townward, -z).Up(y);
    private static FilmPiece On(float x, float y, float z, Func<Node3D> make, float turn = 0f) => new(W(x, y, z), Townward + turn, make);

    // ---- the sets ----

    private static readonly Vector2 Shop = new(-8.5f, -9f), Tower = new(11f, -29f), Mark = new(0.5f, -12.5f), Giant = new(1.5f, -41f);
    private const float ShopTurn = 120f, GiantScale = 12f;
    private static readonly Vector2 ShopFront = new(Mathf.Sin(Mathf.DegToRad(ShopTurn)), -Mathf.Cos(Mathf.DegToRad(ShopTurn)));
    private static Vector2 AtShop(float ahead, float along = 0f) => Shop + ShopFront * ahead + new Vector2(-ShopFront.Y, ShopFront.X) * along;

    private static FilmPiece Bakery((double From, double To)? shadow = null, double breaks = double.PositiveInfinity) => On(Shop.X, 0f, Shop.Y, () =>
        shadow is { } s
            ? new Together(new BakeryFront { BreaksAt = breaks }, new GiantShadow(new Vector2(9.5f, 8.2f), s.From, s.To) { Proud = 4.6f })
            : new BakeryFront { BreaksAt = breaks }, ShopTurn);

    private static FilmPiece Castle(double shakes = double.PositiveInfinity) => On(Tower.X, 0f, Tower.Y, () => new CastleTower { ShakesAt = shakes });

    private const float FieldZ = -35f;
    private static FilmPiece Wheat(params WheatField.Flattening[] flat) => On(0f, 0f, 0f, () => new Leaned(new WheatField(new Vector2(50f, 40f), 7)
    {
        Position = new Vector3(0f, 0f, FieldZ), Clear = [new Vector3(Tower.X, Tower.Y - FieldZ, 4f)], FlattenAt = flat,
    }, Vector3.Zero));

    // the wheat under the giant's feet, in the field's own frame
    private static WheatField.Flattening Trodden(double at) => new(at, Giant - new Vector2(0f, FieldZ), new Vector2(7f, 6f));

    /// <summary>The giant's whole length pressed into the wheat.</summary>
    private static WheatField.Flattening Fallen(double at) => new(at, new Vector2(Giant.X, Giant.Y + 11f - FieldZ), new Vector2(5.5f, 12f), 180f, 0.6f);

    private static FilmPiece Glow(float red = 0.22f, float gold = 0.42f) => On(0f, 5f, 0f, () =>
    {
        var lights = new Node3D();
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.2f, 0.14f), LightEnergy = red, RotationDegrees = new Vector3(-24f, 165f, 0f) });
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.84f, 0.66f), LightEnergy = gold, RotationDegrees = new Vector3(-24f, 28f, 0f) });
        return lights;
    });

    private static FilmPiece Gate(double opens, double? cut = null) => On(-14f, 88f, -230f, () => new GateRift(62f, 84f, opens, cut));
    private static FilmPiece Ash(int count, float z = -8f) => On(0f, 0f, z, () => new AshFall(new Vector3(14f, 8f, 14f), count));

    // ---- the cast ----

    private static Beat At(double t, float x, float z, float heading, Move move, FaceExpression? face = null, float blend = 0.25f, float lift = 0f) =>
        new(t, new Vector2(x, z), heading, move, face, blend, lift);

    private static HumanMeshBuilder.GateRole Role(string name) => HumanMeshBuilder.GateCast().First(r => r.Name == name);

    /// <summary>Kai with one white lock (part 1's price) or two.</summary>
    private static FilmFigure Kai(int white, params Beat[] beats) => new(Role("Kai") with { White = white }) { Beats = beats };
    private static FilmFigure Titan(params Beat[] beats) => new(Role("Collector") with { Scale = GiantScale }) { Beats = beats };
    private static FilmPiece Figure(string cast, params Beat[] beats) => On(0f, 0f, 0f, () => new FilmFigure(cast) { Beats = beats });
    private static FilmPiece Alone(Func<Node3D> make) => On(0f, 0f, 0f, make);

    private static IEnumerable<FilmPiece> People(int n, int seed, Func<int, Beat[]> beats) => Enumerable.Range(0, n).Select(i => Alone(() =>
    {
        var one = FilmFigure.Crowd(1, seed + i)[0];
        one.Beats = beats(i);
        return one;
    }));

    private static float Vary(int i, int salt)
    {
        uint h = (uint)(i * 374761393 + salt * 668265263);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xffff) / 32767.5f - 1f;
    }

    // ---- the chain: out of Kai's left hand, twice round the tower, three times round the giant ----

    /// <summary>Kai, the giant and the chain between them, grown from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static FilmPiece Chained(double from, double to, float pace, Func<FilmFigure> kai, Func<FilmFigure> giant) => Alone(() =>
    {
        var (hero, titan) = (kai(), giant());
        var chain = new RedChain(700, 0.16f)
        {
            Grown = t => Mathf.Clamp((float)((t - from) / (to - from)), 0f, 1f),
            Size = m => Mathf.Lerp(1.2f, 6f, Mathf.Clamp((m - 0.5f) / 30f, 0f, 1f)),
        };
        var all = new Together(hero, new Slowed(titan, pace), chain);
        var half = new Basis(Vector3.Up, Mathf.Pi);
        chain.Path = _ =>
        {
            var foot = new Vector3(Tower.X, 0f, Tower.Y);
            foot.Y = all.Floor?.Invoke(foot) ?? 0f;
            var chest = titan.ChestTransform();
            var bound = new Transform3D(chest.Basis * half, chest.Origin - chest.Basis.Y * (0.10f * GiantScale));
            var tower = RedChain.Coil(new Transform3D(half, foot + Vector3.Up * 8f), CastleTower.Radius + 0.55f, 3f, 2f, 41);
            var round = RedChain.Coil(bound, 0.33f * GiantScale, 0.40f * GiantScale, 3f, 61);
            return RedChain.Join(Leg(hero.HandAt(true), tower[0]), tower, Leg(tower[^1], round[0]), round);
        };
        return all;
    });

    // a straight run in steps as short as a coil's: uneven points make the smoothing overshoot
    private static Vector3[] Leg(Vector3 from, Vector3 to)
    {
        int n = Math.Max(2, (int)(from.DistanceTo(to) / 0.9f));
        return [.. Enumerable.Range(0, n + 1).Select(i => from.Lerp(to, i / (float)n))];
    }

    private static Shot Cut(int number, string name, int bar, int bars, IEnumerable<FilmPiece> pieces, params Key[] keys) => new()
    {
        Number = number, Name = name, FromBar = bar, Bars = bars, Song = Beat160, Hour = Hour, Style = "cartoon", Traffic = 0,
        Near = 0.03f, Occasion = "none", Preroll = 0.5, Pieces = [Glow(), .. pieces], Keys = keys,
    };

    private static readonly string[] Offer = ["POUR UNE CHAÎNE,", "TU DOIS SACRIFIER", "LE SOUVENIR", "DE TA MAISON."];

    private static Spot Near(Vector2 at, float y) => W(at.X, y, at.Y);
    // the page and its price, about Kai's mark as in part 1
    private static Spot M(float x, float y, float z) => W(Mark.X + 0.2f + x, y, Mark.Y + 2.5f + z);

    public static readonly IReadOnlyList<Shot> Shots =
    [
        Cut(1, "La boulangerie", 1, 2,
            [
                Bakery((0.3, 2.4)), Wheat(),
                Alone(() => Kai(1, At(-2, AtShop(9.6f, 0.5f).X, AtShop(9.6f, 0.5f).Y, ShopTurn, Move.SwordAfter, FaceExpression.Determined))),
            ],
            new Key(0, Near(AtShop(15.3f, 0.2f), 1.0f), Near(AtShop(3f, 0f), 3.3f), 33), new Key(3, Near(AtShop(14.6f, 0.2f), 0.9f), Near(AtShop(3f, 0f), 3.5f), 33))
            with { Captions = [new(0.1, 2.85, "Ce monstre attaque le village où j’ai grandi.")], Shake = 0.4f },

        Cut(2, "La Porte", 3, 4,
            [
                Gate(0.0), Castle(), Wheat(), Ash(80),
                Alone(() => Kai(1, At(-2, 0.1f, -7f, 0f, Move.LookUp, FaceExpression.Determined))),
            ],
            new Key(0, W(0.9f, 1.3f, -1.5f), W(-1f, 9f, -40f), 27), new Key(6, W(0.6f, 3.4f, 2.2f), W(-0.8f, 10.5f, -40f), 28))
            with
            {
                Supers = [new(0.2, 2.6, "ECHALLENS · 6 H 12")],
                Captions = [new(0.2, 2.9, "Je m’appelle Kai. Des monstres ont enlevé ma sœur Mila."), new(3.2, 2.7, "Pour la retrouver, je dois fermer sept portes.")],
            },

        Cut(3, "Le géant", 7, 4,
            [
                Gate(-20), Castle(), Wheat(Trodden(0.1)),
                Alone(() => new Slowed(Titan(At(-1.0, Giant.X, Giant.Y, 180f, Move.Drop, lift: 60f), At(0.06, Giant.X, Giant.Y, 180f, Move.Land, blend: 0.05f),
                    At(2.3, Giant.X, Giant.Y, 180f, Move.ClawRaise, blend: 0.8f)), 0.6f)),
                On(Giant.X, 0f, Giant.Y + 3f, () => new DustBurst(0.1, 9f)),
                Figure("Collector", At(-2, 4.2f, -15f, 200f, Move.Stalk), At(6, 1.9f, -6.4f, 200f, Move.Stand)),
                Figure("Collector", At(-2, -3.8f, -17f, 165f, Move.Stalk), At(6, -2.1f, -9f, 165f, Move.Stand)),
                .. People(34, 300, i => {
                    float side = i % 2 == 0 ? -1f : 1f, x = side * (1.1f + MathF.Abs(Vary(i, 1)) * 3.4f), z = -5.5f - i * 0.5f;
                    double go = 0.25 + i % 5 * 0.12;
                    return [At(-2, x, z, Vary(i, 3) * 40f, Move.LookUp, FaceExpression.Shocked), At(go, x, z, 180f, Move.Flee, FaceExpression.Terrified),
                            At(go + 4.6, x + side * (1.2f + i % 3), z + 15f, 180f, Move.Stand)];
                }),
            ],
            new Key(0, W(0.2f, 0.9f, 2.6f), W(1.3f, 9.6f, -41f), 31), new Key(6, W(0f, 0.8f, 1.6f), W(1.3f, 10.4f, -41f), 31))
            with { Captions = [new(2.4, 3.4, "Ce géant va emporter tout le village.")], Shake = 0.9f },

        Cut(4, "Maman", 11, 3,
            [
                Castle(), Wheat(Trodden(-9)), Bakery(),
                Alone(() => new Slowed(Titan(At(-4, Giant.X + 1f, Giant.Y - 9f, 190f, Move.Stalk), At(6, Giant.X, Giant.Y - 1f, 190f, Move.Stand)), 0.6f)),
                Alone(() => Kai(1, At(-2, -1.3f, -12.4f, 5f, Move.Stand, FaceExpression.Determined), At(0.55, -1.3f, -12.4f, 338f, Move.ShoutBack, FaceExpression.Terrified, 0.2f))),
                Figure("Mother", At(-1, AtShop(3.4f).X, AtShop(3.4f).Y, 130f, Move.Walk, FaceExpression.Shocked), At(0.8, AtShop(4.8f).X, AtShop(4.8f).Y, 80f, Move.Stand)),
            ],
            new Key(0, W(-4.7f, 1.5f, -2.0f), W(-1.9f, 3.3f, -14f), 31), new Key(4.5, W(-4.5f, 1.55f, -2.5f), W(-1.9f, 3.4f, -14f), 30))
            with { Captions = [new(0.6, 3.7, "« Maman, rentre dans la boulangerie ! »")], Shake = 0.5f },

        Cut(5, "Elle lui sourit", 14, 1,
            [Bakery(), Figure("Mother", At(-2, AtShop(4.8f).X, AtShop(4.8f).Y, ShopTurn, Move.Stand, FaceExpression.Happy))],
            new Key(0, Near(AtShop(5.85f, 0.18f), 1.6f), Near(AtShop(4.8f), 1.5f), 30), new Key(1.5, Near(AtShop(5.72f, 0.18f), 1.6f), Near(AtShop(4.8f), 1.51f), 30)),

        Cut(6, "L’épée ne suffit pas", 15, 4,
            [
                Castle(), Wheat(Trodden(-9), new(-9, new Vector2(-1f, 8f), new Vector2(6.5f, 5f))),
                Alone(() => new Frozen(new Slowed(Titan(At(-4, -1f, -27f, 180f, Move.ClawRaise), At(0.72, -1f, -27f, 172f, Move.ClawStrike, blend: 0.1f), At(2.0, -1f, -27f, 215f, Move.ClawRaise, blend: 0.6f)), 0.75f), 4.5)),
                Alone(() => new Frozen(Kai(1, At(-2, Mark.X, -14.6f, 0f, Move.SwordAfter, FaceExpression.Furious), At(0.15, Mark.X, -14.6f, 0f, Move.SwordStrike, blend: 0.1f),
                    At(1.5, Mark.X, -14.2f, 0f, Move.Hit, FaceExpression.Pain, 0.06f), At(2.2, Mark.X, Mark.Y, 0f, Move.Kneel, FaceExpression.Pain)), 4.5)),
                Alone(() => new Frozen(new FlyingSword(1.5, new Vector3(Mark.X - 0.3f, 1.2f, -14.6f), new Vector3(2.6f, 0f, -8.6f), 4f), 4.5)),
                On(Mark.X, 1.4f, -15.4f, () => new Leaned(new StrikeSlash(0.57) { Radius = 3f }, new Vector3(-68f, 0f, 14f))),
                On(Shop.X, 0f, Shop.Y, () => new Frozen(new Together(new BakeryFront(), new GiantShadow(new Vector2(9.5f, 8.2f), 2.3, 4.3) { Proud = 4.6f }), 4.5), ShopTurn),
                Alone(() => new Frozen(new FilmFigure("Mother") { Beats = [At(-2, AtShop(5.2f, -0.6f).X, AtShop(5.2f, -0.6f).Y, 95f, Move.LookUp, FaceExpression.Terrified)] }, 4.5)),
                Alone(() => new ImpactLines(1.5, 1.6) { Invert = true }),
            ],
            new Key(0, W(4.2f, 0.9f, -3.6f), W(-0.8f, 8.4f, -26f), 22), new Key(2.0, W(4.2f, 0.9f, -3.4f), W(-0.8f, 8.4f, -26f), 22),
            new Key(3.0, W(4.0f, 1.2f, -3.0f), Near(AtShop(4f), 3.0f), 30), new Key(4.5, W(3.4f, 1.2f, -3.2f), Near(AtShop(4f), 3.0f), 27), new Key(6, W(3.4f, 1.2f, -3.2f), Near(AtShop(4f), 3.0f), 27))
            with { Captions = [new(0.7, 1.9, "Mon épée ne suffit pas !")], Shake = 0.6f },

        Cut(7, "Le Registre", 19, 3,
            [
                Castle(), Wheat(Trodden(-9)), Gate(-20),
                Alone(() => new Frozen(Titan(At(-9, Giant.X, -26f, 185f, Move.ClawRaise, blend: 0f)), 0)),
                Alone(() => Kai(1, At(-2, Mark.X, Mark.Y, 0f, Move.KneelLookUp, FaceExpression.Surprised))),
                On(Mark.X + 0.32f, 1.95f, Mark.Y - 1.4f, () => new LedgerPage(Offer, 0.2) { WritesAt = 1.4 }, 180f),
            ],
            new Key(0, M(-0.9f, 1.5f, -0.2f), M(0.1f, 1.72f, -3.9f), 26), new Key(2, M(-0.75f, 1.6f, -0.7f), M(0.1f, 1.8f, -3.9f), 27),
            new Key(4.5, M(-0.35f, 1.85f, -1.75f), M(0.1f, 1.9f, -3.9f), 28))
            with { Captions = [new(0.05, 2.35, "Le Diable me propose un nouveau pouvoir.")] },

        Cut(8, "J’accepte", 22, 1,
            [Alone(() => Kai(1, At(-2, Mark.X, Mark.Y, 0f, Move.KneelLookUp, FaceExpression.Sad), At(0.55, Mark.X, Mark.Y, 0f, Move.KneelLookUp, FaceExpression.Determined)))],
            new Key(0, M(0.1f, 1.42f, -3.75f), M(-0.2f, 1.12f, -2.5f), 38), new Key(1.5, M(0.0f, 1.42f, -3.55f), M(-0.2f, 1.14f, -2.5f), 38))
            with { Captions = [new(0.55, 0.95, "J’accepte.")] },

        Cut(9, "La chaîne", 23, 1,
            [
                Ash(120, -12f), Alone(() => new ImpactLines(0, 0.14)),
                Alone(() =>
                {
                    var hero = Kai(2, At(-2, Mark.X, Mark.Y, 0f, Move.Stand, FaceExpression.Determined), At(0.15, Mark.X, Mark.Y, 0f, Move.ChainThrow, FaceExpression.Furious, 0.1f));
                    var chain = new RedChain(300, 0.16f) { Grown = t => Mathf.Clamp((float)(t - 0.42) / 0.8f, 0f, 1f), Size = m => 1f + m * 0.22f };
                    chain.Path = _ =>
                    {
                        var hand = hero.HandAt(true);
                        return RedChain.Join([hand, hand + new Vector3(-0.35f, 0.2f, -0.45f), hand + new Vector3(-0.85f, 0.5f, -0.9f), hand + new Vector3(-1.6f, 1.1f, -1.4f), hand + new Vector3(-2.7f, 2.3f, -2.1f), hand + new Vector3(-4.2f, 4.2f, -3f)]);
                    };
                    return new Together(hero, chain);
                }),
            ],
            new Key(0, W(Mark.X + 1.5f, 0.8f, Mark.Y - 2.7f), W(Mark.X - 0.25f, 1.45f, Mark.Y), 32), new Key(1.5, W(Mark.X + 1.35f, 0.7f, Mark.Y - 2.6f), W(Mark.X - 0.3f, 1.5f, Mark.Y), 31))
            with { Shake = 0.9f },

        Cut(10, "Elle ne lâchera jamais", 24, 3,
            [
                Gate(-20), Castle(0.5), Wheat(Trodden(-9)),
                Chained(0.0, 0.5, 0.7f,
                    () => Kai(2, At(-2, -0.6f, -9f, 28f, Move.ChainThrow, FaceExpression.Furious), At(1.4, -0.6f, -9f, 28f, Move.ChainPull, FaceExpression.Furious)),
                    () => Titan(At(-9, Giant.X, Giant.Y, 185f, Move.ClawRaise, blend: 0f), At(0.35, Giant.X, Giant.Y, 185f, Move.Bound, blend: 0.12f))),
                Alone(() => new ImpactLines(0.5, 0.6)),
            ],
            new Key(0, W(1.5f, 1.1f, -1.8f), W(1.6f, 10.2f, -42f), 22), new Key(0.7, W(1.5f, 1.1f, -1.5f), W(1.6f, 10.2f, -42f), 22), new Key(4.5, W(1.6f, 1.4f, -0.8f), W(1.7f, 10.2f, -42f), 22))
            with { Captions = [new(0.75, 3.4, "Cette chaîne ne lâchera jamais !")], Shake = 0.9f },

        Cut(11, "Il tombe", 27, 2,
            [
                Gate(-20), Castle(-0.5), Wheat(Trodden(-9), Fallen(1.45)),
                Chained(-9, -8, 0.8f,
                    () => Kai(2, At(-3, 2.9f, -7f, 20f, Move.ChainPull, FaceExpression.Furious)),
                    () => Titan(At(-9, Giant.X, Giant.Y, 180f, Move.Bound, blend: 0f), At(-1.0, Giant.X, Giant.Y, 180f, Move.Topple, blend: 0.2f))),
                On(Giant.X, 0f, -29f, () => new DustBurst(1.5, 8f)), On(Giant.X, 0f, -19f, () => new DustBurst(1.52, 5f)), Ash(160),
            ],
            new Key(0, W(5f, 1.3f, 2.2f), W(5f, 10f, -40f), 24), new Key(1.4, W(5f, 1.4f, 2.6f), W(4.6f, 6.5f, -36f), 24), new Key(3, W(5.1f, 1.7f, 3.2f), W(4.4f, 4.4f, -32f), 24))
            with { Shake = 1.3f },

        Cut(12, "Mon fils", 29, 2,
            [
                Bakery(), Castle(), Wheat(Trodden(-9), Fallen(-9)), Ash(110, -6f),
                Alone(() => Kai(2, At(-2, 0f, -6f, 300f, Move.Stand, FaceExpression.Calm), At(1.05, 0f, -6f, 278f, Move.Hugged, FaceExpression.Surprised))),
                Figure("Mother", At(-1.2, -5.6f, -6.8f, 98f, Move.Run, FaceExpression.Crying), At(0.9, -0.337f, -6.047f, 98f, Move.Hug, FaceExpression.Crying)),
            ],
            new Key(0, W(-0.5f, 1.35f, -1.0f), W(-0.7f, 1.2f, -6f), 27), new Key(1.2, W(-0.5f, 1.4f, -1.8f), W(-0.3f, 1.25f, -6f), 27), new Key(3, W(-1.1f, 1.5f, -3.4f), W(-0.15f, 1.38f, -6f), 28))
            with { Captions = [new(0.6, 2.3, "« Kai, mon fils ! »")] },

        Cut(13, "On se connaît ?", 31, 2,
            [
                Castle(), Wheat(Trodden(-9), Fallen(-9)), Ash(90, -6f),
                Alone(() => Kai(2, At(-2, 0f, -6f, 278f, Move.Stand, FaceExpression.Neutral), At(0.9, 0f, -6f, 278f, Move.StepBack, FaceExpression.Neutral))),
                Figure("Mother", At(-2, -0.85f, -5.88f, 98f, Move.Stand, FaceExpression.Shocked)),
                Figure("Noe", At(-2, 2.5f, -7.6f, 300f, Move.Write, FaceExpression.Sad)),
            ],
            new Key(0, W(-1.75f, 1.62f, -5.15f), W(0.1f, 1.45f, -6.15f), 30), new Key(3, W(-1.6f, 1.6f, -5.2f), W(0.1f, 1.47f, -6.15f), 27))
            with { Captions = [new(1.0, 1.95, "« Pardon, madame. On se connaît ? »")] },

        Cut(14, "Dans la marge", 33, 2,
            [Wheat(), On(0f, 1.5f, -6f, () => new LedgerPage(Offer, -9) { WritesAt = -9, Margin = "N’écoute pas\nle Diable !", MarginAt = 0.1 }, 180f)],
            new Key(0, W(0.02f, 1.3f, -3.6f), W(0f, 1.3f, -6f), 30), new Key(3, W(0f, 1.3f, -3.9f), W(0f, 1.3f, -6f), 30))
            with { Captions = [new(0.9, 2.05, "Qui écrit dans le contrat du Diable ?")] },
    ];
}
