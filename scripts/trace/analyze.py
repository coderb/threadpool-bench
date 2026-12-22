# Per trace: how signals and outside work are spaced, against a random (Poisson) stream of the same rate, and how spins end.
import array,sys,re,bisect,statistics as st
from concurrent.futures import ProcessPoolExecutor
def q(s,p): return s[min(len(s)-1,int(p*len(s)))]/1e3 if s else float('nan')
def load(f):
    a=array.array('q'); a.frombytes(open(f,'rb').read()); i=0; rings=[]
    while i<len(a):
        n,m=a[i],a[i+1]; ev=a[i+2:i+2+m]; i+=2+m
        if m: rings.append((n>m,ev))
    return rings
def disp(t,lo,hi,w):
    n=int((hi-lo)//w); c=[0]*n
    for x in t:
        k=int((x-lo)//w)
        if 0<=k<n: c[k]+=1
    m=sum(c)/n
    return (sum((x-m)**2 for x in c)/n)/m if m else float('nan')
def one(f):
    rings=load(f)
    hi=max(e[-1]>>4 for _,e in rings)-20_000_000
    lo=max([e[0]>>4 for w,e in rings if w]+[hi-300_000_000,min(e[0]>>4 for _,e in rings)])
    ev={k:[] for k in range(1,9)}; claim=[]; run=[]
    for _,e in rings:
        s=None
        for x in e:
            t=x>>4;k=x&15
            if lo<=t<=hi:
                ev[k].append(t)
                if k==5 and s: claim.append(t-s)
                if k==6 and s: run.append((t,t-s))
            if k==4: s=t
            elif k in(5,6): s=None
    for v in ev.values(): v.sort()
    sig=ev[3]; ms=(hi-lo)/1e6; r=dict(ms=ms)
    for name,t in(("ext",ev[1]),("sig",sig),("all",sorted(ev[1]+ev[2]))):
        g=sorted(b-a for a,b in zip(t,t[1:]))
        if len(g)<50: continue
        m=sum(g)/len(g); sd=(sum((x-m)**2 for x in g)/len(g))**.5
        r[name]=dict(rate=len(t)/ms,mean=m/1e3,p50=q(g,.5),p90=q(g,.9),p99=q(g,.99),cv=sd/m,lt1=sum(x<1000 for x in g)/len(g),
          quiet=sum(x for x in g if x>=10000)/sum(g),d10=disp(t,lo,hi,10_000),d50=disp(t,lo,hi,50_000))
    claim.sort(); after=[]
    for t,_ in run:
        i=bisect.bisect_right(sig,t)
        if i<len(sig): after.append(sig[i]-t)
    after.sort()
    r["spin"]=dict(n=(len(claim)+len(run))/ms,found=len(claim)/max(1,len(claim)+len(run)),c50=q(claim,.5),c90=q(claim,.9),run50=q(sorted(d for _,d in run),.5),
        next50=q(after,.5),next90=q(after,.9),refused=len(ev[7])/ms,woken=len(ev[8])/ms,
        avgspin=(sum(claim)+sum(d for _,d in run))/(hi-lo))
    return f,r
if __name__=="__main__":
    with ProcessPoolExecutor(8) as p: res=list(p.map(one,sys.argv[1:]))
    G={}
    for f,r in res:
        d,b=f.split('/')[-2:]
        m=re.search(r'_c=(\d+)_',b)
        cell="http c="+m[1] if m else ("rf one" if "callers_1_" in b else "rf hits" if "hit" in b else "rf a")
        G.setdefault((cell,d.split('-')[-1]),[]).append(r)
    def md(rs,a,b): v=[r[a][b] for r in rs if a in r]; return st.median(v) if v else float('nan')
    for (c,w),rs in sorted(G.items()):
        print(f"\n## {c} {w} runs={len(rs)} window={st.median(r['ms'] for r in rs):.0f}ms")
        for a in("ext","sig","all","spin"):
            ks=next((r[a].keys() for r in rs if a in r),[])
            print("  ",a," ".join(f"{k}={md(rs,a,k):.2f}" for k in ks))
