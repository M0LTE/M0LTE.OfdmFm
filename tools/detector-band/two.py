#!/usr/bin/env python3
"""two.py BEFORE AFTER : tables of the two-station probe, 8 seeds a row."""
import re,sys
from collections import defaultdict
def load(f):
    d=defaultdict(list)
    for l in open(f):
        m=re.match(r"EDGE (\S+) level (\S+) seed (\d+) \| bursts (\d+) lost (\d+) delivered (\d+)/(\d+) \| tail mode fmt (\S+) x\d+ rate \S+ mean (\S+)",l)
        if m: d[(m[1],float(m[2]))].append((int(m[4]),int(m[5]),int(m[6]),int(m[7]),float(m[9])))
    return d
a,b=load(sys.argv[1]),load(sys.argv[2])
print("| Case | Level | Delivered before | after | Bursts lost before | after | Mean rate at the end, kbit/s, before | after | Seeds that delivered under half, before | after |\n|---|---|---|---|---|---|---|---|---|---|")
def c(v): return f"{sum(x[2] for x in v)}/{sum(x[3] for x in v)}",f"{sum(x[1] for x in v)}/{sum(x[0] for x in v)}",f"{sum(x[4] for x in v)/len(v):.2f}",sum(x[2]*2<x[3] for x in v)
for k in sorted(set(a)|set(b),key=lambda k:(k[0],k[1])):
    x=c(a[k]) if k in a else ("-",)*4; y=c(b[k]) if k in b else ("-",)*4
    print(f"| {k[0]} | {k[1]:g} | {x[0]} | {y[0]} | {x[1]} | {y[1]} | {x[2]} | {y[2]} | {x[3]} | {y[3]} |")
