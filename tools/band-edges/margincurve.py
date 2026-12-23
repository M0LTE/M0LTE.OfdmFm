#!/usr/bin/env python3
"""Tabulate the failure curve from MarginCurveProbe's output (docs/dev/shapes-and-margin-sizing.md, the dated section).

  python3 margincurve.py curve-first.txt curve2.txt

Each MC line is one run: a path, a receiver width, a level, one format sent every burst, a burst length and a seed, with the bursts sent, decoded, lost in the payload,
and lost before it (not found, or found and the header unreadable). "honest" is the margin the arithmetic gives the format on the true path with dead tones counted as
nothing. The curve is the payload loss against that margin; the fit is a normal curve by maximum likelihood (a grid search), which gives the 50, 10 and 2 percent points.
"""
import collections, math, re, sys
from statistics import NormalDist

ETA = [0.2 * (9.3 / 0.2) ** (k / 31) for k in range(32)]
ND = NormalDist()
LINE = re.compile(r"^MC (\S+) (\S+) level (\S+) fmt (\d+) (\S+) seed (\d+) \| rate (\S+) honest (\S+) library (\S+) \| sent (\d+) decoded (\d+) payload (\d+) notfound (\d+) unreadable (\d+) unsent (\d+) \| air (\S+) \| loss (\S+) \| q1k (\S+) footing (\S+)(?: est (\S+))?")


def drive(fmt):
    eta = ETA[fmt % 32]
    return 6 if eta <= 2.5 else 3 if eta <= 5.0 else 0


def bits(fmt):
    eta = ETA[fmt % 32]
    if eta < 0.4:
        return 1
    return next((m for m in (2, 4, 6, 8, 10) if eta / m <= 0.8), 10)


def load(paths):
    """Every run in the files; a run that appears twice (the same path, width, level, format, length and seed: the simulator is deterministic) is taken from the later file."""
    rows = {}
    for path in paths:
      for line in open(path):
        m = LINE.match(line)
        if m:
            rows[(m[1], m[2], m[3], m[4], m[5], m[6])] = (dict(path=m[1], width=m[2], level=float(m[3]), fmt=int(m[4]), length=m[5], seed=int(m[6]), rate=float(m[7]), margin=float(m[8]), library=float(m[9]),
                             sent=int(m[10]), ok=int(m[11]), payload=int(m[12]), notfound=int(m[13]), unreadable=int(m[14]), unsent=int(m[15]), air=float(m[16]), loss=m[17],
                             q1k=float(m[18]), footing=float(m[19]), est=float(m[20]) if m[20] else float('nan')))
    return list(rows.values())


def fit(points):
    """points: (margin, read, payload lost). Returns (m50, spread) of p = Q((m - m50) / spread), or None with nothing to fit."""
    points = [(m, n, k) for m, n, k in points if n > 0]
    lost = sum(k for _, _, k in points)
    if not points or lost == 0 or lost == sum(n for _, n, _ in points):
        return None
    best = None
    for m50 in [x / 20 for x in range(-80, 241)]:
        for s in (0.15, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 1.0, 1.2, 1.5, 2.0, 2.5, 3.0, 4.0):
            ll = 0.0
            for m, n, k in points:
                p = min(max(ND.cdf(-(m - m50) / s), 1e-9), 1 - 1e-9)
                ll += k * math.log(p) + (n - k) * math.log(1 - p)
            if best is None or ll > best[0]:
                best = (ll, m50, s)
    return best[1], best[2]


def pct(k, n):
    return "-" if n == 0 else f"{100 * k / n:.0f}"


