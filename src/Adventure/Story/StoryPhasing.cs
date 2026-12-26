using System;
using System.Collections.Generic;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-cast.md).

/// <summary>
/// One story actor a player sees (#2483): <see cref="Key"/> is unique in that player's set and stable while it shows
/// (<c>mission/actor</c> for a mission's, <c>home/cast</c> between missions), the cast entry, where it stands, its idle and
/// heading (degrees from true north), whether it follows the host (the escort's cast), the mission that shows it ("" home).
/// </summary>
public readonly record struct PhasedActor(string Key, string Cast, TargetRef At, CastIdle Idle, float Heading, bool Follows, string Mission)
{
    public bool Home => Mission.Length == 0;
}

/// <summary>
/// Phasing (#2483, plan 3.4, step 2 of #2393): what one player's story shows, as a list the server sends to that player only.
/// A player in a story attempt (its host, or a party member who joined) sees the attempt's phase: the mission's actors on the
/// current step, and the cast where the host's story has them between missions. A player in no attempt sees its own: the
/// actors waiting at its next point, and the cast where its own story has them. A cast member shows once: a mission's actor
/// hides its home place. Strangers never share a phase, so they never see each other's story actors.
/// </summary>
public static class StoryPhasing
{
    public const string HomeKey = "home";

    private static readonly Dictionary<(string, string), string> Keys = new();

    /// <summary>The key of the actor a mission declares for a cast member on a step, or null when it declares none.</summary>
    public static string? KeyOn(QuestDef mission, int step, string cast)
    {
        foreach (var a in mission.Story?.Actors ?? [])
            if (a.Cast == cast && a.On(step)) return KeyOf(mission.Id, a.Id);
        return null;
    }

    /// <summary>
    /// Where the actor of a cast member walks with the host from on a step: its place on the escort itself; once the escort is behind
    /// it (its later steps are beside the host), where that led. Null: it stands at its place. An attempt opened again after a quit, a
    /// match or a restart has no walker any more: from here a new one starts.
    /// </summary>
    public static AreaTarget? WalksFrom(QuestDef mission, int step, string cast)
    {
        foreach (var a in mission.Story?.Actors ?? [])
        {
            if (a.Cast != cast || !a.On(step)) continue;
            if (step < mission.Steps.Length && mission.Steps[step] is EscortNpcStep now && now.Cast == cast) return a.At as AreaTarget;
            for (int i = Math.Min(step, mission.Steps.Length) - 1; i >= Math.Max(0, a.FromStep); i--)
                if (mission.Steps[i] is EscortNpcStep led && led.Cast == cast) return led.At;
        }
        return null;
    }

    /// <summary>
    /// Where a step sends the player: its own target; for a talk without one, where that cast member is: its place, or, for one who
    /// walks with the host, the last place they were sent to together.
    /// </summary>
    public static TargetRef? PlaceOf(QuestDef mission, int step)
    {
        if (step < 0 || step >= mission.Steps.Length) return null;
        if (mission.Steps[step].Target is { } own) return own;
        if (mission.Steps[step] is not TalkStep talk) return null;
        if (WalksFrom(mission, step, talk.Cast) != null)
            for (int i = step - 1; i >= 0; i--)
                if (mission.Steps[i].Target is { } last) return last;
        foreach (var a in mission.Story?.Actors ?? [])
            if (a.Cast == talk.Cast && a.On(step)) return a.At;
        return null;
    }

    /// <summary>The key of a mission's actor or a home place, made once and kept (the watch runs at 2 Hz for every player).</summary>
    public static string KeyOf(string mission, string id)
    {
        if (Keys.TryGetValue((mission, id), out var k)) return k;
        return Keys[(mission, id)] = mission + "/" + id;
    }

