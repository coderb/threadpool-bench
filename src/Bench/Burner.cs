using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace ThreadPoolBench;

// A neighbor competing for the CPUs: plain threads, outside the pool, each doing fixed units of integer work for as
// long as the run lasts, so that their rate in the measurement window shows what the code measured leaves them. Their
// CPU is left out of the process's (OwnThreads).
internal sealed class Burner {
    private readonly Thread[] threads;
    private readonly long[] units;
    private volatile bool measuring;
    private volatile bool stopping;

    public Burner(int threadCount) {
        this.units = new long[threadCount * 16];
        this.threads = Enumerable.Range(0, threadCount).Select(i => new Thread(() => this.Run(i * 16)) { IsBackground = true, Name = "burner" }).ToArray();
    }

    public void Start() {
        foreach (var thread in this.threads) {
            thread.Start();
        }
    }

    public void BeginMeasuring() {
        this.measuring = true;
    }

    public void EndMeasuring() {
        this.measuring = false;
    }

    // units of work completed in the measurement window
    public long Stop() {
        this.stopping = true;
        foreach (var thread in this.threads) {
            thread.Join();
        }
        return Enumerable.Range(0, this.threads.Length).Sum(i => this.units[i * 16]);
    }

    // slot is the thread's counter, 16 longs apart so that the threads share no cache line
    private void Run(int slot) {
        OwnThreads.RegisterCurrent();
        var x = (ulong)slot + 1;
        long count = 0;
        while (!this.stopping) {
            // about a microsecond of dependent integer work, which the JIT cannot fold away
            for (var i = 0; i < 1000; i++) {
                x ^= x << 13;
                x ^= x >> 7;
                x ^= x << 17;
            }
            if (this.measuring) {
                count++;
            }
        }
        this.units[slot] = count + (long)(x & 0);
    }
}
