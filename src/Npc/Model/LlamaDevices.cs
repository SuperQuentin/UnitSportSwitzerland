using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>One line of <c>llama-server --list-devices</c>: <c>Vulkan0: NVIDIA GeForce RTX 2080 Ti (11264 MiB, 10140 MiB free)</c>.</summary>
public readonly record struct LlamaDevice(string Name, string Description, long TotalMiB, long FreeMiB);

/// <summary>What the game itself renders on (Godot's adapter): its name and whether it is a discrete or an integrated GPU.</summary>
public enum AdapterKind { Unknown, Discrete, Integrated }

public readonly record struct GpuAdapter(string Name, AdapterKind Kind);

/// <summary>The machine the model would run on, as values so the rule stays pure: Apple Silicon is a Mac on Arm, with its memory shared by the GPU.</summary>
public readonly record struct HostInfo(bool Mac, bool Arm64, long TotalMemoryBytes)
{
    public bool AppleSilicon => Mac && Arm64;

    /// <summary>This machine. <c>TotalAvailableMemoryBytes</c> is the physical memory (less a container's limit).</summary>
    public static HostInfo Current => new(OperatingSystem.IsMacOS(),
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64,
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
}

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

    /// <summary>OpenGL appends "/PCIe/SSE2" to a name: either one containing the other is the same GPU.</summary>
    public static bool Same(string a, string b) =>
        a.Length > 0 && b.Length > 0 && (a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The devices that may run the model. llama.cpp does not say which are integrated (their shared memory would win on size), so the
    /// game's own adapter decides: a discrete one allows only itself, an integrated one is left out, unknown (or headless) allows all.
    /// </summary>
    public static List<LlamaDevice> Allowed(IEnumerable<LlamaDevice> devices, GpuAdapter adapter)
    {
        if (string.IsNullOrEmpty(adapter.Name) || adapter.Kind == AdapterKind.Unknown) return devices.ToList();
        bool discrete = adapter.Kind == AdapterKind.Discrete;
        return devices.Where(d => Same(d.Description, adapter.Name) == discrete).ToList();
    }

    /// <summary>
    /// Apple Silicon needs this much TOTAL system memory (GiB) for the local model: the GPU shares it. Not measured: the macOS PR measures it
    /// (docs/notes/npc/model-connection.md, untested on a Mac).
    /// </summary>
    public const long AppleMinMemoryGiB = 16;

    /// <summary>
    /// The device to run on, or why there is none. Apple Silicon has its own rule (Godot may call its GPU integrated, and its "free video
    /// memory" is the system's): enough total memory, then the listed Metal device as it is. An Intel Mac has no local model. Everywhere else:
    /// <see cref="Allowed"/> and <see cref="Choose"/>.
    /// </summary>
    public static (LlamaDevice? Device, string Why) Pick(IReadOnlyList<LlamaDevice> listed, GpuAdapter adapter, long needMiB, HostInfo host)
    {
        if (host.Mac && !host.Arm64) return (null, "local: needs a Mac with Apple Silicon");
        if (host.AppleSilicon)
        {
            if (host.TotalMemoryBytes < AppleMinMemoryGiB * (1L << 30))
                return (null, $"local: needs {AppleMinMemoryGiB} GB of memory on a Mac (this one has {host.TotalMemoryBytes >> 30} GB)");
            return listed.Count == 0 ? (null, "local: no usable GPU") : (listed[0], "");
        }
        var devices = Allowed(listed, adapter);
        if (Choose(devices, needMiB) is { } best) return (best, "");
        return (null, listed.Count == 0 ? "local: no usable GPU"
            : devices.Count == 0 ? $"local: no listed GPU is the game's {adapter.Kind.ToString().ToLowerInvariant()} adapter {adapter.Name}"
            : $"local: no GPU has {needMiB} MiB free (best: {devices.Max(d => d.FreeMiB)} MiB)");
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
