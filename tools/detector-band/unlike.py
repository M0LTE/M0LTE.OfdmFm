import re,sys
from collections import OrderedDict,defaultdict
def load(f):
    d=OrderedDict(); case=None
    for l in open(f):
        m=re.match(r"# (.+), seed (\d+)",l)
        if m: case=(m[1],int(m[2])); continue
        m=re.match(r"#\s+(\d->\d) offered (\d+) .*? delivered (\d+) lost (\d+) .*?\| bursts (\d+) lost (\d+) \[(.*?)\].*?last 20 ([\d.]+) to ([\d.]+)",l)
        if m and case: d.setdefault((case[0],m[1]),{})[case[1]]=(int(m[2]),int(m[3]),int(m[5]),int(m[6]),float(m[8]),float(m[9]),m[7])
    return d
a,b=load(sys.argv[1]),load(sys.argv[2])
print("| Case | Way | Delivered before | after | Bursts lost before | after | Mean of the last rates, kbit/s, before | after |\n|---|---|---|---|---|---|---|---|")
for k in a:
    A,B=a[k],b.get(k,{})
    f=lambda D:(f"{sum(v[1] for v in D.values())}/{sum(v[0] for v in D.values())}",f"{sum(v[3] for v in D.values())}/{sum(v[2] for v in D.values())}",f"{sum((v[4]+v[5])/2 for v in D.values())/max(1,len(D)):.1f}")
    x,y=f(A),f(B); print(f"| {k[0]} | {k[1]} | {x[0]} | {y[0]} | {x[1]} | {y[1]} | {x[2]} | {y[2]} |")
    if len(sys.argv)>3:
        for s in A:
            if s in B and A[s][1]!=B[s][1]: print("    seed",s,A[s][1:],B[s][1:])