def curve_table(rows, key, title, order=None):
    """Payload loss by margin bin (1 dB wide, centred on whole decibels) for each value of key, and the fitted points."""
    groups = collections.defaultdict(list)
    for r in rows:
        groups[key(r)].append(r)
    bins = list(range(-1, 9))
    print(f"\n### {title}\n")
    print("Payload loss, percent of bursts whose header was read, by arithmetic margin (bins 1 dB wide); then the fitted margin at which 50, 10 and 2 percent are lost, and the fitted spread.\n")
    print("| | " + " | ".join(f"{b} dB" for b in bins) + " | Bursts | 50% | 10% | 2% | Spread, dB |")
    print("|---|" + "---|" * (len(bins) + 5))
    for g in (order or sorted(groups)):
        if g not in groups:
            continue
        rs = groups[g]
        cells = []
        for b in bins:
            sel = [r for r in rs if b - 0.5 <= r["margin"] < b + 0.5]
            n = sum(r["ok"] + r["payload"] for r in sel)
            cells.append(pct(sum(r["payload"] for r in sel), n))
        by_fmt = collections.defaultdict(lambda: [0, 0])
        for r in rs:
            a = by_fmt[(r["path"], r["level"], r["fmt"], r["margin"])]
            a[0] += r["ok"] + r["payload"]
            a[1] += r["payload"]
        f = fit([(k[3], a[0], a[1]) for k, a in by_fmt.items()])
        tail = "- | - | - | -" if f is None else f"{f[0]:.1f} | {f[0] + 1.2816 * f[1]:.1f} | {f[0] + 2.0537 * f[1]:.1f} | {f[1]:g}"
        print(f"| {g} | " + " | ".join(cells) + f" | {sum(r['sent'] for r in rs)} | {tail} |")


def header_table(rows, key, title, order=None):
    groups = collections.defaultdict(list)
    for r in rows:
        groups[key(r)].append(r)
    print(f"\n### {title}\n")
    print("| | Bursts sent | Not found, % | Found, header unreadable, % | Payload failed, % | Decoded, % |")
    print("|---|---|---|---|---|---|")
    for g in (order or sorted(groups)):
        if g not in groups:
            continue
        rs = groups[g]
        n = sum(r["sent"] for r in rs)
        print(f"| {g} | {n} | {100 * sum(r['notfound'] for r in rs) / n:.1f} | {100 * sum(r['unreadable'] for r in rs) / n:.1f} | {100 * sum(r['payload'] for r in rs) / n:.1f} | {100 * sum(r['ok'] for r in rs) / n:.1f} |")


