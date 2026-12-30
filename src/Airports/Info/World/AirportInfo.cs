using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.Airports.Info;

/// <summary>
/// The information of the airports in a client's world (#2608): every standing terminal gets its boards and signs
/// (<see cref="TerminalInfo"/>), the player the speakers round them (<see cref="AirportVoice"/>). Clients only; nothing is sent.
/// See <c>docs/notes/world/airport-info.md</c>.
/// </summary>
public partial class AirportInfoNode : Node3D
{
    private readonly Dictionary<string, TerminalInfo> _infos = [];
    private double _next;
    private TerminalInfo? _near;

    public static AirportInfoNode? Instance { get; private set; }
    public AirportVoice Voice { get; private set; } = null!;
    public IReadOnlyDictionary<string, TerminalInfo> Infos => _infos;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        Name = "AirportInfo";
        AddChild(Voice = new AirportVoice());
    }

    /// <summary>The words and the look a place's airport has: its rules, its street's language.</summary>
    public static InfoSetting SettingAt(string code, GlobalPos at) => new(code, InfoWords.Languages(PlaceRules.LanguageAt(at)), PlaceRules.At(at).AirportSigns);

    public override void _Process(double delta)
    {
        if (AirportTerminals.Instance is not { } terminals || GetViewport()?.GetCamera3D() is not { } camera) return;
        if (GameClock.Now >= _next)
        {
            _next = GameClock.Now + 0.5;
            foreach (var (key, building) in terminals.Standing)
            {
                if (_infos.TryGetValue(key, out var had) && IsInstanceValid(had) && had.GetParent() == building) continue;
                foreach (var p in AirportTerminals.Known)
                    if (p.Key == key)
                    {
                        var setting = SettingAt(p.Site.Code, GlobalPos.FromEcef(p.Frame.Origin));
                        var info = TerminalInfo.Create(building.Shape.Plan, setting);
                        foreach (var l in building.Bridges.Landings) l.Signs(setting.Languages);
                        building.AddChild(info);
                        _infos[key] = info;
                    }
            }
            foreach (string gone in _infos.Where(i => !IsInstanceValid(i.Value)).Select(i => i.Key).ToList()) _infos.Remove(gone);
            _near = terminals.At(camera.GlobalPosition) is { } here ? _infos.GetValueOrDefault(here.Place.Key) : null;
        }
        Voice.Listen(IsInstanceValid(_near) ? _near : null, Audio.Ears.Of(this) ?? camera.GlobalPosition);
    }
}
