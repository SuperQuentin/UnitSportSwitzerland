namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The blocks of several tile loops side by side (#2905, docs/notes/tools/roadgen-units.md): a block reads only its loop's inputs and
/// writes only its own tiles, so the order and the thread it runs on change no byte.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>One loop to run (a work frame): made when its first block starts, let go when its last one ends.</summary>
    /// <param name="Make">Makes the loop; its blocks must be as many as <paramref name="Weights"/>, in the same order.</param>
    /// <param name="Weights">What each block costs, in any one unit (bytes of raw roads): only the order of work comes from it.</param>
    /// <param name="BlockDone">A block's numbers, one call at a time over all loops.</param>
    /// <param name="LoopDone">Every block of the loop is written, one call at a time over all loops.</param>
    public sealed record LoopWork(Func<ITileLoop> Make, IReadOnlyList<long> Weights, Action<Stats> BlockDone, Action<ITileLoop> LoopDone);

    /// <summary>The deepest geometry recursion on a thread of our own, with room (the main thread's is the system's choice).</summary>
    private const int CrewStack = 64 << 20;

    /// <summary>
    /// Runs every block of <paramref name="work"/> on <paramref name="threads"/> threads. The loops go heaviest first and one after
    /// another, so few loops' inputs are held at once; inside a loop its heaviest block first, so a long one does not end alone.
    /// A block waits while <paramref name="room"/> says no; it is asked with how many blocks run, and must say yes to 0. The first exception
    /// stops the queue and is thrown here once the running blocks have ended.
    /// </summary>
    public static void RunSideBySide(IReadOnlyList<LoopWork> work, Options options, int threads, Func<int, bool>? room = null)
    {
        var queue = QueueOf(work.Select(w => w.Weights).ToList());
        var loops = work.Select(w => new Lazy<ITileLoop>(w.Make)).ToArray();
        var left = work.Select(w => w.Weights.Count).ToArray();
        object gate = new(), told = new();
        int next = 0, running = 0;
        Exception? failed = null;

        void Work()
        {
            while (true)
            {
                (int Loop, int Block) at;
                lock (gate)
                {
                    // looked at again when a block ends, and every second: memory also comes back from other programs
                    while (failed is null && next < queue.Count && room?.Invoke(running) == false) Monitor.Wait(gate, 1000);
                    if (failed is not null || next >= queue.Count) return;
                    at = queue[next++];
                    running++;
                }
                try
                {
                    var loop = loops[at.Loop].Value;
                    if (loop.Blocks.Count != work[at.Loop].Weights.Count) throw new InvalidOperationException($"a loop of {loop.Blocks.Count} blocks was given {work[at.Loop].Weights.Count} weights");
                    using var units = Plane.Use(loop.Inputs.Units);
                    var session = new Session(options, loop.Inputs);
                    WriteBlock(session, loop, loop.Blocks[at.Block], options);
                    var stats = session.Finish(_ => { });
                    lock (told)
                    {
                        work[at.Loop].BlockDone(stats);
                        if (--left[at.Loop] == 0)
                        {
                            loop.Finish();
                            work[at.Loop].LoopDone(loop);
                            loops[at.Loop] = null!;   // its inputs go: nothing asks for a finished loop again
                        }
                    }
                }
                catch (Exception e) { lock (gate) failed ??= e; }
                finally { lock (gate) { running--; Monitor.PulseAll(gate); } }
            }
        }

        var crew = Enumerable.Range(0, Math.Clamp(threads, 1, Math.Max(1, queue.Count))).Select(i => new Thread(Work, CrewStack) { Name = $"network block {i}" }).ToList();
        foreach (var t in crew) t.Start();
        foreach (var t in crew) t.Join();
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }

    /// <summary>The order blocks are taken in: the heaviest loop first, whole, its heaviest block first; ties by index.</summary>
    public static List<(int Loop, int Block)> QueueOf(IReadOnlyList<IReadOnlyList<long>> weights) =>
        Enumerable.Range(0, weights.Count).OrderByDescending(l => weights[l].Sum()).ThenBy(l => l)
            .SelectMany(l => Enumerable.Range(0, weights[l].Count).OrderByDescending(b => weights[l][b]).ThenBy(b => b).Select(b => (l, b)))
            .ToList();
}
