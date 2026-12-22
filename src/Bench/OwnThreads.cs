using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;

namespace ThreadPoolBench;

// Threads the benchmark runs alongside the code it measures, such as the handoff scenario's external threads and the
// burner, whose CPU time is left out of the process's: on Linux, by their run time in /proc/self/task/<tid>/schedstat.
internal static class OwnThreads {
    private static readonly ConcurrentBag<int> ids = [];

    // called on the thread to register
    public static void RegisterCurrent() {
        if (OperatingSystem.IsLinux()) {
            ids.Add(GetTid());
        }
    }

    // the registered threads' run time so far, in microseconds; 0 off Linux
    public static double CpuUs() {
        double ns = 0;
        foreach (var id in ids) {
            try {
                ns += long.Parse(File.ReadAllText($"/proc/self/task/{id}/schedstat").Split(' ')[0]);
            } catch (IOException) {
                // the thread exited
            }
        }
        return ns / 1000;
    }

    [DllImport("libc", EntryPoint = "gettid")]
    private static extern int GetTid();
}
