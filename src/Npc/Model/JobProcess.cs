using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>
/// A child process that Windows ends however this one ends (#2377): it lives in a job object marked kill-on-close, whose only handle is
/// ours and not inheritable, so even a crash or a killed game takes the llama-server with it. Other systems: a plain
/// <see cref="Process"/>, ended only by the caller.
/// </summary>
public sealed class JobProcess : IDisposable
{
    public Process Process { get; }
    private readonly SafeHandle? _job;

    private JobProcess(Process process, SafeHandle? job) => (Process, _job) = (process, job);

    /// <summary>Starts the program; on Windows in its job. Throws, with the child already ended, when it cannot be started or guarded.</summary>
    public static JobProcess Start(ProcessStartInfo info)
    {
        var job = OperatingSystem.IsWindows() ? NewJob() : null;
        Process? process = null;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException("the program did not start");
            if (job != null && !AssignProcessToJobObject(job, process.SafeHandle))
                throw new InvalidOperationException("the program could not be put in a job object: " + new Win32Exception().Message);
            return new JobProcess(process, job);
        }
        catch (Exception)
        {
            try { process?.Kill(entireProcessTree: true); } catch (Exception) { /* gone already */ }
            process?.Dispose();
            job?.Dispose();
            throw;
        }
    }

    /// <summary>Closes the job: Windows ends the program if it still runs. The process object is the caller's to end first on other systems.</summary>
    public void Dispose()
    {
        _job?.Dispose();
        Process.Dispose();
    }

    // ---- Windows -------------------------------------------------------------------------------------

    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    private sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public JobHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    /// <summary>An unnamed job (no security attributes: the handle is not inherited by the children) that ends its processes when closed.</summary>
    private static JobHandle NewJob()
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new InvalidOperationException("no job object could be made: " + new Win32Exception().Message);
        var limits = new ExtendedLimits { Basic = { LimitFlags = KillOnJobClose } };
        if (!SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
        {
            string why = new Win32Exception().Message;
            job.Dispose();
            throw new InvalidOperationException("the job object could not be set up: " + why);
        }
        return job;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern JobHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(JobHandle job, int infoClass, ref ExtendedLimits info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeHandle job, SafeHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
