using Godot;
using UnitSport.Core;
using UnitSport.Npc.Model;

namespace UnitSport.Ui;

/// <summary>
/// The settings row of the opt-in NPC language model download (#2377, docs/notes/npc/model-connection.md): what it is, its size and the
/// memory it needs, then one state at a time: not downloaded, downloading with Cancel, checking, ready (on/off, delete) or failed (why,
/// try again). Shown only where <see cref="NpcModelHost.RowShown"/>. The download itself lives in <see cref="NpcModelHost.Download"/>, so
/// it goes on when the settings close. Every control is a plain focusable button or toggle: mouse, keyboard, pad and the VR panel alike.
/// <c>--npc-model-row downloading|checking|ready|failed</c> draws a state without a download, for screenshots.
/// </summary>
public partial class NpcModelRow : VBoxContainer
{
    private (NpcDownloadState State, string Error, bool On, bool HasPart) _shown;
    private ProgressBar? _bar;
    private Label? _progress;
    private double _wait;

    /// <summary>Adds the section when the row is offered here.</summary>
    public static void AddTo(Container rows)
    {
        if (!NpcModelHost.RowShown) return;
        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("NPC language model"));
        rows.AddChild(new NpcModelRow { Name = "NpcModelRow" });
    }

    private static string Demo => CmdArgs.Value("--npc-model-row", notFlag: true) ?? "";

    /// <summary>The state to show, from the download or from <c>--npc-model-row</c>.</summary>
    private static (NpcDownloadState State, long Done, string Error, bool HasPart) Snapshot()
    {
        var f = NpcModelFile.Current;
        return Demo switch
        {
            "downloading" => (NpcDownloadState.Downloading, (long)(f.Size * 0.38), "", false),
            "checking" => (NpcDownloadState.Checking, f.Size, "", false),
            "ready" => (NpcDownloadState.Ready, f.Size, "", false),
            "failed" => (NpcDownloadState.Failed, 0, "Not enough free disk space: 5.0 GB needed, 0.6 GB free.", false),
            _ => NpcModelHost.Download is var d ? (d.State, d.Done, d.Error, d.PartBytes > 0) : default,
        };
    }

    private static string Need => HostInfo.Current.AppleSilicon
        ? $"a Mac with Apple Silicon and {LlamaDevices.AppleMinMemoryGiB} GB of memory"
        : $"a graphics card with about {NpcModelFile.Current.MemoryText} of free memory";

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 0);
        Rebuild();
    }

    public override void _Process(double delta)
    {
        if ((_wait -= delta) > 0) return;   // the part's size is read from the disk
        _wait = 0.25;
        var (state, done, error, hasPart) = Snapshot();
        if ((state, error, GameSettings.Current.NpcModel == "local", hasPart) != _shown) Rebuild();
        else if (_bar != null && _progress != null)
        {
            var f = NpcModelFile.Current;
            _bar.Value = (double)done / f.Size;
            _progress.Text = $"Downloading {done * 100 / f.Size} %  ({NpcModelFile.Gb(done)} of {f.SizeText})";
        }
    }

    private void Rebuild()
    {
        var focus = GetViewport()?.GuiGetFocusOwner();
        bool hadFocus = focus != null && IsAncestorOf(focus);
        foreach (var c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        _bar = null; _progress = null; _wait = 0;

        var f = NpcModelFile.Current;
        var (state, done, error, hasPart) = Snapshot();
        _shown = (state, error, GameSettings.Current.NpcModel == "local", hasPart);
        var row = UiKit.Row("Talking NPCs on this device",
            $"NPCs answer in their own words from a language model that runs on this device. {f.SizeText} download from {f.Source}; "
            + $"needs {Need}. Without it, NPCs use the server's lines or the written ones.");
        AddChild(row);
        var right = UiKit.VBox(6);
        right.CustomMinimumSize = new Vector2(UiKit.ControlWidth, 0);
        row.AddChild(right);

        Control? first = null;
        Button Add(string text, Action pressed, bool primary = false)
        {
            var holder = UiKit.HBox(0);
            holder.Alignment = BoxContainer.AlignmentMode.End;
            var b = UiKit.Button(text, primary);
            b.Pressed += pressed;
            holder.AddChild(b);
            right.AddChild(holder);
            first ??= b;
            return b;
        }

        switch (state)
        {
            case NpcDownloadState.NotDownloaded:
                if (hasPart) right.AddChild(UiKit.Text("A part of the file is kept: it resumes where it stopped.", UiTheme.FontTiny, UiTheme.TextDim, wrap: true));
                Add($"Download ({f.SizeText})", AskDownload, primary: true);
                break;
            case NpcDownloadState.Downloading:
                _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12) };
                _progress = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
                right.AddChild(_bar);
                right.AddChild(_progress);
                Add("Cancel", () => { if (Demo.Length == 0) NpcModelHost.Download.Cancel(); });
                break;
            case NpcDownloadState.Checking:
                right.AddChild(UiKit.Text("Checking the file…", UiTheme.FontSmall, UiTheme.TextDim));
                break;
            case NpcDownloadState.Ready:
                var toggle = new CheckButton { Text = "Use it", ButtonPressed = GameSettings.Current.NpcModel == "local", FocusMode = FocusModeEnum.All };
                toggle.Toggled += on =>
                {
                    if (on) { GameSettings.Current.NpcModel = "local"; GameSettings.Current.Commit(); }
                    else NpcModelHost.UseServer();
                };
                var th = UiKit.HBox(0);
                th.Alignment = BoxContainer.AlignmentMode.End;
                th.AddChild(toggle);
                right.AddChild(th);
                first = toggle;
                Add($"Delete (frees {f.SizeText})", AskDelete);
                break;
            default:
                right.AddChild(UiKit.Text(error, UiTheme.FontSmall, UiTheme.Bad, wrap: true));
                Add(hasPart ? "Try again (resumes)" : "Try again", AskDownload, primary: true);
                break;
        }
        if (hadFocus) first?.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void AskDownload()
    {
        var f = NpcModelFile.Current;
        Modal.Confirm(this, "Download the NPC language model?",
            $"{f.SizeText} will be downloaded from {f.Source} and kept on this device. It needs {Need}. "
            + "It is only used while the toggle is on, and you can cancel, turn it off or delete it here at any time.",
            "Download", () => { if (Demo.Length == 0) NpcModelHost.Download.Start(); });
    }

    private void AskDelete()
    {
        var f = NpcModelFile.Current;
        Modal.Confirm(this, "Delete the NPC language model?",
            $"This frees {f.SizeText}. NPCs go back to the server's lines and the written ones; you can download the model again.",
            "Delete", () =>
            {
                if (Demo.Length > 0) return;
                NpcModelHost.UseServer();
                if (!NpcModelHost.Download.Delete()) Modal.Inform(this, "Could not delete", NpcModelHost.Download.Error);
            }, danger: true);
    }
}
