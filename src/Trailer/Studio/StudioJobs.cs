using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace UnitSport.Trailer.Studio;

// Plain C#, no Godot: linked into the unit tests (StudioTests). The film studio's jobs (#3571): tools/trailer.sh as a
// child process, one at a time. A client's text never reaches a command line: a mode of the studio's, shot numbers it
// checked, and a script file it wrote.

/// <summary>A process to run: the program, its arguments one by one, variables to set (null: to remove) and where.</summary>
public sealed record JobSpec(string Program, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string?> Env, string Dir);

public enum JobState { Running, Done, Failed, Cancelled }

public sealed class Job
{
    private const int Kept = 200, LineLength = 300;
    private readonly Queue<string> _log = new();

    public int Id { get; init; }
    public required string Mode { get; init; }
    public required string Name { get; init; }
    public DateTime Started { get; } = DateTime.UtcNow;
    public DateTime? Ended { get; set; }
    public JobState State { get; set; }
    /// <summary>The last line the run said.</summary>
    public string Stage { get; private set; } = "starting";
    /// <summary>What it made, when it is done.</summary>
    public string? Result { get; set; }
    internal CancellationTokenSource Cancel { get; } = new();
    public Task Task { get; internal set; } = Task.CompletedTask;

    public double Seconds => ((Ended ?? DateTime.UtcNow) - Started).TotalSeconds;

    public void Log(string line)
    {
        // ANSI colours and other control characters out, and a bound on both sides
        line = new string(line.Take(LineLength).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (line.Length == 0) return;
        lock (_log)
        {
            _log.Enqueue(line);
            if (_log.Count > Kept) _log.Dequeue();
            Stage = line;
        }
    }

    public IReadOnlyList<string> Tail(int lines)
    {
        lock (_log) return _log.Skip(Math.Max(0, _log.Count - lines)).ToList();
    }
}

/// <summary>One job at a time.</summary>
public sealed class JobRunner(Func<JobSpec, Action<string>, CancellationToken, Task<int>>? run = null)
{
    private readonly Func<JobSpec, Action<string>, CancellationToken, Task<int>> _run = run ?? RunProcess;
    private readonly object _lock = new();
    private int _version, _ids;

    /// <summary>The running job, or the last one.</summary>
    public Job? Current { get; private set; }

    /// <summary>Changes when a job starts or ends.</summary>
    public int Version => _version;

    public bool Busy => Current is { State: JobState.Running };

    /// <summary>
    /// Starts a job, or returns null while one runs. <paramref name="result"/> is asked after an exit code of 0 for what
    /// was made; null from it means the run made nothing and failed.
    /// </summary>
    public Job? TryStart(string mode, string name, JobSpec spec, Func<Job, string?> result)
    {
        Job job;
        lock (_lock)
        {
            if (Busy) return null;
            job = Current = new Job { Id = ++_ids, Mode = mode, Name = name };
            _version++;
        }
        job.Task = Task.Run(async () =>
        {
            JobState state = JobState.Failed;
            try
            {
                int code = await _run(spec, job.Log, job.Cancel.Token);
                job.Cancel.Token.ThrowIfCancellationRequested();
                if (code != 0) job.Log($"exit code {code}");
                else if ((job.Result = result(job)) != null) state = JobState.Done;
                else job.Log("the run made nothing");
            }
            catch (OperationCanceledException) { state = JobState.Cancelled; }
            catch (Exception e) { job.Log($"{e.GetType().Name}: {e.Message}"); }
            lock (_lock)
            {
                job.Ended = DateTime.UtcNow;
                job.State = state;
                _version++;
            }
        });
        return job;
    }

    /// <summary>Stops the running job and every process it started. False when none runs.</summary>
    public bool Cancel()
    {
        Job? job;
        lock (_lock) job = Busy ? Current : null;
        job?.Cancel.Cancel();
        return job != null;
    }

    /// <summary>The process itself: arguments as a list, no shell line; cancelled, its whole tree is killed.</summary>
    public static async Task<int> RunProcess(JobSpec spec, Action<string> line, CancellationToken token)
    {
        var start = new ProcessStartInfo(spec.Program)
        {
            WorkingDirectory = spec.Dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string arg in spec.Args) start.ArgumentList.Add(arg);
        foreach (var (key, value) in spec.Env)
            if (value == null) start.Environment.Remove(key);
            else start.Environment[key] = value;

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) line(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) line(e.Data); };
        process.Start();
        // on Windows a Git Bash child loses its parent, so a walk of the tree misses it: a job object holds them all,
        // and ends them when the studio dies too
        using var group = OperatingSystem.IsWindows() ? ProcessGroup.Of(process) : null;
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            group?.Kill();
            process.Kill(entireProcessTree: true);
            process.WaitForExit(10_000);
            throw;
        }
        return process.ExitCode;
    }

    /// <summary>
    /// The bash that runs tools/trailer.sh. On Windows it is Git's: beside the git on the PATH, else where Git installs;
    /// never the WSL launcher in System32 or an app alias. Null when there is none.
    /// </summary>
    public static string? FindBash(bool windows, IEnumerable<string> path, IEnumerable<string> installs, Func<string, bool> exists)
    {
        if (!windows) return "bash";
        static bool Wsl(string p) => p.Replace('/', '\\').ToLowerInvariant() is var l && (l.Contains("\\system32\\") || l.Contains("\\windowsapps\\"));
        var beside = path.Where(d => d.Length > 0 && exists(Path.Combine(d, "git.exe")))
            // git.exe stands in Git\cmd, Git\bin or Git\mingw64\bin
            .SelectMany(d => new[] { Path.Combine(d, "..", "bin", "bash.exe"), Path.Combine(d, "..", "..", "bin", "bash.exe") });
        var tried = beside.Concat(installs.Where(i => i.Length > 0).Select(i => Path.Combine(i, "Git", "bin", "bash.exe")));
        return tried.Select(Path.GetFullPath).FirstOrDefault(p => !Wsl(p) && exists(p));
    }
}

/// <summary>A Windows job object: a process and all it starts, whoever their parent; ended together, also when closed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class ProcessGroup : IDisposable
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnClose = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTime, PerJobUserTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits info, int length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    private readonly SafeFileHandle _job;

    private ProcessGroup(SafeFileHandle job) => _job = job;

    public static ProcessGroup Of(Process process)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = KillOnClose } };
        if (job.IsInvalid || !SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>())
            || !AssignProcessToJobObject(job, process.Handle))
        {
            var error = new Win32Exception();
            // a run that could not be stopped later is not started
            process.Kill(entireProcessTree: true);
            job.Dispose();
            throw error;
        }
        return new ProcessGroup(job);
    }

    public void Kill() => TerminateJobObject(_job, 1);

    public void Dispose() => _job.Dispose();
}
