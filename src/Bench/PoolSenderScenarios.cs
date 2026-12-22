using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace ThreadPoolBench;

// Loads whose signals come at a fixed gap, wholly or partly from pool threads, so that a spin through the gap may cost CPU
// for little: fork adds an item queued by the continuation of each outside hand-off, chain computes for the gap and yields,
// and relaywork queues an item computing for half the gap while computing on itself.
internal sealed class PoolSenderScenarios : IDisposable {
    private readonly HandoffScenario handoff;
    private readonly long delayTicks;
    private long done;

    public PoolSenderScenarios(string scenario, int delayUs, int concurrency) {
        this.delayTicks = delayUs * Stopwatch.Frequency / 1_000_000;
        this.handoff = scenario == "fork" ? new HandoffScenario(delayUs, concurrency) : null;
    }

    public async Task ForkAsync() {
        await this.handoff.RunOnceAsync().ConfigureAwait(false);
        ThreadPool.UnsafeQueueUserWorkItem(static s => Interlocked.Increment(ref s.done), this, preferLocal: false);
    }

    public async Task ChainAsync() {
        Compute(this.delayTicks);
        await Task.Yield();
    }

    public Task RelayWorkAsync() {
        Compute(this.delayTicks);
        ThreadPool.UnsafeQueueUserWorkItem(static s => Compute(s.delayTicks / 2), this, preferLocal: false);
        return Task.CompletedTask;
    }

    public void Dispose() {
        this.handoff?.Dispose();
    }

    private static void Compute(long ticks) {
        var until = Stopwatch.GetTimestamp() + ticks;
        while (Stopwatch.GetTimestamp() < until) {
            Thread.SpinWait(10);
        }
    }
}
