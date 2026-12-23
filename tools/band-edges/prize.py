#!/usr/bin/env python3
"""Size the prize: band as two boundary numbers against the fixed bands.

Arithmetic on the library's own tables (StandardFormats.Recommend.cs): the bits-a-carrier
table, the lift for a narrower band, the rung ladder, the drive per rung, the 3 dB margin
on the bisection's lattice. No decode simulation.
"""
import math, sys, os
import numpy as np

REPO = os.environ.get("OFDM_REPO", os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
N = 333
HZ = (9 + np.arange(N)) * 48000.0 / 2048
TSYM = 2112 / 48000.0
RUNG_ETA = [0.2, 0.2263699633822193, 0.25621680160833654, 0.28999893998994236,
    0.32823524713202834, 0.3715130043701547, 0.420496925976451, 0.4759393686781249,
    0.5386918872991185, 0.6097183140110003, 0.6901095620806931, 0.7811003814896295,
    0.8840883237782245, 1.0006552074016217, 1.1325914132886605, 1.2819233837658506,
    1.450944747209431, 1.6422515464771115, 1.8587821122020838, 2.1038621933735495,
    2.3812560383760295, 2.6952242110543514, 3.050589029816223, 3.4528086348684903,
    3.9080608212049537, 4.423337924958255, 5.006554220499911, 5.666667477828302,
    6.413816547276027, 7.259477084735732, 8.21663780922844, 9.3]
BAND_TOP = [8000.0, 6500.0, 5000.0, 4000.0, 3000.0, 2000.0, 1500.0, 1000.0]

def constellation(eta):
    if eta < 0.4:
        return 1
    for m in (2, 4, 6, 8, 10):
        if eta / m <= 0.8:
            return m
    return 10

def drive(eta):
    return 6.0 if eta <= 2.5 else 3.0 if eta <= 5.0 else 0.0

GMI = {}
with open(os.path.join(REPO, "src/M0LTE.OfdmFm/Tables/link-gmi.txt")) as f:
    for line in f:
        line = line.strip()
        if not line or line[0] == "#":
            continue
        w = line.split()
        if w[0] != "snr_db":
            GMI[int(w[0])] = np.array([float(x) for x in w[1:]])

CLAMP = False   # True: the library's own arithmetic, which holds a carrier at the table's -10 dB figure however weak it is

def carried(bits, snr_lin):
    db = 10 * np.log10(np.maximum(snr_lin, 1e-6))
    c = np.interp(db, -10.0 + np.arange(56), GMI[bits])   # clamps at both ends, as the library does
    if not CLAMP:
        c = np.where(snr_lin < 0.1, GMI[bits][0] * snr_lin / 0.1, c)   # below -10 dB the bits fall with the signal
    return c

# margin >= 3 dB on the lattice (-40 + k * 80/512) means: holds at the first lattice point at or above 3 dB
MARGIN = -40 + math.ceil((3.0 + 40) / (80 / 512)) * (80 / 512)
SCALE = 10 ** (-MARGIN / 10)

def holds(q, lo, hi, eta):
    """Does a format on carriers lo..hi (inclusive) at this rung hold with the margin?"""
    n = hi - lo + 1
    lift = N / n * 10 ** (drive(eta) / 10)
    return carried(constellation(eta), lift * q[lo:hi + 1] * SCALE).sum() >= eta * n

def best_rate(q, lo, hi):
    """Fastest rung that holds on carriers lo..hi: (kbit/s, rung) or (0, -1)."""
    n = hi - lo + 1
    for r in range(31, -1, -1):
        if holds(q, lo, hi, RUNG_ETA[r]):
            return RUNG_ETA[r] * n / TSYM / 1000, r
    return 0.0, -1

def top_index(top_hz):
    return int(np.sum(HZ <= top_hz)) - 1

def learned(q):
    """What LinkAdaptation.LearnBand makes of a full-band measurement: (band index, low edge carrier)."""
    db = 10 * np.log10(np.maximum(q, 1e-30))
    level = np.median(db[(HZ >= 500) & (HZ <= 2500)])
    topc = [top_index(t) for t in BAND_TOP]
    tops = []
    for b in range(8):
        frm = 0 if b == 7 else topc[b + 1] + 1
        tops.append(np.median(db[(frm + topc[b]) // 2: topc[b] + 1]))
    band = 0
    for b in range(8):
        if tops[b] < level - 14.0:
            continue
        if b > 0 and tops[b - 1] < level - 3.0 and tops[b - 1] <= tops[b] - 6.0:
            band = b
        break
    low = 0
    if db[0] < level - 15.0:
        ok = np.nonzero(db >= level - 12.0)[0]
        low = int(ok[0]) if ok.size else 0
    return band, low

def today(q, rules=True):
    """Best standard format: with rules, only bands no wider than the learned one and nothing counted under a learned low edge, as the receiver recommends."""
    best = (0.0, None, -1)
    band, low = learned(q) if rules else (0, 0)
    if low:
        q = q.copy(); q[:low] = 1e-12
    for top in BAND_TOP[band:]:
        rate, r = best_rate(q, 0, top_index(top))
        if rate > best[0] + 1e-9:
            best = (rate, top, r)
    return best

def fit(q, lows, highs):
    """Best contiguous band with its low index from lows and its top index from highs."""
    best = (0.0, None, None, -1)
    # vectorised over low edges for each (n, rung-class) would be faster; the sets are small enough to walk
    for hi in highs:
        for lo in lows:
            if hi - lo < 7:
                continue
            rate, r = best_rate(q, lo, hi)
            if rate > best[0] + 1e-9:
                best = (rate, HZ[lo], HZ[hi], r)
    return best

def fit_exact(q):
    """Every contiguous band. Prefix sums per (carrier count, constellation, drive) keep it quick."""
    best = (0.0, None, None, -1)
    classes = sorted({(constellation(e), drive(e)) for e in RUNG_ETA})
    for n in range(8, N + 1):
        sums = {}
        for bits, drv in classes:
            c = carried(bits, N / n * 10 ** (drv / 10) * q * SCALE)
            cs = np.concatenate(([0.0], np.cumsum(c)))
            sums[(bits, drv)] = cs[n:] - cs[:-n]          # window starting at lo, n carriers
        for r in range(31, -1, -1):
            eta = RUNG_ETA[r]
            rate = eta * n / TSYM / 1000
            if rate <= best[0] + 1e-9:
                break
            w = sums[(constellation(eta), drive(eta))]
            ok = np.nonzero(w >= eta * n - 1e-9)[0]
            if ok.size:
                lo = int(ok[np.argmax(w[ok])])
                best = (rate, HZ[lo], HZ[lo + n - 1], r)
                break
    return best

# ---- the proposed coarse steps
LOW_STEPS_HZ = [211, 258, 305, 352, 398, 492, 609, 797]           # 3 bits: first carrier used
HIGH_STEPS_HZ = [1000, 1250, 1500, 1750, 2000, 2250, 2500, 2750, 3000, 3500, 4000, 4500, 5000, 5750, 6500, 8000]  # 4 bits
LOWS = [int(np.argmin(np.abs(HZ - h))) for h in LOW_STEPS_HZ]
HIGHS = [top_index(h) for h in HIGH_STEPS_HZ]

# ---- paths
def butter_lp(hz, order):  # power gain
    return 1.0 / (1.0 + (HZ / hz) ** (2 * order))

def butter_hp(hz, order):
    return 1.0 / (1.0 + (hz / HZ) ** (2 * order))

def curve(points):
    lf = np.log10(HZ)
    xs = np.log10([p[0] for p in points]); ys = [p[1] for p in points]
    return 10 ** (np.interp(lf, xs, ys) / 10)

READING = [(200, -41), (300, -11), (500, -3), (1000, 0), (1500, 1), (2000, 2), (2500, -7), (3000, -32), (3500, -46), (4000, -48), (5000, -50), (6000, -47), (8000, -60), (10000, -54)]
WINCHESTER = [(200, 6), (300, 5), (500, 4), (1000, 0), (1500, -3), (2000, -7), (2500, -10), (3000, -13), (3500, -16), (4000, -19), (5000, -23), (6000, -28), (8000, -38), (10000, -48)]
ONE = np.ones(N)

def noise_shape(kind):
    if kind == "fm":      # flat receive audio: the sim's FmNoise exactly (flat to about 300 Hz, then rising 20 dB a decade), 0 dB at 1 kHz
        a = 48000.0 / (2 * math.pi * 300)
        g = lambda hz: 1 + 2 * a * (1 + a) * (1 - np.cos(2 * math.pi * hz / 48000.0))
        return g(HZ) / g(1000.0)
    return ONE.copy()     # de-emphasised or pre-emphasised path: flat

def quality(s_db, tx, rx, noise, floor_db):
    """Signal to noise on each carrier for a full-band burst at full drive. s_db: the ratio at 1 kHz with no filters.
    A transmit filter takes signal only; a receive filter takes signal and noise alike, down to a floor floor_db under the unfiltered signal."""
    s = 10 ** (s_db / 10)
    floor = 10 ** (-floor_db / 10) * s if floor_db is not None else 0.0
    return s * tx * rx / (noise * rx + floor)

VOICE_HP = butter_hp(300, 6)
VOICE_LP = butter_lp(3000, 6)
VOICE = VOICE_HP * VOICE_LP
HP400 = butter_hp(400, 4)
SIM_CASES = {"control": (ONE, ONE), "tx-hp400": (HP400, ONE), "rx-hp400": (ONE, HP400), "tx-reading": (curve(READING), ONE), "rx-reading": (ONE, curve(READING))}
CASES = [
    ("flat data port (control)", ONE, ONE),
    ("voice 300 Hz to 3 kHz, cut at the transmitter", VOICE, ONE),
    ("voice 300 Hz to 3 kHz, cut at the receiver", ONE, VOICE),
    ("low cut only at 300 Hz, at the transmitter", VOICE_HP, ONE),
    ("brick-wall radio (Reading curve), at the transmitter", curve(READING), ONE),
    ("brick-wall radio (Reading curve), at the receiver", ONE, curve(READING)),
    ("sloping radio (Winchester curve), at the transmitter", curve(WINCHESTER), ONE),
    ("sloping radio (Winchester curve), at the receiver", ONE, curve(WINCHESTER)),
    ("low cut at 500 Hz, at the transmitter (sensitivity)", butter_hp(500, 6), ONE),
]

def fmt_today(t):
    return f"{t[0]:6.2f} ({t[1]/1000:g}k r{t[2]})" if t[1] else "  none"

def fmt_fit(t):
    return f"{t[0]:6.2f} ({t[1]:.0f}-{t[2]:.0f} r{t[3]})" if t[1] else "  none"

def table(levels, nk, floor_db=60.0, cases=CASES):
    print(f"\n## noise: {nk}")
    for name, tx, rx in cases:
        print(f"\n{name}")
        print(f"{'level':>6} | {'today':>20} | {'coarse':>24} | {'exact':>24} | coarse gain | exact gain")
        for s in levels:
            q = quality(s, tx, rx, noise_shape(nk), floor_db)
            t = today(q); c = fit(q, LOWS, HIGHS); e = fit_exact(q)
            g = lambda x: f"{(x / t[0] - 1) * 100:+5.0f}%" if t[0] > 0 else "   n/a"
            print(f"{s:6.0f} | {fmt_today(t):>20} | {fmt_fit(c):>24} | {fmt_fit(e):>24} | {g(c[0]):>11} | {g(e[0]):>10}")

def summary(nk, floor_db=60.0, cases=CASES, sweep=range(-22, 51)):
    """Mean gain over 1 dB steps of level, in three classes set by what the flat control does today: under 3, 3 to 15, over 15 kbit/s."""
    ctrl = {s: today(quality(s, ONE, ONE, noise_shape(nk), floor_db))[0] for s in sweep}
    cls = lambda s: None if ctrl[s] < 0.4 else "weak" if ctrl[s] < 3 else "medium" if ctrl[s] < 15 else "strong"
    print(f"\n## noise: {nk}. Mean rate and gain over 1 dB steps of level; weak is where the flat path does 0.4 to 3 kbit/s today, medium 3 to 15, strong over 15")
    print(f"{'case':<55} | {'class':<6} | today | coarse | exact | coarse gain | exact gain")
    out = {}
    for name, tx, rx in cases:
        acc = {}
        for s in sweep:
            k = cls(s)
            if k is None:
                continue
            q = quality(s, tx, rx, noise_shape(nk), floor_db)
            t = today(q)[0]; c = fit(q, LOWS, HIGHS)[0]; e = fit_exact(q)[0]
            if t <= 0:
                continue
            acc.setdefault(k, []).append((t, c, e))
        for k in ("weak", "medium", "strong"):
            a = np.array(acc.get(k, [(np.nan,) * 3]))
            gc = np.mean(a[:, 1] / a[:, 0] - 1) * 100; ge = np.mean(a[:, 2] / a[:, 0] - 1) * 100
            out[(name, k)] = (gc, ge)
            print(f"{name:<55} | {k:<6} | {a[:,0].mean():5.1f} | {a[:,1].mean():6.1f} | {a[:,2].mean():5.1f} | {gc:+10.0f}% | {ge:+9.0f}%")
    return out

if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else "summary"
    if mode == "summary":
        for nk in ("fm", "flat"):
            summary(nk)
    elif mode == "table":
        levels = [float(x) for x in sys.argv[2].split(",")]
        for nk in ("fm", "flat"):
            table(levels, nk)
    elif mode == "sim":     # what the arithmetic says the probe's cases settle on (today's rules, the library's own clamp too)
        for name, (tx, rx) in SIM_CASES.items():
            for s in (-8, 5, 20, 35):
                q = quality(s, tx, rx, noise_shape("fm"), None)
                b, low = learned(q)
                CLAMP = True; lib = today(q)
                CLAMP = False; hon = today(q)
                print(f"{name:<11} level {s:>3}: learned band {BAND_TOP[b]:.0f} low {HZ[low] if low else 0:.0f} | today (library arithmetic) {fmt_today(lib)} | today (honest low end) {fmt_today(hon)} | coarse {fmt_fit(fit(q, LOWS, HIGHS))} | exact {fmt_fit(fit_exact(q))}")

def variants(nk, floor_db=60.0, sweep=range(-22, 51)):
    """What each way of spending header bits buys, as mean gain over today, by class."""
    opts = [
        ("16 tops, no low edge (+1 bit)", [0], HIGHS),
        ("16 tops, 4 low edges 211/305/398/492 (+3 bits)", [LOWS[0], LOWS[2], LOWS[4], LOWS[5]], HIGHS),
        ("16 tops, 8 low edges (+4 bits)", LOWS, HIGHS),
        ("32 tops, 8 low edges (+5 bits)", LOWS, sorted(set(HIGHS + [top_index(h) for h in (1125, 1375, 1625, 1875, 2125, 2375, 2625, 2875, 3250, 3750, 4250, 4750, 5375, 6125, 7000, 7500)]))),
    ]
    ctrl = {s: today(quality(s, ONE, ONE, noise_shape(nk), floor_db))[0] for s in sweep}
    cls = lambda s: None if ctrl[s] < 0.4 else "weak" if ctrl[s] < 3 else "medium" if ctrl[s] < 15 else "strong"
    print(f"\n## noise: {nk}. Mean gain over today, weak / medium / strong")
    print(f"{'case':<55} | " + " | ".join(o[0] for o in opts) + " | exact")
    for name, tx, rx in CASES:
        if "receiver" in name:
            continue
        acc = {k: [] for k in ("weak", "medium", "strong")}
        for s in sweep:
            k = cls(s)
            if k is None:
                continue
            q = quality(s, tx, rx, noise_shape(nk), floor_db)
            t = today(q)[0]
            if t <= 0:
                continue
            acc[k].append([fit(q, lo, hi)[0] / t - 1 for _, lo, hi in opts] + [fit_exact(q)[0] / t - 1])
        cells = []
        for i in range(len(opts) + 1):
            cells.append(" / ".join(f"{np.mean([r[i] for r in acc[k]]) * 100:+.0f}%" for k in ("weak", "medium", "strong")))
        print(f"{name:<55} | " + " | ".join(cells))

if __name__ == "__main__" and len(sys.argv) > 1 and sys.argv[1] == "variants":
    for nk in ("fm", "flat"):
        variants(nk)