    /// <summary>
    /// Fills <paramref name="into"/> (cleared first) with what a phase shows: <paramref name="attempt"/> on
    /// <paramref name="state"/>'s step when the phase is an attempt, else the actors waiting at <paramref name="next"/>'s starts;
    /// then the cast between missions by <paramref name="owner"/>'s story (the host's in an attempt) at <paramref name="hour"/>.
    /// <paramref name="used"/> is scratch (the cast ids already placed).
    /// </summary>
    public static void Fill(List<PhasedActor> into, QuestDef? attempt, QuestState? state, IReadOnlyList<QuestDef> next,
        QuestsProgress owner, double hour, HashSet<string> used)
    {
        into.Clear();
        used.Clear();
        if (attempt is { Story: { } story } && state != null)
        {
            var escort = state.Step < attempt.Steps.Length ? attempt.Steps[state.Step] as EscortNpcStep : null;
            foreach (var a in story.Actors)
                if (a.On(state.Step)) Add(into, used, attempt.Id, a);
            if (escort != null)
                for (int i = 0; i < into.Count; i++)
                    if (into[i].Cast == escort.Cast) into[i] = into[i] with { Follows = true };
        }
        else
            foreach (var m in next)
                if (m.Story is { } s)
                    foreach (var a in s.Actors)
                        if (a.On(StoryActor.WaitingAtStart)) Add(into, used, m.Id, a);
        foreach (var c in StoryCast.All)
        {
            if (used.Contains(c.Id)) continue;
            if (StoryCast.PlaceOf(c.Id, owner, state, hour) is not { } p) continue;
            used.Add(c.Id);
            into.Add(new PhasedActor(KeyOf(HomeKey, c.Id), c.Id, p.At, p.Idle ?? c.Idle, p.Heading, false, ""));
        }
    }

    private static bool Add(List<PhasedActor> into, HashSet<string> used, string mission, StoryActor a)
    {
        if (StoryCast.Get(a.Cast) is not { } c || !used.Add(a.Cast)) return false;
        into.Add(new PhasedActor(KeyOf(mission, a.Id), a.Cast, a.At, a.Idle ?? c.Idle, a.Heading, false, mission));
        return true;
    }

    /// <summary>
    /// Whose phase a player sees (#2483): its own attempt's host (itself), the host whose attempt it joined, or null (no attempt:
    /// its own next points). A party member who has not joined, and every stranger, is in no other player's phase.
    /// </summary>
    public static long? PhaseHost<T>(long viewer, IReadOnlyDictionary<long, long> hostOf, IReadOnlyDictionary<long, T> attempts) =>
        attempts.ContainsKey(viewer) ? viewer : hostOf.TryGetValue(viewer, out long host) && attempts.ContainsKey(host) ? host : null;

    /// <summary>Whether two sets are the same, in order (the server sends a player's set again only when it changed).</summary>
    public static bool Same(List<PhasedActor> a, List<PhasedActor> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (!a[i].Equals(b[i])) return false;
        return true;
    }

    // ---- the escort: the server walks the escorted cast member after its host -------------------------------------

    /// <summary>A follower keeps this far behind its host; it walks within <see cref="RunM"/>, runs beyond, and is put beside the host past <see cref="SnapM"/> (a ride, a trip).</summary>
    public const double KeepM = 2.5, RunM = 8, SnapM = 40, WalkMps = 1.5, RunMps = 6.2;

    /// <summary>
    /// One step of a follower toward its host, in the host's local east and north (metres from the follower): how far to move
    /// east and north this step, and its speed (0 standing). Pure, so the unit tests walk it.
    /// </summary>
    public static (double East, double North, double Speed) Follow(double toEast, double toNorth, double dt)
    {
        double d = Math.Sqrt(toEast * toEast + toNorth * toNorth);
        if (d <= KeepM + 0.05) return (0, 0, 0);
        if (d > SnapM)
        {
            double k = (d - KeepM) / d;
            return (toEast * k, toNorth * k, 0);
        }
        double speed = d > RunM ? RunMps : WalkMps;
        double move = Math.Min(d - KeepM, speed * dt);
        return (toEast / d * move, toNorth / d * move, speed);
    }
}