def main(paths):
    rows = load(paths)
    sent = sum(r["sent"] for r in rows)
    print(f"{len(rows)} runs, {sent} bursts sent, {sum(r['unsent'] for r in rows)} sends that put nothing on the air.")
    dname = lambda r: f"{drive(r['fmt'])} dB drive"
    curve_table(rows, lambda r: "all", "Every run pooled")
    curve_table(rows, dname, "By the format's drive", ["6 dB drive", "3 dB drive", "0 dB drive"])
    curve_table(rows, lambda r: f"{bits(r['fmt'])} bits a tone", "By constellation", [f"{b} bits a tone" for b in (1, 2, 4, 6, 8, 10)])
    curve_table(rows, lambda r: f"{r['path']}, {r['width']}", "By path and receiver width")
    curve_table(rows, lambda r: r["length"], "By burst length", ["short", "long"])
    curve_table(rows, lambda r: f"{r['path']}, level {r['level']:g}", "By path and level", [f"{p}, level {l:g}" for p in ("flat", "wall", "slope") for l in sorted({r['level'] for r in rows})])
    curve_table(rows, lambda r: f"{dname(r)}, {r['length']}", "By drive and burst length", [f"{d} dB drive, {l}" for d in (6, 3, 0) for l in ("short", "long")])
    curve_table(rows, lambda r: f"{dname(r)}, {r['width']}", "By drive and receiver width", [f"{d} dB drive, {w}" for d in (6, 3, 0) for w in ("lp8", "wide")])
    levels = sorted({r["level"] for r in rows})
    header_table(rows, lambda r: f"{r['width']}, level {r['level']:g}", "Where bursts are lost, by receiver width and level", [f"{w}, level {l:g}" for w in ("lp8", "wide") for l in levels])
    header_table(rows, lambda r: f"{r['path']}, {r['width']}, level {r['level']:g}", "Where bursts are lost, by path, receiver width and level",
                 [f"{p}, {w}, level {l:g}" for p in ("flat", "wall", "slope") for w in ("lp8", "wide") for l in levels])
    header_table(rows, lambda r: {2: "opening to 1.5 kHz", 1: "opening to 3 kHz", 0: "full-band opening"}[2 if r['fmt'] // 32 >= 6 else 1 if r['fmt'] // 32 >= 4 else 0],
                 "Where bursts are lost, by the format's opening", ["opening to 1.5 kHz", "opening to 3 kHz", "full-band opening"])

    print("\n### What the receiver measured against the truth\n")
    print("Decoded bursts: the median quality the receiver measured on tones from 800 to 1200 Hz, put on the common footing, less the true figure at 1 kHz (the level), dB. Mean over runs.\n")
    print("| Path | Drive | Short bursts | Long bursts |")
    print("|---|---|---|---|")
    for p in ("flat", "wall", "slope"):
        for d in (6, 3, 0):
            cells = []
            for length in ("short", "long"):
                v = [r["q1k"] - r["footing"] - r["level"] for r in rows if r["path"] == p and drive(r["fmt"]) == d and r["length"] == length and r["ok"] > 0 and r["q1k"] == r["q1k"]]
                cells.append("-" if not v else f"{sum(v) / len(v):+.1f} ({len(v)} runs)")
            print(f"| {p} | {d} dB | {cells[0]} | {cells[1]} |")

    print("\n### The margin the receiver believed against the true one\n")
    print("Decoded bursts in runs that logged it: the margin the burst's own measurement gives its format, less the arithmetic margin on the true path, dB. Mean over runs (lowest, highest).\n")
    print("| Path | Drive | Short bursts | Long bursts |")
    print("|---|---|---|---|")
    for p in ("flat", "wall", "slope"):
        for d in (6, 3, 0):
            cells = []
            for length in ("short", "long"):
                v = [r["est"] - r["margin"] for r in rows if r["path"] == p and drive(r["fmt"]) == d and r["length"] == length and r["ok"] > 0 and r["est"] == r["est"]]
                cells.append("-" if not v else f"{sum(v) / len(v):+.1f} ({min(v):+.1f}, {max(v):+.1f}; {len(v)} runs)")
            print(f"| {p} | {d} dB | {cells[0]} | {cells[1]} |")

    print("\n### Every format tried\n")
    print("| Path | Level | Format | Rate, kbit/s | Top, kHz | Bits a tone | Drive, dB | Arithmetic margin, dB | lp8 short: read, payload lost % | lp8 long | wide short | wide long |")
    print("|---|---|---|---|---|---|---|---|---|---|---|---|")
    tops = [8, 6.5, 5, 4, 3, 2, 1.5, 1]
    keys = sorted({(r["path"], r["level"], r["margin"], r["fmt"], r["rate"]) for r in rows}, key=lambda k: (["flat", "wall", "slope"].index(k[0]), k[1], k[2]))
    for p, level, margin, fmt, rate in keys:
        cells = []
        for w in ("lp8", "wide"):
            for length in ("short", "long"):
                sel = [r for r in rows if (r["path"], r["level"], r["fmt"], r["width"], r["length"]) == (p, level, fmt, w, length)]
                n = sum(r["ok"] + r["payload"] for r in sel)
                cells.append(f"{n} of {sum(r['sent'] for r in sel)}, {pct(sum(r['payload'] for r in sel), n)}")
        print(f"| {p} | {level:g} | {fmt} | {rate:.2f} | {tops[fmt // 32]:g} | {bits(fmt)} | {drive(fmt)} | {margin:.2f} | " + " | ".join(cells) + " |")


if __name__ == "__main__":
    main(sys.argv[1:])
