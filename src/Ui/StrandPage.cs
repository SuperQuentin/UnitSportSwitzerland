using Godot;
using UnitSport.Adventure;

namespace UnitSport.Ui;

/// <summary>
/// The Journal's Likes tab (#3291): likes received and given, the most liked gadget and the last "while you were away" line.
/// Read from this player's <c>strand</c> section, redrawn when it changes.
/// </summary>
public partial class StrandPage : VBoxContainer
{
    private AdventureService? _service;

    public override void _EnterTree()
    {
        _service = AdventureService.Instance;
        if (_service != null) _service.SectionChanged += OnSection;
        Fill();
    }

    public override void _ExitTree()
    {
        if (_service != null) _service.SectionChanged -= OnSection;
        _service = null;
    }

    private void OnSection(string id) { if (id == StrandProgress.Section.Id) Fill(); }

    private void Fill()
    {
        foreach (var child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        AddThemeConstantOverride("separation", 8);
        var s = _service?.Mine.Get(StrandProgress.Section) ?? new StrandProgress();
        if (s.Received == 0 && s.Given == 0)
        {
            AddChild(UiKit.Text("No likes yet. Leave a gadget where others pass, or give one a thumbs-up.", UiTheme.FontBody, UiTheme.TextDim));
            return;
        }
        AddChild(UiKit.Section("Likes"));
        AddChild(UiKit.Text($"Received: {s.Received}", UiTheme.FontBody, UiTheme.Text));
        AddChild(UiKit.Text($"Given: {s.Given}", UiTheme.FontBody, UiTheme.Text));
        if (s.BestLikes > 0)
        {
            AddChild(UiKit.Section("Most liked gadget"));
            string where = s.BestPlace.Length > 0 ? $" at {s.BestPlace}" : "";
            AddChild(UiKit.Text($"Your {s.BestGadget}{where}: {s.BestLikes} {(s.BestLikes == 1 ? "like" : "likes")}", UiTheme.FontBody, UiTheme.Amber));
        }
        if (s.Away.Length > 0)
        {
            AddChild(UiKit.Section("Last time you were away"));
            var line = UiKit.Text(s.Away, UiTheme.FontBody, UiTheme.TextDim);
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            AddChild(line);
        }
    }
}
