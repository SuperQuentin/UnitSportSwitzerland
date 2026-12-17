using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// <c>--interopstress &lt;mode&gt; [seconds] [workers] [busy|idle|reads|disposed|getonly|plain|churn]</c> (#2519): Godot's C# glue from worker threads, hard, while the main thread
/// reads and reshapes a node with hundreds of children as <c>InterestService</c> does. One crash class (0xC0000005 in
/// <c>godotsharp_array_size</c>, <c>ArrayMesh..ctor</c>, <c>MultiMesh..ctor</c>, <c>Label3D..ctor</c>, a
/// <c>StringName</c>'s finalizer) came once in 5-10 London runs; this asks for it in minutes, one suspect at a time:
/// <list type="bullet">
/// <item><c>arrays</c>: a Godot <c>Array</c> filled with packed arrays and read back (<c>LeafPattern.Into</c>'s work);</item>
/// <item><c>objects</c>: <c>ArrayMesh</c>, <c>MultiMesh</c> and <c>Label3D</c> made and freed (no surface: not the mesh store);</item>
/// <item><c>names</c>: <c>StringName</c>s left to the finalizer;</item>
/// <item><c>all</c>: the three together.</item>
/// </list>
/// A crash ends the process (the check script reads no RESULT line); otherwise it prints how much it did and quits.
/// </summary>
public partial class InteropStressCheck : Node
{
    public static bool Requested => CmdArgs.Has("--interopstress");

    private string _mode = "all";
    private double _seconds = 60, _started;
    private Node _holder = null!;
    private CancellationTokenSource _stop = new();
    private Task[] _workers = [];
    private long _arrays, _objects, _names, _reads;
    private int _turn;
    private bool _readMain = true, _churn = true, _dispose, _getOnly, _plain;

    public override void _Ready()
    {
        _mode = CmdArgs.Value("--interopstress", notFlag: true) ?? "all";
        _seconds = CmdArgs.Double("--interopstress", 2) ?? 60;
        _holder = new Node { Name = "StressHolder" };
        AddChild(_holder);
        for (int i = 0; i < 400; i++) _holder.AddChild(new Node3D { Name = $"c{i}" });
        int n = (int)(CmdArgs.Double("--interopstress", 3) ?? Math.Max(2, System.Environment.ProcessorCount - 2));
        var main = CmdArgs.Value("--interopstress", 4, notFlag: true) ?? "busy";
        (_readMain, _churn, _dispose) = (main is "busy" or "reads" or "disposed" or "getonly", main is "busy" or "churn", main == "disposed");
        (_getOnly, _plain) = (main == "getonly", main == "plain");
        _started = Time.GetTicksMsec() / 1000.0;
        var token = _stop.Token;
        _workers = new Task[n];
        for (int w = 0; w < n; w++)
        {
            int seed = w;
            _workers[w] = Task.Factory.StartNew(() => Work(seed, token), TaskCreationOptions.LongRunning);
        }
        GD.Print($"[interopstress] GodotSharp from {typeof(GodotObject).Assembly.Location}");
        GD.Print($"[interopstress] mode {_mode}, {n} workers, {_seconds:F0} s, main thread reads {_readMain} (disposed {_dispose}), churn {_churn}");
    }

    private void Work(int seed, CancellationToken token)
    {
        var rng = new Random(seed);
        bool arrays = _mode is "arrays" or "all", objects = _mode is "objects" or "all", names = _mode is "names" or "all";
        while (!token.IsCancellationRequested)
        {
            if (arrays)
            {
                using var a = new Godot.Collections.Array();
                a.Resize((int)Mesh.ArrayType.Max);
                var v = new Vector3[200 + rng.Next(800)];
                a[(int)Mesh.ArrayType.Vertex] = v;
                a[(int)Mesh.ArrayType.Color] = new Color[v.Length];
                a[(int)Mesh.ArrayType.Custom1] = new float[v.Length * 4];
                a[(int)Mesh.ArrayType.Custom2] = new float[v.Length * 4];
                if (a[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length != v.Length) throw new InvalidOperationException("array read back wrong");
                Interlocked.Increment(ref _arrays);
            }
            if (objects)
            {
                var m = new ArrayMesh();
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D };
                var l = new Label3D { Text = "x" };
                l.Free();
                mm.Dispose();
                m.Dispose();
                Interlocked.Increment(ref _objects);
            }
            if (names)
            {
                for (int i = 0; i < 20; i++) _ = new StringName($"stress_{seed}_{rng.Next(100000)}");
                Interlocked.Increment(ref _names);
            }
        }
    }

    public override void _Process(double delta)
    {
        // InterestService's read, many times a frame, and a few children in and out so the array changes
        for (int k = 0; k < (_readMain ? 20 : 0); k++)
        {
            int count = 0;
            var children = _holder.GetChildren();
            if (_getOnly) { _reads++; continue; }
            foreach (var child in children) if (child is Node3D) count++;
            // disposed here, on the main thread, or left to the finalizer thread as most callers do
            if (_dispose) ((Godot.Collections.Array)children).Dispose();
            _reads += count;
        }
        // the worker's own kind of work on the main thread: untyped arrays, no nodes
        for (int k = 0; k < (_plain ? 200 : 0); k++)
        {
            using var a = new Godot.Collections.Array();
            a.Resize((int)Mesh.ArrayType.Max);
            a[(int)Mesh.ArrayType.Vertex] = new Vector3[64];
            _reads += a[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
        }
        if (_churn)
        {
            var last = _holder.GetChild(_holder.GetChildCount() - 1);
            _holder.RemoveChild(last);
            last.Free();
            _holder.AddChild(new Node3D { Name = $"n{_turn++}" });
        }

        double now = Time.GetTicksMsec() / 1000.0;
        if (now - _started < _seconds) return;
        _stop.Cancel();
        try { Task.WaitAll(_workers); }
        catch (AggregateException e) { GD.Print($"[interopstress] RESULT: FAILED ({e.InnerException?.Message})"); GetTree().Quit(1); return; }
        GD.Print($"[interopstress] {_arrays} arrays, {_objects} object sets, {_names} name batches, {_reads} child reads in {now - _started:F0} s");
        GD.Print("[interopstress] RESULT: ok");
        SetProcess(false);
        GetTree().Quit(0);
    }
}
