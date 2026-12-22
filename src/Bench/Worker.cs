namespace ThreadPoolBench;

// One closed-loop worker's results, published when it stops.
internal sealed class Worker {
    public Worker(int capacity) {
        this.Latencies = new long[capacity];
    }

    // in Stopwatch ticks
    public long[] Latencies { get; }

    public int Recorded { get; set; }

    public long Dropped { get; set; }

    public long Errors { get; set; }

    public string FirstError { get; set; }
}
