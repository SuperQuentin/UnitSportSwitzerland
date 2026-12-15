using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Phone;

/// <summary>
/// The phone in a suit's eye, a real reflection (#2400): the pictures and the checks. <c>--eyeshots</c> is the quick look (pictures in
/// <c>test_output/eye_reflection/</c>); the checks run in <c>--phonecheck --shoulderchecks</c> (<see cref="EyesChecks"/>).
/// </summary>
public partial class PhoneProbe
{
    private const string EyeDir = "eye_reflection/";

    private async Task OpenInEyes(FootPlayer me, PhoneController phone, PhoneScreens.Page page = PhoneScreens.Page.Home)
    {
        if (!phone.IsOut) await Press(PlayerInput.Phone, 0.7);
        phone.Open(page);
        for (int i = 0; i < 60 && !(me.PhoneEyesWanted && me.PhoneCover >= 1f); i++) await Wait(0.1);
        await Wait(0.6);
    }

    private void SaveEyeCam(string file)
    {
        if (DisplayServer.GetName() == "headless" || me_EyePort() is not { } port) return;
        string path = ProjectSettings.GlobalizePath("res://test_output/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        port.GetTexture().GetImage().SavePng(path);
        Log($"eye camera {path}");
    }

    private FootPlayer? _eyeMe;
    private SubViewport? me_EyePort() => _eyeMe?.EyePort;

    /// <summary>The window point of a row of the Contacts list (a point of the inner screen, 0..1 across and down), through the reflection.</summary>
    private static Vector2? EyeWindowOf(FootPlayer me, Vector2 uv) => me.PhoneEyeWindowOf(uv);

    private async Task EyeShots(FootPlayer me, PhoneController phone)
    {
        _eyeMe = me;
        string tag = CmdArgs.Value("--tag") ?? "suit";
        await OpenInEyes(me, phone);
        Log($"eyes: {me.EyeReport()}");
        Shot($"{EyeDir}{tag}_home_standing.png");
        SaveEyeCam($"{EyeDir}{tag}_eyecam.png");
        // walking: the body goes on and the reflection with it
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.W, PhysicalKeycode = Godot.Key.W, Pressed = true });
        await Wait(0.8);
        Shot($"{EyeDir}{tag}_home_walking.png");
        Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.W, PhysicalKeycode = Godot.Key.W, Pressed = false });
        phone.Open(PhoneScreens.Page.Contacts);
        await Wait(0.8);
        var row = EyeWindowOf(me, new Vector2(0.5f, 0.42f));
        Log($"eyes: the Contacts row at {row?.ToString() ?? "none"}");
        if (row is { } at)
        {
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.5);
        }
        Shot($"{EyeDir}{tag}_contacts_cursor.png");
    }
}
