using System;
using System.Runtime.InteropServices;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// A test's window opens behind the others (#2747). <c>display/window/size/no_focus</c>, which every
/// test's <c>test_window.cfg</c> sets (#1378), keeps the focus where it is, but Windows shows such a
/// window in front of the one a person works in: a window that never activates escapes the rule that
/// keeps a background program's window behind. Nothing can move it while Godot starts (up to 10 s on a
/// busy machine), so <c>test_window.cfg</c> also starts it minimized, and it is shown here, already at the
/// bottom of the stack. It stays there: Godot's later size and style changes leave the order alone, and
/// Windows keeps drawing a covered window.
/// Rule note: docs/notes/core/windows-launch-focus.md.
/// </summary>
public static class BackgroundWindow
{
    private const int Bottom = 1; // HWND_BOTTOM: also drops an always-on-top flag
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;
    private const int ShowNoActivate = 4;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    /// <summary>Called as early as the game's code runs: a minimized window draws nothing until then.</summary>
    public static void ShowBehind()
    {
        if (!OperatingSystem.IsWindows() || DisplayServer.GetName() == "headless") return;
        if (!ProjectSettings.GetSetting("display/window/size/no_focus", false).AsBool()) return;
        var window = new IntPtr(DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle));
        if (window == IntPtr.Zero) return;
        if (IsIconic(window)) ShowWindow(window, ShowNoActivate);
        // same thread, before anything is drawn: the window is never seen in front
        if (!SetWindowPos(window, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate))
            GD.PushWarning($"[window] a test's window could not go behind the others: error {Marshal.GetLastWin32Error()}");
    }
}
