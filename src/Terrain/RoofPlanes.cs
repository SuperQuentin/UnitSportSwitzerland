using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A solid's pitched roof triangles by the face they lie in (#3484). Triangles of one flat face count as one whatever the
/// rounding: <see cref="RoofOverhangs.PitchedRoof"/>'s key alone split a face in two wherever a value lay beside a rounding
/// step (three faces out of four on a village's leaf), and an eave next to the split ran out past its corner. The biggest
/// triangle of a face stands for it: its key, its normal and its up-slope are the face's. One reader is one thread's scratch.
/// </summary>
public sealed class RoofPlanes
{
    /// <summary>Triangles lie in one face when their normals differ by no more than 3 degrees and their corners lie this close to its plane, m.</summary>
    public const float SameFace = 0.1f;
    private static readonly float SameWay = MathF.Cos(Mathf.DegToRad(3f));

    /// <summary>For a before and after only (<c>--roofcornersurvey</c>, or a picture with <c>--split-roof-faces</c>): each triangle keeps its own rounded key, as before #3484.</summary>
    internal static bool Off
#if GODOT
        = Core.CmdArgs.Has("--split-roof-faces")
#endif
        ;

    /// <summary>A face: its upward unit normal, its unit up-slope, its key, and a point of it.</summary>
    public readonly record struct Face(Vector3 Normal, Vector3 UpSlope, (int, int, int, int) Key, Vector3 At);

    private readonly List<Face> _faces = new();
    private int[] _of = [];
    // the pitched triangles, biggest first: minus the area as the sort's key, and each one's own plane
    private float[] _area = [];
    private int[] _tri = [];
    private Face[] _own = [];

    /// <summary>Reads the solid's shell: triangles of roof slope, and those above <paramref name="spireFrom"/> however steep.</summary>
    public void Read(Building b, float spireFrom = float.MaxValue)
    {
        _faces.Clear();
        if (_of.Length < b.ShellCount)
        {
            int room = Math.Max(b.ShellCount, 2 * _of.Length);
            (_of, _area, _tri, _own) = (new int[room], new float[room], new int[room], new Face[room]);
        }
        int count = 0;
        Array.Fill(_of, -1, 0, b.ShellCount);
        for (int t = 0; t < b.ShellCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            float len = n.Length();
            if (!(len > 1e-6f && Mathf.Abs(n.Y / len) >= BuildingTriangles.RoofNormalY) && (a.Y + c.Y + d.Y) / 3f <= spireFrom) continue;
            if (!RoofOverhangs.PitchedRoof(a, c, d, out var normal, out var up, out var key)) continue;
            _own[t] = new Face(normal, up, key, a);
            _area[count] = -len;
            _tri[count++] = t;
        }
        if (!Off) Array.Sort(_area, _tri, 0, count);
        for (int k = 0; k < count; k++)
        {
            int t = _tri[k], f = -1;
            ref readonly var own = ref _own[t];
            if (!Off)
            {
                var (a, c, d) = b.Tri(t);
                for (int i = 0; i < _faces.Count && f < 0; i++)
                    if (own.Normal.Dot(_faces[i].Normal) >= SameWay && Near(_faces[i], a) && Near(_faces[i], c) && Near(_faces[i], d)) f = i;
            }
            if (f < 0) { f = _faces.Count; _faces.Add(own); }
            _of[t] = f;
        }
    }

    private static bool Near(in Face f, Vector3 p) => Mathf.Abs(f.Normal.Dot(p - f.At)) <= SameFace;

    /// <summary>The face triangle <paramref name="t"/> of the last solid read lies in; false for a wall or a flat roof.</summary>
    public bool Of(int t, out Face face)
    {
        face = _of[t] < 0 ? default : _faces[_of[t]];
        return _of[t] >= 0;
    }
}
