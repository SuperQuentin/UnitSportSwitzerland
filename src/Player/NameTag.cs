using Godot;
using UnitSport.Net;

namespace UnitSport.Player;

/// <summary>
/// The name over another player's head on every client (#1136), with "VR" or "MOBILE" under it
/// when they play on a headset or a phone (<see cref="FootPlayer.DeviceKind"/>). Drawn to 60 m like
/// a bot's tag (<c>Bots/BotTag</c>) and hidden by walls (depth-tested); a player out of sight is
/// not on this client at all (vision interest), so neither is their tag. The name is the server's
/// (<see cref="ChatManager.TagNames"/>), never one the player's own client claims.
/// </summary>
public partial class NameTag : Label3D
{
    /// <summary>Over the top of the head (<see cref="FootPlayer.HeadTop"/> is already just over it).</summary>
    private const float Lift = 0.2f;

    private readonly FootPlayer _body;
    private ChatManager? _chat;
    private string _name = "";
    private int _device = -1;
    private string _note = "";

    public NameTag(FootPlayer body)
    {
        _body = body;
        Name = "NameTag";
        // the same size on screen near or far: a world-sized name is unreadable past a few metres
        FixedSize = true;
        FontSize = 32;
        PixelSize = 0.0014f;
        OutlineSize = 10;
        OutlineModulate = new Color(0f, 0f, 0f, 0.85f);   // white on a pale sky needs a dark rim
        VerticalAlignment = VerticalAlignment.Bottom;     // the lines grow up from the head, never down over it
        AlphaCut = AlphaCutMode.OpaquePrepass;
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled;
        Shaded = false;
        VisibilityRangeEnd = 60f;
        CastShadow = ShadowCastingSetting.Off;
        TopLevel = true;   // placed at the head each frame: a rider's or a passenger's is not over the body's origin
        Styles.ZoomRanges.Track(this);
    }

    public override void _Ready()
    {
        _chat = _body.GetNodeOrNull<ChatManager>("../../" + ChatManager.NodeName);
        if (_chat != null) _chat.TagNamesReceived += OnNames;
        OnNames();
    }

    public override void _ExitTree()
    {
        if (_chat != null) _chat.TagNamesReceived -= OnNames;
    }

    private void OnNames()
    {
        string name = _chat != null && _chat.TagNames.TryGetValue(_body.GetMultiplayerAuthority(), out var n) ? n : "";
        if (name == _name) return;
        _name = name;
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (_body.DeviceKind != _device || _body.TagNote != _note)
        {
            _device = _body.DeviceKind;
            _note = _body.TagNote;
            Refresh();
        }
        // a box standing still is not a person to name (#3294)
        Visible = Text.Length > 0 && !(_body.InBox && !_body.BoxMoving);
        if (Visible) GlobalPosition = _body.HeadTop + Vector3.Up * Lift;
    }

    private void Refresh()
    {
        Text = Label(_name, _device);
        if (_note.Length > 0) Text += "\n" + _note;   // a shooting range's score (#2407)
        Visible = Text.Length > 0;
    }

    /// <summary>The tag's text: the name, and the device under it when it is not a computer.</summary>
    public static string Label(string name, int device) =>
        name.Length == 0 ? "" : device switch
        {
            FootPlayer.DeviceVr => $"{name}\nVR",
            FootPlayer.DeviceMobile => $"{name}\nMOBILE",
            _ => name,
        };
}
