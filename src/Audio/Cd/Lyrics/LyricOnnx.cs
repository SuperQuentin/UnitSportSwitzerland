using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>What both text models share (#2552): the session's thread cap and a padded batch run.</summary>
internal static class LyricOnnx
{
    public const int Batch = 8, MaxTokens = 128;

    public static InferenceSession Open(string model)
    {
        // few threads: more were slower on short windows (spike)
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Min(4, VocalSeparator.Threads),
            InterOpNumThreads = 1,
        };
        return new InferenceSession(model, options);
    }

    /// <summary>One run over up to <see cref="Batch"/> token sequences, padded to the longest (<paramref name="length"/>).</summary>
    public static IDisposableReadOnlyCollection<DisposableNamedOnnxValue> Run(InferenceSession session,
        IReadOnlyList<int[]> ids, long pad, out int length)
    {
        length = ids.Max(t => t.Length);
        var shape = new[] { ids.Count, length };
        var input = new DenseTensor<long>(shape);
        var mask = new DenseTensor<long>(shape);
        for (int b = 0; b < ids.Count; b++)
            for (int k = 0; k < length; k++)
            {
                input[b, k] = k < ids[b].Length ? ids[b][k] : pad;
                mask[b, k] = k < ids[b].Length ? 1 : 0;
            }
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_ids", input),
            NamedOnnxValue.CreateFromTensor("attention_mask", mask),
        };
        if (session.InputMetadata.ContainsKey("token_type_ids"))
            inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(shape)));
        return session.Run(inputs);
    }
}
