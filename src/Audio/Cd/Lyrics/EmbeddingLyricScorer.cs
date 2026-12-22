using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// Scores text by where a multilingual sentence embedder (fp32 ONNX, mean pooling) puts it between each
/// axis's anchor phrases (<see cref="AxisProjection"/>). One instance per batch of work, then disposed:
/// the model holds about 1 GB.
/// </summary>
public sealed class EmbeddingLyricScorer : ILyricScorer
{
    public const string Default = "minilm";
    /// <summary>Bump when the scoring maths changes: it is in <see cref="Name"/>, so in the config hash.</summary>
    private const int Algorithm = 2;
    private const int Batch = 8, MaxTokens = 128;
    private const long PadId = 1;   // XLM-R; masked anyway

    private readonly InferenceSession _session;
    private readonly SentencePieceTokenizer _tokenizer;
    private readonly AxisProjection[] _axes;

    public string Name { get; }

    /// <summary>The scorer of a fetched model (<c>minilm</c> or <c>mpnet</c>), else null: files missing, or a phone.</summary>
    public static EmbeddingLyricScorer? TryCreate(LyricConfig config, string model = Default, CancellationToken ct = default)
    {
        if (!Available(model)) return null;
        var (onnx, tokens) = Files(model);
        return new EmbeddingLyricScorer(config, model, onnx, tokens, ct);
    }

    /// <summary>Whether this machine can score with <paramref name="model"/>: its files fetched, not a phone.</summary>
    public static bool Available(string model = Default)
    {
        if (Core.Platform.IsMobile || model is not ("minilm" or "mpnet")) return false;
        var (onnx, tokens) = Files(model);
        return File.Exists(onnx) && File.Exists(tokens);
    }

    /// <summary>The <see cref="Name"/> a scorer of <paramref name="model"/> will have, without loading it.</summary>
    public static string NameOf(string model = Default) => $"embed-{model}-v{Algorithm}";

    private static (string Onnx, string Tokens) Files(string model)
    {
        string dir = Path.Combine(LyricModels.Root, model);
        return (Path.Combine(dir, "model.onnx"), Path.Combine(dir, "tokenizer.json"));
    }

    private EmbeddingLyricScorer(LyricConfig config, string model, string onnx, string tokens, CancellationToken ct)
    {
        Name = NameOf(model);
        using (var s = File.OpenRead(tokens))
            _tokenizer = SentencePieceTokenizer.CreateFromTokenizerJson(s, addBeginningOfSentence: true, addEndOfSentence: true);
        // few threads: more were slower on short windows (spike)
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Min(4, VocalSeparator.Threads),
            InterOpNumThreads = 1,
        };
        _session = new InferenceSession(onnx, options);
        try
        {
            float[][] Anchors(IReadOnlyDictionary<string, string[]> phrases) =>
                Embed(LyricConfig.AnchorLanguages.SelectMany(l => phrases[l]).ToArray(), ct);
            var neutral = AxisProjection.Centroid(Anchors(config.Neutral));
            _axes = config.Axes.Select(a => new AxisProjection(Anchors(a.Positive), Anchors(a.Negative), neutral)).ToArray();
        }
        catch { _session.Dispose(); throw; }
    }

    public float[][] Score(IReadOnlyList<string> windows, CancellationToken ct) =>
        Embed(windows, ct).Select(v => _axes.Select(a => a.Score(v)).ToArray()).ToArray();

    /// <summary>Mean-pooled, L2-normalised sentence embeddings.</summary>
    private float[][] Embed(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var result = new float[texts.Count][];
        for (int from = 0; from < texts.Count; from += Batch)
        {
            ct.ThrowIfCancellationRequested();
            var ids = new List<int[]>(Batch);
            for (int i = from; i < Math.Min(from + Batch, texts.Count); i++)
            {
                var t = _tokenizer.EncodeToIds(texts[i]).ToArray();
                if (t.Length > MaxTokens) t = t.Take(MaxTokens - 1).Append(t[^1]).ToArray();
                ids.Add(t);
            }
            int count = ids.Count, length = ids.Max(t => t.Length);
            var shape = new[] { count, length };
            var input = new DenseTensor<long>(shape);
            var mask = new DenseTensor<long>(shape);
            for (int b = 0; b < count; b++)
                for (int k = 0; k < length; k++)
                {
                    input[b, k] = k < ids[b].Length ? ids[b][k] : PadId;
                    mask[b, k] = k < ids[b].Length ? 1 : 0;
                }
            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor("input_ids", input),
                NamedOnnxValue.CreateFromTensor("attention_mask", mask),
            };
            if (_session.InputMetadata.ContainsKey("token_type_ids"))
                inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(shape)));
            using var results = _session.Run(inputs);
            var output = results.First(r => r.Name is "token_embeddings" or "last_hidden_state").AsTensor<float>().ToDenseTensor();
            int width = output.Dimensions[2];
            var span = output.Buffer.Span;
            for (int b = 0; b < count; b++)
            {
                var v = new float[width];
                for (int k = 0; k < ids[b].Length; k++)
                    for (int h = 0; h < width; h++) v[h] += span[(b * length + k) * width + h];
                double norm = Math.Sqrt(v.Sum(x => (double)x * x));
                if (norm > 0) for (int h = 0; h < width; h++) v[h] = (float)(v[h] / norm);
                result[from + b] = v;
            }
        }
        return result;
    }

    public void Dispose() => _session.Dispose();
}
