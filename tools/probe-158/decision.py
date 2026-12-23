import sys, collections, gzip
def op(p): return gzip.open(p,'rt') if p.endswith('.gz') else open(p)
rows=[]
for l in op(sys.argv[1]):
    if not l.startswith('DECISION ') or l.startswith('DECISION path'): continue
    f=[x.strip() for x in l[9:].split('|')]
    r=dict(name=f[0],level=float(f[1]),ppm=float(f[2]),P=int(f[3]),half=int(f[4]),limit=float(f[5]),seeds=f[6],
           faster=int(f[7]),same=int(f[8]),one=int(f[9]),more=int(f[10]),mm=float(f[11]),sd=float(f[12]),
           topabs=float(f[13].split(',')[0]),topin=int(f[13].split(',')[1].split('/')[0]),n=int(f[13].split('/')[1]),lowabs=float(f[14]),true=f[15],edges=f[16])
    rows.append(r)
def sel(**k): return [r for r in rows if all(r[a]==b for a,b in k.items())]
mode=sys.argv[2]
if mode=='A':
    P=int(sys.argv[3]); half=int(sys.argv[4]); limit=float(sys.argv[5]); ppm=float(sys.argv[6])
    print('path | level: faster/same/one slower/slower still of seeds 1-8 (then of all 32) | true format')
    for r in sel(P=P,half=half,limit=limit,ppm=ppm,seeds='1-8'):
        a=[x for x in sel(P=P,half=half,limit=limit,ppm=ppm,seeds='all') if x['name']==r['name'] and x['level']==r['level']][0]
        ok = r['faster']==0 and r['more']<=1
        print(f"{r['name']:16} {r['level']:5.0f}: {r['faster']}/{r['same']}/{r['one']}/{r['more']}  ({a['faster']}/{a['same']}/{a['one']}/{a['more']}) margin err {a['mm']:+.2f} sd {a['sd']:.2f} {'ok' if ok else 'MISS'} | {r['true']} | edges {r['edges']} top off {a['topabs']:.2f} in1 {a['topin']}/{a['n']} low off {a['lowabs']:.2f}")
if mode=='B':
    print('P half limit ppm | cells(seeds1-8) meeting target of N | faster% same% one% more% (all seeds) | margin err mean, mean sd | never-faster cells')
    keys=sorted(set((r['P'],r['half'],r['limit'],r['ppm']) for r in rows))
    for k in keys:
        s8=sel(P=k[0],half=k[1],limit=k[2],ppm=k[3],seeds='1-8'); al=sel(P=k[0],half=k[1],limit=k[2],ppm=k[3],seeds='all')
        ok=sum(1 for r in s8 if r['faster']==0 and r['more']<=1); nf=sum(1 for r in s8 if r['faster']==0)
        within=sum(1 for r in s8 if r['more']<=1)
        N=sum(r['n'] for r in al)
        print(f"{k[0]} {k[1]} {k[2]:.0f} {k[3]:4.0f} | {ok}/{len(s8)} | {100*sum(r['faster'] for r in al)/N:5.1f} {100*sum(r['same'] for r in al)/N:5.1f} {100*sum(r['one'] for r in al)/N:5.1f} {100*sum(r['more'] for r in al)/N:5.1f} | {sum(r['mm'] for r in al)/len(al):+.2f} {sum(r['sd'] for r in al)/len(al):.2f} | never faster {nf}/{len(s8)}, within one step on 7 of 8: {within}/{len(s8)}")
if mode=='L':
    print('level P | faster% same% one% more% | margin err, sd | top off mean, within one % (wall paths) | low off (hp paths)   [half 5 limit 6 ppm 50 all seeds]')
    for lv in sorted(set(r['level'] for r in rows)):
        for P in (2,4,6):
            al=sel(P=P,half=5,limit=6.0,ppm=50.0,seeds='all',level=lv); N=sum(r['n'] for r in al)
            w=[r for r in al if 'wall' in r['name'] or 'slope' in r['name']]; h=[r for r in al if 'hp' in r['name']]
            print(f"{lv:5.0f} {P} | {100*sum(r['faster'] for r in al)/N:5.1f} {100*sum(r['same'] for r in al)/N:5.1f} {100*sum(r['one'] for r in al)/N:5.1f} {100*sum(r['more'] for r in al)/N:5.1f} | {sum(r['mm'] for r in al)/len(al):+.2f} {sum(r['sd'] for r in al)/len(al):.2f} | {sum(r['topabs'] for r in w)/len(w):.2f} {100*sum(r['topin'] for r in w)/sum(r['n'] for r in w):.0f} | {sum(r['lowabs'] for r in h)/len(h):.2f}")
