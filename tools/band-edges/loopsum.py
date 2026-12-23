#!/usr/bin/env python3
"""Tabulate MarginLoopProbe's output: where the margin loop takes a steady link, with the "hit at the start" let-off as shipped ("letoff") and switched off ("held").

  python3 loopsum.py loop.txt

Figures are for the steady part of each run (after the first 60 bursts), station 1 to station 2, and are sums or means over the seeds present.
"""
import collections, re, sys

LINE = re.compile(r"^ML (\S+) (\S+) level (\S+) seed (\d+) \| bursts (\d+) steady (\d+) lost (\d+) read (\d+) payload (\d+) \| classes (\S+) \| margin mean (\S+) effective (\S+) true (\S+) at (.*?) \| air (\S+) goodput (\S+) sentrate (\S+) refused (\d+) \| formats (.*)$")


def main(path):
    runs = collections.defaultdict(list)
    for line in open(path):
        m = LINE.match(line.rstrip("\n"))
        if not m:
            continue
        classes = {} if m[10] == "-" else {k: int(v) for k, v in (x.split(":") for x in m[10].split(","))}
        last = float(m[14].split()[-1].split(":")[1])
        runs[(m[2], float(m[3]), m[1])].append(dict(seed=int(m[4]), steady=int(m[6]), lost=int(m[7]), read=int(m[8]), payload=int(m[9]), classes=classes,
                                                    margin=float(m[11]), effective=float(m[12]), true=float(m[13]), last=last, air=float(m[15]), goodput=float(m[16]), sentrate=float(m[17])))
    print("| Path | Level, dB | Let-off | Seeds | Bursts | Lost, % | Header not read, % | Payload failed, % of read | Failures by class | Margin: mean, at the end | True margin of formats sent | Rate sent, kbit/s | Delivered per air time, kbit/s |")
    print("|---|---|---|---|---|---|---|---|---|---|---|---|---|")
    summary = collections.defaultdict(lambda: collections.defaultdict(list))
    for (p, level, mode) in sorted(runs, key=lambda k: (k[0], k[1], k[2] != "letoff")):
        rs = runs[(p, level, mode)]
        steady = sum(r["steady"] for r in rs)
        read = sum(r["read"] for r in rs)
        payload = sum(r["payload"] for r in rs)
        lost = sum(r["lost"] for r in rs)
        cl = collections.Counter()
        for r in rs:
            cl.update(r["classes"])
        mean = lambda k: sum(r[k] for r in rs) / len(rs)
        print(f"| {p} | {level:g} | {'as shipped' if mode == 'letoff' else 'off'} | {len(rs)} | {steady} | {100 * lost / steady:.1f} | {100 * max(0, steady - read) / steady:.1f} | {100 * payload / read:.1f} | "
              f"{', '.join(f'{k} {v}' for k, v in sorted(cl.items())) or 'none'} | {mean('margin'):.2f}, {mean('last'):.2f} | {mean('true'):.2f} | {mean('sentrate'):.2f} | {mean('goodput'):.3f} |")
        for r in rs:
            summary[(p, level)][mode].append(r)
    print("\nSeed by seed, the let-off off against as shipped (same seeds only): change in delivered rate per air time, percent, and payload failures of bursts read, percent.\n")
    print("| Path | Level, dB | Seeds in both | Delivered: off over as shipped, mean (lowest, highest) | Payload failed: as shipped | off | Mean margin: as shipped | off |")
    print("|---|---|---|---|---|---|---|---|")
    for (p, level), modes in sorted(summary.items()):
        a = {r["seed"]: r for r in modes.get("letoff", [])}
        b = {r["seed"]: r for r in modes.get("held", [])}
        both = sorted(set(a) & set(b))
        if not both:
            continue
        g = [100 * (b[s]["goodput"] / a[s]["goodput"] - 1) for s in both]
        pa = 100 * sum(a[s]["payload"] for s in both) / sum(a[s]["read"] for s in both)
        pb = 100 * sum(b[s]["payload"] for s in both) / sum(b[s]["read"] for s in both)
        print(f"| {p} | {level:g} | {len(both)} | {sum(g) / len(g):+.1f} ({min(g):+.1f}, {max(g):+.1f}) | {pa:.1f} | {pb:.1f} | {sum(a[s]['margin'] for s in both) / len(both):.2f} | {sum(b[s]['margin'] for s in both) / len(both):.2f} |")


if __name__ == "__main__":
    main(sys.argv[1])
