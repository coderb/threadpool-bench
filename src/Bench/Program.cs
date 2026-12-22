using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace ThreadPoolBench;

// Runs one scenario for a warm-up and one measurement window, and prints the window's row (see Report).
internal static class Program {
    // latency samples kept per run, shared among the workers; 32 MB
    private const int latencyCapacity = 4_000_000;

    private static async Task<int> Main(string[] args) {
        if (args is ["header"]) {
            Console.WriteLine(Report.Header);
            return 0;
        }
        if (args is ["summarize", var path]) {
            return Summary.Print(path);
        }
        Options options;
        try {
            options = Options.Parse(args);
        } catch (Exception ex) when (ex is ArgumentException or FormatException) {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(Options.Usage);
            return 2;
        }
        if (options.Cpus > 0 && Environment.ProcessorCount != options.Cpus) {
            Console.Error.WriteLine($"cpus={options.Cpus}, but the process sees {Environment.ProcessorCount} processors");
            return 2;
        }
        IDisposable scenario;
        Func<Task> operation;
        switch (options.Scenario) {
            case "http":
                var url = options.DelayUs > 0 ? new Uri(options.Url, "?d=" + options.DelayUs) : options.Url;
                var http = new HttpScenario(url);
                (scenario, operation) = (http, http.RunOnceAsync);
                break;
            case "handoff":
                var handoff = new HandoffScenario(options.DelayUs, options.Concurrency);
                (scenario, operation) = (handoff, handoff.RunOnceAsync);
                break;
            case "fork":
            case "chain":
            case "relaywork":
                var sender = new PoolSenderScenarios(options.Scenario, options.DelayUs, options.Concurrency);
                (scenario, operation) = (sender, options.Scenario == "fork" ? sender.ForkAsync : options.Scenario == "chain" ? sender.ChainAsync : sender.RelayWorkAsync);
                break;
            default:
                Console.Error.WriteLine("unknown scenario: " + options.Scenario);
                return 2;
        }
        using var disposeScenario = scenario;
        var burner = options.BurnThreads > 0 ? new Burner(options.BurnThreads) : null;
        burner?.Start();
        var loop = new ClosedLoop(operation, options.Concurrency, latencyCapacity);
        loop.Start();
        await Task.Delay(options.Warmup).ConfigureAwait(false);

        // the counters' own allocations fall outside the allocation count
        var before = ProcessCounters.Capture();
        var allocated0 = GC.GetTotalAllocatedBytes(true);
        var stopwatch = Stopwatch.StartNew();
        loop.BeginMeasuring();
        burner?.BeginMeasuring();
        await Task.Delay(options.Measure).ConfigureAwait(false);
        loop.EndMeasuring();
        burner?.EndMeasuring();
        var seconds = stopwatch.Elapsed.TotalSeconds;
        var allocated = GC.GetTotalAllocatedBytes(true) - allocated0;
        var after = ProcessCounters.Capture();

        var result = await loop.StopAsync().ConfigureAwait(false);
        var neighborUnits = burner?.Stop();
        Console.WriteLine(Report.Row(options, seconds, result, before, after, allocated, neighborUnits));
        if (result.FirstError != null) {
            Console.Error.WriteLine("first error: " + result.FirstError);
        }
        return result.Errors == 0 ? 0 : 1;
    }
}
