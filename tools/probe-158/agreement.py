import sys,gzip
def op(p): return gzip.open(p,'rt') if p.endswith('.gz') else open(p)
R=[]
for l in op(sys.argv[1]):
    if not l.startswith('AGREE ') or l.startswith('AGREE path'): continue
    f=[x.strip() for x in l[6:].split('|')]
    R.append(dict(path=f[0],fmt=int(f[1]),drive=int(f[4]),opening=f[5],ppm=float(f[6]),level=float(f[7]),dec=int(f[9]),serr=int(f[10]),
                  diff=None if f[12]=='-' else float(f[12]), pt=None if f[13]=='-' else float(f[13]), prt=None if f[14]=='-' else float(f[14])))
mode=sys.argv[2] if len(sys.argv)>2 else 'P'
def line(x,label):
    d=[r['diff'] for r in x if r['diff'] is not None]
    if not d: return
    n=len(d)
    print(f"{label} | bursts {len(x):3} decoded {n:3} | probe less payload: mean {sum(d)/n:+.2f}  within 1 dB {100*sum(abs(v)<=1 for v in d)/n:5.1f}%  within 1.5 dB {100*sum(abs(v)<=1.5 for v in d)/n:5.1f}%  least {min(d):+.2f} most {max(d):+.2f} | payload less truth {sum(r['pt'] for r in x if r['pt'] is not None)/n:+.2f}  probe less truth {sum(r['prt'] for r in x if r['prt'] is not None)/n:+.2f} | start err {min(r['serr'] for r in x)}..{max(r['serr'] for r in x)}")
if mode=='P':
    for path in sorted(set(r['path'] for r in R)):
        for ppm in sorted(set(r['ppm'] for r in R)):
            for lv in sorted(set(r['level'] for r in R)):
                line([r for r in R if r['path']==path and r['level']==lv and r['ppm']==ppm], f"{path:10} {ppm:4.0f}ppm L{lv:3.0f}")
if mode=='D':
    for path in ('flat/lp8',):
        for op_ in ('Full','UpTo3000Hz','UpTo1500Hz'):
            for dr in (6,3,0):
                line([r for r in R if r['path']==path and r['opening']==op_ and r['drive']==dr and r['level']<=28], f"{path} {op_:10} drive {dr} levels to 28")
