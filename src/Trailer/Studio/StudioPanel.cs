using System;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Trailer.Studio;

/// <summary>
/// The film studio's window (#3571): the address and who called, the running job, the script a client asks to film
/// with Approve and Reject, and the finished films. The only place an approval is given. Every text of a client's is a
/// plain Label. Mouse, keyboard and gamepad; no VR (a desktop tool).
/// </summary>
public partial class StudioPanel(StudioDirector director) : CanvasLayer
{
    private Label _client = null!, _job = null!;
    private Button _cancel = null!;
    private VBoxContainer _approval = null!, _films = null!;
    private int _clientSeen = -1, _approvalSeen = -1, _jobSeen = -1, _secondsSeen = -1;
    private string _stageSeen = "";

    private StudioService Service => director.Service;

    public override void _Ready()
    {
        var back = new PanelContainer { Theme = UiTheme.Get() };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(back);
        var all = UiKit.VBox(8);
        back.AddChild(all);

        var head = UiKit.HBox(16);
        head.AddChild(UiTheme.Title("Film studio"));
        _client = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        _client.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _client.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        head.AddChild(_client);
        all.AddChild(head);

        var job = UiKit.HBox(16);
        _job = UiKit.Text("No job.", UiTheme.FontSmall);
        _job.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _job.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _job.ClipText = true;
        job.AddChild(_job);
        _cancel = UiKit.Button("Cancel job", minWidth: 140);
        _cancel.Disabled = true;
        _cancel.Pressed += () => Service.Jobs.Cancel();
        job.AddChild(_cancel);
        all.AddChild(job);
        all.AddChild(UiKit.Line());

        var body = UiKit.HBox(16);
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        all.AddChild(body);
        _approval = UiKit.VBox(8);
        _approval.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _approval.SizeFlagsStretchRatio = 2.6f;
        body.AddChild(_approval);
        var (scroll, films) = UiKit.ScrollPage(8);
        _films = films;
        body.AddChild(scroll);

        all.AddChild(UiKit.Text(InputHints.Format("{ui_accept} press · Tab or the stick to move"), UiTheme.FontTiny, UiTheme.TextFaint));
    }

    public override void _Process(double delta)
    {
        if (director.ClientVersion != _clientSeen)
        {
            _clientSeen = director.ClientVersion;
            _client.Text = $"{director.Address}   ·   "
                + (director.Client.Length > 0 ? $"{ScriptOutline.Plain(director.Client)} has called" : "no client has called yet");
        }
        if (Service.Approvals.Version != _approvalSeen)
        {
            _approvalSeen = Service.Approvals.Version;
            BuildApproval();
        }
        bool changed = Service.Jobs.Version != _jobSeen;
        if (Service.Jobs.Current is { } job)
        {
            int seconds = (int)job.Seconds;
            if (changed || seconds != _secondsSeen || !ReferenceEquals(job.Stage, _stageSeen))
            {
                (_secondsSeen, _stageSeen) = (seconds, job.Stage);
                _job.Text = $"{job.Mode} of {job.Name}: {job.State.ToString().ToLowerInvariant()}, {seconds} s   {job.Stage}";
                _cancel.Disabled = job.State != JobState.Running;
            }
        }
        if (changed)
        {
            _jobSeen = Service.Jobs.Version;
            BuildFilms();
        }
    }

