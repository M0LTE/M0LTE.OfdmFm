#!/usr/bin/env python3
"""loss.py BEFORE AFTER : the loss baseline by scenario, over the seeds both have."""
import re,sys
from collections import defaultdict,OrderedDict
def load(f):
    d=OrderedDict()
    for l in open(f):
        if l.startswith("LOSS id="):
            k=dict(x.split("=",1) for x in l.split()[1:] if "=" in x); d[(k["id"],int(k["seed"]))]=k
    return d
a,b=load(sys.argv[1]),load(sys.argv[2]); ids=list(OrderedDict.fromkeys(k[0] for k in a))
order="impulses-off impulses-light impulses-moderate impulses-heavy flutter-off flutter-3hz-0.5 flutter-3hz-0.9 flutter-20hz-0.5 flutter-20hz-0.9 flutter-sweep-0.5 flutter-sweep-0.9 step-off step-12db three-off three-impulses hidden-off hidden-impulses busy-144800 busy-off-carrier busy-144800-carrier".split()
print("| Scenario | Seeds | Offered | Delivered before | after | Change | Bursts not decoded before | after |\n|---|---|---|---|---|---|---|---|")
tot=[0,0,0,0,0]
for i in [x for x in order if x in ids]+[x for x in ids if x not in order]:
    ss=[s for s in range(1,9) if (i,s) in a and (i,s) in b]
    if not ss: continue
    f=lambda d,k:sum(int(d[(i,s)][k]) for s in ss)
    A,B=f(a,"delivered"),f(b,"delivered"); n1,n2=f(a,"notdecoded"),f(b,"notdecoded")
    for j,v in enumerate((f(b,"offered"),A,B,n1,n2)): tot[j]+=v
    print(f"| {i} | {len(ss)} | {f(b,'offered')} | {A} | {B} | {100*(B-A)/A:+.1f}% | {n1} | {n2} |")
print(f"| all | | {tot[0]} | {tot[1]} | {tot[2]} | {100*(tot[2]-tot[1])/tot[1]:+.1f}% | {tot[3]} | {tot[4]} |")
