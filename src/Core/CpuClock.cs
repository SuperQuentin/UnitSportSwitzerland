using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UnitSport.Core;

/// <summary>
/// The calling thread's own CPU time, for measuring a block on a loaded machine (#2062): a wall clock counts the time the
/// thread waited for a core, which on a PC shared by ten sessions was most of a traffic tick. On Windows the thread's
/// cycle counter (<c>QueryThreadCycleTime</c>), turned into µs by a rate measured once; elsewhere the wall clock.
/// </summary>
public static class CpuClock
{
    [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();

    private static readonly bool Cycles = OperatingSystem.IsWindows();
    private static double _perUs;

    /// <summary>A reading: cycles on Windows, else Stopwatch ticks. Only differences of two readings on one thread mean anything.</summary>
    public static long Now()
    {
        if (!Cycles) return Stopwatch.GetTimestamp();
        QueryThreadCycleTime(GetCurrentThread(), out ulong c);
        return (long)c;
    }

    /// <summary>A difference of two <see cref="Now"/> readings, in µs of this thread's CPU time.</summary>
    public static double Us(long readings) => Cycles ? readings / PerUs : readings * 1e6 / Stopwatch.Frequency;

    /// <summary>Cycles a µs: the most over a few 5 ms spins (a spin the thread was taken off a core in reads low).</summary>
    private static double PerUs
    {
        get
        {
            if (_perUs > 0) return _perUs;
            double best = 0;
            for (int k = 0; k < 6; k++)
            {
                long w0 = Stopwatch.GetTimestamp(), c0 = Now();
                while (Stopwatch.GetElapsedTime(w0).TotalMilliseconds < 5) { }
                double us = Stopwatch.GetElapsedTime(w0).TotalMilliseconds * 1000;
                best = Math.Max(best, (Now() - c0) / us);
            }
            return _perUs = best;
        }
    }
}
