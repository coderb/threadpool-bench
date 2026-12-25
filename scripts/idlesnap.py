# idlesnap.py: one JSON line of idle time (us) and entries per idle state, summed over all CPUs
import glob,json,time
t={};u={}
for d in glob.glob("/sys/devices/system/cpu/cpu[0-9]*/cpuidle/state*"):
    n=open(d+"/name").read().strip()
    t[n]=t.get(n,0)+int(open(d+"/time").read()); u[n]=u.get(n,0)+int(open(d+"/usage").read())
print(json.dumps({"at":time.time(),"time_us":t,"usage":u}))
