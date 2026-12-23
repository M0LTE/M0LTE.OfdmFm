#!/usr/bin/env python3
"""Count decoded and failed bursts by rate in the Tait bench record of 19 December 2026 (tests/.../Vectors/bench-2026-12-19-weak-direction.txt).

The sender's "Sent" lines are paired with the receiver's "Heard" lines by the rule the replay test uses (FailedFormatRetryTests.Load): the first unused
"Heard" from 0.3 s before the burst to 1.5 s after it ended. A burst with no "Heard" at all is left out. "Working rate" is 8.66 or 8.77 kbit/s, where
every leg settled; the split is at the first decoded burst at that rate in each leg.

  python3 benchcount.py
"""
import collections, os, re

HERE = os.path.dirname(os.path.abspath(__file__))
PATH = os.path.join(HERE, "..", "..", "tests", "M0LTE.OfdmFm.Tests", "Vectors", "bench-2026-12-19-weak-direction.txt")
LINE = re.compile(r"^(\S+) r([12]) (\d\d):(\d\d):(\d\d\.\d+) ofdmtrace +[\d.]+ +(.*)$")
SENT = re.compile(r"^Sent \d+ datagrams? to M0LTE-1 at ([\d.]+) kbit/s, ([\d.]+) s on air")
WORKING = ("8.66", "8.77")

legs = collections.OrderedDict()
for raw in open(PATH):
    raw = raw.rstrip("\n")
    if not raw or raw[0] == "#":
        continue
    m = LINE.match(raw)
    t = int(m[3]) * 3600 + int(m[4]) * 60 + float(m[5])
    tx, rx = legs.setdefault(m[1], ([], []))
    if m[2] == "2":
        if SENT.match(m[6]):
            tx.append((t, m[6]))
    elif m[6].startswith("Heard "):
        rx.append((t, m[6]))

by_rate = collections.defaultdict(lambda: [0, 0])
phase = collections.defaultdict(lambda: [0, 0])
unpaired = 0
working_failures = []
for leg, (tx, rx) in legs.items():
    used = set()
    settled = False
    index = 0
    for t, text in tx:
        m = SENT.match(text)
        rate, air = m[1], float(m[2])
        hit = None
        for i, (rt, _) in enumerate(rx):
            if i in used:
                continue
            if t - 0.3 <= rt <= t + air + 1.5:
                hit = i
                break
            if rt > t + air + 1.5:
                break
        if hit is None:
            unpaired += 1
            continue
        used.add(hit)
        index += 1
        ok = "could not decode" not in rx[hit][1]
        by_rate[rate][0 if ok else 1] += 1
        kind = "at the working rate" if rate in WORKING else "faster" if float(rate) > 8.77 else "slower"
        if ok and rate in WORKING:
            was, settled = settled, True
            phase[("after" if was else "climb", kind)][0] += 1
            continue
        phase[("after" if settled else "climb", kind)][0 if ok else 1] += 1
        if settled and not ok and rate in WORKING:
            working_failures.append(f"{leg}/{index}")

print(f"{len(legs)} legs, {sum(a + b for a, b in by_rate.values())} bursts paired, {unpaired} not heard at all\n")
print("| Rate, kbit/s | Decoded | Failed |\n|---|---|---|")
for rate in sorted(by_rate, key=float):
    print(f"| {rate} | {by_rate[rate][0]} | {by_rate[rate][1]} |")
print("\n| Phase | Rate | Decoded | Failed |\n|---|---|---|---|")
for key in sorted(phase):
    print(f"| {key[0]} | {key[1]} | {phase[key][0]} | {phase[key][1]} |")
print("\nFailures at the working rate after settling (leg/burst): " + ", ".join(working_failures))
