using System;
using System.Collections.Generic;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-dialogue.md).

/// <summary>
/// One answer the host can give (#2564): its words, the flag it sets (none: it only picks a branch), where the scene goes on
/// (<see cref="Goto"/>, a beat's <see cref="StoryBeat.Id"/> or <see cref="StoryScene.End"/>; null: the next beat) and when it is
/// offered at all (<see cref="When"/>).
/// </summary>
public sealed record StoryOption(string Text, string? Flag = null, string Value = "")
{
    public string? Goto { get; init; }
    public FlagCond[] When { get; init; } = [];
}

/// <summary>
/// One beat of a scene: a line by a speaker (a <see cref="StoryCast"/> id, <see cref="StoryScene.You"/> for the host's own
/// newcomer, or empty for a narrator's caption), said only when its conditions hold; with options it is a question. After it the
/// scene goes to <see cref="Goto"/>, or to the next beat.
/// </summary>
public sealed record StoryBeat(string Speaker, string Text)
{
    /// <summary>A name other beats go to. Null when none does.</summary>
    public string? Id { get; init; }
    public string? Goto { get; init; }
    public FlagCond[] When { get; init; } = [];
    public StoryOption[] Options { get; init; } = [];
}

/// <summary>
/// An authored scene (#2564, main story plan 6 piece 4): the lines behind a <c>TalkStep(cast, scene)</c>, as data. English only.
/// Built with <see cref="S"/>, <see cref="L"/>, <see cref="Ask"/> and <see cref="O"/>; played by <see cref="SceneRun"/>, the same
/// on the host's client, which shows it, and on the server, which checks it.
/// </summary>
public sealed record StoryScene(string Id, StoryBeat[] Beats)
{
    /// <summary>The speaker id of the player's own character (the host's, in co-op).</summary>
    public const string You = "you";
    /// <summary>A <c>Goto</c> that ends the scene.</summary>
    public const string End = "end";
    /// <summary>In a text: the host's name.</summary>
    public const string PlayerName = "{player}";
    public const int MaxOptions = 3;
    /// <summary>The longest line and answer the panel shows without scrolling (three lines, one line).</summary>
    public const int MaxLine = 210, MaxOption = 60;

    /// <summary>A scene.</summary>
    public static StoryScene S(string id, params StoryBeat[] beats) => new(id, beats);
    /// <summary>A line; <c>with { Id, Goto, When }</c> for the rest.</summary>
    public static StoryBeat L(string speaker, string text) => new(speaker, text);
    /// <summary>A question with one to three answers.</summary>
    public static StoryBeat Ask(string speaker, string text, params StoryOption[] options) => new(speaker, text) { Options = options };
    /// <summary>An answer that sets a flag (<paramref name="flag"/> null: none) and goes to <paramref name="to"/> (null: the next beat).</summary>
    public static StoryOption O(string text, string? flag = null, string value = "", string? to = null) => new(text, flag, value) { Goto = to };

    /// <summary>The beat named <paramref name="id"/>; the end of the scene for <see cref="End"/> or a name no beat has.</summary>
    public int IndexOf(string id)
    {
        if (id != End)
            for (int i = 0; i < Beats.Length; i++)
                if (Beats[i].Id == id) return i;
        return Beats.Length;
    }

    /// <summary>What is wrong with the scene as written (unknown speakers and names, too long, a loop without a question): for the unit tests.</summary>
    public List<string> Problems()
    {
        var bad = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (Beats.Length == 0) bad.Add($"{Id}: no lines");
        foreach (var b in Beats)
            if (b.Id is { } id && (id == End || !ids.Add(id))) bad.Add($"{Id}: the name '{id}' is taken");
        for (int i = 0; i < Beats.Length; i++)
        {
            var b = Beats[i];
            string at = $"{Id}[{i}]";
            if (b.Speaker.Length > 0 && b.Speaker != You && StoryCast.Get(b.Speaker) is not { IsProp: false }) bad.Add($"{at}: no such speaker '{b.Speaker}'");
            if (string.IsNullOrWhiteSpace(b.Text)) bad.Add($"{at}: no text");
            if (b.Text.Length > MaxLine) bad.Add($"{at}: {b.Text.Length} letters, at most {MaxLine}");
            if (b.Goto is { } to && !Known(to)) bad.Add($"{at}: goes to '{to}', no such beat");
            if (b.Options.Length > MaxOptions) bad.Add($"{at}: {b.Options.Length} answers, at most {MaxOptions}");
            if (b.Options.Length > 0 && b.Goto != null) bad.Add($"{at}: a question's answers say where it goes, not the question");
            foreach (var o in b.Options)
            {
                if (string.IsNullOrWhiteSpace(o.Text)) bad.Add($"{at}: an empty answer");
                if (o.Text.Length > MaxOption) bad.Add($"{at}: answer '{o.Text}' is over {MaxOption} letters");
                if (o.Goto is { } oto && !Known(oto)) bad.Add($"{at}: answer '{o.Text}' goes to '{oto}', no such beat");
                if (o.Flag != null && o.Value.Length == 0) bad.Add($"{at}: answer '{o.Text}' sets {o.Flag} to nothing");
            }
            if (b.Options.Length > 0 && !b.Options.Any(o => o.When.Length == 0)) bad.Add($"{at}: every answer has a condition, one must always be offered (put the condition on the question)");
            // a way back is fine through a question (ask me something else), endless without one that is always asked
            if (b.Goto != null && ComesBackTo(i)) bad.Add($"{at}: goes round without a question that is always asked");
        }
        return bad;

        bool Known(string id) => id == End || ids.Contains(id);
    }

