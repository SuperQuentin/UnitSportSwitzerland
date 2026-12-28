using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.Ui;

/// <summary>
/// Asks for the realistic styles' textures (<see cref="RealisticPack"/>, #3299) before they are needed, downloads
/// them with progress and Cancel, checks them and mounts them. A layer of its own above the menus, the pause menu
/// and the VR panel, so it outlives whatever screen asked.
/// </summary>
public partial class RealisticPackPrompt : CanvasLayer
{
    private static RealisticPackPrompt? _instance;

    private sealed record Ask(string Message, Action Ready, Action? Declined);

    private Control _root = null!;
    private Func<bool> _idle = () => true;
    private Ask? _ask;
    private Modal? _modal;
    private FileDownload? _download;
    private Task<bool>? _check;
    private string? _retry;
    private Input.MouseModeEnum? _mouse;

    /// <summary>At a start: mounts a stored pack; else a saved realistic style shows Cartoon until the player has answered.</summary>
    /// <param name="ready">Whether a menu or a world is up (no loading screen).</param>
    public static void AtStart(Node shell, Func<bool> ready)
    {
        RealisticPack.MountStored();
        if (RealisticPack.Spec == null) return;
        _instance = new RealisticPackPrompt { _idle = ready };
        shell.AddChild(_instance);
        var wanted = StyleKit.Style;
        if (!RealisticPack.Missing || !IsRealistic(wanted)) return;
        GD.Print($"[pack] {StyleKit.Label(wanted)} is saved and its textures are not here: Cartoon until downloaded");
        StyleKit.Choose(VisualStyle.Cartoon);
        _instance.Question($"You play in {StyleKit.Label(wanted)}, whose textures are now a separate download. "
            + "Without them the game shows Cartoon; your setting is kept.", () => StyleKit.Choose(wanted), null);
    }

    public static bool IsRealistic(VisualStyle style) => style is VisualStyle.RealisticLow or VisualStyle.RealisticHigh;

    /// <summary>
    /// True when <paramref name="style"/> can be drawn as it is. Else the player is asked, and
    /// <paramref name="ready"/> runs once the textures are mounted; until then nothing changes.
    /// </summary>
    public static bool Ensure(VisualStyle style, Action ready)
    {
        if (!IsRealistic(style) || !RealisticPack.Missing || _instance == null) return true;
        _instance.Question($"{StyleKit.Label(style)} needs its textures, downloaded once.", ready, null);
        return false;
    }

    private RealisticPackPrompt()
    {
        Name = "RealisticPack";
        Layer = 55;   // over the menus (40); it asks only when no loading screen is up
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        _root = new Control { Name = "Root", Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
    }

    private void Question(string why, Action ready, Action? declined)
    {
        if (_download != null || _check != null) return;   // already on its way
        string data = GameSettings.Current.LowDataActive || DataWatch.Metered ? " You are saving data." : "";
        _ask = new Ask($"{why} Download {FileDownload.Size(RealisticPack.Spec!.Size)}?{data}", ready, declined);
        if (_modal != null && IsInstanceValid(_modal)) _modal.CloseModal();
        _modal = null;
    }

    private void Show(string title, string okText)
    {
        var ask = _ask!;
        _mouse ??= MouseCapture.Mode;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        _modal = Modal.Confirm(_root, title, ask.Message, okText, Download, cancelText: "Not now", cancel: () =>
        {
            GD.Print("[pack] not now");
            Close();
            ask.Declined?.Invoke();
        });
    }

    public override void _Process(double delta)
    {
        if (_check is { IsCompleted: true } check) Checked(check);
        // a question another modal replaced (release notes arriving) comes back once that one is closed
        if (_ask != null && _download == null && _check == null && Modal.Current == null && _idle()
            && (_modal == null || !IsInstanceValid(_modal) || _modal.IsQueuedForDeletion()))
            Show(_retry is { } why ? "Download failed" : "Realistic textures", _retry == null ? "Download" : "Try again");
    }

    private void Download()
    {
        _modal = null;
        _retry = null;
        var spec = RealisticPack.Spec!;
        GD.Print($"[pack] downloading {RealisticPack.Url}");
        _download = FileDownload.Start(this, _root, "Downloading the realistic textures",
            [new FileDownload.Job(RealisticPack.Url, RealisticPack.File, spec.Size)],
            () =>
            {
                _download = null;
                string part = RealisticPack.PartFile;
                _check = Task.Run(() => PackFile.Verify(part, spec));
            },
            Failed,
            () =>
            {
                _download = null;
                GD.Print("[pack] download cancelled");
                var declined = _ask?.Declined;
                Close();
                declined?.Invoke();
            },
            keepPart: true);
    }

    private void Checked(Task<bool> check)
    {
        _check = null;
        try
        {
            if (!check.Result)
            {
                System.IO.File.Delete(RealisticPack.PartFile);
                Failed("What arrived is not the expected file.");
                return;
            }
            if (!RealisticPack.Install())
            {
                Failed("The downloaded file could not be opened.");
                return;
            }
        }
        catch (Exception e)
        {
            Failed(e.GetBaseException().Message);
            return;
        }
        var ready = _ask?.Ready;
        Close();
        ready?.Invoke();
    }

    private void Failed(string why)
    {
        _download = null;
        GD.PushWarning($"[pack] download failed: {why}");
        if (_ask == null) return;
        _retry = why;
        _ask = _ask with { Message = $"{why} Check the connection and try again, or keep playing without the realistic textures." };
    }

    private void Close()
    {
        _ask = null;
        _retry = null;
        _modal = null;
        if (_mouse is { } mouse) MouseCapture.Mode = mouse;
        _mouse = null;
    }
}
