using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// The one way to persist a JSON file: written to a unique <c>.part</c> next to it, then moved over it,
/// so a crash or a full disk mid-write leaves the previous file whole instead of a truncated one.
/// Callers keep their own try/catch: this throws like <see cref="File.WriteAllText(string, string?)"/>.
/// Reading goes through <see cref="Load{T}"/> or <see cref="Read"/>, which never throw: a file that does not read is kept
/// aside before the next save could replace it (<see cref="StoreFile"/>, #2679).
/// </summary>
public static class JsonStore
{
    /// <summary>Indented, default naming: shared so a save does not build new options each time.</summary>
    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Serializes <paramref name="value"/> (UTF-8, no BOM) to <paramref name="path"/>, an OS path or
    /// a <c>user://</c> one, creating its folder. <paramref name="options"/> null = compact, default naming.</summary>
    public static void Save<T>(string path, T value, JsonSerializerOptions? options = null) =>
        SaveText(path, JsonSerializer.Serialize(value, options));

    /// <summary><see cref="Save"/> for a store that writes its own JSON text.</summary>
    public static void SaveText(string path, string json) => SaveQueue.WriteAtomic(ProjectSettings.GlobalizePath(path), json);

    /// <summary>What <paramref name="path"/> holds, or a new <typeparamref name="T"/> when there is no file or it does not read (kept aside then).</summary>
    public static T Load<T>(string path, JsonSerializerOptions? options = null) where T : class, new()
    {
        T? value = null;
        Read(path, json => value = JsonSerializer.Deserialize<T>(json, options) ?? throw new JsonException("the file says null"));
        return value ?? new T();
    }

    /// <summary>
    /// Hands the text of <paramref name="path"/> to <paramref name="load"/>. Throw in there for anything the store cannot use
    /// (another shape, another version): the file is then kept aside. False when there is no file or it did not read.
    /// </summary>
    public static bool Read(string path, Action<string> load) => StoreFile.Read(ProjectSettings.GlobalizePath(path), load);

    /// <summary>
    /// Like <see cref="Save"/>, but only the serializing happens now (the snapshot: later changes to
    /// <paramref name="value"/> are not in it); the file is written by <see cref="SaveQueue"/>'s
    /// background writer, in order, last save per file wins, flushed on quit. For saves made while
    /// playing (a plant, a claim, a deposit). Serializing errors throw here; write errors go to
    /// <paramref name="onError"/>, on the writer thread.
    /// </summary>
    public static void SaveAsync<T>(string path, T value, JsonSerializerOptions? options = null, Action<Exception>? onError = null) =>
        SaveQueue.Enqueue(ProjectSettings.GlobalizePath(path), JsonSerializer.Serialize(value, options), onError);
}
