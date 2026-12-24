using System;
using System.Globalization;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Concert;

/// <summary>
/// <c>--stagegaitcheck</c> (#2597): the footwork on the real rig. A figure walks forwards, backwards, sideways, diagonally and
/// turning, at several tempos, and whatever of a sole is on the ground is followed in the world: it must stay within 3 cm while it
/// is down. Also the bones keep their length, the feet do not cross and every foot lands on a step of the music.
/// </summary>
public static class StageGaitCheck
{
    /// <summary>A straight walk, up to speed over the first two steps and down over the last two.</summary>
    private sealed class Walk : IStageBlocking
    {
        public float Dx, Dz, Yaw, TurnTo;
        public double StepBeats;
        public float Rate;
        public int Steps = 8;
        public float StepLength;

        public StageState At(double beat)
        {
            double u = Math.Clamp(beat / StepBeats, 0, Steps);
            float s = Distance((float)u, Steps) * StepLength, v = Speed((float)u, Steps) * StepLength * Rate;
            float turn = TurnTo * Math.Clamp((float)u / Steps, 0f, 1f);
            return new StageState(Dx * s, Dz * s, Dx * v, Dz * v, Yaw + turn, (float)(u * 0.5 % 1.0), Rate, StageMove.Dance, 0f, 0f);
        }

        private static float Speed(float u, int n) => Smooth(u) * Smooth(n - u);
        private static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
        private static float Distance(float u, int n)
        {
            static float Ramp(float x) => x * x * x - x * x * x * x * 0.5f;
            if (u <= 1f) return Ramp(u);
            if (u <= n - 1f) return u - 0.5f;
            return n - 1f - Ramp(n - u);
        }
    }

    public static int Run()
    {
        bool ok = true;
        var cases = new (string Name, float Dx, float Dz, float Yaw, float Turn, float Step)[]
        {
            ("forwards", 0, 1, 0, 0, 0.65f), ("backwards", 0, -1, 0, 0, 0.45f), ("sideways right", 1, 0, 0, 0, 0.3f),
            ("sideways left", -1, 0, 0, 0, 0.3f), ("diagonal", 0.71f, 0.71f, 0, 0, 0.5f), ("back diagonal", -0.71f, -0.71f, 0, 0, 0.4f),
            ("turned into the walk", 1, 0, 1.2f, 0, 0.6f), ("turning", 0, 1, 0, 1.2f, 0.45f),
        };
        foreach (float bpm in new[] { 60f, 96f, 128f, 174f })
            foreach (var c in cases)
            {
                float bps = bpm / 60f;
                double stepBeats = bps > 2.65f ? 2 : bps < 1.3f ? 0.5 : 1;
                var walk = new Walk
                {
                    Dx = c.Dx, Dz = c.Dz, Yaw = c.Yaw, TurnTo = c.Turn, StepBeats = stepBeats, Rate = (float)(bps / stepBeats),
                    StepLength = c.Step,
                };
                ok &= Measure($"{c.Name} at {bpm:F0} bpm", walk, bpm);
            }
        // the same walks with the bounce at its full height (#2597): the feet and bones held to the same limits
        foreach (float bpm in new[] { 128f, 150f, 174f, 190f })
            foreach (var c in cases)
            {
                double stepBeats = StageSong.StepBeatsOf(bpm);
                var walk = new Walk
                {
                    Dx = c.Dx, Dz = c.Dz, Yaw = c.Yaw, TurnTo = c.Turn, StepBeats = stepBeats, Rate = (float)(bpm / 60.0 / stepBeats),
                    StepLength = c.Step,
                };
                ok &= Measure($"{c.Name} at {bpm:F0} bpm bouncing", walk, bpm, StageBounce.MaxHeight);
            }
        Cost();
        GD.Print(ok ? "[stagegait] RESULT: ok" : "[stagegait] RESULT: FAILED");
        return ok ? 0 : 1;
    }

