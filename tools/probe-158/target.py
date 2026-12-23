import sys,gzip,collections
def op(p): return gzip.open(p,'rt') if p.endswith('.gz') else open(p)
P=[];D={}
for l in op(sys.argv[1]):
    if l.startswith('PICK ') and not l.startswith('PICK kind'):
        f=[x.strip() for x in l[5:].split('|')]
        a=f[9].split(','); b=f[10].split(','); e=f[11].split(',')
        P.append(dict(kind=f[0],case=f[1],width=int(f[2]),ppm=float(f[3]),level=float(f[4]),found=int(f[6]),dec=int(f[7][0]),meas=(f[7][1:]!='n'),serr=int(f[8]),
                      rr=float(a[0]),tm=float(a[1]),old=int(b[0]),orr=float(b[1]),otm=float(b[2]),top=int(e[0]),low=int(e[1]),wider=(int(f[12]) if len(f)>12 else 0),wrr=(float(f[13].split(',')[0]) if len(f)>13 else 0),wtm=(float(f[13].split(',')[1]) if len(f)>13 else 0),wwider=(int(f[13].split(',')[2]) if len(f)>13 else 0)))
    elif l.startswith('DECODE ') and not l.startswith('DECODE case'):
        f=[x.strip() for x in l[7:].split('|')]
        D[(f[0],float(f[1]),int(f[2]))]=(float(f[3]),int(f[4]))
mode=sys.argv[2] if len(sys.argv)>2 else 'T'
def pct(x,p): 
    x=sorted(x); return x[min(len(x)-1,int(len(x)*p))]
def row(x,label):
    tm=[r['tm'] for r in x]; rr=[r['rr'] for r in x]
    n=len(x)
    sh=[D.get((r['case'],r['level'],r['old']),(float('nan'),0))[0] for r in x]
    sh=[s for s in sh if s==s]
    tsh=[v[0] for k,v in D.items() if v[1]==1 and any(k[0]==r['case'] and k[1]==r['level'] for r in x[:1])]
    nm=sum(1 for r in x if not r['meas'])
    print(f"{label} | n {n:4} not measured {nm:3} | margin>=2.5: {100*sum(t>=2.45 for t in tm)/n:5.1f}%  >=2.0: {100*sum(t>=1.95 for t in tm)/n:5.1f}%  least {min(tm):5.2f}  5th pct {pct(tm,0.05):5.2f}  median {pct(tm,0.5):5.2f} | within one step slower {100*sum(v>=0.88 for v in rr)/n:5.1f}%  mean rate {sum(rr)/n:.3f} | 256: mean rate {sum(r['orr'] for r in x)/n:.3f} picks decoding: mean {100*sum(sh)/max(1,len(sh)):5.1f}% under 80%: {100*sum(s<0.8 for s in sh)/max(1,len(sh)):5.1f}% | found {100*sum(r['found'] for r in x)/n:3.0f}% decoded {100*sum(r['dec'] for r in x)/n:3.0f}% start err {min(r['serr'] for r in x)}..{max(r['serr'] for r in x)}")
keys=sorted(set((r['kind'],r['width'],r['ppm']) for r in P))
if mode in ('T','F'):
    # F: only probes after a burst the finder found and the receiver decoded, with the probe measured: what a station has
    for k in keys:
        for lv in sorted(set(r['level'] for r in P)):
            x=[r for r in P if (r['kind'],r['width'],r['ppm'])==k and r['level']==lv]
            allx=len(x)
            if mode=='F': x=[r for r in x if r['found'] and r['dec'] and r['meas']]
            if x: row(x,f"{k[0]:9} {k[1]:3} {k[2]:4.0f}ppm L{lv:4.0f} ({len(x)} of {allx})")
if mode=='C':  # by case for one config
    kind,width,ppm=sys.argv[3],int(sys.argv[4]),float(sys.argv[5])
    for case in sorted(set(r['case'] for r in P)):
        for lv in sorted(set(r['level'] for r in P)):
            x=[r for r in P if r['kind']==kind and r['width']==width and r['ppm']==ppm and r['level']==lv and r['case']==case]
            if x: row(x,f"{case:16} L{lv:4.0f}")
if mode=='E':  # edges
    for lv in sorted(set(r['level'] for r in P)):
        x=[r for r in P if r['kind']=='built' and r['width']==333 and r['ppm']==50 and r['level']==lv]
        w=[r for r in x if 'wall' in r['case'] or 'slope' in r['case']]; h=[r for r in x if 'hp' in r['case']]
        print(f"L{lv:4.0f} top within one step (wall, slope paths) {100*sum(abs(r['top'])<=1 for r in w)/len(w):5.1f}%  low edge exact (low-cut paths) {100*sum(r['low']==0 for r in h)/len(h):5.1f}%")
