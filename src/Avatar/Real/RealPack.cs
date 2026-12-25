using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>
/// The realistic styles' human parts (#309, docs/notes/avatar/realistic-people.md): <c>assets/realistic/people/people.bin</c>, written by
/// <c>tools/realistic/people/build_people.py</c>. A JSON head (name, type, shape, offset), then raw arrays. No engine call in here.
/// </summary>
public sealed class RealPack
{
    private readonly byte[] _data;
    private readonly int _base;
    private readonly Dictionary<string, (string Kind, int[] Shape, int At)> _head = new();

    public RealPack(byte[] data)
    {
        if (data.Length < 8 || data[0] != 'P' || data[1] != 'P' || data[2] != 'L' || data[3] != '1') throw new InvalidDataException("not a people pack (a Git LFS pointer?)");
        _data = data;
        int n = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        _base = 8 + n;
        using var doc = JsonDocument.Parse(data.AsMemory(8, n));
        foreach (var e in doc.RootElement.EnumerateObject())
            _head[e.Name] = (e.Value[0].GetString()!, e.Value[1].EnumerateArray().Select(x => x.GetInt32()).ToArray(), e.Value[2].GetInt32());
    }

    public bool Has(string name) => _head.ContainsKey(name);
    public int[] Shape(string name) => _head[name].Shape;

    public byte[] Bytes(string name)
    {
        var (_, shape, at) = _head[name];
        return _data.AsSpan(_base + at, shape[0]).ToArray();
    }

    public string[] Names(string name) => JsonSerializer.Deserialize<string[]>(Bytes(name))!;

    public float[] Floats(string name)
    {
        var (kind, shape, at) = _head[name];
        int n = 1;
        foreach (int s in shape) n *= s;
        var o = new float[n];
        var raw = _data.AsSpan(_base + at);
        switch (kind)
        {
            case "f32": MemoryMarshal.Cast<byte, float>(raw[..(n * 4)]).CopyTo(o); break;
            case "f16":
                var h = MemoryMarshal.Cast<byte, Half>(raw[..(n * 2)]);
                for (int i = 0; i < n; i++) o[i] = (float)h[i];
                break;
            case "u8": for (int i = 0; i < n; i++) o[i] = raw[i]; break;
            default: throw new InvalidDataException($"{name} is {kind}");
        }
        return o;
    }

    public int[] Ints(string name)
    {
        var (_, shape, at) = _head[name];
        int n = shape[0] * shape[1];
        var u = MemoryMarshal.Cast<byte, ushort>(_data.AsSpan(_base + at, n * 2));
        var o = new int[n];
        for (int i = 0; i < n; i++) o[i] = u[i];
        return o;
    }

    /// <summary>An array of points, its first dimensions run together.</summary>
    public Vector3[] Points(string name)
    {
        var f = Floats(name);
        var o = new Vector3[f.Length / 3];
        for (int i = 0; i < o.Length; i++) o[i] = new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
        return o;
    }

    public Vector2[] Pairs(string name)
    {
        var f = Floats(name);
        var o = new Vector2[f.Length / 2];
        for (int i = 0; i < o.Length; i++) o[i] = new Vector2(f[i * 2], f[i * 2 + 1]);
        return o;
    }
}
