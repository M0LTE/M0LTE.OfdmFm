import sys,collections
R=[]
import gzip
for l in (gzip.open(sys.argv[1],'rt') if sys.argv[1].endswith('.gz') else open(sys.argv[1])):
    if not l.startswith('CLOCK ') or l.startswith('CLOCK variant'): continue
    f=[x.strip() for x in l[6:].split('|')]
    if f[5]=='-': continue
    R.append((f[0],f[1],int(f[2]),float(f[3]),float(f[4]),float(f[5]),float(f[6])))
base={(r[1],r[2],r[3]):r[5] for r in R if r[0]==(sys.argv[2] if len(sys.argv)>2 else 'same-say') and r[4]==0}
vs=[]
for r in R:
    if r[0] not in vs: vs.append(r[0])
print('variant | for each ppm 0,50,100,200,950: worst error dB over paths, widths (levels>=8) / mean abs  || the same for levels -8,0 relative to same-say at 0 ppm')
for v in vs:
    out=[]
    for lo,hi,rel in ((8,99,False),(-99,7,True)):
        for ppm in (0,50,100,200,950):
            x=[(r[5]-(base.get((r[1],r[2],r[3]),0) if rel else 0)) for r in R if r[0]==v and r[4]==ppm and lo<=r[3]<=hi]
            if x: out.append(f"{min(x):+5.1f}/{sum(abs(a) for a in x)/len(x):4.2f}")
        out.append('||')
    print(f"{v:20} | "+" ".join(out))
if len(sys.argv)>3:
    v=sys.argv[3]
    print('detail',v,': path tones level | error at 0,50,100,200,950')
    keys=sorted(set((r[1],r[2],r[3]) for r in R if r[0]==v))
    for k in keys:
        print(k, ' '.join(f"{r[5]:+.1f}" for ppm in (0,50,100,200,950) for r in R if r[0]==v and (r[1],r[2],r[3])==k and r[4]==ppm))
