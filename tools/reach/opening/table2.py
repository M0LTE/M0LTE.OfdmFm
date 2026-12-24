#!/usr/bin/env python3
"""table2.py DIR : the 3 kHz and full-band openings on the realistic FM link. Reads real2-<variant>-<link>-144.txt."""
import glob,os,re,sys
from collections import defaultdict
d=sys.argv[1]; T=defaultdict(dict)
for f in glob.glob(d+"/real2-*.txt"):
    m=re.match(r"(?:real2-)?(3k-\dt-\dh|full-\dt-\dh)-(lp8|cut300|cut400)",os.path.basename(f))
    for l in open(f):
        if l.startswith("R "):
            p=[x.strip() for x in l.split("|")]; T[m[1],m[2]][float(p[1])]=(int(p[5]),int(p[6].split(",")[2]),int(p[7].split(",")[2]),int(p[4]))
def cross(r,i,t):
    ls=sorted(r); ok=None
    for l in reversed(ls):
        if r[l][i]/200>=t: ok=l
        else: break
    if ok is None: return None
    j=ls.index(ok)
    if j==0: return ok
    a,b=r[ls[j-1]][i]/200,r[ok][i]/200
    return ok-(b-t)/(b-a)*(ok-ls[j-1])
S=lambda x:"above" if x is None else f"{x:.2f}"
links={"lp8":"flat","cut300":"300 Hz cut","cut400":"400 Hz cut"}
print("| Path | Opening | Levels run | Header 50% / 90% | Payload 50% / 90% | Whole chain 50% / 90% | Chain 90% against today's | Least found |\n|---|---|---|---|---|---|---|---|")
for fam,base in (("3k","3k-3t-2h"),("full","full-1t-1h")):
    for k in links:
        for v in sorted({a for a,b in T if a.startswith(fam)},key=lambda v:(v!=base,v)):
            r=T.get((v,k))
            if not r: continue
            c=[f"{S(cross(r,i,.5))} / {S(cross(r,i,.9))}" for i in range(3)]
            g=(cross(T[base,k],2,.9) or 9)-(cross(r,2,.9) or 9)
            n=re.findall(r"\d",v[2:] if fam=="3k" else v)
            print(f"| {links[k]} | {'3 kHz' if fam=='3k' else 'full band'} {n[0]}+{n[1]} | {len(r)} | {' | '.join(c)} | {g:+.2f} dB | {min(x[3] for x in r.values())} of 200 |")
print()
for k in sorted(T): print(k, {l:T[k][l] for l in sorted(T[k])})
