// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Stage (phase 4)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>The two hand puppets of the show: the plush marmot (the mascot) and the goat who rings the bell.</summary>
public enum Puppet { Murmel = 0, Zottel = 1 }

/// <summary>What a puppet does between two cues. Every pose is a pure function of the seconds since its cue (<see cref="PuppetFrames.Frame"/>).</summary>
public enum PuppetPose { Hidden, Rest, Wave, Bow, Hop, Sleep, Shake, Cheer, LookUp, Peek }

/// <summary>A puppet's place in its window at an instant: sideways and up in metres from its slot, the roll (rad, about the forward axis) and a scale.</summary>
public readonly record struct PuppetFrame(float X, float Y, float Roll, float Scale);

/// <summary>One row of the show's script: from <see cref="T"/> seconds into the show <see cref="Who"/> is in <see cref="Pose"/>, and says <see cref="Line"/> (if any) for <see cref="Hold"/> seconds.</summary>
public sealed record PuppetCue(float T, Puppet Who, PuppetPose Pose, string Line = "", float Hold = 0);

/// <summary>The puppets' poses as functions of time: no state, nothing to send, the same on every peer.</summary>
public static class PuppetFrames
{
    /// <summary>How far below its slot a hidden puppet is (the booth's front panel covers it), m.</summary>
    public const float HiddenDrop = -1.0f;

    /// <summary>The puppet's frame <paramref name="since"/> seconds after its cue started <paramref name="pose"/>.</summary>
    public static PuppetFrame Frame(PuppetPose pose, float since)
    {
        float t = Math.Max(0, since);
        // coming up from below takes a moment after any cue that is not Hidden: the rise is blended in by the caller's easing of the previous frame
        switch (pose)
        {
            case PuppetPose.Hidden: return new PuppetFrame(0, HiddenDrop, 0, 1);
            case PuppetPose.Rest: return new PuppetFrame(0, 0, 0.03f * (float)Math.Sin(t * 1.6), 1);
            case PuppetPose.Wave: return new PuppetFrame(0.04f * (float)Math.Sin(t * 9), 0.02f, 0.28f * (float)Math.Sin(t * 9), 1);
            case PuppetPose.Bow: return new PuppetFrame(0, -0.08f * Smooth(t, 0.5f), -0.55f * Smooth(t, 0.6f) * (1 - Smooth(t - 1.6f, 0.6f)), 1);
            case PuppetPose.Hop: return new PuppetFrame(0, 0.28f * Math.Abs((float)Math.Sin(t * 6.5)), 0.1f * (float)Math.Sin(t * 6.5), 1);
            case PuppetPose.Sleep: return new PuppetFrame(0, -0.30f, 0.85f + 0.03f * (float)Math.Sin(t * 1.2), 0.95f);
            case PuppetPose.Shake: return new PuppetFrame(0.03f * (float)Math.Sin(t * 14), 0.04f, 0.2f * (float)Math.Sin(t * 14), 1);
            case PuppetPose.Cheer: return new PuppetFrame(0, 0.22f + 0.06f * (float)Math.Sin(t * 8), 0.08f * (float)Math.Sin(t * 4), 1.08f);
            case PuppetPose.LookUp: return new PuppetFrame(0, 0.06f, -0.22f * Smooth(t, 0.5f), 1);
            case PuppetPose.Peek: return new PuppetFrame(0, -0.55f + 0.5f * Smooth(t, 0.8f), 0.12f * (float)Math.Sin(t * 3), 1);
            default: return new PuppetFrame(0, HiddenDrop, 0, 1);
        }
    }

    private static float Smooth(float t, float over)
    {
        float x = Math.Clamp(t / over, 0f, 1f);
        return x * x * (3 - 2 * x);
    }
}

/// <summary>
/// The puppet show's script (#2342, phase 4): a short original story about our own mascot, the plush marmot Murmel, and Zottel the goat, as a table of
/// cues. Driven from the show's start on the shared clock (<c>FurconService.ShowStart</c>); a time maps to every puppet's pose and to the line on screen,
/// deterministically, so nothing is sent per frame and every peer shows the same picture at the same second. No real convention, person or show is named.
/// </summary>
public static class PuppetTimeline
{
    /// <summary>The curtain: opens over these seconds, closes over the last ones.</summary>
    public const float CurtainOpenFrom = 1.0f, CurtainOpenTo = 3.0f, CloseSeconds = 2.5f;

    /// <summary>The show's length, s: the curtain has closed when it ends.</summary>
    public const float Duration = 76f;

    private static PuppetCue C(float t, Puppet who, PuppetPose pose, string line = "", float hold = 0) => new(t, who, pose, line, hold);

