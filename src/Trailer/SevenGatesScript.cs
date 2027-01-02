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
/// "Sept Portes" (#3121, <c>docs/trailer/sept-portes.md</c>), part 1, "Prends-le": Geneva at dusk, a vertical film of
/// 34 bars at 160 BPM. Every shot plays on the paved quay north of the Rotonde du Mont-Blanc: metres in the stage's
/// own frame (<see cref="W"/>), x to the right along the quay, z away from the lake, the Jet d'Eau straight ahead (−Z).
/// </summary>
public static class SevenGatesScript
{
    /// <summary>The temporary beat, made by the storyboard's page; the real song keeps its bars.</summary>
    private static readonly Song Beat160 = new("Sept Portes temp", 160.0, 0.0, 51.0, "", "");

    private static readonly Spot Quay = new(2500707.7, 1118461.2);
    private const float Lakeward = 137.3f;   // the Jet d'Eau's bearing from there, 440 m off
    private const float Lake = 372f;
    private const double Hour = 18.4;   // violet dusk under the fixed sun

    private static Spot W(float x, float y, float z) => Quay.Toward(Lakeward + 90f, x).Toward(Lakeward, -z).Up(y);
    private static Spot OverLake(float x, float alt, float z) => W(x, 0f, z) with { H = Lake + alt, Agl = false };

    private static FilmPiece On(float x, float y, float z, Func<Node3D> make, float turn = 0f) => new(W(x, y, z), Lakeward + turn, make);

    // ---- the cast, their beats in the stage's metres ----

    private static FilmPiece Figure(string cast, params Beat[] beats) => On(0, 0, 0, () => new FilmFigure(cast) { Beats = beats });

    /// <summary>Kai before he pays: no white in his hair yet.</summary>
    private static FilmPiece KaiBefore(params Beat[] beats) =>
        On(0, 0, 0, () => new FilmFigure(HumanMeshBuilder.GateCast().First() with { White = 0 }) { Beats = beats });

    private static Beat At(double t, float x, float z, float heading, Move move, FaceExpression? face = null, float blend = 0.25f, float lift = 0f) =>
        new(t, new Vector2(x, z), heading, move, face, blend, lift);

    /// <summary>A Collector falling out of the Gate, on its feet at <paramref name="lands"/>, then stalking inland.</summary>
    private static FilmPiece Falling(double lands, float x, float z, float heading, float walks) => Figure("Collector",
        At(lands - 1.1, x, z, heading, Move.Drop, lift: 45f), At(lands, x, z, heading, Move.Land, blend: 0.05f),
        At(lands + 1.6, x, z, heading, Move.Stalk, blend: 0.4f), At(lands + 7.6, x + walks * 0.15f, z + walks, heading, Move.Stand));

    private static IEnumerable<FilmPiece> People(int n, int seed, Func<int, Beat[]> beats) => Enumerable.Range(0, n).Select(i =>
        On(0, 0, 0, () =>
        {
            var one = FilmFigure.Crowd(1, seed + i)[0];
            one.Beats = beats(i);
            return one;
        }));

