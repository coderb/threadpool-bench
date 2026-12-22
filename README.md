# threadpool-bench

The benchmarks behind the measurements posted on https://github.com/dotnet/runtime/pull/138808, with the two builds
that compare its spin ceiling at 4 and at 16 times the estimated wake latency ("change 3").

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
18c3d46, carried to v11.0.1; its patch 1 is the pull request's work up to 2a9e0f44e72 as one commit. The other build
adds change 3.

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

The rows record the process's `DOTNET_*` environment variables, which can include local paths.

## License

MIT. The patches under `corelib/` change dotnet/runtime, which is MIT licensed by the .NET Foundation and
contributors.
