using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ThreadPoolBench;

// Runs an operation on a number of workers, each starting its next operation as its last one completes, and records
// the latency of each operation that completes while the measurement window is open.
internal sealed class ClosedLoop {
    private readonly Func<Task> operation;
    private readonly Worker[] workers;
    private Task[] tasks;
    private volatile bool measuring;
    private volatile bool stopping;

    // latencyCapacity is shared among the workers; an operation past a worker's share is counted but not recorded
    public ClosedLoop(Func<Task> operation, int concurrency, int latencyCapacity) {
        this.operation = operation;
        var perWorker = Math.Max(latencyCapacity / concurrency, 1024);
        this.workers = Enumerable.Range(0, concurrency).Select(_ => new Worker(perWorker)).ToArray();
    }

    public void Start() {
        this.tasks = this.workers.Select(worker => Task.Run(() => this.RunWorkerAsync(worker))).ToArray();
    }

    public void BeginMeasuring() {
        this.measuring = true;
    }

    public void EndMeasuring() {
        this.measuring = false;
    }

    public async Task<LoopResult> StopAsync() {
        this.stopping = true;
        await Task.WhenAll(this.tasks).ConfigureAwait(false);
        return new LoopResult(this.workers);
    }

    private async Task RunWorkerAsync(Worker worker) {
        // counted in locals and published once at the end, so that the workers share no cache line while running
        var latencies = worker.Latencies;
        var recorded = 0;
        long dropped = 0;
        long errors = 0;
        string firstError = null;
        while (!this.stopping) {
            var start = Stopwatch.GetTimestamp();
            try {
                await this.operation().ConfigureAwait(false);
            } catch (Exception ex) {
                if (this.measuring) {
                    errors++;
                    firstError ??= ex.GetType().Name + ": " + ex.Message;
                }
                continue;
            }
            if (this.measuring) {
                var elapsed = Stopwatch.GetTimestamp() - start;
                if (recorded < latencies.Length) {
                    latencies[recorded++] = elapsed;
                } else {
                    dropped++;
                }
            }
        }
        worker.Recorded = recorded;
        worker.Dropped = dropped;
        worker.Errors = errors;
        worker.FirstError = firstError;
    }
}
