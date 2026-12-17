using Godot;
using UnitSport.Net;

namespace UnitSport.PaintArena;

/// <summary>
/// The client's reveal and results (#2408 phase 2, step 15): a <see cref="PaintMatchScreen"/> exists exactly while this client is in the arena and its game is in the Reveal or the
/// Results phase. It is made and ended from the game's state alone, so a leave, a lobby that comes back, a server that drops and a late arrival all end up with the camera, the pointer
/// and the HUD handed back (<see cref="CloseScreen"/> is also called by <c>Leave</c>).
/// </summary>
public partial class PaintManager
{
    private PaintMatchScreen? _screen;

    /// <summary>The reveal or results screen, while one is up (a probe asks it).</summary>
    public PaintMatchScreen? Screen => _screen != null && IsInstanceValid(_screen) ? _screen : null;

    private void ScreenTick(double now)
    {
        if (LocalPlayer()?.CameraOrNull is { } eye && eye.Environment != ArenaNode.Sky()) eye.Environment = ArenaNode.Sky();   // whatever sets a camera's own environment (doors, portals) is put right
        var g = Mine;
        bool want = InMatch && Arena != null && g is { Phase: PaintPhase.Reveal or PaintPhase.Results };
        if (want && Screen == null) _screen = PaintMatchScreen.Begin(this, Arena!, _myTeam, Me, LocalPlayer());
        else if (!want && _screen != null) CloseScreen();
        if (want) Screen?.Tick(g!, now);
    }

    private void CloseScreen()
    {
        var s = _screen;
        _screen = null;
        if (s != null && IsInstanceValid(s)) s.Close();
    }

    /// <summary>A command as typed at the console (the screen's Leave).</summary>
    public void RunCommand(string command) => GetNodeOrNull<ChatManager>("../" + ChatManager.NodeName)?.Send(command);
}