    /// <summary>A number in −1..1 for person <paramref name="i"/>.</summary>
    private static float Vary(int i, int salt)
    {
        uint h = (uint)(i * 374761393 + salt * 668265263);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xffff) / 32767.5f - 1f;
    }

    // ---- the sky ----

    private static FilmPiece Gate(double opens, double? cut = null) =>
        new(OverLake(-18f, 178f, -330f), Lakeward, () => new GateRift(100f, 135f, opens, cut));

    private static FilmPiece Jet(double? cut = null) => new(OverLake(0f, 0f, -439f), Lakeward, () => new JetDeau(cut));

    /// <summary>The Gate's red light from over the lake, and a paler one from behind the camera so faces read.</summary>
    private static FilmPiece Glow(float red = 0.32f, float pale = 0.4f) => On(0, 5f, 0, () =>
    {
        var lights = new Node3D();
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.16f, 0.12f), LightEnergy = red, RotationDegrees = new Vector3(-24f, 165f, 0f) });
        lights.AddChild(new DirectionalLight3D { SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, LightColor = new Color(1f, 0.86f, 0.8f), LightEnergy = pale, RotationDegrees = new Vector3(-28f, 25f, 0f) });
        return lights;
    });

    private static FilmPiece Ash(int count, float z = -4f) => On(0, 0, z, () => new AshFall(new Vector3(14f, 8f, 14f), count));

    private static Shot Cut(int number, string name, int bar, int bars, IEnumerable<FilmPiece> pieces, params Key[] keys) => new()
    {
        Number = number, Name = name, FromBar = bar, Bars = bars, Song = Beat160, Hour = Hour, Style = "cartoon", Traffic = 0,
        Near = 0.03f, Occasion = "none", Preroll = 0.5, Pieces = [Glow(), .. pieces], Keys = keys,
    };

    private static readonly string[] Offer = ["POUR UNE ÉPÉE,", "TU DOIS SACRIFIER", "TON SOUVENIR", "DU VISAGE DE MILA."];

    public static readonly IReadOnlyList<Shot> Shots =
    [
        Cut(1, "Le bras", 1, 2,
            [
                Gate(0.35), Jet(),
                On(-0.02f, 1.52f, 7.35f, () => new Leaned(new InkedArm { ClenchAt = 2.2 }, new Vector3(62f, 0f, -24f))),
            ],
            new Key(0, W(0f, 1.62f, 8f), W(-0.6f, 4.6f, -6f), 26), new Key(3, W(0.02f, 1.6f, 8.12f), W(-0.6f, 4.9f, -6f), 25))
            with { Captions = [new(0.1, 2.85, "J’écris le nom de ma sœur pour ne pas l’oublier.")], Shake = 0.35f },

        Cut(2, "La Porte", 3, 4,
            [
                Gate(-8), Jet(), .. People(48, 40, i => {
                    // rows of six, each at its own spot: a crowd, and nobody inside anybody
                    float x = (i % 6 - 2.5f) * 1.6f + Vary(i, 1) * 0.5f, z = 3f - i / 6 * 1.6f + Vary(i, 2) * 0.45f, heading = Vary(i, 3) * 14f;
                    return [At(-2, x, z, heading, i % 3 == 0 ? Move.LookUp : Move.Stand, FaceExpression.Surprised),
                            At(0.375 * (i * 5 % 8), x, z, heading, i % 3 == 0 ? Move.LookUp : Move.PhoneUp)];
                }),
            ],
            new Key(0, W(0.6f, 1.5f, 8.5f), W(-1f, 5.2f, -10f), 24), new Key(6, W(-0.4f, 4.6f, 9.5f), W(-1f, 8f, -10f), 24))
            with
            {
                Supers = [new(0.2, 2.6, "GENÈVE · 20 H 54")],
                Captions = [new(0.2, 2.9, "Il y a 200 ans, mon village a trompé le Diable."), new(3.2, 2.7, "Ce soir, il revient se faire payer.")],
            },

        Cut(3, "Les Huissiers", 7, 4,
            [
                Gate(-20), Jet(), Falling(0.75, -1.5f, -6.5f, 176f, 6f), Falling(1.5, 1.9f, -9f, 186f, 6f), Falling(3.0, 0.2f, -2.8f, 180f, 2.4f),
                .. People(33, 80, i => {
                    // three to a row, off the middle: the lens and the landing monsters stay clear
                    int row = i / 3;
                    float side = (i % 3) switch { 0 => -1f, 1 => 1f, _ => row % 2 == 0 ? -1f : 1f };
                    float x = side * ((i % 3 == 2 ? 2.7f : 1.1f) + MathF.Abs(Vary(i, 1)) * 0.9f), z = 1.7f - row * 0.62f + Vary(i, 2) * 0.2f;
                    double go = 0.3 + row * 0.15;
                    return [At(-2, x, z, Vary(i, 3) * 20f, Move.PhoneUp, FaceExpression.Shocked), At(go, x, z, 180f, Move.Flee, FaceExpression.Terrified),
                            At(go + 4.6, x + side * (1.6f + i % 3), z + 19f, 180f, Move.Stand)];
                }),
            ],
            new Key(0, W(0.3f, 0.9f, 8.2f), W(0f, 3.4f, -6f), 26), new Key(6, W(0.1f, 0.75f, 6.6f), W(0f, 2.7f, -6f), 28))
            with { Captions = [new(2.6, 3.3, "Ses monstres enlèvent les gens.")], Shake = 0.7f },

        Cut(4, "Kai", 11, 3,
            [
                Gate(-20), KaiBefore(At(-2, -36f, 0f, 90f, Move.Run, FaceExpression.Determined), At(6, 9f, -1.4f, 90f, Move.Run)),
                .. People(54, 120, i => {
                    float z = Vary(i, 1) * 4.4f, x = -42f + i * 1.1f;
                    z = z < 0 ? z - 3.4f : MathF.Max(z, 1.2f);   // clear of Kai and of the camera's own path
                    return [At(-2, x + 8f, z, 270f, Move.Flee, FaceExpression.Terrified), At(6, x - 24f, z, 270f, Move.Run)];
                }),
            ],
            new Key(0, W(-20.2f, 1.25f, -0.9f), W(-27f, 1.35f, -0.2f), 40), new Key(4.5, W(4.6f, 1.2f, -2.2f), W(-1.6f, 1.35f, -1.1f), 46))
            with { Captions = [new(0.6, 3.8, "Il y a deux ans, ils ont pris ma sœur Mila…")], Shake = 0.9f },

        Cut(5, "Lâchée", 14, 1, [], new Key(0, Pt.Set(-0.03f, 0.02f, 1.95f), Pt.Set(-0.03f, 0f, 0f), 24), new Key(1.5, Pt.Set(-0.03f, 0f, 1.8f), Pt.Set(-0.03f, 0f, 0f), 24))
            with { Set = () => new SlippingHands(0.45), SetAt = Quay, Captions = [new(0.1, 1.4, "…parce que j’ai lâché sa main.")] },

        Cut(6, "À genoux", 15, 4,
            [
                Gate(-20), Jet(),
                On(0, 0, 0, () => new Frozen(new FilmFigure("Collector") { Beats = [
                    At(-2, 0.9f, -8.4f, 180f, Move.Stalk), At(1.1, 0.75f, -5.2f, 180f, Move.ClawStrike, blend: 0.2f),
                    At(2.3, 0.75f, -5.2f, 180f, Move.Tilt), At(3.0, 0.65f, -4.6f, 180f, Move.ClawRaise, blend: 0.5f)] }, 4.5)),
                On(0, 0, 0, () => new Frozen(new FilmFigure(HumanMeshBuilder.GateCast().First() with { White = 0 }) { Beats = [
                    At(-2, -0.2f, -2.9f, 180f, Move.Shield, FaceExpression.Determined), At(1.5, -0.2f, -2.7f, 180f, Move.Hit, FaceExpression.Pain, 0.06f),
                    At(2.2, -0.2f, -2.5f, 180f, Move.Kneel, FaceExpression.Pain)] }, 4.5)),
                On(0, 0, 0, () => new Frozen(new FilmFigure("Noe") { Beats = [At(-2, 0.62f, -1.55f, 200f, Move.Cower, FaceExpression.Terrified)] }, 4.5)),
                // the blow knocks Kai's phone out of his pocket: shot 12 gives it back
                On(0, 0, 0, () => new Frozen(new Dropped(new PhonePhoto { Scale = Vector3.One * 1.5f }, 1.6,
                    new Vector3(-0.05f, 1.0f, -2.5f), new Vector3(-0.28f, 0.09f, -1.85f), new Vector3(-52f, 12f, 8f)), 4.5)),
                On(0, 0, -4, () => new Frozen(new AshFall(new Vector3(10f, 6f, 10f), 90), 4.5)),
                On(0, 0, 0, () => new ImpactLines(1.5, 1.6) { Invert = true }),
            ],
            new Key(0, W(-0.1f, 0.95f, 2.4f), W(0.2f, 1.7f, -5f), 26), new Key(4.5, W(0f, 0.65f, 1.7f), W(0.25f, 1.8f, -5f), 26),
            new Key(6, W(0f, 0.65f, 1.7f), W(0.25f, 1.8f, -5f), 26))
            with { Shake = 0.5f },

        Cut(7, "Le Registre", 19, 3,
            [
                Gate(-20), Jet(), Figure("Collector", At(-9, 0.65f, -5.9f, 180f, Move.ClawRaise, blend: 0f)),
                KaiBefore(At(-2, -0.2f, -2.5f, 0f, Move.KneelLookUp, FaceExpression.Surprised)),
                On(0.12f, 1.95f, -3.9f, () => new LedgerPage(Offer, 0.2) { WritesAt = 1.4 }, 180f),
            ],
            new Key(0, W(-0.9f, 1.5f, -0.2f), W(0.1f, 1.72f, -3.9f), 26), new Key(2, W(-0.75f, 1.6f, -0.7f), W(0.1f, 1.8f, -3.9f), 27),
            new Key(4.5, W(-0.35f, 1.85f, -1.75f), W(0.1f, 1.9f, -3.9f), 28)),

        Cut(8, "Prends-le", 22, 1, [KaiBefore(At(-2, -0.2f, -2.5f, 0f, Move.KneelLookUp, FaceExpression.Sad), At(0.55, -0.2f, -2.5f, 0f, Move.KneelLookUp, FaceExpression.Determined))],
            new Key(0, W(0.1f, 1.42f, -3.75f), W(-0.2f, 1.12f, -2.5f), 38), new Key(1.5, W(0.0f, 1.42f, -3.55f), W(-0.2f, 1.14f, -2.5f), 38))
            with { Captions = [new(0.55, 0.95, "J’accepte.")] },

        Cut(9, "La lame", 23, 1,
            [
                Figure("Kai", At(-2, -0.2f, -2.5f, 0f, Move.KneelLookUp, FaceExpression.Determined), At(0.1, -0.2f, -2.5f, 0f, Move.SwordRise, FaceExpression.Determined)),
                On(0, 0, 0, () => new ImpactLines(0, 0.14)), Ash(120),
            ],
            new Key(0, W(0.7f, 0.5f, -5.1f), W(-0.2f, 1.2f, -2.5f), 28), new Key(1.5, W(0.5f, 0.4f, -5.0f), W(-0.2f, 1.45f, -2.5f), 26))
            with { Shake = 0.8f },

        Cut(10, "Je ne lâche rien", 24, 3,
            [
                Gate(-20, 0.62), Jet(0.6),
                Figure("Kai", At(-2, -0.2f, -2.5f, 0f, Move.SwordAfter, FaceExpression.Determined), At(0, -0.2f, -2.5f, 0f, Move.SwordStrike), At(1.2, -0.2f, -3.1f, 0f, Move.SwordAfter)),
                Figure("Collector", At(-9, 0.75f, -5.6f, 180f, Move.ClawRaise, blend: 0f), At(0.5, 0.75f, -5.6f, 180f, Move.Severed), At(1.2, 0.75f, -5.6f, 180f, Move.Burn)),
                Figure("Collector", At(-9, -2.3f, -8f, 172f, Move.Tilt, blend: 0f), At(0.53, -2.3f, -8f, 172f, Move.Severed), At(1.4, -2.3f, -8f, 172f, Move.Burn)),
                Figure("Collector", At(-9, 2.7f, -9f, 188f, Move.ClawRaise, blend: 0f), At(0.56, 2.7f, -9f, 188f, Move.Severed), At(1.6, 2.7f, -9f, 188f, Move.Burn)),
                On(-0.2f, 1.3f, -3.4f, () => new Leaned(new StrikeSlash(0.42) { Radius = 3.4f }, new Vector3(-68f, 0f, 14f))),
                new(OverLake(0f, 70f, -300f), Lakeward, () => new Leaned(new StrikeSlash(0.5) { Radius = 170f }, new Vector3(0f, 0f, 32f))),
                On(0, 0, 0, () => new ImpactLines(0.7, 0.8)),
            ],
            new Key(0, W(-1.3f, 1.05f, 1.6f), W(0f, 2.9f, -7f), 26), new Key(0.6, W(-1.3f, 1.05f, 1.9f), W(0f, 3.2f, -7f), 24),
            new Key(4.5, W(-1.2f, 1.5f, 3.8f), W(0f, 3.8f, -7f), 24))
            with { Captions = [new(0.75, 3.2, "Cette fois, je ne lâche pas !")], Shake = 0.9f },

        Cut(11, "Le papier brûle", 27, 2,
            [
                Gate(-20, -1.2), Jet(-3.8),
                Figure("Kai", At(-3, -0.2f, -3.1f, 0f, Move.SwordAfter, FaceExpression.Determined)),
                Figure("Collector", At(-9, 0.4f, -5.6f, 180f, Move.ClawRaise, blend: 0f), At(-3.2, 0.4f, -5.6f, 180f, Move.Severed), At(-2.6, 0.4f, -5.6f, 180f, Move.Burn)),
                Figure("Collector", At(-9, -2.3f, -8f, 172f, Move.Tilt, blend: 0f), At(-3.1, -2.3f, -8f, 172f, Move.Severed), At(-2.4, -2.3f, -8f, 172f, Move.Burn)),
                On(0.4f, 1.5f, -5.6f, () => new BurningShards(0.4)), On(-2.3f, 1.5f, -8f, () => new BurningShards(0.75)), Ash(260),
            ],
            new Key(0, W(2.3f, 0.7f, -1.4f), W(-0.7f, 1.7f, -5.2f), 26), new Key(3, W(2.0f, 0.8f, -0.8f), W(-0.7f, 2f, -5.2f), 26)),

        Cut(12, "Le téléphone", 29, 3,
            [
                Jet(-60), Ash(160),
                Figure("Kai", At(-2, -0.55f, -3f, 60f, Move.Stand, FaceExpression.Calm)),
                Figure("Noe", At(-2, 1.9f, -3.2f, 285f, Move.Walk, FaceExpression.Neutral), At(1.4, 0.5f, -3.35f, 290f, Move.HoldOut, FaceExpression.Sad, 0.4f)),
            ],
            new Key(0, W(0.1f, 1.25f, 1.7f), W(0f, 1.15f, -3.2f), 27), new Key(4.5, W(0.05f, 1.25f, 1.0f), W(0f, 1.2f, -3.2f), 27))
            with { Captions = [new(1.3, 3.1, "« Monsieur, vous avez perdu votre téléphone ! »")] },

        Cut(13, "Mila", 32, 2, [Ash(120, 6f), On(0f, 1.35f, 6f, () => new Leaned(new PhonePhoto(), new Vector3(-6f, 4f, -5f)))],
            new Key(0, W(0.01f, 1.338f, 6.32f), W(0f, 1.328f, 6f), 30), new Key(3, W(0f, 1.333f, 6.28f), W(0f, 1.328f, 6f), 30))
            with { Captions = [new(0.7, 2.2, "C’est qui, cette fille ?")] },

        Cut(14, "L’encre", 34, 1,
            [Jet(-60), On(-0.02f, 1.52f, 7.35f, () => new Leaned(new InkedArm { WritesAt = -0.6, LettersPerSecond = 9 }, new Vector3(62f, 0f, -24f)))],
            new Key(0, W(0f, 1.62f, 7.95f), W(-0.6f, 4.6f, -6f), 28), new Key(1.5, W(0f, 1.62f, 8f), W(-0.6f, 4.6f, -6f), 26)),
    ];
}
