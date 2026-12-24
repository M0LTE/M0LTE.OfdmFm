#!/usr/bin/env python3
"""sense.py BEFORE AFTER : the carrier-sense comparison, summed over the seeds both files have."""
import re,sys
from collections import defaultdict
def load(f):
    d={}
    for l in open(f):
        m=re.match(r"(.+), seed (\d+): (.*)",l)
        if m: d[(m[1],int(m[2]))]=m[3]
    return d
a,b=load(sys.argv[1]),load(sys.argv[2])
g=lambda s,p:int(m[1]) if (m:=re.search(p,s)) else 0
P=[("delivered",r"delivered (\d+)"),("lost",r"lost (\d+)"),("bursts",r"(?:of|bursts) (\d+)[,]"),("collided or overlapping",r"(?:collided bursts|collided|overlapping transmissions) (\d+)"),("not noticed before the end",r"(\d+) not noticed")]
print("| Case | Seeds | "+" | ".join(f"{n}, before -> after" for n,_ in P)+" | median notice, ms, before -> after |\n|"+"---|"*(len(P)+3))
for c in ["two stations, detection alone","two stations, carrier sense","three stations, detection alone","three stations, carrier sense","soak, detection alone","soak, carrier sense"]:
    ss=[s for s in range(1,9) if (c,s) in a and (c,s) in b]
    if not ss: continue
    med=lambda d:sorted(g(d[(c,s)],r"median (\d+)") for s in ss)[len(ss)//2]
    print(f"| {c} | {len(ss)} | "+" | ".join(f"{sum(g(a[(c,s)],p) for s in ss)} -> {sum(g(b[(c,s)],p) for s in ss)}" for _,p in P)+f" | {med(a)} -> {med(b)} |")
