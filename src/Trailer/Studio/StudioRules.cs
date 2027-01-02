using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UnitSport.Trailer.Studio;

// Plain C#, no Godot: linked into the unit tests (StudioTests). The film studio's rules (#3571,
// docs/notes/trailer/studio-mcp.md): where scripts may be, what a client may pass, and who may film.

/// <summary>The scripts folder: a script is <c>&lt;name&gt;.json</c> in it, and nothing else is ever read or written for a client.</summary>
public sealed class ScriptStore(string dir)
{
    public const int MaxScripts = 200;

    public string Dir { get; } = Path.GetFullPath(dir);

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>The file of a script, null when the name is not one (so it can never leave the folder).</summary>
    public string? PathOf(string name)
    {
        if (!FilmScript.IsName(name)) return null;
        string path = Path.GetFullPath(Path.Combine(Dir, name + ".json"));
        return path.StartsWith(Dir + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path : null;
    }

    public IReadOnlyList<string> Names() => !Directory.Exists(Dir) ? [] :
        Directory.EnumerateFiles(Dir, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(FilmScript.IsName).OrderBy(n => n, StringComparer.Ordinal).ToList();

    /// <summary>A script's bytes, null when there is none or it is too large to be one.</summary>
    public byte[]? Read(string name)
    {
        if (PathOf(name) is not { } path) return null;
        var file = new FileInfo(path);
        return file.Exists && file.Length <= FilmScript.MaxBytes ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Writes a script that has been checked; false when the folder is full.</summary>
    public bool Write(string name, byte[] bytes)
    {
        string path = PathOf(name) ?? throw new ArgumentException("not a script name", nameof(name));
        Directory.CreateDirectory(Dir);
        if (!File.Exists(path) && Names().Count >= MaxScripts) return false;
        File.WriteAllBytes(path, bytes);
        return true;
    }

    /// <summary>Bytes read as a script: UTF-8, a byte order mark allowed.</summary>
    public static (FilmScript? Film, IReadOnlyList<ScriptProblem> Problems) Parse(byte[] bytes, FilmCatalogue catalogue)
    {
        string json;
        try { json = new UTF8Encoding(false, true).GetString(bytes); }
        catch (ArgumentException) { return (null, [new ScriptProblem("script", "is not UTF-8 text")]); }
        return FilmScript.Read(json.TrimStart('﻿'), catalogue);
    }
}

public enum ApprovalState { Pending, Approved, Rejected, Busy }

public sealed record ApprovalRequest(string Name, string Hash, byte[] Bytes);

public sealed record ApprovalDecision(string Name, string Hash, bool Approved, string Reason);

/// <summary>
/// Who may film: only the exact bytes a person approved with a click in this run, held here and never read from disk
/// again. <see cref="Approve"/> and <see cref="Reject"/> are the panel's buttons and nothing else calls them.
/// </summary>
public sealed class Approvals
{
    private readonly object _lock = new();
    private readonly Dictionary<string, ApprovalDecision> _decisions = new();
    private readonly Dictionary<string, byte[]> _approved = new();
    private ApprovalRequest? _pending;
    private int _version;

    /// <summary>Changes with every request and decision: the panel rebuilds on it.</summary>
    public int Version => _version;

    public ApprovalRequest? Pending { get { lock (_lock) return _pending; } }

    public ApprovalDecision? DecisionOf(byte[] bytes)
    {
        lock (_lock) return _decisions.GetValueOrDefault(ScriptStore.Hash(bytes));
    }

    public IReadOnlyList<ApprovalDecision> Decisions() { lock (_lock) return _decisions.Values.ToList(); }

    /// <summary>
    /// Puts these bytes before the person. A version already decided answers with that decision; one request waits at a
    /// time (<see cref="ApprovalState.Busy"/>), so that what is on screen is never swapped under the person's pointer.
    /// </summary>
    public ApprovalState Request(string name, byte[] bytes)
    {
        string hash = ScriptStore.Hash(bytes);
        lock (_lock)
        {
            if (_decisions.TryGetValue(hash, out var d)) return d.Approved ? ApprovalState.Approved : ApprovalState.Rejected;
            if (_pending != null) return _pending.Hash == hash ? ApprovalState.Pending : ApprovalState.Busy;
            _pending = new(name, hash, (byte[])bytes.Clone());
            _version++;
            return ApprovalState.Pending;
        }
    }

    /// <summary>The Approve button, for the script it showed (<paramref name="shownHash"/>).</summary>
    public bool Approve(string shownHash) => Decide(shownHash, true, "");

    /// <summary>The Reject button; the reason goes back to the client.</summary>
    public bool Reject(string shownHash, string reason) => Decide(shownHash, false, reason.Length > 200 ? reason[..200] : reason);

    private bool Decide(string hash, bool approved, string reason)
    {
        lock (_lock)
        {
            if (_pending is not { } p || p.Hash != hash) return false;
            _decisions[hash] = new(p.Name, hash, approved, reason);
            if (approved) _approved[hash] = p.Bytes;
            _pending = null;
            _version++;
            return true;
        }
    }

    /// <summary>The approved copy of exactly these bytes, null when a person has not approved them.</summary>
    public byte[]? ApprovedCopy(byte[] current)
    {
        lock (_lock) return _approved.GetValueOrDefault(ScriptStore.Hash(current));
    }
}

/// <summary>What a script comes to, without building it: its length, its shots, what the person reads before approving.</summary>
public static class ScriptOutline
{
    /// <summary>The film at a reading pace, s (the validator's measure; the recorded voice differs a little).</summary>
    public static double Seconds(FilmScript film) => film.Scenes.Sum(s =>
        SpeechTiming.Lay(s.Say.Select(FilmScript.Spoken).ToList()).Steps * SpeechTiming.Step + s.Hold);

    /// <summary>The shot numbers of each scene: one a view, at least one, numbered through the film from 1.</summary>
    public static IReadOnlyList<int[]> Shots(FilmScript film)
    {
        int next = 1;
        return film.Scenes.Select(s =>
        {
            var shots = Enumerable.Range(next, Math.Max(1, s.Views.Count)).ToArray();
            next += shots.Length;
            return shots;
        }).ToList();
    }

    public static bool Outdoors(FilmScript film) => film.Scenes.Any(s => s.Where != null);

    /// <summary>A client's text as one plain line: no control or format characters (a direction override hides a url).</summary>
    public static string Plain(string text) => new(text.Select(c =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format ? '?' : c).ToArray());

    /// <summary>Where a scene plays, for the person and the client.</summary>
    public static string Place(ScriptScene scene) => scene.Where is not { } w ? (scene.Night ? "the Workshop, at night" : "the Workshop")
        : string.Create(CultureInfo.InvariantCulture, $"{w.Place ?? "LV95"} ({w.East:F0}, {w.North:F0}), at {w.Hour:0.#} h, {w.Weather}");

    /// <summary>The words a scene draws on the board, empty when it draws none.</summary>
    public static string Board(ScriptScene scene) => string.Join(" / ", scene.Board.Select(b =>
        string.Join(" ", new[] { b.Value, b.Label, b.From, b.To.Length > 0 ? "> " + b.To : "", b.Text }
            .Concat(b.Bars.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Label} {x.Value}")))
            .Concat(b.Items).Where(t => t.Length > 0))));
}

/// <summary>Checks a tool call's arguments against its schema: a wrong or unknown one is an error, never a default.</summary>
public static class StudioArgs
{
    public static string? Problem(JsonElement args, JsonObject schema)
    {
        var properties = schema["properties"]!.AsObject();
        if (args.ValueKind != JsonValueKind.Object) return "arguments must be an object";
        foreach (var member in args.EnumerateObject())
        {
            if (properties[member.Name] is not JsonObject rule)
                return $"unknown argument \"{(member.Name.Length > 40 ? member.Name[..40] : member.Name)}\". Allowed: {string.Join(", ", properties.Select(p => p.Key))}";
            if (Value(member.Value, rule, member.Name) is { } wrong) return wrong;
        }
        if (schema["required"] is JsonArray required)
            foreach (var name in required.Select(r => r!.GetValue<string>()))
                if (!args.TryGetProperty(name, out _)) return $"\"{name}\" is missing";
        return null;
    }

    private static string? Value(JsonElement v, JsonObject rule, string name)
    {
        var types = rule["type"] is JsonArray a ? a.Select(t => t!.GetValue<string>()).ToArray() : [rule["type"]!.GetValue<string>()];
        string type = v.ValueKind switch
        {
            JsonValueKind.String => "string",
            JsonValueKind.Number => "integer",
            JsonValueKind.Array => "array",
            JsonValueKind.Object => "object",
            _ => "other",
        };
        if (!types.Contains(type)) return $"\"{name}\" must be of type {string.Join(" or ", types)}";
        int Bound(string key, int none) => rule[key]?.GetValue<int>() ?? none;
        if (type == "string" && v.GetString()!.Length > Bound("maxLength", int.MaxValue))
            return $"\"{name}\" is longer than {Bound("maxLength", 0)} characters";
        if (type == "integer" && (!v.TryGetInt32(out int i) || i < Bound("minimum", int.MinValue) || i > Bound("maximum", int.MaxValue)))
            return $"\"{name}\" must be a whole number from {Bound("minimum", int.MinValue)} to {Bound("maximum", int.MaxValue)}";
        if (type == "array")
        {
            if (v.GetArrayLength() > Bound("maxItems", int.MaxValue)) return $"\"{name}\" has more than {Bound("maxItems", 0)} entries";
            foreach (var item in v.EnumerateArray())
                if (Value(item, rule["items"]!.AsObject(), name + "[]") is { } wrong) return wrong;
        }
        return null;
    }
}
