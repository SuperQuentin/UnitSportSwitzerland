using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (PaintNavTests; docs/notes/bots/paint-arena.md).

/// <summary>How a waypoint is reached from the one before: walked (ramps too), dropped to, or climbed up a painted wall as a marmot.</summary>
public enum PaintStep : byte { Walk, Drop, Climb }

/// <summary>
/// An arena's waypoint graph (#2590): one node per metre of every surface a body can stand on, the edges between neighbours (walk, drop, climb of a
/// paintable wall), made from the layout's solids once per layout, so it is as symmetric as the layout and never out of date. Arena-local.
/// Only nodes a player can reach from a spawn are kept. A* works in preallocated arrays: no allocation per search (one searcher at a time).
/// </summary>
public sealed class PaintNav
{
    public const float Spacing = 1f;
    private const float Radius = 0.3f, StepUp = 0.55f, MaxDrop = 3.6f, MaxClimb = 3.2f;

    public readonly record struct Edge(int To, PaintStep Step, float Cost);

    public ArenaLayout Layout { get; }
    private readonly Vector3[] _nodes;
    private readonly bool[] _platform;
    private readonly Edge[] _edges;
    private readonly int[] _first;            // edges of node i: _first[i] .. _first[i + 1]
    private readonly int[] _colFirst, _colNodes;
    private readonly int[] _twin;
    private readonly int _cols, _rows;

    public int Count => _nodes.Length;
    /// <summary>The node half a turn about the middle from <paramref name="i"/>: what the other team sees from its side.</summary>
    public int Twin(int i) => _twin[i];
    public Vector3 this[int i] => _nodes[i];
    /// <summary>On a spawn platform: left by dropping off, never climbed back to.</summary>
    public bool Platform(int i) => _platform[i];
    public ReadOnlySpan<Edge> EdgesOf(int i) => _edges.AsSpan(_first[i], _first[i + 1] - _first[i]);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ArenaLayout, Task<PaintNav>> Built = new();

    /// <summary>
    /// The layout's graph, built once on a worker thread (seconds on a busy PC): the server's main thread never waits for it, it asks
    /// <c>IsCompletedSuccessfully</c> and the bots stand until then.
    /// </summary>
    public static Task<PaintNav> Begin(ArenaLayout layout)
    {
        lock (Built) return Built.GetValue(layout, static l => Task.Run(() => new PaintNav(l)));
    }

    /// <summary>The graph, waited for: only where a wait freezes nobody (tests, the simulation's start).</summary>
    public static PaintNav Of(ArenaLayout layout) => Begin(layout).Result;

