using System;
using System.Collections;
using System.Globalization;
using System.Linq;

namespace ThreadPoolBench;

// One tab-separated row per run. Per-operation columns divide the change over the measurement window by the
// operations completed in it:
//   runtime          the runtime the client ran on
//   label            the run's name for its configuration, as the runner passed it
//   scenario, c      the scenario, with -d<us> for a server delay, and its number of closed-loop workers
//   secs, ops, ops_s the measurement window, the operations completed in it, and their rate
//   p50_us .. max_us latency per operation, from just before it starts to just after it completes
//   cpu/user/sys_us_op  the process's CPU time, and its split into user and kernel time, without the benchmark's own
//                    threads alongside the scenario (OwnThreads), whose time is taken out of the user time
//   vcsw_op, ivcsw_op   context switches: voluntary (the thread blocked) and involuntary (it was preempted)
//   runq_us_op       time the process's threads were runnable but waiting for a CPU
//   tp_items_op      thread pool work items completed
//   lock_cont_op     Monitor.LockContentionCount: lock acquisitions that had to wait
//   gc0, gc1, gc2    collections in the window
//   alloc_b_op       bytes allocated
//   os_threads, tp_threads  the process's threads and the thread pool's, at the end of the window
//   errors, dropped  operations that failed, and ones completed past the latency buffer and so absent from it
//   settings         the DOTNET_ThreadPool_*, DOTNET_gc* and DOTNET_SYSTEM_NET_SOCKETS_* environment variables the
//                    process started with
//   corelib          the start of the module version id of the System.Private.CoreLib loaded, which tells builds apart
//   engine           the socket engine's diagnostic counters per operation, in a build carrying them (EngineCounters)
//   pool             the worker semaphore's adaptive state at the end of the window, in a build carrying it (PoolState)
//   neighbor_ops_s   the burner's units of work per second in the window, with burn=<threads>; "none" without
// "nan" is a counter the platform does not report.
internal static class Report {
    public const string Header =
        "runtime\tlabel\tscenario\tc\tsecs\tops\tops_s\tp50_us\tp90_us\tp99_us\tp999_us\tmax_us\t" +
        "cpu_us_op\tuser_us_op\tsys_us_op\tvcsw_op\tivcsw_op\trunq_us_op\ttp_items_op\tlock_cont_op\t" +
        "gc0\tgc1\tgc2\talloc_b_op\tos_threads\ttp_threads\terrors\tdropped\tsettings\tcorelib\tengine\tpool\tneighbor_ops_s";

    public static string Row(Options options, double seconds, LoopResult result, ProcessCounters before, ProcessCounters after, long allocated, long? neighborUnits) {
        double ops = Math.Max(result.Operations, 1);
        var user = (after.UserUs - before.UserUs - (after.OwnUs - before.OwnUs)) / ops;
        var kernel = (after.KernelUs - before.KernelUs) / ops;
        object[] fields = [
            Environment.Version.ToString(),
            options.Label,
            options.ScenarioName,
            options.Concurrency,
            F(seconds, 2),
            result.Operations,
            F(result.Operations / seconds, 0),
            F(result.PercentileUs(50), 1),
            F(result.PercentileUs(90), 1),
            F(result.PercentileUs(99), 1),
            F(result.PercentileUs(99.9), 1),
            F(result.PercentileUs(100), 1),
            F(user + kernel, 2),
            F(user, 2),
            F(kernel, 2),
            F((after.VoluntarySwitches - before.VoluntarySwitches) / ops, 3),
            F((after.InvoluntarySwitches - before.InvoluntarySwitches) / ops, 3),
            F((after.RunQueueUs - before.RunQueueUs) / ops, 2),
            F((after.ThreadPoolItems - before.ThreadPoolItems) / ops, 2),
            F((after.LockContentions - before.LockContentions) / ops, 4),
            after.Gen0 - before.Gen0,
            after.Gen1 - before.Gen1,
            after.Gen2 - before.Gen2,
            F(allocated / ops, 0),
            after.OsThreads,
            after.ThreadPoolThreads,
            result.Errors,
            result.Dropped,
            Settings(),
            typeof(object).Module.ModuleVersionId.ToString("N")[..8],
            EngineCounters.PerOperation(before.Engine, after.Engine, ops),
            PoolState.Capture(),
            neighborUnits is long units ? F(units / seconds, 0) : "none",
        ];
        return string.Join('\t', fields.Select(f => Convert.ToString(f, CultureInfo.InvariantCulture)));
    }

    private static string F(double value, int decimals) {
        return double.IsNaN(value) ? "nan" : value.ToString("F" + decimals, CultureInfo.InvariantCulture);
    }

    private static string Settings() {
        var settings = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Select(e => (string)e.Key)
            .Where(k => k.StartsWith("DOTNET_ThreadPool_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("DOTNET_gc", StringComparison.OrdinalIgnoreCase) || k.StartsWith("DOTNET_SYSTEM_NET_SOCKETS_", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .Select(k => k["DOTNET_".Length..] + "=" + Environment.GetEnvironmentVariable(k));
        var joined = string.Join(',', settings);
        return joined.Length == 0 ? "default" : joined;
    }
}
