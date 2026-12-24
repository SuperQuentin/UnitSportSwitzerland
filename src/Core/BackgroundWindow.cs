using System;
using System.Runtime.InteropServices;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// A test's window opens behind the others (#2747). <c>display/window/size/no_focus</c>, which every
/// test's <c>test_window.cfg</c> sets (#1378), keeps the focus where it is, but Windows shows such a
/// window in front of the one a person works in: a window that never activates escapes the rule that
/// keeps a background program's window behind. Sent to the bottom of the stack once, it stays there:
/// Godot's later size and style changes leave the order alone. Windows keeps drawing a covered window.
/// Rule note: docs/notes/core/windows-launch-focus.md.
/// </summary>
public static class BackgroundWindow
{
    private const int Bottom = 1; // HWND_BOTTOM: also drops an always-on-top flag
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>Called as early as the game's code runs: until then the window shows its boot picture in front.</summary>
    public static void SendBehind()
    {
        if (!OperatingSystem.IsWindows() || DisplayServer.GetName() == "headless") return;
        if (!ProjectSettings.GetSetting("display/window/size/no_focus", false).AsBool()) return;
        var window = new IntPtr(DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle));
        if (window == IntPtr.Zero || !SetWindowPos(window, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate))
            GD.PushWarning($"[window] a test's window could not go behind the others: error {Marshal.GetLastWin32Error()}");
    }
}