    /// <summary>
    /// Whether a beat can come round to itself with nothing asked on the way: past the beats whose conditions may fail and the
    /// questions that may offer nothing, whatever the flags are (it does not ask whether they can all be so at once).
    /// </summary>
    private bool ComesBackTo(int start)
    {
        var seen = new bool[Beats.Length];
        var open = new Stack<int>();
        Leave(start);
        while (open.Count > 0)
        {
            int at = open.Pop();
            if (at == start) return true;
            if (at >= Beats.Length || seen[at]) continue;
            seen[at] = true;
            Leave(at);
        }
        return false;

        void Leave(int at)
        {
            var b = Beats[at];
            if (!b.Options.Any(o => o.When.Length == 0)) open.Push(b.Goto is { } to ? IndexOf(to) : at + 1);
            if (b.When.Length > 0) open.Push(at + 1);
        }
    }
}

/// <summary>
/// A scene being played (#2564): where it stands, the answers given, which lines and options hold. The host's client runs one to
/// show the scene; the server runs its own beside it and moves it only along what the scene allows (<see cref="Reach"/>,
/// <see cref="Pick"/>, <see cref="Finish"/>), so a client can neither skip a question nor give an answer that is not offered.
/// The answers' flags stay in the run (<see cref="Picked"/>) until the talk is done.
/// </summary>
public sealed class SceneRun
{
    private readonly Func<string, string?> _flag;

    /// <param name="flag">The story's flags (the attempt's choices first, then the saved ones); the run's own answers come before both.</param>
    public SceneRun(StoryScene scene, Func<string, string?> flag)
    {
        Scene = scene;
        _flag = flag;
        Beat = Settle(0);
    }

    public StoryScene Scene { get; }
    /// <summary>The beat on now; <see cref="Over"/> past the last one.</summary>
    public int Beat { get; private set; }
    public bool Over => Beat >= Scene.Beats.Length;
    public StoryBeat? Now => Over ? null : Scene.Beats[Beat];
    /// <summary>The flags the answers set so far; the talk's end writes them to the attempt.</summary>
    public Dictionary<string, string> Picked { get; } = new(StringComparer.Ordinal);
    /// <summary>The last question answered and its option (−1: none yet), for whoever joins the scene late.</summary>
    public int AnsweredBeat { get; private set; } = -1;
    public int AnsweredOption { get; private set; } = -1;

    public string? Flag(string name) => Picked.TryGetValue(name, out var v) ? v : _flag(name);

    /// <summary>The beat on now waits for an answer: it has an option that is offered.</summary>
    public bool Asks
    {
        get
        {
            if (Now is not { } b) return false;
            for (int i = 0; i < b.Options.Length; i++) if (Offers(i)) return true;
            return false;
        }
    }

    /// <summary>Whether option <paramref name="i"/> of the beat on now is offered.</summary>
    public bool Offers(int i) => Now is { } b && i >= 0 && i < b.Options.Length && Holds(b.Options[i].When);

    /// <summary>Goes on to the next line that holds. False when the beat waits for an answer, or the scene is over.</summary>
    public bool Next()
    {
        if (Over || Asks) return false;
        Beat = Settle(After(Beat));
        return true;
    }

    /// <summary>Goes on past the lines to the next question or the end. At most every beat once: a scene that goes round without a question stops somewhere.</summary>
    public void SkipLines()
    {
        for (int n = 0; n <= Scene.Beats.Length && Next(); n++) { }
    }

