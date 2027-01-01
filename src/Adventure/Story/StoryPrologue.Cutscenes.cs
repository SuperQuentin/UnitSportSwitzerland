using System.Collections.Generic;
using UnitSport.Cinema;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Adventure.Story;

/// <summary>The prologue's cutscenes (#2659), staged from the approved script.</summary>
public static partial class StoryPrologue
{
    private const string Me = StoryCutscene.You;

    /// <summary>The middle of the train at the platform, on the track, and the way it leaves (down the valley, to Brig).</summary>
    private static readonly AreaTarget Track = new("Betten Talstation, the train", 2649116.4, 1135741.0, 1);
    private const float TrackHeading = 247.3f;
    /// <summary>From the edge (<see cref="View"/>): the bend of the ice, on both sides of the two who look at it.</summary>
    private static readonly Pt ViewDown = Pt.Set(300, -480, -2990);
    /// <summary>The glacier in the photo's middle, and Konkordiaplatz, where it is made.</summary>
    private static readonly Spot Aletsch = new(2648549, 1143455, 60), Konkordia = new(2647500, 1150300, 150);

    public static readonly StoryCutscene[] Cutscenes =
    [
        // ---- P1 --------------------------------------------------------------------------------------------------------
        new("p1-arrival", CutStage.Place(Platform, TrackHeading + 90),
        [
            new CutShot
            {
                Seconds = 6, FadeIn = 1, Card = "Betten Talstation", CardSub = "826 m",
                Acts = [CutAct.Hide(0, "cabin")],
                Keys = [new Key(0, Pt.Set(9, 1.1f, 1.2f), Pt.Set(-6, 1.7f, 2.6f), 30), new Key(6, Pt.Set(8, 1.2f, 1), Pt.Set(-6, 1.8f, 2.4f), 30)],
            },
            new CutShot
            {
                Seconds = 7,   // from across the track: the train goes, and there is the mountain
                Keys = [new Key(0, Pt.Set(9, 1.8f, 13), Pt.Set(0, 3, 0), 28), new Key(3, Pt.Set(9, 1.8f, 13), Pt.Set(0, 3, 0), 28), new Key(7, Pt.Set(9, 1.8f, 13), Pt.Set(-2, 14, -30), 26)],
                Smooth = 0.4f,
                Acts = [CutAct.Walk(0.3, "train", -150, 4.3f, 14)],
            },
            new CutShot
            {
                Seconds = 5,
                // over the shoulder from below, up between the two houses: the head stays over the subtitle, the forest and the ridge behind it
                Keys = [new Key(0, Pt.Set(2.55f, 0.95f, 1.6f), Pt.Set(-14, 9.4f, -56), 32), new Key(4, Pt.Set(2.55f, 0.95f, 1.6f), Pt.Set(-14, 26, -56), 32)],
                Smooth = 0.3f,
                Lines = [new CutLine(Me, "Up there?") { At = 2.2 }],
            },
            new CutShot
            {
                Seconds = 4, FadeOut = 1,
                Keys = [new Key(0, Pt.Set(6, 1.7f, -1), Pt.Set(-24, 25, -46), 45), new Key(4, Pt.Set(6, 1.7f, -1), Pt.Set(-19, 11, -29), 45)],
                // down the way-up cable, 4 m right of the map's line (840.7 m at its foot, a metre up for every two along), 40 m out to 18
                Acts = [CutAct.Show(0, "cabin"), CutAct.Walk(0, "cabin", -13.8f, -29.2f, 5.4f) with { Up = 18.2f }],
            },
        ])
        { Marks = [new CutMark("train", -22, 4.3f, -90), new CutMark("cabin", -21.0f, -50.0f, -19) { Up = 29.2f }, new CutMark(Me, 2.2f, 0, -20), new CutMark("friend1", 0.6f, 0.6f, -10)] },

        new("p1-terrace", CutStage.Of("anna"),
        [
            new CutShot
            {
                Seconds = 5, FadeIn = 0.4,
                Keys = [new Key(0, Pt.Set(1.0f, 0.4f, -2.6f), Pt.Set(0, 0.15f, -0.9f), 50), new Key(5, Pt.Set(0.8f, 0.35f, -2.3f), Pt.Set(0, 0.15f, -0.9f), 50)],
            },
            new CutShot
            {
                Seconds = 6,
                Keys = [new Key(0, Pt.Set(0.9f, 1.7f, 4.6f), Pt.Set(0.9f, 1.3f, -10), 32), new Key(6, Pt.Set(0.9f, 1.75f, 5.2f), Pt.Set(0.9f, 1.3f, -10), 32)],
                Lines = [new CutLine("anna", "You can come back. Sit down, next time.") { Wait = 0.8 }],
            },
            new CutShot
            {
                Seconds = 13, FadeOut = 1.2, Card = "What the Ice Gives Back", CardTitle = true,
                Keys = [new Key(0, Pt.Set(1, 2, 7), Pt.Set(0, 1.5f, -4), 28), new Key(3, Pt.Set(1, 8, 12), Pt.Set(0, 9, -12), 28), new Key(13, Pt.Set(2, 48, 34), Pt.Set(0, 46, -80), 28)],
                Smooth = 0.6f,
                Acts = [CutAct.Startle(0.4, "anna")],
            },
        ])
        { Marks = [new CutMark(Me, 2.1f, 0.1f), new CutMark("friend1", 3.2f, 0.4f)] },

        // ---- P2 --------------------------------------------------------------------------------------------------------
        // they have just walked out to the edge and seen it; first nobody says anything
        new("p2-down", CutStage.Place(View, 330),
        [
            new CutShot
            {
                Seconds = 8, FadeIn = 0.4,
                Keys = [new Key(0, Pt.Set(0.8f, 2.4f, 5), ViewDown, 30), new Key(8, Pt.Set(0.8f, 2.4f, 4.5f), ViewDown, 30)],
                Lines = [new CutLine("sepp", "There. That's the Aletsch.") { At = 4 }],
            },
            new CutShot
            {
                Seconds = 9,
                Keys = [new Key(0, Pt.Set(0.8f, 3.5f, 8), ViewDown, 24), new Key(9, Pt.Set(0.8f, 8, 13), ViewDown, 24)],
                Lines = [new CutLine("sepp", "You don't have to say anything.") { At = 5 }],
            },
            new CutShot
            {
                Seconds = 6, FadeIn = 0.6, FadeOut = 0.8, Card = "Further down",
                // 130 m under the edge: over the ground there, not over the stage's
                Keys = [new Key(0, new Spot(2648941, 1140542, 3), new Spot(2648932, 1140553, 0.8f), 34), new Key(6, new Spot(2648941, 1140542, 3.6f), new Spot(2648929, 1140559, 0.8f), 34)],
                Acts =
                [
                    CutAct.Put(0, "sepp", 71, -295, 0), CutAct.Put(0, Me, 72.2f, -292, 0), CutAct.Put(0, "friend1", 70, -290, 0),
                    CutAct.Walk(0.05, "sepp", 71, -305), CutAct.Walk(0.05, Me, 72.2f, -302), CutAct.Walk(0.05, "friend1", 70, -300),
                ],
            },
        ])
        {
            Marks = [new CutMark("sepp", 0, 0), new CutMark(Me, 1.4f, 0.4f), new CutMark("friend1", 2.6f, 0.9f)],
            EndsAt = WayDown, EndsHeading = 344,
        },

        new("p2-tin", CutStage.Place(Glint, 15),
        [
            new CutShot
            {
                Seconds = 5, FadeIn = 0.5,
                Keys = [new Key(0, Pt.Set(0.4f, 1.8f, 2.9f), Pt.Set(0, 0.05f, 0), 32), new Key(5, Pt.Set(0.18f, 0.72f, 0.95f), Pt.Set(0, 0.05f, 0), 40)],
            },
            new CutShot
            {
                Seconds = 5.5,
                Keys = [new Key(0, Pt.Set(0.7f, 0.9f, -3.6f), Pt.Set(-0.25f, 1.77f, 1.5f), 40)],   // he stands 1.9 m above the tin
                Shake = 0.2f,
                Lines = [new CutLine("sepp", "Leave it. It'll be somebody's lunch. They throw everything in.") { At = 0.4 }],
                Acts = [CutAct.Put(0, "sepp", -0.9f, 3.6f, 180), CutAct.Put(0, Me, 0.1f, 0.75f, 0), CutAct.Pose(0.3, Me, CutPose.Reach)],
            },
            new CutShot
            {
                Seconds = 7,   // the lid: A.I. · 1957. Only the wind
                Keys = [new Key(0, Pt.Set(0.06f, 0.62f, 0.28f), Pt.Set(0, 0.05f, 0), 50), new Key(7, Pt.Set(0.03f, 0.42f, 0.2f), Pt.Set(0, 0.05f, 0), 50)],
                Acts = [CutAct.Put(0, Me, 0.1f, 1.3f, 0), CutAct.Pose(0, Me, CutPose.Stand)],
            },
            new CutShot
            {
                Seconds = 6,
                Keys = [new Key(0, Pt.On(Me, 0.55f, 1.6f, 0.9f), Pt.On("sepp", 0, 1.45f), 45)],
                Lines = [new CutLine(Me, "A.I. Nineteen fifty-seven.") { At = 1.2 }],
                Acts = [CutAct.Face(0, Me, "sepp"), CutAct.Face(0, "sepp", Me), CutAct.Pose(0, Me, CutPose.Read)],
            },
            new CutShot
            {
                Seconds = 9,
                Keys = [new Key(0, Pt.On("sepp", 0.3f, 1.6f, -1.5f), Pt.On("sepp", 0, 1.58f), 60), new Key(9, Pt.On("sepp", 0.22f, 1.6f, -1.15f), Pt.On("sepp", 0, 1.58f), 60)],
                Lines = [new CutLine("sepp", "Hm.") { At = 5 }],
            },
            new CutShot
            {
                FadeOut = 0.8,
                Keys = [new Key(0, Pt.Set(9, 14, 15), Pt.Set(-2, 0, 1), 30), new Key(12, Pt.Set(15, 40, 34), Pt.Set(-2, 0, -4), 28)],
                Smooth = 0.3f,
                Lines = [new CutLine("sepp", "We're going up.") { Wait = 1.2 }, new CutLine(Me, "But the stakes..."), new CutLine("sepp", "The stakes can wait. We're going up.")],
            },
        ])
        {
            Marks = [new CutMark("tin", 0, 0), new CutMark(Me, 2.4f, 8, -15), new CutMark("sepp", -4.2f, 3, 40), new CutMark("friend1", 3, 3.4f, -40)],
            EndsAt = LastRock, EndsHeading = 20,
        },

        // ---- P3 --------------------------------------------------------------------------------------------------------
        new("p3-print", CutStage.Of("filmlab"),
        [
            new CutShot
            {
                Seconds = 5, FadeIn = 0.6, Card = "Brig", CardSub = "Two hours later",
                Keys = [new Key(0, Pt.Set(3.4f, 1.5f, -7.5f), Pt.Set(0.8f, 1.4f, 0), 32)],
                Acts = [CutAct.Hide(0, "filmlab"), CutAct.Hide(0, "pigeon")],
            },
            new CutShot
            {
                Seconds = 4,
                Keys = [new Key(0, Pt.Set(-1.9f, 0.6f, -3.8f), Pt.Set(0.8f, 0.85f, 0), 35)],
                Lines = [new CutLine("filmlab", "Ha!") { At = 2 }],
                Acts = [CutAct.Show(0, "pigeon"), CutAct.Walk(0, "pigeon", 1.7f, -0.9f, 0.6f)],
            },
            new CutShot
            {
                Seconds = 7,
                Keys = [new Key(0, Pt.On(Me, 0.5f, 1.6f, 0.9f), Pt.On("filmlab", 0, 1.35f), 40)],
                Shake = 0.2f,
                Lines = [new CutLine("filmlab", "Number one.") { At = 3.6 }],
                Acts = [CutAct.Hide(0, "pigeon"), CutAct.Show(0, "filmlab"), CutAct.Face(0, Me, "filmlab"), CutAct.Face(0, "filmlab", Me), CutAct.Pose(0, "filmlab", CutPose.Read), CutAct.Pose(3.4, "filmlab", CutPose.Show)],
            },
            new CutShot { Seconds = 8, FadeIn = 0.5, Picture = "bettmerhorn-1957", Keys = [new Key(0, Pt.Set(2, 1.5f, -3), Pt.Set(0, 1.3f, 0), 40)] },
            new CutShot
            {
                FadeOut = 0.6,
                Keys = [new Key(0, Pt.Set(0.9f, 1.7f, -3.4f), Pt.Set(0.7f, 1.35f, 0), 42), new Key(20, Pt.Set(0.9f, 1.65f, -2.8f), Pt.Set(0.7f, 1.35f, 0), 42)],
                Lines =
                [
                    new CutLine("filmlab", "The Bettmerhorn. I sold that postcard for thirty years. But you're not my postcard, are you. No."),
                    new CutLine(Me, "What's wrong with it?"),
                    new CutLine("filmlab", "Nothing. Go and stand there. Take the same one. Then you tell me."),
                    new CutLine("filmlab", "The others are still in the bath. There's an aeroplane on one, look at you, on the ice, on skis."),
                ],
                Acts = [CutAct.Pose(0, "filmlab", CutPose.Read)],
            },
        ])
        { Marks = [new CutMark("pigeon", -0.8f, -1, 90), new CutMark("filmlab", 0, 0), new CutMark(Me, 1.5f, -0.9f, -20), new CutMark("friend1", 2.8f, -0.5f, -40)] },

        new("p3-heli", CutStage.Of("sepp"),
        [
            new CutShot
            {
                Seconds = 6, FadeIn = 0.4,
                // still, on the middle of its circle (20 degrees left, 190 m below): wherever the shared clock has the helicopter, it is in the picture
                Keys = [new Key(0, Pt.Set(1.7f, 3.9f, 4.65f), Pt.Set(-1.72f, -0.55f, -4.75f), 32)],
            },
            new CutShot
            {
                Seconds = 7,
                Keys = [new Key(0, Pt.On("ruppen-heli", -11, 2.2f, 6), Pt.On("ruppen-heli", 0, 1.6f, 2), 40), new Key(7, Pt.On("ruppen-heli", -8, 2, 5), Pt.On("ruppen-heli", 0, 1.7f, 2.6f), 40)],
                Lines = [new CutLine(Me, "Is he looking for something?") { At = 2.5 }],
            },
            new CutShot
            {
                Seconds = 13,
                Keys = [new Key(0, Pt.On("sepp", -0.9f, 1.62f, -1.5f), Pt.On("sepp", 0, 1.55f), 55), new Key(13, Pt.On("sepp", -0.7f, 1.62f, -1.1f), Pt.On("sepp", 0, 1.56f), 55)],
                Lines = [new CutLine("sepp", "Nobody here talks about the Imboden plane.") { At = 3 }, new CutLine("sepp", "Not to strangers.") { Wait = 1.4 }],
            },
            new CutShot
            {
                Seconds = 7, FadeOut = 0.6,
                Keys = [new Key(0, Pt.Set(2.4f, 1.9f, -4.4f), Pt.On("sepp", 0, 1.3f), 46)],
                Smooth = 0.3f,
                Lines = [new CutLine("sepp", "Careful on the way down.") { At = 3.6 }],
                Acts = [CutAct.Walk(0.3, "sepp", -0.8f, 3.4f, 1.2f)],
            },
        ])
        { Marks = [new CutMark("sepp", 0, 0), new CutMark(Me, 1.7f, 0.2f), new CutMark("friend1", 2.8f, 0.8f)] },

        new("p3-bench", CutStage.Of("anna"),
        [
            new CutShot
            {
                Seconds = 6, FadeIn = 0.8,
                Keys = [new Key(0, Pt.Set(3.2f, 1.4f, -4.6f), Pt.Set(0, 0.9f, 0), 35), new Key(6, Pt.Set(2.8f, 1.4f, -4.2f), Pt.Set(0, 1.1f, 0), 35)],
                Acts = [CutAct.Startle(3, "anna")],
            },
            new CutShot
            {
                Seconds = 9,
                Keys = [new Key(0, Pt.Set(1.0f, 1.25f, -2.0f), Pt.Set(0, 1.15f, 0), 50), new Key(9, Pt.Set(0.75f, 1.22f, -1.6f), Pt.Set(0, 1.15f, 0), 50)],
            },
            new CutShot
            {
                Seconds = 8, FadeOut = 1.2, Card = "End of the prologue", CardSub = "The story continues in a later version.", CardTitle = true,
                Keys = [new Key(0, Pt.Set(0, 1.6f, -1.5f), Pt.Set(0, 30, -40), 30), new Key(8, Pt.Set(0, 1.6f, -1.5f), Pt.Set(0, 34, -40), 30)],
            },
        ]),

        // ---- the walk-away ending: four stages, black between them ------------------------------------------------------------
        new("p3-forgotten", CutStage.Of("corinne"),
        [
            new CutShot
            {
                Seconds = 6, FadeOut = 0.8,
                Keys = [new Key(0, Pt.On(Me, 0.55f, 1.6f, 0.9f), Pt.On("corinne", 0, 1.4f), 42)],
                Lines = [new CutLine("corinne", "Thank you. This copy is yours.") { At = 1.6 }],
                Acts = [CutAct.Pose(1.2, "corinne", CutPose.Show)],
            },
        ])
        { Marks = [new CutMark("corinne", 0, 0), new CutMark(Me, 0.3f, -1.7f, 180), new CutMark("friend1", 1.6f, -1.9f, 195)] },

        new("p3-paper", CutStage.Place(new AreaTarget("the Bettmerhorn, the photo's stand", 2649326, 1140566, 1), 341),
        [
            new CutShot
            {
                FadeIn = 1.5, FadeOut = 1, Card = "Six months later",
                Keys = [new Key(0, Pt.Set(0, 1.7f, 0), Aletsch, 28), new Key(24, Pt.Set(0, 2.1f, -0.6f), Aletsch, 32)],
                Lines =
                [
                    new CutLine("", "Bettmeralp. A tin found on the Aletsch glacier has not been claimed.") { Wait = 3 },
                    new CutLine("", "According to the police, it held a notebook and a film, neither of them legible. It will be kept for the period required by law."),
                    new CutLine("", "The water main in the lower village will be off on Tuesday.") { Wait = 0.8 },
                ],
            },
        ]),

        new("p3-empty", CutStage.Of("bench"),
        [
            new CutShot
            {
                Seconds = 12, FadeIn = 0.8, FadeOut = 1,
                Keys = [new Key(0, Pt.Set(2.6f, 1.1f, -4.6f), Pt.Set(0, 0.45f, -0.4f), 35), new Key(12, Pt.Set(1.9f, 0.9f, -3.6f), Pt.Set(0, 0.4f, -0.5f), 35)],
            },
        ]),

        new("p3-credits", CutStage.Place(new AreaTarget("the Aletsch glacier", 2648549, 1143455, 1), 10),
            Credits(("What the Ice Gives Back", null), ("The village's people are invented.", "The glacier is not."),
                ("Between 1957 and 2023 it lost 4.5 cubic kilometres of ice.", "GLAMOS, Swiss Glacier Volume Change 2025"),
                ("Landscape", "swisstopo"), ("Made by the people of UnitSportSwitzerland", null), ("Somebody else may still ask.", null))),
    ];

    /// <summary>One slow flight up the ice towards Konkordia, never arriving, a card for each stretch of it.</summary>
    private static CutShot[] Credits(params (string Title, string? Sub)[] cards)
    {
        const double each = 11;
        const float metres = 95;   // a stretch
        var shots = new List<CutShot>();
        var from = new Spot(2648560, 1143300, 45);
        for (int i = 0; i < cards.Length; i++)
            shots.Add(new CutShot
            {
                Seconds = each, FadeIn = i == 0 ? 1.5 : 0, FadeOut = i == cards.Length - 1 ? 2.5 : 0,
                Card = cards[i].Title, CardSub = cards[i].Sub, CardTitle = true,
                Keys = [new Key(0, from.TowardTrue(10, i * metres), Konkordia, 28), new Key(each, from.TowardTrue(10, (i + 1) * metres), Konkordia, 28)],
            });
        return shots.ToArray();
    }
}
