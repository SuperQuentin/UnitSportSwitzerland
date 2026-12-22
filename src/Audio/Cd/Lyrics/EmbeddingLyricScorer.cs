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
    private const int Batch = 8, MaxTokens = 128;
    private const long PadId = 1;   // XLM-R; masked anyway

    private readonly InferenceSession _session;
    private readonly SentencePieceTokenizer _tokenizer;
    private readonly AxisProjection[] _axes;

    public string Name { get; }

    /// <summary>The scorer of a fetched model (<c>minilm</c> or <c>mpnet</c>), else null: files missing, or a phone.</summary>
    public static EmbeddingLyricScorer? TryCreate(LyricConfig config, string model = Default, CancellationToken ct = default)
    {
        if (Core.Platform.IsMobile || model is not ("minilm" or "mpnet")) return null;
        string dir = Path.Combine(LyricModels.Root, model);
        string onnx = Path.Combine(dir, "model.onnx"), tokens = Path.Combine(dir, "tokenizer.json");
        return File.Exists(onnx) && File.Exists(tokens) ? new EmbeddingLyricScorer(config, model, onnx, tokens, ct) : null;
    }

    private EmbeddingLyricScorer(LyricConfig config, string model, string onnx, string tokens, CancellationToken ct)
    {
        Name = "embed-" + model;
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
            float[] Centroid(IReadOnlyDictionary<string, string[]> phrases)
            {
                var all = Embed(LyricConfig.AnchorLanguages.SelectMany(l => phrases[l]).ToArray(), ct);
                var mean = new float[all[0].Length];
                foreach (var v in all)
                    for (int i = 0; i < mean.Length; i++) mean[i] += v[i] / all.Length;
                return mean;
            }
            var neutral = Centroid(config.Neutral);
            _axes = config.Axes.Select(a => new AxisProjection(Centroid(a.Positive), Centroid(a.Negative), neutral)).ToArray();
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
