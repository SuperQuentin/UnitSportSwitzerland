using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// <c>--lyricfake &lt;go file&gt;</c> (tools/lyricnetcheck.sh): a made-up transcript and a counting scorer in place of
/// whisper and the embedder, so the queue, the gate, saving and replication are checked with no model. Never in an
/// export, and only for the checks' fixture CDs (<see cref="CdLibrary.IsFixture"/>): no real song is ever scored by it.
/// </summary>
internal static class LyricCheck
{
    public static bool On => !OS.HasFeature("template") && CmdArgs.Has("--lyricfake");

    public const string ScorerName = "check-fake-v1";

    /// <summary>The made-up words' marker: a check looks for it in what a client received.</summary>
    public const string Marker = "zz";

    // (axis, positive, from): six seconds of one token each, far enough apart on one axis for the cooldown
    private static readonly (int Axis, bool Positive, float From)[] Blocks =
        { (0, true, 2f), (1, false, 10f), (2, true, 18f), (3, true, 26f), (0, false, 34f), (2, false, 42f) };

    private static string Token(int axis, bool positive) => $"{Marker}{axis}{(positive ? 'p' : 'n')}";

    /// <summary>Waits for <paramref name="go"/> to appear (the check's first client is in by then), then "hears" the words.</summary>
    public static async Task<LyricTranscript> TranscribeAsync(string go, LyricConfig config, CancellationToken ct)
    {
        for (int i = 0; i < 2400 && !File.Exists(go); i++) await Task.Delay(100, ct);
        var words = Blocks.SelectMany(b => Enumerable.Range(0, 12).Select(i =>
            new LyricWord(b.From + 0.5f * i, b.From + 0.5f * i + 0.4f, Token(b.Axis, b.Positive)))).ToArray();
        return new LyricTranscript
        {
            Model = WhisperTranscriber.Model, Language = "en", Words = words, Gate = config.VocalGate, Languages = config.Languages,
        };
    }

    public sealed class Scorer : ILyricScorer
    {
        public string Name => ScorerName;

        public float[][] Score(IReadOnlyList<string> windows, CancellationToken ct) => windows.Select(w =>
        {
            var words = w.Split(' ');
            return Enumerable.Range(0, LyricConfig.AxisNames.Length).Select(a =>
                (words.Count(x => x == Token(a, true)) - words.Count(x => x == Token(a, false))) / (float)words.Length).ToArray();
        }).ToArray();

        public void Dispose() { }
    }
}
