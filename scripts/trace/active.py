# Per traced load: who signals, and what the other workers are doing while one spins (16 W traces show the long spins)
import glob,re,sys,os,bisect,statistics as st
from concurrent.futures import ProcessPoolExecutor
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import analyze
def one(f):
    rings=[[(x>>4,x&15) for x in e] for _,e in analyze.load(f) if e]
    raw=analyze.load(f); hi=max(e[-1]>>4 for _,e in raw)-20_000_000
    lo=max([e[0]>>4 for w,e in raw if w]+[hi-300_000_000,min(e[0]>>4 for _,e in raw)])
    ws=ss=0; ev=[]
    for n,e in enumerate(rings):
        worker=any(k in(4,5,6,8) for _,k in e); state=None
        for t,k in e:
            if k==3 and lo<=t<=hi: ss+=1; ws+=worker
            new={4:'s',5:'b',8:'b',6:'p',7:'p'}.get(k)
            if new and new!=state: ev.append((t,n,state,new)); state=new
    ev.sort(); b=s=0; start={}; T=[0.0]*4; tot=0.0; prev=None; late=[0.0,0.0,0.0]
    # time-weighted over spinning threads: others busy 0/1+, others spinning 0/1+
    for t,n,old,new in ev:
        if prev is not None and prev>=lo and t<=hi and s:
            d=(t-prev)*s; tot+=d
            T[(b>0)*2+(s>1)]+=d
            for u in start.values():
                a=max(0,t-max(prev,u+8000))
                late[0]+=a
                if b>0 : late[1]+=a
                if b+s>1: late[2]+=a
        prev=t
        if old=='s': s-=1; start.pop(n,None)
        if old=='b': b-=1
        if new=='s': s+=1; start[n]=t
        if new=='b': b+=1
    q=lambda x: x/tot if tot else float('nan')
    l=lambda x: x/late[0] if late[0] else float('nan')
    return ws/max(1,ss), q(T[0]),q(T[1]),q(T[2]),q(T[3]), l(late[1]), l(late[2])
if __name__=='__main__':
    fs=[(d,f) for d in sys.argv[2:] for f in sorted(glob.glob(f"{sys.argv[1]}/{d}/*.trace"))]
    with ProcessPoolExecutor(8) as p: res=list(p.map(one,[f for _,f in fs]))
    G={}
    for (d,f),r in zip(fs,res):
        b=os.path.basename(f); h=re.search(r'scenario=(\w+)_c=(\d+)_delay=(\d+)',b)
        c=f"{h[1]} c={h[2]} d={h[3]}" if h else ("rf one" if "callers_1_" in b else "rf hits" if "hit" in b else "rf a")
        G.setdefault((c,d),[]).append(r)
    print("load; signals sent by workers | spinning time: alone, +spinner only, +busy only, +both | of spinning past 8 us: some other busy, some other busy or spinning")
    for (c,d),rs in sorted(G.items()): print(f"{c:18}{d:13}"+" ".join(f"{st.median(r[i] for r in rs):5.2f}" for i in range(7)))