if mode=='M':
    P=int(sys.argv[3]); half=int(sys.argv[4]); limit=float(sys.argv[5]); ppm=float(sys.argv[6])
    names=sorted(set(r['name'] for r in rows))
    for nm in names:
        out=[]
        for lv in (-12,-8,0,8,20):
            a=[x for x in sel(P=P,half=half,limit=limit,ppm=ppm,seeds='all',name=nm,level=float(lv))][0]
            b=[x for x in sel(P=P,half=half,limit=limit,ppm=ppm,seeds='1-8',name=nm,level=float(lv))][0]
            out.append(f"{a['mm']:+.1f}/{a['sd']:.1f} {b['faster']}{b['same']}{b['one']}{b['more']} {a['faster']:2}/{a['same']:2}/{a['one']:2}/{a['more']:2} t{a['topabs']:.1f}")
        print(f"{nm:16} | "+" | ".join(out))
if mode=='T':
    T=[]
    for l in op(sys.argv[1]):
        if not l.startswith('TAKEOFF ') or l.startswith('TAKEOFF path'): continue
        f=[x.strip() for x in l[8:].split('|')]
        T.append(dict(name=f[0],level=float(f[1]),P=int(f[2]),limit=float(f[3]),down=float(f[4]),seeds=f[5],faster=int(f[6]),same=int(f[7]),one=int(f[8]),more=int(f[9])))
    print('P limit down | levels>=0: faster% same% one% more% (all seeds); cells of seeds 1-8 never faster, within one on 7 of 8, both | all levels the same')
    for P in (2,4,6):
        for lim in sorted(set(t['limit'] for t in T)):
            for dn in sorted(set(t['down'] for t in T)):
                out=[]
                for lo in (0,-99):
                    al=[t for t in T if t['P']==P and t['limit']==lim and t['down']==dn and t['seeds']=='all' and t['level']>=lo]
                    s8=[t for t in T if t['P']==P and t['limit']==lim and t['down']==dn and t['seeds']=='1-8' and t['level']>=lo]
                    N=sum(t['faster']+t['same']+t['one']+t['more'] for t in al)
                    nf=sum(1 for t in s8 if t['faster']==0); w=sum(1 for t in s8 if t['more']<=1 ); b=sum(1 for t in s8 if t['more']<=1 and t['faster']==0)
                    out.append(f"{100*sum(t['faster'] for t in al)/N:5.1f} {100*sum(t['same'] for t in al)/N:5.1f} {100*sum(t['one'] for t in al)/N:5.1f} {100*sum(t['more'] for t in al)/N:5.1f}; {nf}, {w}, {b} of {len(s8)}")
                print(f"{P} {lim} {dn} | "+" | ".join(out))
if mode=='X':
    # least true margin and most faster, per level, for a setting
    P=int(sys.argv[3]); half=int(sys.argv[4]); limit=float(sys.argv[5])
    R=[]
    for l in op(sys.argv[1]):
        if not l.startswith('DECISION ') or l.startswith('DECISION path'): continue
        f=[x.strip() for x in l[9:].split('|')]
        if int(f[3])==P and int(f[4])==half and float(f[5])==limit and f[6]=='all':
            R.append((f[0],float(f[1]),float(f[2]),float(f[17]),float(f[18]),int(f[7]),int(f[8]),int(f[9]),int(f[10]),float(f[11]),float(f[12])))
    print('ppm level | faster same one more % | margin err mean sd | least true margin over paths | most faster %')
    for ppm in (0,50,100,950):
        for lv in (-12,-8,0,8,20):
            x=[r for r in R if r[1]==lv and r[2]==ppm]
            if not x: continue
            N=sum(r[5]+r[6]+r[7]+r[8] for r in x)
            print(f"{ppm:4} {lv:4} | {100*sum(r[5] for r in x)/N:5.1f} {100*sum(r[6] for r in x)/N:5.1f} {100*sum(r[7] for r in x)/N:5.1f} {100*sum(r[8] for r in x)/N:5.1f} | {sum(r[9] for r in x)/len(x):+.2f} {sum(r[10] for r in x)/len(x):.2f} | {min(r[3] for r in x):.2f} | {max(r[4] for r in x):.1f}")