    /// <summary>The script, in time order. Both puppets have a cue at 0 (hidden) and at the end (hidden again).</summary>
    public static readonly PuppetCue[] Cues =
    [
        C(0, Puppet.Murmel, PuppetPose.Hidden),
        C(0, Puppet.Zottel, PuppetPose.Hidden),
        C(4, Puppet.Murmel, PuppetPose.Sleep, "Zzz... five more minutes of winter...", 4.0f),
        C(9, Puppet.Zottel, PuppetPose.Hop, "Murmel! Wake up! The echo has gone missing!", 4.5f),
        C(14, Puppet.Murmel, PuppetPose.Shake, "Missing? Echoes do not just go missing.", 4.0f),
        C(19, Puppet.Zottel, PuppetPose.Wave, "I yodelled into the valley. Nothing came back.", 4.5f),
        C(19, Puppet.Murmel, PuppetPose.LookUp),
        C(24, Puppet.Murmel, PuppetPose.Cheer, "Then we shall look for it! Bring the little bell.", 4.5f),
        C(29, Puppet.Zottel, PuppetPose.Bow, "I rang it all morning. It only went ding.", 4.5f),
        C(34, Puppet.Murmel, PuppetPose.Hop, "Shh! Do you hear that? Something squeaks under the stone.", 5.0f),
        C(39, Puppet.Zottel, PuppetPose.Peek, "A very small voice. Hello?", 3.5f),
        C(44, Puppet.Murmel, PuppetPose.Wave, "Come out, little echo. We are friends.", 4.5f),
        C(49.5f, Puppet.Zottel, PuppetPose.LookUp, "...friends, friends, friends...", 4.0f),
        C(54, Puppet.Murmel, PuppetPose.Cheer, "There it is!", 2.5f),
        C(54, Puppet.Zottel, PuppetPose.Hop),
        C(58, Puppet.Zottel, PuppetPose.Shake, "It repeats everything I say!", 3.5f),
        C(62, Puppet.Murmel, PuppetPose.Bow, "Thank you for watching. Mind the marmot's whistle on the way out.", 5.5f),
        C(68, Puppet.Zottel, PuppetPose.Wave, "Good night, everyone!", 3.0f),
        C(72, Puppet.Murmel, PuppetPose.Hidden),
        C(72, Puppet.Zottel, PuppetPose.Hidden),
    ];

    /// <summary>The pose and frame of a puppet <paramref name="t"/> seconds into the show: the last cue of its own at or before <paramref name="t"/> (hidden before the first).</summary>
    public static (PuppetPose Pose, PuppetFrame Frame, float Since) Of(Puppet who, float t)
    {
        PuppetCue? last = null;
        foreach (var c in Cues)
        {
            if (c.T > t) break;
            if (c.Who == who) last = c;
        }
        if (last == null) return (PuppetPose.Hidden, PuppetFrames.Frame(PuppetPose.Hidden, 0), 0);
        float since = t - last.T;
        return (last.Pose, PuppetFrames.Frame(last.Pose, since), since);
    }

    /// <summary>How far open the curtain is, 0 shut .. 1 open.</summary>
    public static float Curtain(float t)
    {
        if (t <= CurtainOpenFrom) return 0;
        if (t < CurtainOpenTo) return (t - CurtainOpenFrom) / (CurtainOpenTo - CurtainOpenFrom);
        float closeAt = Duration - CloseSeconds;
        if (t >= Duration) return 0;
        return t < closeAt ? 1f : 1f - (t - closeAt) / CloseSeconds;
    }

    /// <summary>The cue whose line shows at <paramref name="t"/> (the latest line begun and not yet held out), or null.</summary>
    public static PuppetCue? Subtitle(float t)
    {
        PuppetCue? found = null;
        foreach (var c in Cues)
        {
            if (c.T > t) break;
            if (c.Line.Length > 0 && t < c.T + c.Hold) found = c;
        }
        return found;
    }

    /// <summary>Index of the first cue with a line at or after <paramref name="t"/> (the voice cursor), or <c>Cues.Length</c>.</summary>
    public static int NextLine(float t)
    {
        for (int i = 0; i < Cues.Length; i++)
            if (Cues[i].Line.Length > 0 && Cues[i].T >= t) return i;
        return Cues.Length;
    }

    /// <summary>The show is on at a time since its start: from the start to <see cref="Duration"/>.</summary>
    public static bool Playing(double since) => since >= 0 && since < Duration;

    /// <summary>The share of the show a watcher must have been in the ballroom for to count as having seen it to the end.</summary>
    public const double WatchedShare = 0.85;

    /// <summary>What is wrong with the script, for the tests; empty when it is sound.</summary>
    public static List<string> Problems()
    {
        var p = new List<string>();
        float prev = 0;
        foreach (var c in Cues)
        {
            if (c.T < prev) p.Add($"cue at {c.T} is out of order");
            prev = c.T;
            if (c.T < 0 || c.T >= Duration) p.Add($"cue at {c.T} is outside the show");
            if (c.Line.Length > 0 && (c.Hold <= 0 || c.T + c.Hold > Duration - CloseSeconds)) p.Add($"the line at {c.T} does not end before the curtain closes");
            if (c.Line.Length > 100) p.Add($"the line at {c.T} is too long to read");
        }
        foreach (Puppet who in Enum.GetValues<Puppet>())
        {
            if (!Array.Exists(Cues, c => c.Who == who && c.T == 0)) p.Add($"{who} has no pose at 0");
            if (!Array.Exists(Cues, c => c.Who == who && c.T >= Duration - 8 && c.Pose == PuppetPose.Hidden)) p.Add($"{who} is not hidden at the end");
        }
        return p;
    }
}
