using System;
using System.Diagnostics;
using System.Linq;

namespace ThreadPoolBench;

// The operations a closed loop completed in its measurement window, and their latency percentiles.
internal sealed class LoopResult {
    private readonly long[] sorted;

    public LoopResult(Worker[] workers) {
        this.sorted = workers.SelectMany(w => w.Latencies.Take(w.Recorded)).ToArray();
        Array.Sort(this.sorted);
        this.Operations = this.sorted.Length + workers.Sum(w => w.Dropped);
        this.Dropped = workers.Sum(w => w.Dropped);
        this.Errors = workers.Sum(w => w.Errors);
        this.FirstError = workers.Select(w => w.FirstError).FirstOrDefault(e => e != null);
    }

    public long Operations { get; }

    // completed but not recorded, so absent from the percentiles
    public long Dropped { get; }

    public long Errors { get; }

    public string FirstError { get; }

    // nearest rank, in microseconds
    public double PercentileUs(double percentile) {
        if (this.sorted.Length == 0) {
            return double.NaN;
        }
        var rank = (int)Math.Ceiling(percentile / 100 * this.sorted.Length);
        var index = Math.Clamp(rank - 1, 0, this.sorted.Length - 1);
        return this.sorted[index] * 1e6 / Stopwatch.Frequency;
    }
}
