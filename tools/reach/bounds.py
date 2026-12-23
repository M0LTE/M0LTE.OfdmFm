#!/usr/bin/env python3
"""Simple bounds for the reach investigation (M0LTE.OfdmFm#153), from the per-tone signal to noise
ratios the bench's calib part prints (CALIBTONES lines, level 0).

Detection: a matched filter over the opening's six known training symbols, in noise of known
spectrum (each tone weighted by its own signal to noise ratio), at the false-alarm setting the
present rule has (seven times the median of the correlation's size on noise, which is 4.72
standard deviations). Header: 51 bits in 336 coded bits, two a tone a symbol, each tone at its own
signal to noise ratio, by the normal approximation to the finite-length bound (capacity less
sqrt(dispersion) times the normal quantile), channel known.
Usage: bounds.py calib.txt
"""
import math, sys

def q_inv(p):
    lo, hi = -10.0, 10.0
    for _ in range(80):
        mid = (lo + hi) / 2
        if 0.5 * math.erfc(mid / math.sqrt(2)) > p: lo = mid
        else: hi = mid
    return (lo + hi) / 2

def cap_disp(snr):
    # binary input, y = +1 + n, n ~ N(0, 1/snr): information density i = 1 - log2(1 + exp(-L)), L = 2*snr*y
    s = 1 / math.sqrt(snr)
    n = 2001; lim = 9.0
    c = v = 0.0; tot = 0.0
    for j in range(n):
        z = -lim + 2 * lim * j / (n - 1)
        w = math.exp(-z * z / 2)
        y = 1 + s * z
        L = 2 * snr * y
        i = 1 - (math.log1p(math.exp(-L)) / math.log(2) if L > -700 else -L / math.log(2))
        c += w * i; v += w * i * i; tot += w
    c /= tot; v = v / tot - c * c
    return c, v

def header_bits(tones_db, level, eps, uses_per_tone=6):
    C = V = 0.0
    for t in tones_db:
        c, v = cap_disp(10 ** ((t + level) / 10))
        C += uses_per_tone * c; V += uses_per_tone * v
    return C - math.sqrt(V) * q_inv(eps)

def solve(f, lo=-60.0, hi=20.0):
    for _ in range(60):
        mid = (lo + hi) / 2
        if f(mid) < 0: lo = mid
        else: hi = mid
    return (lo + hi) / 2

median_factor = 7 * 0.6745  # 7 x median of |N(0,1)|
for line in open(sys.argv[1]):
    if not line.startswith("CALIBTONES"): continue
    _, name, vals = line.split()
    tones = [float(x) for x in vals.split(",")]
    total = sum(10 ** (t / 10) for t in tones)
    # d^2 = 2 * (symbols) * (2112/2048) * sum of tone snr
    def d2(level): return 2 * 6 * (2112 / 2048) * total * 10 ** (level / 10)
    det50 = solve(lambda L: d2(L) - median_factor ** 2)
    det90 = solve(lambda L: d2(L) - (median_factor + 1.2816) ** 2)
    hdr50 = solve(lambda L: header_bits(tones, L, 0.5) - 51)
    hdr90 = solve(lambda L: header_bits(tones, L, 0.1) - 51)
    print(f"BOUND {name} | detection 50% {det50:.1f} 90% {det90:.1f} | header 50% {hdr50:.1f} 90% {hdr90:.1f}")