    /// <summary>Answers the question on now; false (nothing changes) when it is not a question or the option is not offered.</summary>
    public bool Pick(int option)
    {
        if (!Offers(option)) return false;
        var o = Now!.Options[option];
        (AnsweredBeat, AnsweredOption) = (Beat, option);
        if (o.Flag != null) Picked[o.Flag] = o.Value;
        Beat = Settle(o.Goto is { } to ? Scene.IndexOf(to) : Beat + 1);
        return true;
    }

    /// <summary>Goes on to <paramref name="beat"/> along the scene, past lines only: false (nothing changes) when a question or the end comes first.</summary>
    public bool Reach(int beat)
    {
        int from = Beat;
        // at most every beat once: a way round always passes a question
        for (int n = 0; n <= Scene.Beats.Length; n++)
        {
            if (Beat == beat) return true;
            if (!Next()) break;
        }
        Beat = from;
        return false;
    }

    /// <summary>Goes on to the end past the lines left (skipped ones); false (nothing changes) when a question is still open.</summary>
    public bool Finish() => Reach(Scene.Beats.Length);

    private int After(int beat) => Scene.Beats[beat].Goto is { } to ? Scene.IndexOf(to) : beat + 1;

    /// <summary>The first beat from <paramref name="beat"/> on whose conditions hold (a beat that does not hold is passed to the one after it, not to its goto).</summary>
    private int Settle(int beat)
    {
        while (beat < Scene.Beats.Length && !Holds(Scene.Beats[beat].When)) beat++;
        return beat;
    }

    private bool Holds(FlagCond[] when)
    {
        foreach (var c in when) if (!c.Holds(Flag(c.Flag))) return false;
        return true;
    }
}

/// <summary>
/// Every written scene by id (#2564): <see cref="Main"/> is the main story's (the prologue's content, step 6 of #2393, writes it),
/// beside the checks' (<see cref="StoryTestChain.Scenes"/>). A <c>ChoiceStep</c> becomes a scene of one question (<see cref="Of(Step)"/>).
/// </summary>
public static class StoryScenes
{
    /// <summary>The main story's scenes: ids <c>p1-beiz</c>, <c>p3-fundbuero</c>, ... (mission first). See <see cref="StoryPrologue"/>.</summary>
    public static readonly StoryScene[] Main = StoryPrologue.Scenes;

    private static readonly Dictionary<string, StoryScene> ById = Index();

    private static Dictionary<string, StoryScene> Index()
    {
        var d = new Dictionary<string, StoryScene>(StringComparer.Ordinal);
        foreach (var s in Main) d[s.Id] = s;
        foreach (var s in StoryTestChain.Scenes) d[s.Id] = s;
        return d;
    }

    public static StoryScene? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>What a step plays: a talk's written scene (null: none written, the talk ends at once), a choice's question, null for any other step.</summary>
    public static StoryScene? Of(Step step) => step switch
    {
        TalkStep t => Get(t.Scene),
        ChoiceStep c => Question(c),
        _ => null,
    };

    /// <summary>A choice step as a scene of one question: its prompt by <see cref="ChoiceStep.Cast"/>, an answer per option.</summary>
    private static StoryScene Question(ChoiceStep c)
    {
        var options = new StoryOption[c.Options.Length];
        for (int i = 0; i < options.Length; i++) options[i] = new StoryOption(c.Label(i), c.Flag, c.Options[i]);
        return new StoryScene("choice:" + c.Flag, [new StoryBeat(c.Cast, c.Describe()) { Options = options }]);
    }

    /// <summary>The scenes' errors, and the talks and choices of <paramref name="chains"/> with none or a wrong one: for the unit tests.</summary>
    public static List<string> Problems(params StoryChain[] chains)
    {
        var bad = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in new[] { Main, StoryTestChain.Scenes })
            foreach (var s in set)
            {
                if (!seen.Add(s.Id)) bad.Add($"{s.Id}: twice");
                bad.AddRange(s.Problems());
            }
        foreach (var chain in chains)
            foreach (var m in chain.Missions)
                foreach (var step in m.Steps)
                {
                    if (step is TalkStep t && Get(t.Scene) == null) bad.Add($"{m.Id}: no scene '{t.Scene}' for the talk with {t.Cast}");
                    if (step is ChoiceStep c) bad.AddRange(Question(c).Problems());
                }
        return bad;
    }
}