    private PaintNav(ArenaLayout layout)
    {
        Layout = layout;
        var b = layout.Bounds;
        _cols = (int)MathF.Round(b.Size.X / Spacing);
        _rows = (int)MathF.Round(b.Size.Z / Spacing);
        var columns = new List<int>[_cols * _rows];
        var all = new List<Vector3>();
        var platform = new List<bool>();
        var heights = new List<(float Y, bool Platform)>();
        for (int r = 0; r < _rows; r++)
            for (int c = 0; c < _cols; c++)
            {
                float x = b.Position.X + (c + 0.5f) * Spacing, z = b.Position.Z + (r + 0.5f) * Spacing;
                heights.Clear();
                foreach (var box in layout.Boxes)
                {
                    if (x <= box.Min.X || x >= box.Max.X || z <= box.Min.Z || z >= box.Max.Z) continue;
                    float y = Top(box, x, z);
                    if (y < -0.01f || y > 3.5f || !Clear(layout, x, y, z) || heights.Exists(h => MathF.Abs(h.Y - y) < 0.1f)) continue;
                    heights.Add((y, !box.Paintable && box.Tint != PaintTeam.None));
                }
                var list = columns[r * _cols + c] = new List<int>(heights.Count);
                foreach (var (y, p) in heights)
                {
                    list.Add(all.Count);
                    all.Add(new Vector3(x, y, z));
                    platform.Add(p);
                }
            }

        var edges = new List<Edge>[all.Count];
        // the costly part, and each node's list is its own: half the cores (the layout is only read), the rest stay the game's
        Parallel.For(0, _rows, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount / 2) }, r =>
        {
            for (int c = 0; c < _cols; c++)
                foreach (int from in columns[r * _cols + c])
                {
                    var list = edges[from] = new List<Edge>(8);
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if ((dr == 0 && dc == 0) || c + dc < 0 || c + dc >= _cols || r + dr < 0 || r + dr >= _rows) continue;
                            foreach (int to in columns[(r + dr) * _cols + c + dc])
                                if (Connect(layout, all[from], all[to], dr == 0 || dc == 0) is { } e) list.Add(e with { To = to });
                        }
                }
        });

        // only what a player standing at a spawn can get to
        var seen = new bool[all.Count];
        var queue = new Queue<int>();
        foreach (var spawns in new[] { layout.SpawnsA, layout.SpawnsB })
            foreach (var s in spawns)
                for (int i = 0; i < all.Count; i++)
                    if (!seen[i] && (all[i] - s.Position).LengthSquared() < 0.8f) { seen[i] = true; queue.Enqueue(i); }
        while (queue.Count > 0)
            foreach (var e in edges[queue.Dequeue()])
                if (!seen[e.To]) { seen[e.To] = true; queue.Enqueue(e.To); }

        var index = new int[all.Count];
        int n = 0;
        for (int i = 0; i < all.Count; i++) index[i] = seen[i] ? n++ : -1;
        _nodes = new Vector3[n];
        _platform = new bool[n];
        _first = new int[n + 1];
        var flat = new List<Edge>(n * 8);
        for (int i = 0; i < all.Count; i++)
        {
            if (index[i] < 0) continue;
            _nodes[index[i]] = all[i];
            _platform[index[i]] = platform[i];
            _first[index[i]] = flat.Count;
            foreach (var e in edges[i])
                if (index[e.To] >= 0) flat.Add(e with { To = index[e.To] });
        }
        _first[n] = flat.Count;
        _edges = flat.ToArray();

        _colFirst = new int[columns.Length + 1];
        var cn = new List<int>(n);
        for (int k = 0; k < columns.Length; k++)
        {
            _colFirst[k] = cn.Count;
            foreach (int i in columns[k])
                if (index[i] >= 0) cn.Add(index[i]);
        }
        _colFirst[columns.Length] = cn.Count;
        _colNodes = cn.ToArray();

        _g = new float[n];
        _came = new int[n];
        _mark = new int[n];
        _heap = new (float, int)[_edges.Length + 8];
        _twin = new int[n];
        for (int i = 0; i < n; i++) _twin[i] = Nearest(new Vector3(-_nodes[i].X, _nodes[i].Y, -_nodes[i].Z));
    }

    // ---- geometry ----------------------------------------------------------------------------------------------

    private static float Top(in ArenaBox box, float x, float z)
    {
        if (box.Ramp == ArenaRamp.None) return box.Max.Y;
        float along = box.Ramp switch
        {
            ArenaRamp.PosX => (x - box.Min.X) / box.Size.X, ArenaRamp.NegX => (box.Max.X - x) / box.Size.X,
            ArenaRamp.PosZ => (z - box.Min.Z) / box.Size.Z, _ => (box.Max.Z - z) / box.Size.Z,
        };
        return box.Min.Y + Math.Clamp(along, 0f, 1f) * box.Size.Y;
    }

    private static bool Solid(ArenaLayout layout, float x, float y, float z)
    {
        var p = new Vector3I((int)MathF.Round(x * 1000f), (int)MathF.Round(y * 1000f), (int)MathF.Round(z * 1000f));
        var boxes = layout.Boxes;
        for (int i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            // most boxes are elsewhere: said cheaply in metres before the exact test in millimetres (the graph asks millions of times)
            if (x < box.Min.X - 0.01f || x > box.Max.X + 0.01f || z < box.Min.Z - 0.01f || z > box.Max.Z + 0.01f || y < box.Min.Y - 0.01f || y > box.Max.Y + 0.01f) continue;
            if (box.Contains(p)) return true;
        }
        return false;
    }

    /// <summary>Room for a standing body with its feet at this point.</summary>
    public static bool Clear(ArenaLayout layout, float x, float y, float z)
    {
        for (int h = 0; h < 4; h++)
        {
            float up = y + (h == 0 ? 0.02f : h == 1 ? 0.45f : h == 2 ? 1.0f : 1.65f);
            if (Solid(layout, x, up, z)) return false;
            if (h == 0) continue;   // at the feet only the centre: a ramp or a step beside them is no obstacle
            if (Solid(layout, x + Radius, up, z) || Solid(layout, x - Radius, up, z) || Solid(layout, x, up, z + Radius) || Solid(layout, x, up, z - Radius)
                || Solid(layout, x + 0.21f, up, z + 0.21f) || Solid(layout, x - 0.21f, up, z - 0.21f) || Solid(layout, x + 0.21f, up, z - 0.21f) || Solid(layout, x - 0.21f, up, z + 0.21f))
                return false;
        }
        return true;
    }

    /// <summary>The highest surface under (x, y + 0.3, z), or -100.</summary>
    public static float Floor(ArenaLayout layout, float x, float y, float z)
    {
        float best = -100f;
        var boxes = layout.Boxes;
        for (int i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            if (x < box.Min.X || x > box.Max.X || z < box.Min.Z || z > box.Max.Z) continue;
            float top = Top(box, x, z);
            if (top <= y + 0.3f && top > best) best = top;
        }
        return best;
    }

    /// <summary>A straight walk from <paramref name="a"/> to <paramref name="b"/> (feet): floor all the way without a step, and room for the body.</summary>
    public static bool CanWalk(ArenaLayout layout, Vector3 a, Vector3 b)
    {
        float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
        int n = Math.Max(1, (int)MathF.Ceiling(len / 0.25f));
        float y = a.Y;
        for (int i = 1; i <= n; i++)
        {
            var p = a.Lerp(b, i / (float)n);
            float floor = Floor(layout, p.X, y, p.Z);
            if (MathF.Abs(floor - y) > 0.3f || !Clear(layout, p.X, floor, p.Z)) return false;
            y = floor;
        }
        return MathF.Abs(y - b.Y) <= 0.3f;
    }

    /// <summary>Whether there is a paintable wall to climb from the feet <paramref name="a"/> up to the surface at <paramref name="b"/>, one step aside.</summary>
    public static bool Climbable(ArenaLayout layout, Vector3 a, Vector3 b, out Vector3 normal)
    {
        normal = Vector3.Zero;
        var dir = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        float len = dir.Length();
        if (len < 0.1f) return false;
        dir /= len;
        for (float y = a.Y + 0.25f; ; y += 0.4f)
        {
            float at = Math.Min(y, b.Y - 0.1f);
            var from = new Vector3(a.X, at, a.Z);
            if (!layout.Raycast(from, from + dir * 0.95f, out _, out var n, out int panel) || panel < 0 || !layout.Panels[panel].Paintable
                || MathF.Abs(n.Y) > 0.2f || n.Dot(-dir) < 0.9f || (normal != Vector3.Zero && n.Dot(normal) < 0.9f)) return false;
            normal = n;
            if (at >= b.Y - 0.1f) return true;
        }
    }

    private static Edge? Connect(ArenaLayout layout, Vector3 a, Vector3 b, bool straight)
    {
        float dh = b.Y - a.Y, dist = new Vector2(b.X - a.X, b.Z - a.Z).Length();
        if (MathF.Abs(dh) <= StepUp && CanWalk(layout, a, b)) return new Edge(0, PaintStep.Walk, dist);
        if (!straight) return null;
        if (dh < -StepUp && dh >= -MaxDrop)
        {
            // room over the edge at the height left, and all the way down
            var over = a.Lerp(b, 0.5f);
            if (!Clear(layout, over.X, a.Y + 0.05f, over.Z)) return null;
            for (float y = a.Y; y > b.Y; y -= 0.4f)
                if (!Clear(layout, b.X, y, b.Z)) return null;
            return new Edge(0, PaintStep.Drop, dist + 0.6f);
        }
        if (dh > StepUp && dh <= MaxClimb && Climbable(layout, a, b, out _))
        {
            for (float y = a.Y; y <= b.Y; y += 0.4f)
                if (Solid(layout, a.X, y + 0.6f, a.Z)) return null;
            return new Edge(0, PaintStep.Climb, dist + 5f + dh * 2f);
        }
        return null;
    }

    // ---- searching ---------------------------------------------------------------------------------------------

    /// <summary>The node nearest a feet position (within two metres sideways), or -1.</summary>
    public int Nearest(Vector3 p)
    {
        var b = Layout.Bounds;
        int c = Math.Clamp((int)MathF.Floor((p.X - b.Position.X) / Spacing), 0, _cols - 1), r = Math.Clamp((int)MathF.Floor((p.Z - b.Position.Z) / Spacing), 0, _rows - 1);
        int best = -1;
        float bd = float.MaxValue;
        for (int ring = 0; ring <= 2 && (best < 0 || ring <= 1); ring++)
            for (int dr = -ring; dr <= ring; dr++)
                for (int dc = -ring; dc <= ring; dc++)
                {
                    if (Math.Max(Math.Abs(dr), Math.Abs(dc)) != ring || c + dc < 0 || c + dc >= _cols || r + dr < 0 || r + dr >= _rows) continue;
                    int k = (r + dr) * _cols + c + dc;
                    for (int i = _colFirst[k]; i < _colFirst[k + 1]; i++)
                    {
                        var q = _nodes[_colNodes[i]];
                        float up = p.Y - q.Y;
                        // a surface above the feet is rarely the one they stand on
                        float d = (q.X - p.X) * (q.X - p.X) + (q.Z - p.Z) * (q.Z - p.Z) + up * up * (up < -0.4f ? 16f : 2f);
                        if (d < bd) { bd = d; best = _colNodes[i]; }
                    }
                }
        return best;
    }

    private readonly float[] _g;
    private readonly int[] _came, _mark;
    private readonly (float F, int Node)[] _heap;
    private int _heapCount, _search;

    /// <summary>
    /// The cheapest way from node <paramref name="from"/> to <paramref name="to"/>, written into <paramref name="path"/> without <paramref name="from"/>:
    /// the number of nodes, 0 when there is none. A longer way than the buffer is cut at its far end. The edge from <paramref name="banA"/> to
    /// <paramref name="banB"/> is left out (the one a bot got stuck on).
    /// </summary>
    public int Path(int from, int to, int[] path, int banA = -1, int banB = -1)
    {
        if (from < 0 || to < 0 || from == to) return 0;
        _search++;
        _heapCount = 0;
        _g[from] = 0f; _mark[from] = _search; _came[from] = -1;
        Push(0f, from);
        var goal = _nodes[to];
        while (_heapCount > 0)
        {
            var (f, at) = Pop();
            if (at == to) break;
            if (f > _g[at] + (_nodes[at] - goal).Length() + 0.001f) continue;   // an older, dearer entry
            for (int i = _first[at]; i < _first[at + 1]; i++)
            {
                var e = _edges[i];
                if (at == banA && e.To == banB) continue;
                float g = _g[at] + e.Cost;
                if (_mark[e.To] == _search && g >= _g[e.To]) continue;
                _mark[e.To] = _search; _g[e.To] = g; _came[e.To] = at;
                Push(g + (_nodes[e.To] - goal).Length(), e.To);
            }
        }
        if (_mark[to] != _search) return 0;
        int n = 0;
        for (int at = to; at != from; at = _came[at]) n++;
        int skip = Math.Max(0, n - path.Length), k = n - 1;
        for (int at = to; at != from; at = _came[at], k--)
            if (k < path.Length) path[k] = at;
        return n - skip;
    }

    public PaintStep StepBetween(int from, int to)
    {
        for (int i = _first[from]; i < _first[from + 1]; i++)
            if (_edges[i].To == to) return _edges[i].Step;
        return PaintStep.Walk;
    }

    private void Push(float f, int node)
    {
        if (_heapCount >= _heap.Length) return;
        int i = _heapCount++;
        while (i > 0 && _heap[(i - 1) / 2].F > f) { _heap[i] = _heap[(i - 1) / 2]; i = (i - 1) / 2; }
        _heap[i] = (f, node);
    }

    private (float F, int Node) Pop()
    {
        var top = _heap[0];
        var last = _heap[--_heapCount];
        int i = 0;
        while (2 * i + 1 < _heapCount)
        {
            int c = 2 * i + 1;
            if (c + 1 < _heapCount && _heap[c + 1].F < _heap[c].F) c++;
            if (_heap[c].F >= last.F) break;
            _heap[i] = _heap[c];
            i = c;
        }
        _heap[i] = last;
        return top;
    }
}
