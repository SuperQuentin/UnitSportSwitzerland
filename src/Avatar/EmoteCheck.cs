using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--emotecheck</c> (#404): the emote wheel's catalog holds together (a name per emote, every
/// one on a page, every <c>DanceId</c> it can send distinct), and every emote builds a figure at
/// every point of two bars, standing and walking, and flowing into the next one, with no vertex
/// off at infinity or out of a 1.3 m reach of the feet. Each emote must move the figure and be a
/// pose of its own, so a wiring slip (two entries on one move, an emote drawing nothing) shows.
/// Headless, no scene.
/// </summary>
public static class EmoteCheck
{
    public static int Run()
    {
        int failed = 0;
        void Fail(string why)
        {
            failed++;
            GD.Print($"[emotecheck] FAIL {why}");
        }

        int count = HumanMeshBuilder.EmoteCount;
        // every emote has one slot on the wheel (#2501: the layout is its own, the catalog is append only)
        var placed = new int[count];
        for (int page = 0; page < HumanMeshBuilder.EmotePages.Length; page++)
        {
            if (HumanMeshBuilder.EmoteSlots(page) > HumanMeshBuilder.EmotesPerPage) Fail($"page {page} has more than {HumanMeshBuilder.EmotesPerPage} slots");
            for (int slot = 0; slot < HumanMeshBuilder.EmoteSlots(page); slot++)
                if (HumanMeshBuilder.EmoteAt(page, slot) is var at && (uint)at < (uint)count) placed[at]++;
                else Fail($"page {page} slot {slot} holds {at}, not an emote");
        }
        for (int i = 0; i < count; i++)
            if (placed[i] != 1) Fail($"emote {i} {HumanMeshBuilder.EmoteName(i)} is on {placed[i]} wheel slots, not one");
        if (HumanMeshBuilder.EmoteIndex("Sing") != 39) Fail("Sing is no longer emote 39: the table is append only, a DanceId on the wire");
        if (HumanMeshBuilder.EmotePageOf(HumanMeshBuilder.EmoteIndex("Sing")) != 0) Fail("Sing is not on the wheel's first page");
        var names = new HashSet<string>();
        for (int i = 0; i < count; i++)
            if (!names.Add(HumanMeshBuilder.EmoteName(i))) Fail($"emote {i}: no name, or a name used twice");

        var palette = HumanPalette.ForRider(2);
        var rest = Vertices(HumanMeshBuilder.BuildStride(palette, 0f, 0f));
        var signatures = new List<(int Emote, float[] Sig)>();
        int built = 0;
        for (int i = 0; i < count; i++)
        {
            int move = HumanMeshBuilder.EmoteMoves + i;
            int next = HumanMeshBuilder.EmoteMoves + (i + 1) % count;
            float moved = 0f;
            var sig = new float[8];
            for (int f = 0; f < 32; f++)
            {
                float bars = f / 16f;
                var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, move, (bars * 4f) % 1f, bars % 1f, (int)bars, 1f);
                foreach (float speed in new[] { 0f, 1.4f })
                {
                    var v = Vertices(HumanMeshBuilder.BuildStride(palette, speed, bars % 1f, dance: dance));
                    built++;
                    if (Problem(v) is { } why) Fail($"{HumanMeshBuilder.EmoteName(i)} at bar {bars:F2}, speed {speed}: {why}");
                    if (speed == 0f && v.Length == rest.Length)
                    {
                        moved = Mathf.Max(moved, Distance(v, rest));
                        if (f % 4 == 1) sig[f / 4] = Sum(v);
                    }
                }
                // half way through the crossfade into the next emote
                var flow = dance with { Move = next, PrevMove = move, MoveBlend = 0.5f };
                built++;
                if (Problem(Vertices(HumanMeshBuilder.BuildStride(palette, 0f, 0f, dance: flow))) is { } fwhy)
                    Fail($"{HumanMeshBuilder.EmoteName(i)} flowing into the next: {fwhy}");
            }
            if (moved < 0.05f) Fail($"{HumanMeshBuilder.EmoteName(i)} hardly moves the figure ({moved:F3} m)");
            foreach (var (other, osig) in signatures)
            {
                float d = 0f;
                for (int k = 0; k < sig.Length; k++) d += Mathf.Abs(sig[k] - osig[k]);
                if (d < 1e-3f) Fail($"{HumanMeshBuilder.EmoteName(i)} is drawn exactly like {HumanMeshBuilder.EmoteName(other)}");
            }
            signatures.Add((i, sig));
        }

        // #2342: with the phone's camera or a selfie up, an emote that fits keeps the phone's hand where it is and out of the face, and moves the rest;
        // with no weight the arms are the phone's, with no phone the emote's
        int fitting = 0;
        foreach (var arm in new[] { ItemArmPose.PhoneRaised, ItemArmPose.PhoneSelfie, ItemArmPose.PhoneSelfieFar })
        {
            var still = HumanMeshBuilder.MountsFor(0f, 0f, arm, 2f);
            for (int i = 0; i < count; i++)
            {
                if (!HumanMeshBuilder.EmoteFitsPhone(i)) continue;
                fitting++;
                float drift = 0f, face = float.MaxValue, free = 0f;
                for (int f = 0; f < 32; f++)
                {
                    float bars = f / 16f;
                    var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, HumanMeshBuilder.EmoteMoves + i, (bars * 4f) % 1f, bars % 1f, (int)bars, 1f, FreeHand: true);
                    var m = HumanMeshBuilder.MountsFor(0f, 0f, arm, 2f, dance);
                    drift = Mathf.Max(drift, m.HandL.DistanceTo(still.HandL));
                    face = Mathf.Min(face, m.HandL.DistanceTo(m.Head));
                    free = Mathf.Max(free, m.HandR.DistanceTo(still.HandR));
                    if (Problem(Vertices(HumanMeshBuilder.BuildStride(palette, 0f, 0f, arm: arm, armBlend: 2f, dance: dance))) is { } why) Fail($"{HumanMeshBuilder.EmoteName(i)} with {arm} at bar {bars:F2}: {why}");
                    if (HumanMeshBuilder.MountsFor(0f, 0f, arm, 2f, dance with { Weight = 0.0011f }).HandR.DistanceTo(still.HandR) > 0.01f) Fail($"{HumanMeshBuilder.EmoteName(i)} with {arm}: the free hand jumps as the emote starts");
                }
                if (CmdArgs.Has("--emotephone")) GD.Print($"[emotecheck] {arm} {HumanMeshBuilder.EmoteName(i)}: phone hand off by {drift:F3} m, {face:F2} m from the head, free hand moves {free:F2} m");
                if (drift > 0.12f) Fail($"{HumanMeshBuilder.EmoteName(i)} pulls the phone's hand {drift:F2} m off with {arm}");
                if (face < 0.2f) Fail($"{HumanMeshBuilder.EmoteName(i)} brings the head {face:F2} m to the phone's hand with {arm}");
                if (free < 0.05f) Fail($"{HumanMeshBuilder.EmoteName(i)} with {arm}: the free hand stays on the phone");
            }
        }
        GD.Print($"[emotecheck] {fitting / 3} of {count} emotes can be played with the phone's camera up");

        // #2501: every table move has a tempo range, and every style has a move that fits (at x0.5, x1 or x2) at every tempo 60..200
        foreach (string name in HumanMeshBuilder.MovesWithoutTempo()) Fail($"{name} has no tempo range (DanceTempo)");
        foreach (var style in System.Enum.GetValues<Audio.Cd.MusicStyle>())
        {
            if (style == Audio.Cd.MusicStyle.RatDance) continue;
            int fewest = int.MaxValue, fewestAtOne = int.MaxValue;
            for (int bpm = 60; bpm <= 200; bpm++)
            {
                int fit = 0, one = 0;
                foreach (var r in HumanMeshBuilder.MoveTempo(style))
                {
                    if (DanceTempo.Fits(bpm, r)) fit++;
                    if (DanceTempo.FitsAtOne(bpm, r)) one++;
                }
                fewest = Mathf.Min(fewest, fit);
                fewestAtOne = Mathf.Min(fewestAtOne, one);
                if (fit == 0) Fail($"{style}: no move fits {bpm} bpm");
            }
            GD.Print($"[emotecheck] {style}: at every tempo 60..200 at least {fewest} moves fit, {fewestAtOne} at x1");
        }

        // #728: every style's moves and both halves of a break set, standing and walking, and the
        // floor moves flowing in and out: no vertex lost, none through the floor (a floor move may
        // reach further out: the windmill's legs sweep round the shoulders)
        foreach (var style in System.Enum.GetValues<Audio.Cd.MusicStyle>())
        {
            int moves = HumanMeshBuilder.MoveCount(style);
            var all = new List<int>();
            for (int m = 0; m < moves; m++) all.Add(m);
            if (style == Audio.Cd.MusicStyle.HipHop)
                all.AddRange(new[] { HumanMeshBuilder.BreakDown, HumanMeshBuilder.BreakPowerWindmill, HumanMeshBuilder.BreakPowerHeadspin });
            for (int k = 0; k < all.Count; k++)
            {
                int move = all[k];
                bool floor = move >= HumanMeshBuilder.BreakMoves;
                int prev = move == HumanMeshBuilder.BreakDown ? 0 : floor ? HumanMeshBuilder.BreakDown : all[(k + all.Count - 1) % all.Count];
                float torso = float.MaxValue, head = float.MaxValue, hands = float.MaxValue;
                for (int f = 0; f < 32; f++)
                {
                    float bars = f / 16f;
                    var dance = new DanceParams(style, move, (bars * 4f) % 1f, bars % 1f, (int)bars, 1f,
                        f < 2 ? prev : -1, f < 2 ? 0.5f : 1f);
                    var clearance = HumanMeshBuilder.Clearance(dance);
                    torso = Mathf.Min(torso, clearance.Torso);
                    head = Mathf.Min(head, clearance.Head);
                    hands = Mathf.Min(hands, clearance.Hands);
                    foreach (float speed in new[] { 0f, 1.4f })
                    {
                        built++;
                        if (Problem(Vertices(HumanMeshBuilder.BuildStride(palette, speed, bars % 1f, dance: dance)), floor ? 1.9f : 1.3f) is { } why)
                            Fail($"{style} {HumanMeshBuilder.MoveName(style, move)} at bar {bars:F2}, speed {speed}: {why}");
                    }
                    // #728: the music layer at its extremes — a loud peak on the kick with the melody
                    // at its top and a long note — still keeps every joint in reach and off the floor
                    built++;
                    var peak = dance with { Level = 1f, Kick = 1f, Section = 2, Bpm = 150f, Rise = 1f, Hold = 1f };
                    var peakClearance = HumanMeshBuilder.Clearance(peak);
                    torso = Mathf.Min(torso, peakClearance.Torso);
                    head = Mathf.Min(head, peakClearance.Head);
                    hands = Mathf.Min(hands, peakClearance.Hands);
                    if (Problem(Vertices(HumanMeshBuilder.BuildStride(palette, 0f, 0f, dance: peak)), floor ? 1.9f : 1.3f) is { } pwhy)
                        Fail($"{style} {HumanMeshBuilder.MoveName(style, move)} with the music layer at bar {bars:F2}: {pwhy}");
                }
                // #728: hands must not pass through the torso, the head or each other. Floor moves are
                // excluded: a six-step and a headspin put the hands on the floor beside the body.
                if (!floor && (torso < 0.21f || head < 0.14f || hands < 0.085f))
                    Fail($"{style} {HumanMeshBuilder.MoveName(style, move)}: clearance torso {torso:F2} (>= 0.21), "
                        + $"head {head:F2} (>= 0.14), hands {hands:F2} (>= 0.085)");
            }
        }

        // #907: every aura pose over its whole progress, standing and walking, and flowing from the
        // waiting stance: no vertex lost, none through the floor; each moves the figure and no two match
        var auraPoses = new List<int>();
        foreach (var s in System.Enum.GetValues<Combat.AuraStance>())
            if (s is not Combat.AuraStance.None and < Combat.AuraStance.MoveBase) auraPoses.Add((int)s);
        foreach (var m in Combat.AuraRules.Moves) auraPoses.Add(Combat.AuraRules.PoseOf(m));
        var auraSigs = new List<(int Pose, float[] Sig)>();
        foreach (int pose in auraPoses)
        {
            int move = HumanMeshBuilder.AuraMoves + pose;
            float moved = 0f;
            var sig = new float[8];
            for (int f = 0; f < 32; f++)
            {
                float r = f / 32f;
                var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, move, (r * 8f) % 1f, r, 0, 1f,
                    f < 2 ? HumanMeshBuilder.AuraMoves + (int)Combat.AuraStance.Waiting : -1, f < 2 ? 0.5f : 1f);
                foreach (float speed in new[] { 0f, 1.4f })
                {
                    var v = Vertices(HumanMeshBuilder.BuildStride(palette, speed, r, dance: dance));
                    built++;
                    if (Problem(v) is { } why) Fail($"aura pose {pose} at {r:F2}, speed {speed}: {why}");
                    if (speed == 0f && v.Length == rest.Length)
                    {
                        moved = Mathf.Max(moved, Distance(v, rest));
                        if (f % 4 == 1) sig[f / 4] = Sum(v);
                    }
                }
            }
            if (moved < 0.05f) Fail($"aura pose {pose} hardly moves the figure ({moved:F3} m)");
            foreach (var (other, osig) in auraSigs)
            {
                float d = 0f;
                for (int k = 0; k < sig.Length; k++) d += Mathf.Abs(sig[k] - osig[k]);
                if (d < 1e-3f) Fail($"aura pose {pose} is drawn exactly like {other}");
            }
            auraSigs.Add((pose, sig));
        }

        GD.Print(failed == 0
            ? $"[emotecheck] RESULT: ok ({count} emotes, {auraPoses.Count} aura poses, {built} figures)"
            : $"[emotecheck] RESULT: FAILED — {failed} problems");
        return failed == 0 ? 0 : 1;
    }

    private static Vector3[] Vertices(ArrayMesh mesh) =>
        mesh.GetSurfaceCount() == 0 ? System.Array.Empty<Vector3>()
            : mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();

    private static string? Problem(Vector3[] vertices, float reach = 1.3f)
    {
        if (vertices.Length == 0) return "no surface";
        foreach (var v in vertices)
            if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)
                || Mathf.Abs(v.X) > reach || Mathf.Abs(v.Z) > reach || v.Y < -0.05f || v.Y > 2.7f)
                return $"a vertex at {v}";
        return null;
    }

    /// <summary>The largest distance any vertex is from where it stands at rest.</summary>
    private static float Distance(Vector3[] a, Vector3[] b)
    {
        float max = 0f;
        for (int i = 0; i < a.Length; i++) max = Mathf.Max(max, a[i].DistanceTo(b[i]));
        return max;
    }

    private static float Sum(Vector3[] v)
    {
        float s = 0f;
        for (int i = 0; i < v.Length; i++) s += v[i].X * 0.7f + v[i].Y + v[i].Z * 1.3f;
        return s;
    }
}
