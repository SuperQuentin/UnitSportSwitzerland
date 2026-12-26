using System;
using System.Collections.Generic;
using System.IO;

namespace UnitSport.Core;

/// <summary>
/// The one way to read a saved file (#2679). A store that does not read (not JSON, another shape, a disk error) used to load as
/// empty, and the next save then wrote that emptiness over the player's data. Here the bad file is first copied beside itself
/// (<c>bank.json.unreadable</c>, then <c>.unreadable.2</c>, ... never over an earlier copy) and an error names it. While no copy
/// can be made the file is held: <see cref="SaveQueue.WriteAtomic"/> refuses to write over it, trying the copy again at each save,
/// so the session goes on unsaved rather than the data lost.
/// Plain .NET, no Godot: <see cref="JsonStore.Load{T}"/> and <see cref="JsonStore.Read"/> are the game's entry points for <c>user://</c> paths.
/// </summary>
public static class StoreFile
{
    public const string Suffix = ".unreadable";

    /// <summary>Where the errors go; the game points it at <c>GD.PushError</c>. May be called from any thread.</summary>
    public static Action<string> LogError { get; set; } = Console.Error.WriteLine;

    /// <summary>The files that did not read and have no copy yet (full paths), and why they did not read.</summary>
    private static readonly Dictionary<string, string> Held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Hands the text of <paramref name="path"/> (an OS path) to <paramref name="load"/>, which throws when it is not what it
    /// should be. False when there is no file, or it did not read: it is then kept aside, and the caller starts empty.
    /// What <paramref name="load"/> throws never leaves here.
    /// </summary>
    public static bool Read(string path, Action<string> load)
    {
        path = Path.GetFullPath(path);
        lock (Held) Held.Remove(path);
        if (!File.Exists(path)) return false;
        try
        {
            load(File.ReadAllText(path));
            return true;
        }
        catch (Exception e)
        {
            KeepAside(path, e.Message);
            return false;
        }
    }

    /// <summary>
    /// Copies <paramref name="path"/> beside itself before something else replaces it, or holds it against every save when that
    /// fails. For a caller that finds out only later that a file it read is not usable; <see cref="Read"/> does it by itself.
    /// </summary>
    public static void KeepAside(string path, string why)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) return;
        try
        {
            string copy = Copy(path);
            LogError($"[store] {path} does not read: {why}. Kept as {copy}; starting without it");
        }
        catch (Exception e)
        {
            lock (Held) Held[path] = why;
            LogError($"[store] {path} does not read: {why}. No copy could be made ({e.Message}): nothing is saved over it until one can");
        }
    }

    /// <summary>
    /// Called before a file is replaced or deleted: throws when it is held and still cannot be copied aside.
    /// </summary>
    public static void BeforeReplace(string path)
    {
        path = Path.GetFullPath(path);
        lock (Held)
        {
            if (!Held.TryGetValue(path, out string? why)) return;
            if (File.Exists(path))
            {
                string copy;
                try { copy = Copy(path); }
                catch (Exception e)
                {
                    throw new IOException($"not saved over {path}: it did not read ({why}) and could not be copied aside ({e.Message})", e);
                }
                LogError($"[store] {path}: now kept as {copy}, saving again");
            }
            Held.Remove(path);
        }
    }

    /// <summary>The copy's path: a new one, or an earlier copy that already holds the same bytes (the same bad file at every start).</summary>
    private static string Copy(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        // written whole under another name, then moved: a full disk never leaves half a copy that looks like one
        string part = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            for (int n = 1; ; n++)
            {
                string copy = n == 1 ? path + Suffix : $"{path}{Suffix}.{n}";
                if (File.Exists(copy))
                {
                    if (new FileInfo(copy).Length == bytes.Length && File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes)) return copy;
                    continue;
                }
                if (!File.Exists(part)) File.WriteAllBytes(part, bytes);
                try { File.Move(part, copy, overwrite: false); }
                catch (IOException) when (File.Exists(copy)) { n--; continue; }   // another process took that name: look at it again
                return copy;
            }
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
        }
    }
}
