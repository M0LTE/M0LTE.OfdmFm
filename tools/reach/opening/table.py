#!/usr/bin/env python3
"""Job 2 table: for each opening variant, the nine-in-ten (and half) level of the header, the payload and the whole chain.
Simulator files op-<variant>-<fm|white>.txt (STAGE lines), realistic-link files real-<variant>-<link>-<bytes>.txt (R lines). Usage: job2.py DIR"""
import sys, os, re, glob
from collections import defaultdict
d = sys.argv[1]

def crossing(levels, share, target):
    ok = None
    for i in range(len(levels) - 1, -1, -1):
        if share[i] >= target: ok = i
        else: break
    if ok is None: return None
    if ok == 0: return levels[0] - 0.001  # at or below the lowest level run
    lo, hi = share[ok - 1], share[ok]
    return levels[ok] - (hi - target) / (hi - lo) if hi > lo else levels[ok]

def fmt(x, lowest):
    if x is None: return "above"
    return f"<={lowest:.1f}" if x < lowest else f"{x:.1f}"

sim = defaultdict(dict)   # (variant, noise, case) -> level -> (hdr, pay, chain)
for f in sorted(glob.glob(os.path.join(d, "op-*.txt"))):
    m = re.match(r"op-(.+)-(fm|white)\.txt", os.path.basename(f))
    for line in open(f):
        if not line.startswith("STAGE ") or line.startswith("STAGE case"): continue
        p = [x.strip() for x in line[6:].split("|")]
        n = int(p[3])
        sim[(m.group(1), m.group(2), p[0])][float(p[2])] = (int(p[7]) / n, int(p[8]) / n, int(p[9]) / n, int(p[4]) / n)
real = defaultdict(dict)  # (variant, link, bytes) -> cnr -> (hdr, pay smoothed, chain band+loop, found)
for f in sorted(glob.glob(os.path.join(d, "real-*.txt"))):
    m = re.match(r"real-(.+)-(lp8|cut300|cut400)-(\d+)\.txt", os.path.basename(f))
    for line in open(f):
        if not line.startswith("R "): continue
        p = [x.strip() for x in line.split("|")]
        pay = [int(x) for x in p[6].split(",")]; ch = [int(x) for x in p[7].split(",")]
        real[(m.group(1), m.group(2), m.group(3))][float(p[1])] = (int(p[5]) / 200, pay[2] / 200, ch[2] / 200, int(p[4]) / 200)

def row(by):
    lv = sorted(by)
    out = []
    for i in range(3):
        sh = [by[l][i] for l in lv]
        out.append(fmt(crossing(lv, sh, 0.5), lv[0]) + " / " + fmt(crossing(lv, sh, 0.9), lv[0]))
    return out, crossing(lv, [by[l][2] for l in lv], 0.9), crossing(lv, [by[l][0] for l in lv], 0.9), min(by[l][3] for l in lv)

variants = []
for k in list(sim) + list(real):
    if k[0] not in variants: variants.append(k[0])
conds = [("sim", "fm", "flat-lp8"), ("sim", "fm", "txhp300-lp8"), ("sim", "fm", "txhp400-lp8"), ("sim", "white", "flat-lp8"), ("sim", "white", "txhp300-lp8"), ("sim", "white", "txhp400-lp8"),
         ("real", "lp8", "20"), ("real", "cut300", "20"), ("real", "cut400", "20"), ("real", "lp8", "144")]
print("| Condition | Variant | header 50% / 90% | payload 50% / 90% | whole chain 50% / 90% | chain 90% against today's opening | least found |")
print("|---|---|---|---|---|---|---|")
for c in conds:
    src = sim if c[0] == "sim" else real
    base = src.get(("51b-6t-3h", c[1], c[2]))
    b90 = row(base)[1] if base else None
    for v in variants:
        by = src.get((v, c[1], c[2]))
        if not by: continue
        cells, c90, h90, found = row(by)
        gain = "" if b90 is None or c90 is None else f"{b90 - c90:+.1f} dB"
        print(f"| {c[0]} {c[1]} {c[2]} | {v} | {cells[0]} | {cells[1]} | {cells[2]} | {gain} | {100 * found:.0f}% |")
