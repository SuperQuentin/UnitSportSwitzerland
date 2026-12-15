using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>One line of <c>llama-server --list-devices</c>: <c>Vulkan0: NVIDIA GeForce RTX 2080 Ti (11264 MiB, 10140 MiB free)</c>.</summary>
public readonly record struct LlamaDevice(string Name, string Description, long TotalMiB, long FreeMiB);

/// <summary>
/// The GPU the local llama-server runs on (#2377). Without one llama.cpp quietly runs on the CPU (5 s or more a turn), and with several it
/// splits the model over them: so one device is chosen first and passed as <c>--device</c> with <c>--split-mode none</c>.
/// </summary>
public static partial class LlamaDevices
{
    [GeneratedRegex(@"^\s+(?<name>[^\s:]+): (?<text>.+) \((?<total>\d+) MiB, (?<free>\d+) MiB free\)\s*$", RegexOptions.Multiline)]
    private static partial Regex Line();

    /// <summary>The devices the program printed. Anything else in the output, and a CPU entry, is not one.</summary>
    public static List<LlamaDevice> Parse(string? output)
    {
        var found = new List<LlamaDevice>();
        foreach (Match m in Line().Matches(output ?? ""))
        {
            string name = m.Groups["name"].Value;
            if (name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase)) continue;
            found.Add(new(name, m.Groups["text"].Value, long.Parse(m.Groups["total"].Value, CultureInfo.InvariantCulture),
                long.Parse(m.Groups["free"].Value, CultureInfo.InvariantCulture)));
        }
        return found;
    }

    /// <summary>The device with the most free memory that has <paramref name="needMiB"/> free, or null.</summary>
    public static LlamaDevice? Choose(IEnumerable<LlamaDevice> devices, long needMiB)
    {
        LlamaDevice? best = null;
        foreach (var d in devices)
            if (d.FreeMiB >= needMiB && (best == null || d.FreeMiB > best.Value.FreeMiB)) best = d;
        return best;
    }
}
