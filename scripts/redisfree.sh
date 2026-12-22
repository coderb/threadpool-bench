#!/usr/bin/env bash
# Runs the Redis-free repro of dotnet/runtime#135855 (https://github.com/seredis/dotnet11-threadpool-repro) by
# hand, on the runtimes of this repo's variants, so that private dotnet roots can be measured: its own runner
# builds one Docker image per published runtime.
#
#   scripts/redisfree.sh <repro checkout> <out.jsonl> <repeats> <variant>... -- <cell>...
#
# A variant is net10, net11, or the name of a dotnet root under $TPBENCH_WORK/roots (corelib/build.sh), or
# <label>:<one of those>:<VAR=value,...> to run it with settings under its own label, {repo} in a value standing
# for this repo's path. A cell
# is name:cpus:client options, with the options' spaces as commas, e.g. "a:2-7:--callers,64,--work-us,5".
# Each repetition runs every cell on every variant, rotating the variants' order. The server is the repro's
# blocking echo server on .NET 10, on $SERVER_CPUS.
set -euo pipefail

repro=$1
out=$2
repeats=$3
shift 3
variants=()
while [[ $1 != -- ]]; do
    variants+=("$1")
    shift
done
shift
cells=("$@")

repo_dir=$(cd "$(dirname "$0")/.." && pwd)
work=${TPBENCH_WORK:-$repo_dir/work}
server_cpus=${SERVER_CPUS:?set SERVER_CPUS to the CPUs of the echo server, such as 8-15}
port=${PORT:-7000}
bin=$work/redisfree-bin

for tfm in net10.0 net11.0; do
    dotnet build -c Release "$repro/src/Repro/Repro.csproj" -p:Tfm=$tfm -o "$bin/$tfm" -v q -nologo | grep -E 'error|warn' || true
done

taskset -c "$server_cpus" dotnet "$bin/net10.0/Repro.dll" serve --port "$port" > /dev/null &
server=$!
trap 'kill $server' EXIT
sleep 2

run() {
    local root=$1 settings=$2 cpus=$3 label=$4
    shift 4
    local env=()
    [[ -n $settings ]] && IFS=, read -ra env <<< "${settings//\{repo\}/$repo_dir}"
    case $root in
        net10) env "${env[@]}" taskset -c "$cpus" dotnet "$bin/net10.0/Repro.dll" client --port "$port" --label "$label" "$@" ;;
        net11) env "${env[@]}" taskset -c "$cpus" dotnet "$bin/net11.0/Repro.dll" client --port "$port" --label "$label" "$@" ;;
        *) env DOTNET_ROOT="$work/roots/$root" "${env[@]}" taskset -c "$cpus" "$work/roots/$root/dotnet" "$bin/net11.0/Repro.dll" client --port "$port" --label "$label" "$@" ;;
    esac
}

n=${#variants[@]}
for ((r = 0; r < repeats; r++)); do
    for cell in "${cells[@]}"; do
        name=${cell%%:*}
        rest=${cell#*:}
        cpus=${rest%%:*}
        IFS=, read -ra opts <<< "${rest#*:}"
        for ((i = 0; i < n; i++)); do
            variant=${variants[(i + r) % n]}
            label=$variant root=$variant settings=
            if [[ $variant == *:* ]]; then
                IFS=: read -r label root settings <<< "$variant"
            fi
            echo "rep $((r + 1)) cell $name $label" >&2
            run "$root" "$settings" "$cpus" "$label/$name" "${opts[@]}" >> "$out"
        done
    done
done
