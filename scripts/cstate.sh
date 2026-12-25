#!/bin/bash
# scripts/cstate.sh <on|off> <server cpus> <client cpus>: 4 W, the sender rule and 16 W on http, hand-offs and the Redis-free
# cells, with deep idle states enabled (on) or disabled by `cpupower idle-set -D 2` (off). It records the time spent
# in each idle state per stage and each CPU's clock once a second, and refuses to start on a busy machine or when the
# idle states do not match <on|off>.
set -u
cd "$(dirname "$0")/.."; tag=$1 server=$2 client=$3; v=pr138808-18c3d46
o=out/cstate-$tag; mkdir -p out
off=0; on=0
for s in /sys/devices/system/cpu/cpu0/cpuidle/state*; do
    (( $(cat $s/latency) >= 2 )) || continue
    if (( $(cat $s/disable) )); then off=$((off + 1)); else on=$((on + 1)); fi
done
case $tag in
    on) (( off == 0 )) || { echo "deep idle states are disabled; run: sudo cpupower idle-set -E" >&2; exit 1; } ;;
    off) (( on == 0 )) || { echo "deep idle states are enabled; run: sudo cpupower idle-set -D 2" >&2; exit 1; } ;;
    *) echo "usage: scripts/cstate.sh <on|off> <server cpus> <client cpus>" >&2; exit 2 ;;
esac
load=$(cut -d' ' -f1 /proc/loadavg)
awk -v l=$load 'BEGIN { exit !(l > 2) }' && { echo "1-minute load is $load; wait for the machine to be idle" >&2; exit 1; }
{
    echo "host $(hostname) tag $tag $(date -Is) load $(cut -d' ' -f1-3 /proc/loadavg)"
    echo "governor $(cat /sys/devices/system/cpu/cpu0/cpufreq/scaling_governor) epp $(cat /sys/devices/system/cpu/cpu0/cpufreq/energy_performance_preference 2>/dev/null)"
    for s in /sys/devices/system/cpu/cpu0/cpuidle/state*; do echo "idle $(cat $s/name) latency $(cat $s/latency) disabled $(cat $s/disable)"; done
} > $o.log
# one line per second: time, then each CPU's clock in kHz, numbered as the kernel numbers them
(while :; do echo "$(date +%s) $(cat /sys/devices/system/cpu/cpu[0-9]*/cpufreq/scaling_cur_freq | tr '\n' ' ')"; sleep 1; done) > $o-freq.txt &
sampler=$!
trap 'kill $sampler 2>/dev/null' EXIT
stage() {
    local name=$1; shift
    echo "stage $name start $(date +%s) $(python3 -I scripts/idlesnap.py)" >> $o.log
    "$@"
    echo "stage $name end $(date +%s) $(python3 -I scripts/idlesnap.py)" >> $o.log
}
run() { ./run.sh "$@" variants/sender.txt > /dev/null 2>> $o.err; echo "file $(ls -t out/*.tsv | head -1)" >> $o.log; }
: > $o.err
stage http run -r 4 -c "1 4 16 64" -w 2 -m 4
stage hand1 run -s handoff -r 3 -c 1 -d "10 15 20 30" -w 1 -m 2
stage hand4 run -s handoff -r 3 -c 4 -d "5 15" -w 1 -m 2
rm -f $o-rf.jsonl; w=--warmup,2,--duration,4
stage rf env SERVER_CPUS=$server scripts/redisfree.sh work/repro $o-rf.jsonl 4 4w:$v: sender:$v-sender: 16w:$v-ceil: -- \
    a:$client:--callers,64,--work-us,5,$w one:$client:--callers,1,$w hits:$client:--callers,64,--work-us,1,--hit,0.78,$w 2>> $o.err
echo "file $o-rf.jsonl" >> $o.log
echo "done $(date -Is) load $(cut -d' ' -f1-3 /proc/loadavg)" >> $o.log
python3 -I scripts/cscmp.py $o.log
