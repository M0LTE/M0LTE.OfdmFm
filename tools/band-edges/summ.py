import re, sys, collections
rows = collections.defaultdict(list)
for line in open(sys.argv[1]):
    m = re.match(r"EDGE (\S+) level (\S+) seed (\d+) \| bursts (\d+) lost (\d+) delivered (\d+)/(\d+) \| tail mode fmt (-?\d+) x(\d+) rate (\S+) mean (\S+) lo (\S+) hi (\S+) \| band (\d+) low (\d+)", line)
    if m:
        rows[(m[1], float(m[2]))].append(m)
print(f"{'case':<11} {'level':>5} | seeds | settled format: seeds | mean tail rate | lost bursts/sent | learned band: seeds | low edge: seeds")
for (case, level), ms in sorted(rows.items()):
    fm = collections.Counter(f"{m[8]} ({float(m[10]):.2f})" for m in ms)
    band = collections.Counter(m[14] for m in ms); low = collections.Counter(m[15] for m in ms)
    rate = sum(float(m[11]) for m in ms) / len(ms)
    lost = sum(int(m[5]) for m in ms); sent = sum(int(m[4]) for m in ms)
    j = lambda c: ", ".join(f"{k}: {v}" for k, v in sorted(c.items(), key=lambda kv: -kv[1]))
    print(f"{case:<11} {level:>5.0f} | {len(ms)} | {j(fm)} | {rate:.2f} | {lost}/{sent} | {j(band)} | {j(low)}")