if mode=='D':  # decode share of the true response's picks
    for k,v in sorted(D.items()):
        if v[1]==1: print(k, v[0])
if mode=='S':  # decode share of picks by case and level, and the true pick's share
    kind,width,ppm=sys.argv[3],int(sys.argv[4]),float(sys.argv[5])
    print('case | per level -12,-8,0,8,20: mean decode share of the probe picks % / the true response pick: format, share %')
    for case in sorted(set(r['case'] for r in P)):
        out=[]
        for lv in (-12,-8,0,8,20):
            x=[r for r in P if r['kind']==kind and r['width']==width and r['ppm']==ppm and r['level']==lv and r['case']==case]
            sh=[D[(case,lv,r['old'])][0] for r in x if (case,lv,r['old']) in D]
            tp=[(k[2],v[0]) for k,v in D.items() if k[0]==case and k[1]==lv and v[1]==1]
            out.append(f"{100*sum(sh)/max(1,len(sh)):3.0f}/"+",".join(f"{a}:{100*b:.0f}" for a,b in tp))
        print(f"{case:16} | "+" | ".join(out))
if mode=='Q':  # 950 ppm: decoded bursts only, and start error share within the slack
    for width in (333,56):
        for lv in (-12,-8,0,8,20):
            x=[r for r in P if r['kind']=='built' and r['width']==width and r['ppm']==200 and r['level']==lv]
            d=[r for r in x if r['dec']==1]; ok=[r for r in d if -20<=r['serr']<=20]
            for lab,y in (('decoded',d),('decoded, start within 20',ok)):
                tm=[r['tm'] for r in y]
                if tm: print(f"950ppm {width} L{lv} {lab}: n {len(y)} of {len(x)} | >=2.5: {100*sum(t>=2.45 for t in tm)/len(tm):.1f}% least {min(tm):.2f} | rate {sum(r['rr'] for r in y)/len(y):.3f}")

if mode=='N':
    # The target as worded after the second review, pooled over the offsets. True margins come from a search that stops at 0.05 dB, so 1.95 counts as 2 and 1.45 as 1.5.
    print('tones level | probes, measured | of all: 2 dB or more %, under 1.5 dB (count), least | of measured: 2 dB or more %, under 1.5 dB (count), least | pick uses unsent tones % | within one step slower % | mean rate (measured)')
    for width in sorted(set(r['width'] for r in P), reverse=True):
        for lv in sorted(set(r['level'] for r in P)):
            x=[r for r in P if r['kind']=='built' and r['width']==width and r['level']==lv]
            if not x: continue
            m=[r for r in x if r['meas']]
            def part(y):
                if not y: return '   -      -     -  '
                tm=[r['tm'] for r in y]
                return f"{100*sum(t>=1.95 for t in tm)/len(tm):6.2f}% {sum(t<1.45 for t in tm):4} {min(tm):6.2f}"
            print(f"{width:3} {lv:4.0f} | {len(x):5} {len(m):5} | {part(x)} | {part(m)} | {100*sum(r['wider'] for r in x)/len(x):5.1f} | {100*sum(r['rr']>=0.88 for r in x)/len(x):5.1f} | {(sum(r['rr'] for r in m)/len(m) if m else 0):.3f}")

if mode=='W':
    # The pick by a receiver that knows the sender's limit, against the same wording.
    print('tones level | probes, measured | of all: 2 dB or more %, under 1.5 dB (count), least | of measured: the same | uses unsent tones % | within one step slower % | mean rate (measured)')
    for width in sorted(set(r['width'] for r in P), reverse=True):
        for lv in sorted(set(r['level'] for r in P)):
            x=[r for r in P if r['kind']=='built' and r['width']==width and r['level']==lv]
            if not x: continue
            m=[r for r in x if r['meas']]
            def part(y):
                if not y: return '   -      -     -  '
                tm=[r['wtm'] for r in y]
                return f"{100*sum(t>=1.95 for t in tm)/len(tm):6.2f}% {sum(t<1.45 for t in tm):4} {min(tm):6.2f}"
            print(f"{width:3} {lv:4.0f} | {len(x):5} {len(m):5} | {part(x)} | {part(m)} | {100*sum(r['wwider'] for r in x)/len(x):5.1f} | {100*sum(r['wrr']>=0.88 for r in x)/len(x):5.1f} | {(sum(r['wrr'] for r in m)/len(m) if m else 0):.3f}")
