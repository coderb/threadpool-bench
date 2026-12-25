# threadpool-bench

The benchmarks behind the measurements posted on https://github.com/dotnet/runtime/pull/138808, with builds that
compare its spin ceiling at 4 and at 16 times the estimated wake latency W ("change 3"), at 16 W only while pool
threads send the signals, and with a trace of when work reaches the pool.

## What each load does

All of them are closed loops: each of `c` callers starts its next operation when its last one completes. There is no
timer and no deliberate burst, so when work reaches the pool depends on how fast the pool, the client and the server
run.

- `http`: each caller awaits a GET through `SocketsHttpHandler` over HTTP/1.1, on a connection of its own, to a
  Kestrel server in another process on the same machine. The server always runs on .NET 10, so only the client's
  runtime varies. `-d <us>` makes the server busy-wait that long before it answers; the default is no delay.
- `handoff`: no sockets. Each operation hands a `TaskCompletionSource` to a thread outside the pool, which completes
  it after a set delay. Each caller has its own delay; they are not synchronized. It measures what spinning through a
  gap costs.
- `fork`: as `handoff`, but the continuation of each hand-off also queues an item that does nothing, so that pool
  threads send about half of the semaphore's signals while the gap is still set from outside.
- `chain`: each operation computes on its pool thread for the delay, then awaits `Task.Yield()`.
- `relaywork`: each operation computes for the delay, and queues an item that computes for half of it.
- The Redis-free repro of dotnet/runtime#135855, https://github.com/seredis/dotnet11-threadpool-repro, run by
  `scripts/redisfree.sh` on the builds here: callers share one connection, and one read loop completes every reply it
  finds in a read.

The async SqlClient figures posted on the pull request came from a separate test that needs a SQL Server, and is not
included.

## Building

Linux, with the .NET 11 SDK and the .NET 10 and 11.0.1 runtimes installed.

```
corelib/build.sh pr138808-18c3d46
corelib/build.sh pr138808-18c3d46-ceil
```

Each clones dotnet/runtime at v11.0.1, applies the patches in `corelib/<name>/`, rebuilds `System.Private.CoreLib` as
IL, and makes a private dotnet root under `./work` (or `$TPBENCH_WORK`). `pr138808-18c3d46` is the pull request at
18c3d46, carried to v11.0.1; its patch 1 is the pull request's work up to 2a9e0f44e72 as one commit. The others add
one patch each:

- `pr138808-18c3d46-ceil`: change 3, a ceiling of 16 W.
- `pr138808-18c3d46-sender`: 16 W while a moving average says pool threads send at least a quarter of the signals,
  and 4 W otherwise.
- `pr138808-18c3d46-trace` and `pr138808-18c3d46-ceil-trace`: 4 W and 16 W with the trace below.

## Running

```
./run.sh -r 5 -c "1 4 16 64" -w 3 -m 8 variants/change3.txt
./run.sh -s handoff -r 2 -c "1 4" -d "5 15 30 60 100" -w 2 -m 5 variants/change3.txt
```

`run.sh` rotates the variants' order each repetition, writes a row per run to `out/` and prints each variant's
medians. `variants/stock.txt` compares the installed .NET 10 and 11. The columns are described in
`src/Bench/Report.cs`; the `pool` column is the semaphore's estimated wake latency, spin limit and spinner cap at the
end of the run.

The Redis-free cells, with the client on CPUs 2-7 and the server on 8-15 (choose sets that share no core):

```
git clone https://github.com/seredis/dotnet11-threadpool-repro work/repro
git -C work/repro checkout 0c8f8d7
mkdir -p out
SERVER_CPUS=8-15 scripts/redisfree.sh work/repro out/redisfree.jsonl 3 \
    pr138808-18c3d46 pr138808-18c3d46-ceil -- \
    a:2-7:--callers,64,--work-us,5 one:2-7:--callers,1 hits:2-7:--callers,64,--work-us,1,--hit,0.78
```

`variants/sender.txt` compares the three ceilings; the new loads run as `-s fork`, `-s chain` and `-s relaywork`,
with `-d` the gap in microseconds.

## Tracing

The trace builds record, per thread, when work is queued from outside the pool and by pool threads, when the semaphore
is signaled, and how each spin starts and ends. A startup hook stops the trace after a set time and writes it when the
process exits:

```
dotnet build -c Release scripts/trace/hook
mkdir -p traces/4w traces/16w
./run.sh -r 3 -c "4 16 64" -w 2 -m 5 variants/trace.txt
python3 scripts/trace/analyze.py traces/*/*.trace
python3 scripts/trace/active.py traces 4w 16w
```

`analyze.py` reads the last 300 ms before the trace stopped: `d10` is the variance over the mean of arrivals per 10 us
window (1 for a random stream), and `next50` how long after a spin ran out the next signal came. `active.py` gives the
share of signals that pool threads sent, and what the other pool threads were doing while one spun. Tracing costs a
few percent of throughput.

The rows record the process's `DOTNET_*` environment variables, which can include local paths.

## Deep idle states

`scripts/cstate.sh` runs the three ceilings on http, hand-offs and the Redis-free cells in one pass, and records the
time spent in each idle state per stage and each CPU's clock once a second. Run it once with every idle state enabled
and once after `sudo cpupower idle-set -D 2` (`sudo cpupower idle-set -E` restores them), giving the server's and
the client's CPUs:

```
scripts/cstate.sh on 8-15 2-7
sudo cpupower idle-set -D 2
scripts/cstate.sh off 8-15 2-7
sudo cpupower idle-set -E
python3 scripts/cscmp.py out/cstate-on.log out/cstate-off.log
```

It refuses to start when the idle states don't match `on` or `off`, or when the 1-minute load is over 2.

## License

MIT. The patches under `corelib/` change dotnet/runtime, which is MIT licensed by the .NET Foundation and
contributors.