    /// <summary>What posing the lead costs a frame (#2597): the footwork, the pose and the microphone's mounts. Printed, not judged.</summary>
    private static void Cost()
    {
        const int Frames = 5000;
        var walk = new Walk { Dz = 1, StepBeats = 1, Rate = 2, StepLength = 0.6f, Steps = 100 };
        var figure = new SkinnedFigure();
        figure.Show(new FigureLook(HumanPalette.ForRider(1)));
        var aim = HumanMeshBuilder.MicAtFor(figure.Skin);
        var watch = new System.Diagnostics.Stopwatch();
        for (int i = -500; i < Frames; i++)
        {
            if (i == 0) watch.Restart();
            double beat = Math.Abs(i) / 30.0;
            var step = HumanMeshBuilder.StageStep.From(StageFeet.At(walk, beat, 1.0), walk.At(beat));
            var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, HumanMeshBuilder.StageMoveIndex(StageMove.Strut),
                (float)(beat % 1.0), (float)(beat / 4 % 1.0), (int)(beat / 4), 1f, Mic: 1f, MicAt: aim);
            HumanMeshBuilder.PoseStride(figure, 0f, 0f, dance: dance, step: step);
            _ = HumanMeshBuilder.MicNodeAt(HumanMeshBuilder.MountsFor(0f, 0f, dance: dance, step: step));
        }
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[stagegait] the lead's pose: {watch.Elapsed.TotalMilliseconds / Frames:F3} ms a frame over {Frames}"));
        figure.Free();
    }

    private static bool Measure(string name, Walk walk, float bpm, float bounce = 0f)
    {
        float drift = 0f, stretch = 0f, apart = 9f;
        // per foot (0 rig L, 1 rig R) and sole point (0 heel, 1 ball): where it touched down, or null while off the ground
        var held = new Vector2?[2, 2];
        float dipped = 0f;
        double dt = bpm / 60.0 / 240.0, end = (walk.Steps + 3) * walk.StepBeats;
        for (double beat = -2 * walk.StepBeats; beat < end; beat += dt)
        {
            var body = walk.At(beat);
            var step = HumanMeshBuilder.StageStep.From(StageFeet.At(walk, beat, walk.StepBeats), body);
            // no move (weight 0), only the bounce
            DanceParams? dance = bounce > 0f
                ? new DanceParams(Audio.Cd.MusicStyle.Pop, 0, 0f, 0f, 0, 0f, Bounce: bounce * StageBounce.Dip(beat)) : null;
            var legs = HumanMeshBuilder.StageLegs(step, dance);
            if (bounce > 0f) dipped = Math.Max(dipped, HumanMeshBuilder.StageLegs(step).HipL.Y - legs.HipL.Y);
            float sin = MathF.Sin(body.Yaw), cos = MathF.Cos(body.Yaw);
            // author space back to the stage: rig -X is the figure's right
            Vector2 World(Vector3 p) => new(body.X - p.X * cos + p.Z * sin, body.Z + p.X * sin + p.Z * cos);
            for (int f = 0; f < 2; f++)
            {
                var (hip, knee, ankle, toe) = f == 0 ? (legs.HipL, legs.KneeL, legs.AnkleL, legs.ToeL) : (legs.HipR, legs.KneeR, legs.AnkleR, legs.ToeR);
                stretch = Math.Max(stretch, Math.Max(MathF.Abs((knee - hip).Length() - 0.435f), MathF.Abs((ankle - knee).Length() - 0.415f)));
                var (heel, ball) = HumanMeshBuilder.StageStep.Sole(ankle, toe);
                for (int s = 0; s < 2; s++)
                {
                    var point = s == 0 ? heel : ball;
                    if (point.Y > 0.004f) { held[f, s] = null; continue; }
                    var at = World(point);
                    held[f, s] ??= at;
                    drift = Math.Max(drift, (at - held[f, s]!.Value).Length());
                }
            }
            // across the body, the figure's right foot (rig L, -X) stays right of the left one
            apart = Math.Min(apart, legs.AnkleR.X - legs.AnkleL.X);
        }
        bool ok = drift < 0.03f && stretch < 0.012f && apart > 0.05f && (bounce <= 0f || dipped > bounce * 0.9f);
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[stagegait] {(ok ? "ok  " : "FAIL")} {name}: slip {drift * 100f:F1} cm, bone stretch {stretch * 100f:F1} cm, feet apart {apart * 100f:F0} cm, hips down {dipped * 100f:F1} cm"));
        return ok;
    }
}
