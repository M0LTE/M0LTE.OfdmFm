#!/usr/bin/env python3
"""Tabulate ConstellationThresholdProbe's output: how far the real decoder's half-decode level sits above the level the bits table says each format needs,
for the rule's constellation and for one, two and three sizes bigger at the same information rate.

  python3 thresholds.py thresholds.txt

The last tables set the fastest measured format at each level with the rule's constellation against the fastest with any size.
"""
import collections, re, sys

LINE = re.compile(r"^CT up (\d) (\S+) fmt (\d+) \| bits (\d+) code (\S+) info (\S+) drive (\S+) rate (\S+) \| table (\S+) measured (\S+) gap (\S+) \| (.*)$")


def main(path):
    rows = {}
    for line in open(path):
        m = LINE.match(line.rstrip("\n"))
        if m:
            rows[(m[2], int(m[3]), int(m[1]))] = dict(bits=int(m[4]), code=float(m[5]), info=float(m[6]), drive=float(m[7]), table=float(m[9]),
                                                      measured=None if m[10] == "none" else float(m[10]), gap=None if m[11] == "none" else float(m[11]), note=m[12])
    for p in ("flat", "slope"):
        fmts = sorted({k[1] for k in rows if k[0] == p})
        if not fmts:
            continue
        print(f"\n### {'Flat path' if p == 'flat' else 'Winchester curve at the transmitter'}\n")
        print("Each cell: constellation bits and code rate; the level the table says it needs and the level at which half of 32 bursts decoded (dB, signal to noise at 1 kHz for a full-band burst at full drive); the gap between them.\n")
        print("| Top and step | Information bits a tone | Drive, dB | Rule's constellation | One size bigger | Two sizes bigger | Three sizes bigger | Best measured level | Gain in level over the rule's, dB |")
        print("|---|---|---|---|---|---|---|---|---|")
        for f in fmts:
            cells = []
            seen = set()
            meas = {}
            for up in range(4):
                r = rows.get((p, f, up))
                if r is None or (r["bits"], round(r["code"], 3)) in seen:
                    cells.append("-")
                    continue
                seen.add((r["bits"], round(r["code"], 3)))
                if r["measured"] is None:
                    cells.append(f"{r['bits']} at {r['code']:.2f}: table {r['table']:.1f}, not decoded 14 dB over it")
                else:
                    cells.append(f"{r['bits']} at {r['code']:.2f}: {r['table']:.1f}, {r['measured']:.1f}, gap {r['gap']:+.1f}")
                    meas[up] = r["measured"]
            r0 = rows.get((p, f, 0))
            best = min(meas, key=meas.get) if meas else None
            gain = "-" if best is None or 0 not in meas else f"{meas[0] - meas[best]:+.1f}"
            print(f"| {[8, 6.5, 5, 4, 3, 2, 1.5, 1][f // 32]:g} kHz, {f % 32} | {r0['info'] if r0 else float('nan'):.2f} | {r0['drive'] if r0 else float('nan'):g} | " + " | ".join(cells) + f" | {'-' if best is None else ('rule' if best == 0 else f'{best} bigger') + f', {meas[best]:.1f}'} | {gain} |")
        print("\nGap between the decoder and the table, by constellation and code rate (every format measured on this path):\n")
        print("| Constellation bits | Code rate under 0.35 | 0.35 to 0.5 | 0.5 to 0.65 | 0.65 to 0.8 | over 0.8 |")
        print("|---|---|---|---|---|---|")
        for bits in (1, 2, 4, 6, 8, 10):
            cells = []
            for lo, hi in ((0, 0.35), (0.35, 0.5), (0.5, 0.65), (0.65, 0.8), (0.8, 1.01)):
                g = [r["gap"] for k, r in rows.items() if k[0] == p and r["bits"] == bits and lo <= r["code"] < hi and r["gap"] is not None]
                n = sum(1 for k, r in rows.items() if k[0] == p and r["bits"] == bits and lo <= r["code"] < hi and r["gap"] is None)
                cells.append("-" if not g and not n else (f"{sum(g) / len(g):+.1f} ({len(g)})" if g else "") + (f" {n} not decoded" if n else ""))
            print(f"| {bits} | " + " | ".join(cells) + " |")




