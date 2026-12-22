using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ThreadPoolBench;

// The process's cumulative counters at one moment; a measurement is the difference of two.
// A counter the platform cannot report is NaN.
internal sealed class ProcessCounters {
    private const int rusageSelf = 0;

    public double UserUs { get; private init; }

    public double KernelUs { get; private init; }

    public double VoluntarySwitches { get; private init; }

    public double InvoluntarySwitches { get; private init; }

    // time the process's threads were runnable but waiting for a CPU; threads that exited are no longer counted
    public double RunQueueUs { get; private init; }

    public long ThreadPoolItems { get; private init; }

    public long LockContentions { get; private init; }

    public int Gen0 { get; private init; }

    public int Gen1 { get; private init; }

    public int Gen2 { get; private init; }

    public int OsThreads { get; private init; }

    public int ThreadPoolThreads { get; private init; }

    public EngineCounters Engine { get; private init; }

    // the CPU of the benchmark's own threads alongside the scenario (OwnThreads), to leave out of UserUs
    public double OwnUs { get; private init; }

    public static ProcessCounters Capture() {
        var counters = OperatingSystem.IsLinux() ? CaptureLinux() : CaptureOther();
        return new ProcessCounters {
            UserUs = counters.UserUs,
            KernelUs = counters.KernelUs,
            VoluntarySwitches = counters.VoluntarySwitches,
            InvoluntarySwitches = counters.InvoluntarySwitches,
            RunQueueUs = counters.RunQueueUs,
            OsThreads = counters.OsThreads,
            ThreadPoolItems = ThreadPool.CompletedWorkItemCount,
            LockContentions = Monitor.LockContentionCount,
            Gen0 = GC.CollectionCount(0),
            Gen1 = GC.CollectionCount(1),
            Gen2 = GC.CollectionCount(2),
            ThreadPoolThreads = ThreadPool.ThreadCount,
            Engine = EngineCounters.Capture(),
            OwnUs = OwnThreads.CpuUs(),
        };
    }

    // getrusage covers every thread the process has had, exited ones included
    private static unsafe ProcessCounters CaptureLinux() {
        // struct rusage on 64-bit Linux: two timevals, then 14 longs, of which the last two are the switch counts
        var usage = stackalloc long[18];
        if (GetRusage(rusageSelf, usage) != 0) {
            throw new InvalidOperationException("getrusage failed: errno " + Marshal.GetLastPInvokeError());
        }
        double runQueueNs = 0;
        var threads = 0;
        foreach (var task in Directory.EnumerateDirectories("/proc/self/task")) {
            try {
                // run time, run-queue wait (both ns), timeslices
                var fields = File.ReadAllText(Path.Combine(task, "schedstat")).Split(' ');
                runQueueNs += long.Parse(fields[1]);
                threads++;
            } catch (IOException) {
                // the thread exited after the listing
            }
        }
        return new ProcessCounters {
            UserUs = usage[0] * 1e6 + usage[1],
            KernelUs = usage[2] * 1e6 + usage[3],
            VoluntarySwitches = usage[16],
            InvoluntarySwitches = usage[17],
            RunQueueUs = runQueueNs / 1000,
            OsThreads = threads,
        };
    }

    // TODO: Windows context switches, from the per-thread counts NtQuerySystemInformation(SystemProcessInformation) reports
    private static ProcessCounters CaptureOther() {
        using var process = Process.GetCurrentProcess();
        return new ProcessCounters {
            UserUs = process.UserProcessorTime.Ticks / 10.0,
            KernelUs = process.PrivilegedProcessorTime.Ticks / 10.0,
            VoluntarySwitches = double.NaN,
            InvoluntarySwitches = double.NaN,
            RunQueueUs = double.NaN,
            OsThreads = process.Threads.Count,
        };
    }

    [DllImport("libc", EntryPoint = "getrusage", SetLastError = true)]
    private static extern unsafe int GetRusage(int who, long* usage);
}
