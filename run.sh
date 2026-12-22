#!/bin/bash
# Runs a scenario once per variant per repetition, rotating the variants' order each repetition so that drift
# over the run falls on all of them alike, and appends a row per run to out/<time>-<scenario>.tsv. It starts the
# server for the network scenarios, and prints the medians per variant at the end.
#
#   run.sh [-r reps] [-c "concurrency ..."] [-d "delay us ..."] [-p "client cpus ..."] [-S server-cpus]
#          [-n burner-threads] [-s scenario] [-w warmup] [-m measure] [variants-file]
#
# -d is the server's delay for the http scenario, and the external threads' for handoff. -n runs that many burner
# threads in the client process, on its CPUs, and reports their rate (Burner).
#
# -p limits the client to a set of CPUs, as a container's CPU limit would: each item is either a count N, the first
# N cores with one hardware thread each, or a CPU list in taskset's form, such as 0-7. The server is moved to the
# CPUs of every core the client does not use, or to -S's list, so that the two do not compete for a core. Rows
# name the client's processor count in the scenario, such as http-p4.
#
# The variants file (default variants/stock.txt) describes its format.
set -euo pipefail
cd "$(dirname "$0")"

reps=3
concurrencies="16"
delays="0"
client_sets=""
server_cpus=""
burn=0
scenario=http
warmup=5
measure=10
while getopts r:c:d:p:S:n:s:w:m: opt; do
    case $opt in
        r) reps=$OPTARG ;;
        c) concurrencies=$OPTARG ;;
        d) delays=$OPTARG ;;
        p) client_sets=$OPTARG ;;
        S) server_cpus=$OPTARG ;;
        n) burn=$OPTARG ;;
        s) scenario=$OPTARG ;;
        w) warmup=$OPTARG ;;
        m) measure=$OPTARG ;;
        *) exit 2 ;;
    esac
done
shift $((OPTIND - 1))
variants_file=${1:-variants/stock.txt}
roots=${TPBENCH_ROOTS:-roots}
port=5180

./build.sh >/dev/null

mapfile -t variants < <(grep -vE '^\s*(#|$)' "$variants_file")
for v in "${variants[@]}"; do
    read -r _ tfm root _ <<<"$v"
    [[ -f src/Bench/bin/Release/$tfm/tpbench.dll ]] || { echo "no client build for $tfm" >&2; exit 1; }
    [[ $root == - || -x $roots/$root/dotnet ]] || { echo "no dotnet in $roots/$root" >&2; exit 1; }
done

mkdir -p out
out=out/$(date +%Y%m%d-%H%M%S)-$scenario.tsv
dotnet src/Bench/bin/Release/net10.0/tpbench.dll header >"$out"

if [[ $scenario == http ]]; then
    dotnet src/Server/bin/Release/net10.0/tpbench-server.dll $port &
    server=$!
    trap 'kill $server' EXIT
    for _ in $(seq 100); do
        (exec 3<>/dev/tcp/127.0.0.1/$port) 2>/dev/null && break
        sleep 0.1
    done
fi

# the CPUs of a taskset list, one per line
expand_cpus() {
    local part
    for part in ${1//,/ }; do
        if [[ $part == *-* ]]; then
            seq "${part%-*}" "${part#*-}"
        else
            echo "$part"
        fi
    done
}

# a core's identity: its package and core id
core_of() {
    echo "$(cat /sys/devices/system/cpu/cpu$1/topology/physical_package_id):$(cat /sys/devices/system/cpu/cpu$1/topology/core_id)"
}

# the client's CPU list for a -p item
client_cpus() {
    if [[ $1 == *[-,]* ]]; then
        echo "$1"
        return
    fi
    local cpu cores=() taken=()
    for cpu in $(expand_cpus "$(cat /sys/devices/system/cpu/online)"); do
        local core
        core=$(core_of "$cpu")
        [[ " ${cores[*]} " == *" $core "* ]] && continue
        cores+=("$core")
        taken+=("$cpu")
        ((${#taken[@]} == $1)) && break
    done
    ((${#taken[@]} == $1)) || { echo "fewer than $1 cores" >&2; exit 1; }
    local IFS=,
    echo "${taken[*]}"
}

# the CPUs of every core none of the given CPUs is on
other_cores_cpus() {
    local cpu used=() free=()
    for cpu in $(expand_cpus "$1"); do
        used+=("$(core_of "$cpu")")
    done
    for cpu in $(expand_cpus "$(cat /sys/devices/system/cpu/online)"); do
        [[ " ${used[*]} " == *" $(core_of "$cpu") "* ]] || free+=("$cpu")
    done
    local IFS=,
    echo "${free[*]}"
}

n=${#variants[@]}
for ((rep = 0; rep < reps; rep++)); do
    for p in ${client_sets:-all}; do
        pin=()
        cpus_arg=()
        if [[ $p != all ]]; then
            cpus=$(client_cpus "$p")
            pin=(taskset -c "$cpus")
            cpus_arg=(cpus=$(expand_cpus "$cpus" | wc -l))
            if [[ $scenario == http ]]; then
                taskset -a -cp "${server_cpus:-$(other_cores_cpus "$cpus")}" $server >/dev/null
            fi
            echo "client on CPUs $cpus, server on $(taskset -cp $server | sed 's/.*: //')" >&2
        fi
        for d in $delays; do
            for c in $concurrencies; do
                for ((i = 0; i < n; i++)); do
                    read -r label tfm root settings <<<"${variants[(i + rep) % n]}"
                    host=dotnet
                    env=()
                    if [[ $root != - ]]; then
                        host=$roots/$root/dotnet
                        env+=("DOTNET_ROOT=$roots/$root")
                    fi
                    for s in $settings; do
                        env+=("${s//\{repo\}/$PWD}")
                    done
                    "${pin[@]}" env "${env[@]}" "$host" "src/Bench/bin/Release/$tfm/tpbench.dll" \
                        scenario=$scenario c=$c delay=$d burn=$burn "${cpus_arg[@]}" warmup=$warmup measure=$measure label=$label >>"$out" || true
                    echo "rep $((rep + 1))/$reps p=$p d=$d c=$c $label: $(tail -1 "$out" | cut -f7,13,8,10)" >&2
                done
            done
        done
    done
done

echo "$out"
dotnet src/Bench/bin/Release/net10.0/tpbench.dll summarize "$out"
