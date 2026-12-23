#!/usr/bin/env python3
"""Tabulates the reach bench's STAGE lines (M0LTE.OfdmFm#153): for each case and detector variant, the
level at which each stage first holds 50% and 90% of the bursts (working down from strong signal, linear
between the 1 dB steps). Usage: summ.py stages*.txt [--rows case,variant] prints the raw shares too."""
import sys
from collections import defaultdict

STAGES = ["candidate", "in tolerance", "header from candidate", "header at true start", "payload at true start", "whole chain"]
rows = defaultdict(dict)
files = [a for a in sys.argv[1:] if not a.startswith("--")]
want = [a[7:] for a in sys.argv[1:] if a.startswith("--rows=")]
for f in files:
    for line in open(f):
        if not line.startswith("STAGE ") or line.startswith("STAGE case"):
            continue
        p = [x.strip() for x in line[6:].split("|")]
        n = int(p[3])
        rows[(p[0], p[1])][float(p[2])] = [int(x) / n for x in p[4:10]]

def crossing(levels, share, target):
    # the lowest level from which every level above also holds the target
    ok = None
    for i in range(len(levels) - 1, -1, -1):
        if share[i] >= target:
            ok = i
        else:
            break
    if ok is None:
        return None
    if ok == 0:
        return f"<={levels[0]:.0f}"
    lo, hi = share[ok - 1], share[ok]
    return f"{levels[ok] - (hi - target) / (hi - lo):.1f}" if hi > lo else f"{levels[ok]:.1f}"

print("| Case | Detector | " + " | ".join(f"{s} 50% / 90%" for s in STAGES) + " |")
print("|---|---|" + "---|" * len(STAGES))
for (case, variant), by in rows.items():
    levels = sorted(by)
    cells = []
    for s in range(len(STAGES)):
        share = [by[l][s] for l in levels]
        cells.append(f"{crossing(levels, share, 0.5) or 'never'} / {crossing(levels, share, 0.9) or 'never'}")
    print(f"| {case} | {variant} | " + " | ".join(cells) + " |")

for w in want:
    case, variant = w.split(",")
    by = rows[(case, variant)]
    print(f"\n{case}, {variant}: share of bursts (%)\n")
    print("| Level | " + " | ".join(STAGES) + " |")
    print("|---|" + "---|" * len(STAGES))
    for l in sorted(by):
        print(f"| {l:.0f} | " + " | ".join(f"{100 * x:.0f}" for x in by[l]) + " |")
