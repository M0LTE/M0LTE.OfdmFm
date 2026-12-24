#!/usr/bin/env python3
"""Turns the lab's deviation-rows.csv and probe-deviation-rows.csv into the two tables the library reads. Run from the repository's root."""
import csv

FOLDER = "docs/occupied-bandwidth-158/"
TABLES = "src/M0LTE.OfdmFm/Tables/"


def rows(name, keys):
    with open(FOLDER + name) as f:
        reader = csv.reader(f)
        header = next(reader)
        return header[keys:], [([int(v) for v in r[:keys]], r[keys:]) for r in reader]


def write(name, note, deviations, lines):
    with open(TABLES + name, "w") as f:
        f.write(f"# {note}\n# One column for each peak deviation, kHz: {' '.join(deviations)}\n")
        for figures in lines:
            f.write(" ".join(f"{float(v):.2f}" for v in figures) + "\n")


deviations, bursts = rows("deviation-rows.csv", 3)
bursts.sort(key=lambda r: (r[0][1], -r[0][0], r[0][2]))
assert len(bursts) == 4 * 16 * 10
# A narrower top can read a few hundredths wider than its neighbour, and more at figures too small to matter. The wider top then takes the narrower one's figure, so
# that a cap which allows a top allows every narrower one too.
for low in range(4):
    for top in range(14, -1, -1):
        for drive in range(10):
            here = (low * 16 + top) * 10 + drive
            bursts[here] = (bursts[here][0], [max(a, b, key=float) for a, b in zip(bursts[here][1], bursts[here + 10][1])])
write("link-bandwidth.txt", "99 percent occupied bandwidth of a burst, kHz, no guard: a line for each low edge (0 to 3), top edge (0 to 15) and total drive (0 to 9 dB), the drive changing fastest", deviations, [r[1] for r in bursts])

deviations, probe = rows("probe-deviation-rows.csv", 1)
probe.sort(key=lambda r: -r[0][0])
assert len(probe) == 16
write("link-probe-bandwidth.txt", "99 percent occupied bandwidth of a probe, kHz, no guard: a line for each top edge (0 to 15)", deviations, [r[1] for r in probe])
