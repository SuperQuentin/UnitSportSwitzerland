#if DEBUG
using System;
using System.ComponentModel;
using System.Reflection;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// <c>/graphics ultra</c> or <c>/graphics RealShadows Low</c>: the realistic styles' options changed in the running game as
/// the menu does, without saving (#2791). For measuring them in one launch; editor builds only.
/// </summary>
public static class GraphicsCommand
{
    public const string Usage = "Usage: /graphics [low | medium | high | ultra | <option> <value>]";

    /// <summary>The reply to a <c>/graphics</c> line, or null when the line is another command.</summary>
    public static string? Run(string text)
    {
        string[] p = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0 || p[0] != "/graphics") return null;
        var s = GameSettings.Current;
        if (p.Length == 1) return $"{GraphicsPresets.Of(s.Real)}: {s.Real}";
        if (p.Length == 2)
        {
            if (!Enum.TryParse<GraphicsPreset>(p[1], true, out var preset) || GraphicsPresets.Options(preset) is not { } options) return Usage;
            s.Real = options;
        }
        else
        {
            if (typeof(RealSettings).GetProperty(p[1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is not { CanWrite: true } option) return Usage;
            try { option.SetValue(s, TypeDescriptor.GetConverter(option.PropertyType).ConvertFromInvariantString(p[2])); }
            catch (Exception e) when (e is FormatException or ArgumentException or NotSupportedException) { return Usage; }
        }
        GameSettings.NotifyChanged();
        return $"{GraphicsPresets.Of(s.Real)}: {s.Real}";
    }
}
#endif
