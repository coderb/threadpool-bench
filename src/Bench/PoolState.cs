using System;
using System.Globalization;
using System.Reflection;

namespace ThreadPoolBench;

// The adaptive state of the thread pool's worker semaphore in a build carrying dotnet/runtime#138808's spin
// heuristics, read by reflection from its private fields: the estimated wake latency and the spin limit, in
// microseconds, and the cap on concurrent spinners. A build without them has none. In a build timing
// ThreadPoolWorkQueue.MayHaveWork (DOTNET_ThreadPool_MayHaveWorkTiming=1), also
// its calls since the process started, and per call: the mean time, the share that reached the work-stealing queues
// and the share that found no work; and per call that reached them, the mean queues read and listed.
internal static class PoolState {
    private static readonly object semaphore = typeof(object).Assembly
        .GetType("System.Threading.PortableThreadPool+WorkerThread")?
        .GetField("s_semaphore", BindingFlags.NonPublic | BindingFlags.Static)?
        .GetValue(null);

    // the field, its name in the column, and the right shift that turns its fixed-point value into the unit named
    private static readonly (string Field, string Name, int Shift)[] fields = [
        ("_wakeLatencyUsecScaled", "wake_us", 3),
        ("_dynamicSpinLimitScaled", "spin_us", 3),
        ("_spinnerCap", "cap", 16),
    ];

    // name=value pairs joined by commas, such as "cap=1.25,spin_us=8.0,wake_us=6.5"; "none" when the build has none
    public static string Capture() {
        if (semaphore == null) {
            return "none";
        }
        var type = semaphore.GetType();
        var pairs = new System.Collections.Generic.List<string>();
        foreach (var (field, name, shift) in fields) {
            if (type.GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(semaphore) is int value) {
                pairs.Add(name + "=" + (value / (double)(1 << shift)).ToString("F2", CultureInfo.InvariantCulture));
            }
        }
        pairs.AddRange(MayHaveWork());
        return pairs.Count == 0 ? "none" : string.Join(',', pairs);
    }

    private static System.Collections.Generic.IEnumerable<string> MayHaveWork() {
        var type = typeof(object).Assembly.GetType("System.Threading.ThreadPoolWorkQueue");
        long Read(string field) => type?.GetField(field, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is long value ? value : -1;
        var calls = Read("s_mayHaveWorkCalls");
        if (calls <= 0) {
            yield break;
        }
        var scans = Math.Max(Read("s_mayHaveWorkScans"), 1);
        string F(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
        yield return "mhw_calls=" + calls;
        yield return "mhw_ns=" + F(Read("s_mayHaveWorkTicks") * 1e9 / System.Diagnostics.Stopwatch.Frequency / calls);
        yield return "mhw_scan=" + F(Read("s_mayHaveWorkScans") / (double)calls);
        yield return "mhw_empty=" + F(Read("s_mayHaveWorkEmpty") / (double)calls);
        yield return "mhw_read=" + F(Read("s_mayHaveWorkQueuesRead") / (double)scans);
        yield return "mhw_listed=" + F(Read("s_mayHaveWorkQueuesListed") / (double)scans);
    }
}
