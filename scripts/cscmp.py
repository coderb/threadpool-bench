# cscmp.py <cstate log> [<cstate log>]: per pass, the share of idle time in each idle state and the clocks per stage;
# then per cell, each variant's median throughput and CPU per operation, and the sender rule's and 16 W's gain over
# 4 W in each pass.
import csv,json,re,statistics as st,sys

def load(path):
    stages,files,snaps={},[],{}
    for line in open(path):
        w=line.split(" ",4)
        if w[0]=="stage":
            snaps[(w[1],w[2])]=(int(w[3]),json.loads(w[4]))
        elif w[0]=="file":
            files.append(w[1].strip())
    for (name,edge),(t,j) in snaps.items():
        if edge=="start" and (name,"end") in snaps:
            stages[name]=(t,snaps[(name,"end")][0],j,snaps[(name,"end")][1])
    cells={}
    for f in files:
        if f.endswith(".jsonl"):
            for l in open(f):
                r=json.loads(l); v,c=r["label"].split("/")
                cells.setdefault("rf "+c,{}).setdefault(v,[]).append((r["ops_per_sec"],r["cpu_us_per_op"]))
        else:
            for r in csv.DictReader(open(f),delimiter="\t"):
                cells.setdefault(f'{r["scenario"]} c={r["c"]}',{}).setdefault(r["label"],[]).append((float(r["ops_s"]),float(r["cpu_us_op"])))
    freq=[]
    for l in open(path.replace(".log","-freq.txt")):
        w=l.split()
        if len(w)>1: freq.append((int(w[0]),[int(x)/1e6 for x in w[1:]]))
    return stages,cells,freq

def describe(path,stages,freq):
    print(f"== {path}")
    for name,(t0,t1,a,b) in stages.items():
        d={k:b["time_us"][k]-a["time_us"].get(k,0) for k in b["time_us"]}
        tot=sum(d.values()) or 1
        samples=[f for t,f in freq if t0<=t<=t1]
        busy=[max(f) for f in samples]
        print(f"  {name:6} idle by state: "+" ".join(f"{k} {100*v/tot:.0f}%" for k,v in d.items())+
              (f" | clock GHz, busiest CPU per second: median {st.median(busy):.2f}, all CPUs median {st.median(x for f in samples for x in f):.2f}" if samples else ""))

def med(R,i): return st.median(r[i] for r in R)

runs=[(p,)+load(p) for p in sys.argv[1:]]
for p,stages,cells,freq in runs: describe(p,stages,freq)
names=[re.search(r"cstate-(\w+)\.log",p)[1] for p,*_ in runs]
print("\ncell".ljust(20)+"".join(f"| 4w {n}: ops/s cpu ".ljust(26)+f"| sender/4w {n} ".ljust(16)+f"| 16w/4w {n} ".ljust(14) for n in names))
for cell in sorted(runs[0][2],key=lambda c:(re.sub(r"\d+","",c),[int(x) for x in re.findall(r"\d+",c)])):
    out=f"{cell:19}"
    for p,stages,cells,freq in runs:
        V=cells.get(cell)
        if not V or "4w" not in V: out+=" | (missing)"; continue
        b=med(V["4w"],0)
        out+=f" | {b/1e3:8.1f}k {med(V['4w'],1):5.2f}  "
        for v in("sender","16w"):
            out+=f" | {100*(med(V[v],0)/b-1):+6.1f}% {med(V[v],1):5.2f} " if v in V else " | -"
    print(out)
