#if DEBUG
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Godot;

namespace UnitSport.Styles;

/// <summary>
/// Tuning a style in the running game (#2729, docs/notes/styles/look-lab.md): shaders read again from disk with their
/// includes, and the look's own numbers set over what <see cref="StyleKit"/> gives. A launch of the real world costs
/// minutes and a turn in the machine's queue, a line here a second. Editor builds only; nothing is saved: what is
/// right is then written into the code.
/// </summary>
public static class LookLab
{
    public const string Usage = "Usage: /look [reset | halls.shade 0|1 | day.sun real|fixed | day.date 2027-07-15 | env.<property> v | sky.<property> v | sun.<property> v | <role>.<uniform> v | global.<uniform> v] (v: 1.2, 0.1,0.2,0.3, true, or a picture's path)";

    /// <summary><c>/look halls.shade 0</c>: a terminal's inner walls without their shadow, to see and to measure what it does (#3349).</summary>
    internal static bool HallShade { get; private set; } = true;

    private static readonly Dictionary<(string Group, string Name), string> Set = new();
    private static readonly Dictionary<string, Shader> Reloaded = new();
    private static bool _failed;

    /// <summary>What each number was before a line set it: <c>/look reset</c> puts it back, so one lane's trial never shows in the next one's.</summary>
    private static readonly Dictionary<(GodotObject On, string Name), Variant> Before = new();

    private static void Put(GodotObject on, string name, Variant value)
    {
        if (on is ShaderMaterial m)
        {
            Before.TryAdd((on, name), m.GetShaderParameter(name));
            m.SetShaderParameter(name, value);
        }
        else
        {
            Before.TryAdd((on, name), on.Get(name));
            on.Set(name, value);
        }
    }

    private static void PutBack()
    {
        foreach (var ((on, name), value) in Before)
        {
            if (!GodotObject.IsInstanceValid(on)) continue;
            if (on is ShaderMaterial m) m.SetShaderParameter(name, value);
            else on.Set(name, value);
        }
        Before.Clear();
    }

    /// <summary>The shader read from disk in place of <paramref name="path"/>'s, if it was reloaded.</summary>
    internal static Shader? Override(string path) => Reloaded.GetValueOrDefault(path);

    /// <summary>
    /// Reads every shader the live materials use again from <paramref name="root"/> (a checkout's folder; null: this
    /// one's), its includes written into it, so an edit in another worktree can be seen too. With <paramref name="only"/>
    /// (names, comma between) just the shaders whose file name holds one: a lane's own, beside the others as built. The
    /// count, or what failed.
    /// </summary>
    internal static string Reload(IEnumerable<string> paths, string? root, string? only)
    {
        root ??= ProjectSettings.GlobalizePath("res://");
        int n = 0;
        foreach (string path in new HashSet<string>(paths))
        {
            if (only != null && !System.Array.Exists(only.Split(','), o => Path.GetFileName(path).Contains(o, System.StringComparison.OrdinalIgnoreCase))) continue;
            string file = Path.Combine(root, path["res://".Length..]);
            if (!File.Exists(file)) return $"No {file}.";
            try { Reloaded[path] = new Shader { ResourceName = path, Code = Inline(file, root, 0) }; }
            catch (IOException e) { return $"{path}: {e.Message}"; }
            n++;
        }
        GD.Print($"[look] reloaded {n} shaders from {root}");
        return $"Reloaded {n} shaders.";
    }

    /// <summary>The file with every <c>#include</c> of the project replaced by its text (their own guards hold).</summary>
    private static string Inline(string file, string root, int depth)
    {
        if (depth > 12) throw new IOException($"includes nest too deep at {file}");
        var sb = new StringBuilder();
        foreach (string line in File.ReadAllLines(file))
        {
            string t = line.TrimStart();
            if (t.StartsWith("#include") && t.IndexOf("res://", System.StringComparison.Ordinal) is var at and >= 0)
                sb.AppendLine(Inline(Path.Combine(root, t[(at + 6)..t.LastIndexOf('"')]), root, depth + 1));
            else sb.AppendLine(line);
        }
        return sb.ToString();
    }