    private static void Clear(Node box)
    {
        foreach (var child in box.GetChildren())
        {
            box.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static Label Line(Container into, string text, int size = UiTheme.FontBody, Color? colour = null)
    {
        var label = UiKit.Text(ScriptOutline.Plain(text), size, colour, wrap: true);
        into.AddChild(label);
        return label;
    }

    private void BuildFilms()
    {
        Clear(_films);
        Line(_films, "Finished films", UiTheme.FontHeading);
        var films = Service.Films();
        if (films.Count == 0) Line(_films, "None yet.", UiTheme.FontSmall, UiTheme.TextDim);
        foreach (var (name, version, path) in films.Reverse())
        {
            var show = UiKit.Button($"{name} v{version}: show in folder");
            show.ClipText = true;
            show.Pressed += () => OS.ShellShowInFileManager(path);
            _films.AddChild(show);
        }
    }

    private void BuildApproval()
    {
        Clear(_approval);
        if (Service.Approvals.Pending is not { } request)
        {
            Line(_approval, "Nothing to approve.", UiTheme.FontHeading);
            Line(_approval, "When a client asks to film a script, it shows here to read first.", UiTheme.FontSmall, UiTheme.TextDim);
            foreach (var d in Service.Approvals.Decisions())
                Line(_approval, $"{d.Name} ({d.Hash[..12]}): {(d.Approved ? "approved" : "rejected")}", UiTheme.FontSmall,
                    d.Approved ? UiTheme.Good : UiTheme.Warn);
            return;
        }

        Line(_approval, "Approve this film?", UiTheme.FontHeading, UiTheme.Amber);
        var (scroll, rows) = UiKit.ScrollPage(4);
        scroll.FocusMode = Control.FocusModeEnum.All;
        scroll.DrawFocusBorder = true;
        // keyboard and pad read the whole of it: up and down scroll, and leave at either end
        scroll.GuiInput += e =>
        {
            int step = e.IsActionPressed("ui_down", true) ? 80 : e.IsActionPressed("ui_up", true) ? -80 : 0;
            if (step == 0) return;
            int from = scroll.ScrollVertical;
            scroll.ScrollVertical = from + step;
            if (scroll.ScrollVertical != from) scroll.AcceptEvent();
        };
        _approval.AddChild(scroll);
        Fill(rows, request);

        var buttons = UiKit.HBox(16);
        var reason = new LineEdit { PlaceholderText = "Why not (optional, the AI reads it)", MaxLength = 200, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var reject = UiKit.Button("Reject", minWidth: 140);
        var approve = UiKit.Button("Approve and allow filming", primary: true, minWidth: 220);
        string shown = request.Hash;
        reject.Pressed += () => Service.Approvals.Reject(shown, reason.Text);
        approve.Pressed += () => Service.Approvals.Approve(shown);
        // armed after a moment: a click or a key already on its way when the script appears decides nothing
        approve.Disabled = reject.Disabled = true;
        GetTree().CreateTimer(1.0).Timeout += () =>
        {
            if (IsInstanceValid(approve)) approve.Disabled = reject.Disabled = false;
        };
        buttons.AddChild(reason);
        buttons.AddChild(reject);
        buttons.AddChild(approve);
        _approval.AddChild(buttons);
        scroll.CallDeferred(Control.MethodName.GrabFocus);
    }

    /// <summary>What the person reads: every line said and drawn, where, the sources, the length, the stills.</summary>
    private void Fill(VBoxContainer rows, ApprovalRequest request)
    {
        var (film, _) = ScriptStore.Parse(request.Bytes, ScriptFilm.Catalogue);
        if (film == null) return;   // a request is only made for a script that checked
        Line(rows, film.Title, UiTheme.FontHeading);
        Line(rows, $"{film.Name}  ·  version {request.Hash[..12]}  ·  about {ScriptOutline.Seconds(film):F0} s  ·  "
            + (Service.HasVoice(film.Name) ? "voice recorded" : "no voice recorded"), UiTheme.FontSmall, UiTheme.TextDim);
        for (int i = 0; i < film.Scenes.Count; i++)
        {
            var scene = film.Scenes[i];
            rows.AddChild(UiKit.Spacer(8));
            Line(rows, $"Scene {i + 1}: {scene.Name}  ·  {ScriptOutline.Place(scene)}", UiTheme.FontSmall, UiTheme.Amber);
            foreach (string sentence in scene.Say) Line(rows, FilmScript.Spoken(sentence));
            if (ScriptOutline.Board(scene) is { Length: > 0 } board) Line(rows, "On the board: " + board, UiTheme.FontSmall, UiTheme.TextDim);
        }
        rows.AddChild(UiKit.Spacer(8));
        Line(rows, "Sources", UiTheme.FontSmall, UiTheme.Amber);
        if (film.Sources.Count == 0) Line(rows, "None.", UiTheme.FontSmall, UiTheme.TextDim);
        foreach (var source in film.Sources)
        {
            Line(rows, source.Text, UiTheme.FontSmall);
            Line(rows, source.Url, UiTheme.FontSmall, UiTheme.TextDim).AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        }
        rows.AddChild(UiKit.Spacer(8));
        Line(rows, "Stills", UiTheme.FontSmall, UiTheme.Amber);
        if (!Service.HasStillsOf(film.Name, request.Hash))
        {
            Line(rows, "No stills of this version.", UiTheme.FontSmall, UiTheme.TextDim);
            return;
        }
        for (int page = 1; director.Sheet(film.Name, page) is { } sheet; page++)
        {
            var image = new Image();
            if (image.LoadPngFromBuffer(sheet.Png) != Error.Ok) break;
            const float width = 460;
            rows.AddChild(new TextureRect
            {
                Texture = ImageTexture.CreateFromImage(image),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(width, width * image.GetHeight() / image.GetWidth()),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
        }
    }
}