def envelope(path):
    """With only the formats measured: the fastest that half-decodes at each level, with the rule's constellation alone and with any size allowed, by path."""
    rows = []
    for line in open(path):
        m = LINE.match(line.rstrip("\n"))
        if m and m[10] != "none":
            rows.append((m[2], int(m[3]), int(m[1]), float(m[8]), float(m[10]), int(m[4]), float(m[5])))
    tops = [8, 6.5, 5, 4, 3, 2, 1.5, 1]
    for p in ("flat", "slope"):
        rs = [r for r in rows if r[0] == p]
        if not rs:
            continue
        both = {(r[1]) for r in rs if r[2] > 0}          # formats that have a bigger size measured too
        print(f"\n### {'Flat path' if p == 'flat' else 'Winchester curve at the transmitter'}: the fastest measured format that half-decodes at each level\n")
        print("Only formats measured with a bigger size as well are in the comparison.\n")
        print("| Level, dB | Rule's constellation only: kbit/s (top, step) | Any size: kbit/s (top, step, bits at code rate) | Gain, % |")
        print("|---|---|---|---|")
        gains = []
        for level in range(-8, 41, 2):
            rule = max((r for r in rs if r[2] == 0 and r[1] in both and r[4] <= level), key=lambda r: r[3], default=None)
            anys = max((r for r in rs if r[1] in both and r[4] <= level), key=lambda r: r[3], default=None)
            if rule is None and anys is None:
                continue
            d = lambda r: "-" if r is None else f"{r[3]:.2f} ({tops[r[1] // 32]:g} kHz, {r[1] % 32}" + (f", {r[5]} at {r[6]:.2f})" if r[2] else ")")
            g = "-" if rule is None else f"{(anys[3] / rule[3] - 1) * 100:+.0f}"
            if rule is not None:
                gains.append(anys[3] / rule[3] - 1)
            print(f"| {level} | {d(rule)} | {d(anys)} | {g} |")
        if gains:
            print(f"\nMean gain over the levels where the rule's constellation decodes anything: {sum(gains) / len(gains) * 100:+.1f}%.")


def penalty(path):
    """What the decoder needed over the rule's constellation at the same rate, beyond what the table says: the gap with the bigger size less the gap with the rule's."""
    rows = {}
    for line in open(path):
        m = LINE.match(line.rstrip("\n"))
        if m and m[11] != "none":
            rows[(m[2], int(m[3]), int(m[1]))] = (float(m[11]), float(m[10]))
    print("\n### The extra the decoder needs with a bigger constellation, beyond the table\n")
    print("The gap with the bigger size less the gap with the rule's, dB, over every format measured both ways; and the plain difference in measured level.\n")
    print("| Path | Sizes bigger | Formats | Extra gap: mean (lowest, highest) | Measured level, bigger less rule's: mean (lowest, highest) |")
    print("|---|---|---|---|---|")
    for p in ("flat", "slope"):
        for up in (1, 2, 3):
            d = [(rows[(p, f, up)][0] - rows[(p, f, 0)][0], rows[(p, f, up)][1] - rows[(p, f, 0)][1]) for (pp, f, u) in rows if pp == p and u == up and (p, f, 0) in rows]
            if d:
                g = [x for x, _ in d]
                l = [y for _, y in d]
                print(f"| {p} | {up} | {len(d)} | {sum(g) / len(g):+.2f} ({min(g):+.1f}, {max(g):+.1f}) | {sum(l) / len(l):+.2f} ({min(l):+.1f}, {max(l):+.1f}) |")


if __name__ == "__main__":
    main(sys.argv[1])
    penalty(sys.argv[1])
    envelope(sys.argv[1])