    /// <summary>The reply to a <c>/look</c> line, or null when the line is another command.</summary>
    public static string? Run(string text)
    {
        string[] p = text.Split(' ', 3, System.StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0 || p[0] != "/look") return null;
        if (p.Length == 1) return Set.Count == 0 ? Usage : string.Join("  ", System.Linq.Enumerable.Select(Set, s => $"{s.Key.Group}.{s.Key.Name} {s.Value}"));
        if (p[1] == "reset")
        {
            Set.Clear();
            PutBack();
            _failed = false;
            Reloaded.Clear();
            StyleKit.Reconfigure();
            return "Look as built.";
        }
        int dot = p[1].IndexOf('.');
        if (p.Length != 3 || dot <= 0) return Usage;
        string group = p[1][..dot].ToLowerInvariant(), name = p[1][(dot + 1)..];
        // the engine knows its own properties in snake case only; the C# name is what one reads in the code
        if (group is "env" or "sun") name = name.ToSnakeCase();
        if (group == "halls" && name == "shade")
        {
            HallShade = p[2].Trim() != "0";
            return $"halls.shade = {HallShade}";
        }
        if (group is not ("env" or "sky" or "sun" or "global" or "day") && !System.Enum.TryParse<MaterialRole>(group, true, out _)) return Usage;
        if (group == "day") return Day(name, p[2].Trim());
        Set[(group, name)] = p[2].Trim();
        _failed = false;
        GD.Print($"[look] {p[1]} {p[2]}");
        if (group == "global") RenderingServer.GlobalShaderParameterSet(name, Parse(p[2], Variant.Type.Float));
        else if (group is not ("env" or "sky" or "sun")) StyleKit.Reconfigure();
        return $"{p[1]} = {p[2]}";
    }

    /// <summary>
    /// The day the sun is read on, kept by a reset: a <c>--shot-queue</c> run stands under the fixed sun (62° due south at
    /// noon) unless it says so, and a photo's hour then means nothing.
    /// </summary>
    private static string Day(string name, string value)
    {
        if (name == "sun" && value is ("real" or "fixed")) World.SunPath.Model = value == "real" ? World.SunModel.Real : World.SunModel.Fixed;
        else if (name == "date" && System.DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            World.SunPath.Today = () => date;
        else return Usage;
        GD.Print($"[look] day.{name} {value}");
        return $"day.{name} = {value}";
    }

    /// <summary>The numbers set for a material of <paramref name="role"/>, last, over the style's own.</summary>
    internal static void Apply(ShaderMaterial m, MaterialRole role)
    {
        foreach (var ((group, name), value) in Set)
        {
            if (!group.Equals(role.ToString(), System.StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var u in m.Shader.GetShaderUniformList())
                if (u.AsGodotDictionary() is var d && d["name"].AsString() == name)
                    Put(m, name, Parse(value, d["type"].As<Variant.Type>()));
        }
    }

    /// <summary>Each frame after <see cref="StyleKit.DriveEnvironment"/>, over what it wrote.</summary>
    internal static void Drive(Godot.Environment env, DirectionalLight3D? sun)
    {
        if (Set.Count == 0 || _failed) return;
        foreach (var ((group, name), value) in Set)
        {
            GodotObject? on = group switch { "env" => env, "sky" => env.Sky?.SkyMaterial, "sun" => sun, _ => null };
            if (on == null) continue;
            if (on is ShaderMaterial sky) { Put(sky, name, Parse(value, Variant.Type.Float)); continue; }
            var was = on.Get(name);
            if (was.VariantType == Variant.Type.Nil)
            {
                GD.PrintErr($"[look] no {group}.{name}");
                _failed = true;
                return;
            }
            Put(on, name, Parse(value, was.VariantType));
        }
    }

    private static readonly Dictionary<string, Texture2D> Pictures = new();

    private static Variant Parse(string v, Variant.Type type)
    {
        var inv = CultureInfo.InvariantCulture;
        if (v is "true" or "false") return v == "true";
        if (type == Variant.Type.Object || v.Contains('/')) return Picture(v);
        string[] n = v.Split(',');
        var f = new float[n.Length];
        for (int i = 0; i < n.Length; i++)
            if (!float.TryParse(n[i], NumberStyles.Float, inv, out f[i])) return default;
        return (type, f.Length) switch
        {
            (Variant.Type.Int, 1) => (int)f[0],
            (Variant.Type.Bool, 1) => f[0] != 0,
            (_, 1) => f[0],
            (_, 2) => new Vector2(f[0], f[1]),
            (Variant.Type.Vector3, _) => new Vector3(f[0], f[1], f[2]),
            (_, 3) => new Color(f[0], f[1], f[2]),
            _ => new Color(f[0], f[1], f[2], f[3]),
        };
    }

    private static Texture2D? Picture(string file)
    {
        if (Pictures.TryGetValue(file, out var t)) return t;
        if (Image.LoadFromFile(file) is not { } image) return null;
        image.GenerateMipmaps();
        return Pictures[file] = ImageTexture.CreateFromImage(image);
    }
}
#endif
