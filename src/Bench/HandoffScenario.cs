using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ThreadPoolBench;

// Work reaching the pool from outside it, without sockets: each operation hands a TaskCompletionSource to a thread of
// its own outside the pool, which waits the delay and completes it, so that the continuation is queued to the pool as
// a socket completion is. The pool worker that awaited it is left idle for the delay, which is what the pool's spin
// is tuned against. The external threads busy-wait, for timing that sleeps cannot give, and their CPU is left out of
// the process's (OwnThreads).
internal sealed class HandoffScenario : IDisposable {
    private readonly long delayTicks;
    private readonly External[] externals;
    // the external threads not holding a completion; one per closed-loop worker, so a worker always finds one
    private readonly ConcurrentQueue<External> idle = new();
    private volatile bool stopping;

    public HandoffScenario(int delayUs, int concurrency) {
        this.delayTicks = delayUs * Stopwatch.Frequency / 1_000_000;
        this.externals = Enumerable.Range(0, concurrency).Select(_ => new External(this)).ToArray();
        foreach (var e in this.externals) {
            this.idle.Enqueue(e);
        }
    }

    public Task RunOnceAsync() {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        External e;
        while (!this.idle.TryDequeue(out e)) {
            Thread.SpinWait(10);
        }
        e.Hand(completion);
        return completion.Task;
    }

    public void Dispose() {
        this.stopping = true;
        foreach (var e in this.externals) {
            e.Thread.Join();
        }
    }

    private sealed class External {
        private readonly HandoffScenario owner;
        private TaskCompletionSource pending;

        public External(HandoffScenario owner) {
            this.owner = owner;
            this.Thread = new Thread(this.Run) { IsBackground = true, Name = "handoff" };
            this.Thread.Start();
        }

        public Thread Thread { get; }

        public void Hand(TaskCompletionSource completion) {
            Volatile.Write(ref this.pending, completion);
        }

        private void Run() {
            OwnThreads.RegisterCurrent();
            while (!this.owner.stopping) {
                var completion = Interlocked.Exchange(ref this.pending, null);
                if (completion == null) {
                    Thread.SpinWait(10);
                    continue;
                }
                var until = Stopwatch.GetTimestamp() + this.owner.delayTicks;
                while (Stopwatch.GetTimestamp() < until) {
                    Thread.SpinWait(10);
                }
                // back among the idle before completing, so that the continuation's next operation finds it
                this.owner.idle.Enqueue(this);
                completion.SetResult();
            }
        }
    }
}
