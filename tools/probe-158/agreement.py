import sys,collections
R=[]
for l in open(sys.argv[1]):
    if not l.startswith('AGREE ') or l.startswith('AGREE path'): continue
    f=[x.strip() for x in l[6:].split('|')]
    R.append(f)
def fl(x): return None if x=='-' else float(x)
print('probe less payload, by path and level: formats with a decode | mean of means | least burst | most burst | payload-truth mean | probe-truth mean || rows where payload reads over 1 dB under truth (clipped) left out: count')
for path in sorted(set(f[0] for f in R)):
    for lv in ('0','8','20','35','50'):
        x=[f for f in R if f[0]==path and f[2]==lv and f[5]!='-']
        ok=[f for f in x if fl(f[13])>-1.0]
        if not ok: continue
        print(f"{path:10} L{lv:>3} | {len(ok):2} | {sum(fl(f[5]) for f in ok)/len(ok):+.2f} | {min(fl(f[6]) for f in ok):+.2f} | {max(fl(f[7]) for f in ok):+.2f} | {sum(fl(f[13]) for f in ok)/len(ok):+.2f} | {sum(fl(f[15]) for f in ok)/len(ok):+.2f} || {len(x)-len(ok)}")
print()
print('probe less opening by opening and drive (flat/lp8 and flat/wide), levels 0, 8, 20: mean | least | most ; opening-truth mean')
for op in ('Full','UpTo3000Hz','UpTo1500Hz'):
    for dr in ('6 dB','3 dB','0 dB'):
        for lv in ('0','8','20','35','50'):
            x=[f for f in R if f[0].startswith('flat') and op in f[1] and dr in f[1] and f[2]==lv and f[9]!='-']
            if not x: continue
            print(f"{op:11} {dr} L{lv:>3} | {sum(fl(f[9]) for f in x)/len(x):+.2f} | {min(fl(f[10]) for f in x):+.2f} | {max(fl(f[11]) for f in x):+.2f} ; {sum(fl(f[14]) for f in x)/len(x):+.2f}")
