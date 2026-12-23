import sys
R=[]
for l in open(sys.argv[1]):
    if not l.startswith('AGREE ') or l.startswith('AGREE path'): continue
    f=[x.strip() for x in l[6:].split('|')]
    R.append(f)
def fl(x): return None if x=='-' else float(x)
print('path | format | level: decoded, probe-payload mean [least..most], probe-opening mean [least..most], payload-truth, opening-truth, probe-truth')
for f in R:
    print(f"{f[0]:10} {f[1]:38} L{f[2]:>3} P{f[3]} d{f[4]} | pay {f[5]:>6} [{f[6]}..{f[7]}] | open {f[9]:>6} [{f[10]}..{f[11]}] | {f[13]} {f[14]} {f[15]}")
