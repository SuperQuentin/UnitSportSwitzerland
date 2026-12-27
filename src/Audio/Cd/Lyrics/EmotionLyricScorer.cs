using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// Scores text with a multilingual emotion classifier (mmBERT-small, 28 labels) through <see cref="EmotionMap"/>.
/// Only <c>--lyrictable</c> uses it, to compare with <see cref="EmbeddingLyricScorer"/>. About 1 GB: dispose it.
/// </summary>
public sealed class EmotionLyricScorer : ILyricScorer
{
    public const string Model = "emotions";
    /// <summary>Bump when the label map or the normalisation changes: it is in <see cref="Name"/>.</summary>
    private const int Algorithm = 1;
    private const long PadId = 0;

    private readonly InferenceSession _session;
    private readonly GemmaTokenizer _tokenizer;
    private readonly float[] _on;

    public string Name => $"emotion-mmbert-small-v{Algorithm}";

    /// <summary>Null on a phone, or with the files missing (<c>get-lyric-models.sh --emotions</c>).</summary>
    public static EmotionLyricScorer? TryCreate(LyricConfig config)
    {
        if (Core.Platform.IsMobile) return null;
        string dir = Path.Combine(LyricModels.Root, Model);
        string onnx = Path.Combine(dir, "model.onnx"), tokens = Path.Combine(dir, "tokenizer.json");
        return File.Exists(onnx) && File.Exists(tokens) ? new EmotionLyricScorer(config, onnx, tokens) : null;
    }

    private EmotionLyricScorer(LyricConfig config, string onnx, string tokens)
    {
        using (var s = File.OpenRead(tokens)) _tokenizer = new GemmaTokenizer(s);
        _on = config.Axes.Select(a => a.On).ToArray();
        _session = LyricOnnx.Open(onnx);
    }

    public float[][] Score(IReadOnlyList<string> windows, CancellationToken ct)
    {
        var result = new float[windows.Count][];
        for (int from = 0; from < windows.Count; from += LyricOnnx.Batch)
        {
            ct.ThrowIfCancellationRequested();
            var ids = windows.Skip(from).Take(LyricOnnx.Batch).Select(t => _tokenizer.Encode(t, LyricOnnx.MaxTokens)).ToArray();
            using var results = LyricOnnx.Run(_session, ids, PadId, out _);
            var logits = results.First(r => r.Name == "logits").AsTensor<float>().ToDenseTensor().Buffer.Span;
            for (int b = 0; b < ids.Length; b++)
                result[from + b] = EmotionMap.Score(logits.Slice(b * EmotionMap.Labels.Length, EmotionMap.Labels.Length), _on);
        }
        return result;
    }

    public void Dispose() => _session.Dispose();
}
