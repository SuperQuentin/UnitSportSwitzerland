using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Cd.Motion;

namespace UnitSport.Audio.Cd;

/// <summary>
/// The broad feel of a track, decided once by <see cref="BeatAnalyzer"/> when the CD is burnt.
/// Picks which dance moves the figures draw from (<c>Avatar.HumanMeshBuilder.ApplyDance</c>).
/// Replicated as an int: append only. <see cref="RatDance"/> is never analysed: the dance takes it
/// for the chess type beat (<see cref="CdLibrary.RatBeatId"/>, #370).
/// </summary>
public enum MusicStyle { Pop = 0, Rock = 1, Electronic = 2, HipHop = 3, Chill = 4, Folk = 5, RatDance = 6 }

/// <summary>
/// One burnt CD: the facts every peer needs to play it in time and dance to it. The audio itself
/// is <c>&lt;Id&gt;.ogg</c> beside <c>&lt;Id&gt;.json</c> in the server's CD directory
/// (<see cref="CdLibrary"/>), streamed to clients through <see cref="CdCache"/>.
/// </summary>
/// <param name="Duration">Seconds.</param>
/// <param name="Bpm">Tempo.</param>
/// <param name="BeatOffset">Seconds from the start of the file to the first beat.</param>
/// <param name="Energy">0..1, loudness of the track overall.</param>
/// <param name="Source">Where a CD the game burns itself comes from (<see cref="CdLibrary.RatBeatSource"/>), else empty.</param>
/// <param name="Analysis">Envelope, downbeat and sections (#725); null on a CD burnt before it, until the backfill.</param>
/// <param name="Lyrics">What its words lean to, when (#2552); null until scored, or with no lyric models where it was burnt.</param>
/// <param name="Videos">The videos its tracked performance was last made from (#3126), links only; null when none. Removing the performance keeps them.</param>
/// <param name="Motion">Its tracked performance (<see cref="MotionTrack"/>), what there is of it; null when it has none.</param>
public sealed record CdInfo(int Id, string Title, float Duration, float Bpm, float BeatOffset, MusicStyle Style, float Energy,
    string Source = "", [property: JsonPropertyName("analysis")] CdAnalysis? Analysis = null,
    [property: JsonPropertyName("lyrics"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LyricTimeline? Lyrics = null,
    [property: JsonPropertyName("motion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CdMotion? Motion = null,
    IReadOnlyList<TrackVideo>? Videos = null)
{
    // checked however it comes: from the JSON on disk, off the wire or from a run of the tracker
    private readonly IReadOnlyList<TrackVideo>? _videos = TrackVideo.Sane(Videos);

    /// <inheritdoc cref="CdInfo(int, string, float, float, float, MusicStyle, float, string, CdAnalysis?, LyricTimeline?, CdMotion?, IReadOnlyList{TrackVideo}?)" path="/param[@name='Videos']"/>
    [JsonPropertyName("videos"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TrackVideo>? Videos { get => _videos; init => _videos = TrackVideo.Sane(value); }

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Hard electronic (#2130, <see cref="HardDance"/>): derived from the analysis at load, never stored or sent.</summary>
    [JsonIgnore] public bool Hard => HardDance.Is(this);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static CdInfo? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<CdInfo>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>For an RPC argument: everything as plain variants.</summary>
    public Godot.Collections.Dictionary ToDict()
    {
        var d = new Godot.Collections.Dictionary
        {
            ["id"] = Id, ["title"] = Title, ["duration"] = Duration, ["bpm"] = Bpm,
            ["offset"] = BeatOffset, ["style"] = (int)Style, ["energy"] = Energy, ["source"] = Source,
        };
        if (Analysis != null) d["analysis"] = Analysis.ToDict();
        if (Lyrics != null)
        {
            var (t0, t1, kind, level) = LyricWire.Pack(Lyrics.Events);
            d["lyrics"] = new Godot.Collections.Dictionary { ["t0"] = t0, ["t1"] = t1, ["kind"] = kind, ["level"] = level, ["v"] = Lyrics.Version };
        }
        if (Motion is { } m)
            d["motion"] = new Godot.Collections.Dictionary
            {
                ["hash"] = m.Hash, ["bytes"] = m.Bytes, ["dance"] = m.Dance, ["lips"] = m.Lips, ["stage"] = m.Stage, ["cameras"] = m.Cameras, ["duration"] = m.Duration,
            };
        if (Videos != null)
        {
            var (url, title, used, why) = TrackVideo.Pack(Videos);
            d["videos"] = new Godot.Collections.Dictionary { ["url"] = url, ["title"] = title, ["used"] = used, ["why"] = why };
        }
        return d;
    }

    public static CdInfo FromDict(Godot.Collections.Dictionary d) => new(
        d["id"].AsInt32(), d["title"].AsString(), d["duration"].AsSingle(), d["bpm"].AsSingle(),
        d["offset"].AsSingle(), (MusicStyle)d["style"].AsInt32(), d["energy"].AsSingle(),
        d.TryGetValue("source", out var source) ? source.AsString() : "",
        d.TryGetValue("analysis", out var a) && a.VariantType == Godot.Variant.Type.Dictionary
            ? CdAnalysis.FromDict(a.AsGodotDictionary()) : null,
        d.TryGetValue("lyrics", out var l) && l.VariantType == Godot.Variant.Type.Dictionary
            ? LyricsFromDict(l.AsGodotDictionary()) : null,
        d.TryGetValue("motion", out var m) && m.VariantType == Godot.Variant.Type.Dictionary
            ? MotionFromDict(m.AsGodotDictionary()) : null,
        d.TryGetValue("videos", out var x) && x.VariantType == Godot.Variant.Type.Dictionary
            ? VideosFromDict(x.AsGodotDictionary()) : null);

    private static TrackVideo[]? VideosFromDict(Godot.Collections.Dictionary d) =>
        d.TryGetValue("url", out var u) && u.VariantType == Godot.Variant.Type.PackedStringArray
        && d.TryGetValue("title", out var t) && t.VariantType == Godot.Variant.Type.PackedStringArray
        && d.TryGetValue("used", out var s) && s.VariantType == Godot.Variant.Type.PackedByteArray
        && d.TryGetValue("why", out var w) && w.VariantType == Godot.Variant.Type.PackedStringArray
            ? TrackVideo.Unpack(u.AsStringArray(), t.AsStringArray(), s.AsByteArray(), w.AsStringArray())
            : null;

    private static CdMotion? MotionFromDict(Godot.Collections.Dictionary d)
    {
        float F(string key) => d.TryGetValue(key, out var v) ? v.AsSingle() : 0f;
        int I(string key) => d.TryGetValue(key, out var v) ? v.AsInt32() : 0;
        var m = new CdMotion(d.TryGetValue("hash", out var h) ? h.AsString() : "", I("bytes"), F("dance"), F("lips"), F("stage"), I("cameras"), F("duration"));
        return m.Valid ? m : null;
    }

    private static LyricTimeline? LyricsFromDict(Godot.Collections.Dictionary d)
    {
        var lyrics = d.TryGetValue("t0", out var t0) && t0.VariantType == Godot.Variant.Type.PackedFloat32Array
        && d.TryGetValue("t1", out var t1) && t1.VariantType == Godot.Variant.Type.PackedFloat32Array
        && d.TryGetValue("kind", out var kind) && kind.VariantType == Godot.Variant.Type.PackedByteArray
        && d.TryGetValue("level", out var level) && level.VariantType == Godot.Variant.Type.PackedByteArray
            ? LyricWire.Unpack(t0.AsFloat32Array(), t1.AsFloat32Array(), kind.AsByteArray(), level.AsByteArray())
            : null;
        if (lyrics != null && d.TryGetValue("v", out var v) && v.VariantType == Godot.Variant.Type.Int)
            lyrics.Version = LyricGate.VersionOrDefault(v.AsInt64());
        return lyrics;
    }

    /// <summary>One line for the UI and the logs: "Title · 128 bpm · Electronic · 3:42".</summary>
    public string Describe() =>
        $"{Title} · {Bpm.ToString("F0", CultureInfo.InvariantCulture)} bpm · {Style} · {(int)Duration / 60}:{(int)Duration % 60:D2}";
}
