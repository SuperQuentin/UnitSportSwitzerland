using System;
using System.Text.Json;
using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Styles;

/// <summary>
/// A start's side of <see cref="StyleTrial"/>: asks "Keep Realistic+?" over whatever is up, goes back when nobody answers, and
/// keeps the first world after it under watch. A layer of its own above the menus and the loading screen: it is there at the
/// title and in a world, and its clock runs whether or not anything can be seen.
/// </summary>
public partial class TrialRun : CanvasLayer
{
    /// <summary>How long the question waits for an answer.</summary>
    public const int Seconds = 15;

    /// <summary>How long the first world has to stay up before Realistic+ is trusted.</summary>
    private const double WorldSeconds = 20;

    private const string Plus = "Realistic+";

    private static VisualStyle From => GameSettings.Current.StyleTrial?.From ?? StyleKit.Default;

    /// <summary>
    /// Whether this run may touch the trial: a player's own start on a screen. Never a check, a probe, a <c>--style</c> run,
    /// one in a headset or on the server.
    /// </summary>
    private static bool Applies => !GameSettings.TestRun && !CmdArgs.Has("--style") && !XR.XrSession.Active
        && DisplayServer.GetName() != "headless" && Platform.CanSpawnProcesses;

    /// <summary>Whether Realistic+ is on trial in this run: the title's valley then draws with its effects too, which only the world has otherwise.</summary>
    public static bool Asking { get; private set; }

    private readonly Func<bool> _ready;
    private readonly Func<bool> _inWorld;
    private readonly Action _quit;
    private Control _root = null!;
    private bool _asked;
    private int _frames;
    private double _shown, _inWorldFor;

    private TrialRun(Func<bool> ready, Func<bool> inWorld, Action quit)
    {
        (_ready, _inWorld, _quit) = (ready, inWorld, quit);
        Name = "StyleTrial";
        Layer = 60;   // the loading screen is on 50
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>
    /// Before the first menu: settles a trial left by the last run and says what this one does. True if the game was started
    /// again and this one has to quit.
    /// </summary>
    /// <param name="ready">Whether a menu or a world is up (no loading screen).</param>
    public static bool AtStart(Node shell, Func<bool> ready, Func<bool> inWorld, Action quit)
    {
        if (!Applies) return false;
        var s = GameSettings.Current;
        var trial = s.StyleTrial;
        var step = StyleTrial.AtStart(trial, s.VisualStyle, RendererRelaunch.IsRelaunch, StyleKit.OnForwardPlus);
        if (step != TrialStep.Nothing) GD.Print($"[style] trial: {step} ({trial?.Stage.ToString() ?? "none"}, from {From})");
        string former = StyleKit.Label(From), say = "";
        switch (step)
        {
            case TrialStep.Restart:
                return RendererRelaunch.Relaunch();
            case TrialStep.Ask:
                Save(trial! with { Stage = TrialStage.Asking });
                Asking = true;
                break;
            case TrialStep.Revert:
                Save(null, From);
                say = $"The last start in {Plus} stopped too early, so the game is back in {former}.";
                break;
            case TrialStep.TellGoneBack:
                Save(null);
                say = $"{Plus} was not kept, so the game is back in {former}.";
                break;
            case TrialStep.NoForwardPlus:
                Save(null, VisualStyle.RealisticLow);
                say = $"This computer cannot run {Plus}, so the game shows {StyleKit.Label(VisualStyle.RealisticLow)}.";
                break;
        }
        var run = new TrialRun(ready, inWorld, quit) { _asked = !Asking };
        shell.AddChild(run);
        if (say.Length > 0) Callable.From(() => Modal.Inform(run._root, "Visual style", say)).CallDeferred();
        return false;
    }

    /// <summary>The restart onto Forward+ starts a trial; a start that never answers is found by the next one.</summary>
    internal static void Restarting()
    {
        if (Applies && GameSettings.Current.StyleTrial is { Stage: TrialStage.Picked } t) Save(t with { Stage = TrialStage.Restarting });
    }

    /// <summary>The restart did not start: as before it.</summary>
    internal static void NotRestarted()
    {
        if (Applies && GameSettings.Current.StyleTrial is { Stage: TrialStage.Restarting } t) Save(t with { Stage = TrialStage.Picked });
    }

    /// <summary>A world is about to load. The first one after "Keep" is under watch until it has stayed up a while.</summary>
    public static void WorldLoading()
    {
        if (Applies && StyleKit.EffectsOn && GameSettings.Current.StyleTrial is { Stage: TrialStage.Kept } t) Save(t with { Stage = TrialStage.FirstWorld });
    }

    /// <summary>The player left the world, or the game, by the menu, so the game was drawing and answering.</summary>
    public static void WorldLeft()
    {
        if (Applies && GameSettings.Current.StyleTrial is { Stage: TrialStage.FirstWorld }) Save(null);
    }

    public override void _Ready()
    {
        _root = new Control { Name = "Root", Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
    }

    public override void _Process(double delta)
    {
        if (_asked) { WatchFirstWorld(delta); return; }
        if (!_ready()) { _shown = _frames = 0; return; }
        // a moment for the picture to be there, so that the question is about what the player sees
        _shown += delta;
        if (++_frames < 20 || _shown < 1.5) return;
        _asked = true;
        var mouse = MouseCapture.Mode;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        Ask(_root, From, Seconds, Keep, GoBack);

        void Keep()
        {
            MouseCapture.Mode = mouse;
            Asking = false;
            // answered in a world: that is the test the title's answer still has to pass
            Save(_inWorld() ? null : new StyleTrial(From, TrialStage.Kept));
            GD.Print("[style] trial: kept");
        }
    }

    /// <summary>The question itself (<c>--menucheck</c> asks it too). <paramref name="goBack"/> gets whether the time ran out.</summary>
    public static Modal Ask(Control host, VisualStyle from, int seconds, Action keep, Action<bool> goBack)
    {
        string former = StyleKit.Label(from);
        return Modal.Countdown(host, $"Keep {Plus}?", left => $"Without an answer the game goes back to {former} in {left} s.", seconds,
            $"Keep {Plus}", keep, $"Back to {former}", goBack);
    }

    private void GoBack(bool timedOut)
    {
        GD.Print($"[style] trial: back to {From}{(timedOut ? ", no answer" : "")}");
        Asking = false;
        Save(timedOut ? new StyleTrial(From, TrialStage.GoneBack) : null, From);
        // Forward+ itself may be what does not draw: the former style starts on its own renderer
        if (RendererRelaunch.Relaunch(forwardPlus: false)) _quit();
        else GameSettings.NotifyChanged();
    }

    private void WatchFirstWorld(double delta)
    {
        if (GameSettings.Current.StyleTrial?.Stage != TrialStage.FirstWorld) return;
        _inWorldFor = _inWorld() ? _inWorldFor + Math.Min(delta, 0.25) : 0;
        if (_inWorldFor < WorldSeconds) return;
        Save(null);
        GD.Print("[style] trial: the first world stayed up, Realistic+ is trusted");
    }

    /// <summary>These two alone, at once: this run's command line must not become the saved settings, and a crash must find them.</summary>
    private static void Save(StyleTrial? trial, VisualStyle? style = null)
    {
        GameSettings.Current.StyleTrial = trial;
        if (style is { } to)
        {
            StyleKit.ChooseSetting(to);
            GameSettings.Current.StyleTrial = trial;
            GameSettings.SaveOnly(nameof(GameSettings.VisualStyle), to.ToString());
        }
        GameSettings.SaveOnly(nameof(GameSettings.StyleTrial), JsonSerializer.SerializeToNode(trial));
    }
}
