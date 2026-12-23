#!/usr/bin/env python3
"""Loading shapes and the safety margin: arithmetic on the library's tables (#113, #158).

Built on prize.py (same bits-a-tone table, rate ladder, drive rule, margin lattice, path models and level classes).
No decode simulation: every figure is an upper bound on a real receiver.

A format here is (low edge, top edge, rate step, shape). The rate step gives, as now, a base constellation m, a code
rate c = eta / m and a drive. A shape lowers the constellation of some tones by whole sizes (10, 8, 6, 4, 2, 1 bits,
never under 1). The burst keeps ONE code rate c: it carries c * sum(bits) information bits a symbol and holds when the
bits table, summed over the tones at each tone's own constellation, reaches that with the margin taken off.

  python3 shapes.py compute        work out every scheme on every path and level (about ten minutes, 4 processes); writes shapes-cache.npz
  python3 shapes.py report         the tables of docs/dev/shapes-and-margin-sizing.md, from the cache
  python3 shapes.py margin         what each decibel of margin costs
  python3 shapes.py check          the uniform shape through this code against prize.fit, and a slow direct sum
  python3 shapes.py simcheck       today's formats by the arithmetic at the simulator runs' levels
  python3 shapes.py lossmodel      the loss rate a throughput-optimal margin accepts, under a stated cost model
  python3 shapes.py rule           the constellation rule's 0.8 lowered: no header bits
  python3 shapes.py sizes          a constellation size field, by the table and with the decoder's measured penalty
  python3 shapes.py drives         a five-drive ladder against the library's three
  python3 shapes.py ladder         which rate steps a faster one beats, and the gaps where the drive falls
  python3 shapes.py tait           the two-Tait bench profile of #113
"""
import itertools, math, os, sys
import numpy as np
import prize as p

N = p.N
HZ = p.HZ
TSYM = p.TSYM
LADDER = np.array([0, 1, 2, 4, 6, 8, 10])
POS = {1: 1, 2: 2, 4: 3, 6: 4, 8: 5, 10: 6}
GMI_ROWS = np.vstack([np.zeros(56)] + [p.GMI[b] for b in (1, 2, 4, 6, 8, 10)])
DB_AXIS = -10.0 + np.arange(56)

# the design's edges (docs/dev/on-air-change-158.md): tone index = transform bin - 9
LOWS = [0, 4, 8, 12]
HIGHS = [b - 9 for b in (341, 277, 245, 213, 192, 170, 149, 128, 117, 106, 96, 85, 74, 64, 53, 42)]
BANDS = [(lo, hi) for hi in HIGHS for lo in LOWS]


# The peak limit's own distortion, as a ceiling on every tone's signal to noise at each drive, dB. The library's arithmetic has none (a drive is that many
# decibels for nothing). "limit" is measured on the renderer's own bursts (ConstellationThresholdProbe.ClipCeiling in the test project: the error the 0.95
# peak limit leaves on the payload's tones, all tones together, at each format's own level). The distortion is known exactly, so the margin is not taken off it.
# (The first issue of this work had a "bench" case of 14, 24 and 40 dB. It was wrong: the 14 dB it rested on is stated on the common footing, not on the tone.)
CLIP_CASES = {"none": None, "limit": {6.0: 23.0, 4.5: 28.5, 3.0: 35.5, 1.5: 45.8, 0.0: 53.0}}    # 4.5 and 1.5 dB: the same sum on random symbols, for the five-drive ladder
CLIP_NAME = os.environ.get("SHAPES_CLIP", "none")
CLIP = CLIP_CASES[CLIP_NAME]
# How a shaped format is driven. "follows" (the default): by the information bits a tone it really carries, as the library's rule does for every format.
# "capped": never more than its rate step's own drive, which is what the first issue did and which holds a shape stepped down from a 0 dB step at 0 dB.
DRIVE_RULE = os.environ.get("SHAPES_DRIVE", "follows")


def clipped(snr_lin, drive_db):
    return snr_lin if CLIP is None else 1.0 / (1.0 / np.maximum(snr_lin, 1e-30) + 10 ** (-CLIP[drive_db] / 10))


# The drive ladder. "three": the library's (6 dB to 2.5 information bits a tone, 3 dB to 5, then 0). "five": a half-way drive on the two steps after each fall
# (4.5 dB from 2.5 to 3.2 bits, 1.5 dB from 5 to 6), to size what the 4 to 5 dB gaps at steps 21 and 26 cost.
DRIVE_MAP = os.environ.get("SHAPES_DRIVEMAP", "three")
DRIVES = (6.0, 3.0, 0.0) if DRIVE_MAP == "three" else (6.0, 4.5, 3.0, 1.5, 0.0)


def drive_of(eta):
    """The drive for an information rate, scalar or array."""
    e = np.asarray(eta, dtype=float)
    if DRIVE_MAP == "three":
        return np.where(e <= 2.5, 6.0, np.where(e <= 5.0, 3.0, 0.0))
    return np.where(e <= 2.5, 6.0, np.where(e <= 3.2, 4.5, np.where(e <= 5.0, 3.0, np.where(e <= 6.0, 1.5, 0.0))))


def scale_for(margin_db):
    """The library's margin test on its lattice: holds at the first lattice point at or above the margin."""
    m = -40 + math.ceil((margin_db + 40) / (80 / 512) - 1e-9) * (80 / 512)
    return 10 ** (-m / 10)


def carried_all(snr_lin):
    """Bits a tone carries at each ladder size: array (7, n). Row 0 is an unused tone. Below -10 dB the bits fall with the signal, as in prize.py."""
    db = 10 * np.log10(np.maximum(snr_lin, 1e-6))
    out = np.empty((7, snr_lin.size))
    out[0] = 0.0
    for k in range(1, 7):
        c = np.interp(db, DB_AXIS, GMI_ROWS[k])
        out[k] = np.where(snr_lin < 0.1, GMI_ROWS[k][0] * snr_lin / 0.1, c)
    return out


def ladder(steps_per_rung=1):
    """The 32 rate steps, or the same geometric ladder with more steps between its ends (the finer-rate control)."""
    n = 31 * steps_per_rung
    if steps_per_rung == 1:
        return list(p.RUNG_ETA)
    return [0.2 * (9.3 / 0.2) ** (k / n) for k in range(n + 1)]


def constellation(eta, most=0.8):
    """The library's rule with its 0.8 as a parameter: the smallest constellation whose code rate is no more than `most` (one bit under 0.4 as now)."""
    if eta < 0.4:
        return 1
    for m in (2, 4, 6, 8, 10):
        if eta / m <= most:
            return m
    return 10


def classes(etas, most=0.8):
    """Rate steps grouped by (constellation, drive): within a group only the code rate changes."""
    out = {}
    for e in etas:
        out.setdefault((constellation(e, most), float(drive_of(e))), []).append(e)
    return [(m, d, np.array(sorted(v))) for (m, d), v in sorted(out.items())]


# ---- shapes: a function from the tones of a band to "sizes down" (0, 1, 2, ...)
def shape_uniform(hz, x):
    return np.zeros(hz.size, dtype=int)


def log_stair(knee, ratio, most):
    """One size down at the knee, another each time the frequency rises by the ratio, at most `most` sizes."""
    def f(hz, x):
        k = np.where(hz >= knee, 1 + np.floor(np.log(np.maximum(hz, knee) / knee) / np.log(ratio) + 1e-9), 0).astype(int)
        return np.minimum(k, most)
    return f


def lin_stair(knee, every, most):
    def f(hz, x):
        k = np.where(hz >= knee, 1 + np.floor((np.maximum(hz, knee) - knee) / every + 1e-9), 0).astype(int)
        return np.minimum(k, most)
    return f


def frac_steps(points):
    """One size down above each fraction of the band (by tone count between the format's own edges)."""
    def f(hz, x):
        k = np.zeros(hz.size, dtype=int)
        for pt in points:
            k += (x >= pt).astype(int)
        return k
    return f


def low_step(below, top=None):
    """One size down under a frequency, and optionally over the top fraction of the band too."""
    def f(hz, x):
        k = (hz < below).astype(int)
        if top is not None:
            k += (x >= top).astype(int)
        return k
    return f


def candidates():
    c = [("uniform", shape_uniform)]
    for knee in (500, 700, 1000, 1400, 2000, 2800, 4000):
        c.append((f"one size down above {knee} Hz", log_stair(knee, 2.0, 1)))
        for ratio, name in ((2 ** 0.5, "half octave"), (2.0, "octave"), (4.0, "two octaves")):
            c.append((f"down a size at {knee} Hz and every {name} above", log_stair(knee, ratio, 5)))
    for knee in (1000, 2000, 3000):
        for every in (500, 1000, 2000):
            c.append((f"down a size at {knee} Hz and every {every} Hz above", lin_stair(knee, every, 5)))
    for pt in ((1 / 4,), (1 / 3,), (1 / 2,), (2 / 3,), (3 / 4,), (1 / 3, 2 / 3), (1 / 2, 3 / 4), (1 / 4, 1 / 2), (1 / 4, 1 / 2, 3 / 4), (1 / 5, 2 / 5, 3 / 5, 4 / 5)):
        c.append(("one size down above " + ", ".join(f"{q:.2f}" for q in pt) + " of the band", frac_steps(pt)))
    c.append(("one size down under 400 Hz", low_step(400)))
    c.append(("one size down under 600 Hz", low_step(600)))
    c.append(("one size down under 400 Hz and over the top half", low_step(400, 0.5)))
    return c


def shifted(f, up):
    return lambda hz, x: f(hz, x) - up


BASE = candidates()
CANDS = list(BASE)
for up in (1, 2):
    for name, f in BASE:
        CANDS.append((f"{'one size' if up == 1 else 'two sizes'} bigger than the rule" + ("" if name == "uniform" else ", then " + name), shifted(f, up)))
CANDS.append(("three sizes bigger than the rule", shifted(shape_uniform, 3)))
CANDS.append(("one size smaller than the rule", shifted(shape_uniform, -1)))
NAMES = [c[0] for c in CANDS]
CONST = [NAMES.index(x) for x in ("uniform", "one size bigger than the rule", "two sizes bigger than the rule", "three sizes bigger than the rule", "one size smaller than the rule")]
_STEPS = {}


def steps_for(lo, hi):
    """Sizes down for every candidate on a band: (shapes, n)."""
    key = (lo, hi)
    if key not in _STEPS:
        hz = HZ[lo:hi + 1]
        n = hz.size
        x = (np.arange(n) + 0.5) / n
        _STEPS[key] = np.vstack([f(hz, x) for _, f in CANDS])
    return _STEPS[key]


def shaped_rates(q, etas=None, margin_db=3.0, bands=BANDS, steps=None, power=None, most=0.8):
    """Best rate (kbit/s) for every candidate shape over the bands and rate steps: array (shapes,).
    steps: override the (shapes, n) table (None: all candidates). power: a function (hz) -> linear power weights, renormalised to keep the total."""
    etas = etas or p.RUNG_ETA
    cls = classes(etas, most)
    sc = scale_for(margin_db)
    best = None
    for lo, hi in bands:
        n = hi - lo + 1
        st = steps_for(lo, hi) if steps is None else steps(lo, hi)
        if best is None:
            best = np.zeros(st.shape[0])
        qq = q[lo:hi + 1]
        if power is not None:
            w = power(HZ[lo:hi + 1])
            qq = qq * w * (n / w.sum())
        cols = np.arange(n)
        cache = {}
        for m, d, es in cls:
            idx = np.clip(POS[m] - st, 1, 6)
            bits = LADDER[idx].sum(axis=1)
            eff = es[None, :] / m * bits[:, None] / n                 # information bits a tone, by shape and rate step
            need = drive_of(eff)
            if DRIVE_RULE == "capped":
                need = np.minimum(d, need)
            for d2 in DRIVES:
                if not (need == d2).any():
                    continue
                if d2 not in cache:
                    cache[d2] = carried_all(clipped(N / n * 10 ** (d2 / 10) * qq * sc, d2))
                got = cache[d2][idx, cols].sum(axis=1)
                ok = (es[None, :] <= (m * got / bits * (1 + 1e-12))[:, None]) & (need == d2)
                rate = np.where(ok, eff * n, 0.0).max(axis=1) / TSYM / 1000
                best = np.maximum(best, rate)
    return best


def uniform_only(lo, hi):
    return np.zeros((1, hi - lo + 1), dtype=int)


def const_only(lo, hi):
    """One constellation throughout: the rule's, one, two and three sizes bigger, one smaller."""
    return np.array([0, -1, -2, -3, 1])[:, None] * np.ones((1, hi - lo + 1), dtype=int)


def drive_cap(d):
    """The drive rule read as a limit on mean information bits a tone: 6 dB up to 2.5, 3 dB up to 5."""
    return 2.5 if d == 6.0 else 5.0 if d == 3.0 else 9.3


def bounds(q, margin_db=3.0, bands=BANDS):
    """No rate steps, capacity-achieving code at the table's figures, on the design's bands:
    (uniform with the constellation rule, uniform with the best single constellation, ideal loading by tone, uniform where every tone must hold the code rate alone)."""
    sc = scale_for(margin_db)
    rule = free = load = worst = 0.0
    for lo, hi in bands:
        n = hi - lo + 1
        for d in (6.0, 3.0, 0.0):
            c = carried_all(clipped(N / n * 10 ** (d / 10) * q[lo:hi + 1] * sc, d))
            cap = drive_cap(d) * n
            sums = c[1:].sum(axis=1)                                   # one constellation throughout, each size
            free = max(free, min(sums.max(), cap))
            load = max(load, min(c.max(axis=0).sum(), cap))
            worst = max(worst, min((c[1:].min(axis=1) * n).max(), cap))
            for k, m in enumerate((1, 2, 4, 6, 8, 10)):
                # the rule: a constellation serves eta from 0.8 of the size below (0.4 for 2 bits, nothing under for 1) to 0.8 of its own (9.3 for 10)
                lo_eta = {1: 0.0, 2: 0.4, 4: 1.6, 6: 3.2, 8: 4.8, 10: 6.4}[m]
                hi_eta = {1: 0.4, 2: 1.6, 4: 3.2, 6: 4.8, 8: 6.4, 10: 9.3}[m]
                e = min(sums[k] / n, hi_eta, drive_cap(d))
                if e >= lo_eta and p.drive(e) == d:
                    rule = max(rule, e * n)
    f = 1 / TSYM / 1000
    return rule * f, free * f, load * f, worst * f


def bounds_exact(q, margin_db=3.0):
    """Ideal loading by tone and the best single constellation, no rate steps, over every contiguous band of 8 tones or more."""
    sc = scale_for(margin_db)
    free = load = 0.0
    for n in range(8, N + 1):
        for d in (6.0, 3.0, 0.0):
            c = carried_all(clipped(N / n * 10 ** (d / 10) * q * sc, d))
            cap = drive_cap(d) * n
            cs = np.concatenate((np.zeros((7, 1)), np.cumsum(c, axis=1)), axis=1)
            win = cs[:, n:] - cs[:, :-n]
            free = max(free, min(win[1:].max(), cap))
            cm = np.concatenate(([0.0], np.cumsum(c.max(axis=0))))
            load = max(load, min((cm[n:] - cm[:-n]).max(), cap))
    f = 1 / TSYM / 1000
    return free * f, load * f


# ---- power shaping: the same constellation on every tone, unequal power, total power kept
TILTS = [0.0, 1.5, 3.0, 4.5, 6.0, 9.0]    # dB an octave of transmit pre-emphasis


def tilt(db_oct):
    return lambda hz: (hz / 1000.0) ** (db_oct / (10 * math.log10(2)))


# ---- paths
def slope(db_oct, knee=None):
    """A path falling db_oct dB an octave, 0 dB at 1 kHz; with a knee, level below it."""
    f = HZ if knee is None else np.maximum(HZ, knee)
    ref = 1000.0 if knee is None else max(1000.0, knee)
    return 10 ** (-db_oct * np.log2(f / ref) / 10)


TILT_LAB_PORT = [(200, 0), (2000, -13), (4000, -25), (8000, -44), (10000, -50)]     # docs/tilt.md "measured sloping port"
ONE = p.ONE
PATHS = [
    # name, transmit response, receive response, used to choose the shapes
    ("Flat data port", ONE, ONE, True),
    ("Sharp 300 Hz cut", p.VOICE_HP, ONE, True),
    ("500 Hz cut", p.butter_hp(500, 6), ONE, True),
    ("Voice, 300 Hz to 3 kHz", p.VOICE, ONE, True),
    ("Brick wall at 2.6 kHz", p.curve(p.READING), ONE, True),
    ("Slope, 3 dB an octave", slope(3), ONE, True),
    ("Slope, 9 dB an octave", slope(9), ONE, True),
    ("Sloping radio (Winchester)", p.curve(p.WINCHESTER), ONE, False),
    ("Slope, 6 dB an octave", slope(6), ONE, False),
    ("Slope, 12 dB an octave", slope(12), ONE, False),
    ("Slope, 6 dB an octave above 1.5 kHz", slope(6, 1500), ONE, False),
    ("Tilt lab's measured sloping port", p.curve(TILT_LAB_PORT), ONE, False),
    ("Voice, cut at the receiver", ONE, p.VOICE, False),
    ("Winchester curve at the receiver", ONE, p.curve(p.WINCHESTER), False),
]
NOISES = ("fm", "flat")
SWEEP = list(range(-22, 51))
KLASSES = ("weak", "medium", "strong")
LADDERS = (1, 2, 4, 8)      # rate steps per present step: 32, 63, 125 and 249 steps


def level_class(nk):
    """prize.summary's classes: by what the flat path does today, under 3, 3 to 15, over 15 kbit/s (nothing under 0.4)."""
    ctrl = {s: p.today(p.quality(s, ONE, ONE, p.noise_shape(nk), 60.0))[0] for s in SWEEP}
    return {s: None if ctrl[s] < 0.4 else "weak" if ctrl[s] < 3 else "medium" if ctrl[s] < 15 else "strong" for s in SWEEP}


def _job(args):
    pi, nk, s = args
    _, tx, rx, _ = PATHS[pi]
    q = p.quality(s, tx, rx, p.noise_shape(nk), 60.0)
    shaped = shaped_rates(q)
    fine = [shaped_rates(q, etas=ladder(k), steps=const_only) for k in LADDERS]     # (ladders, 5 constellation offsets)
    power = [shaped_rates(q, steps=uniform_only, power=tilt(t))[0] for t in TILTS]
    b = bounds(q)
    be = bounds_exact(q)
    margins = [shaped_rates(q, steps=uniform_only, margin_db=m)[0] for m in range(0, 7)]
    return pi, nk, s, shaped, fine, power, b, be, margins


def compute(path):
    import multiprocessing as mp
    jobs = []
    for nk in NOISES:
        cls = level_class(nk)
        jobs += [(pi, nk, s) for pi in range(len(PATHS)) for s in SWEEP if cls[s] is not None]
    with mp.Pool(int(os.environ.get("SHAPES_PROCS", "4"))) as pool:
        res = pool.map(_job, jobs, chunksize=8)
    np.savez(path,
             key=np.array([(pi, NOISES.index(nk), s) for pi, nk, s, *_ in res]),
             shaped=np.array([r[3] for r in res]), fine=np.array([r[4] for r in res]), power=np.array([r[5] for r in res]),
             bounds=np.array([r[6] for r in res]), exact=np.array([r[7] for r in res]), margins=np.array([r[8] for r in res]))
    print(f"wrote {path}: {len(res)} path, noise and level points")


class Data:
    def __init__(self, path):
        z = np.load(path)
        self.key, self.shaped, self.fine, self.power = z["key"], z["shaped"], z["fine"], z["power"]
        self.bounds, self.exact, self.margins = z["bounds"], z["exact"], z["margins"]
        cls = {nk: level_class(nk) for nk in NOISES}
        self.klass = np.array([KLASSES.index(cls[NOISES[k[1]]][k[2]]) for k in self.key])
        self.base = self.shaped[:, 0]                       # the design's scheme: uniform, 16 tops, 4 lows, 32 steps
        self.ok = self.base > 0
        self.ratio = self.shaped / np.where(self.ok, self.base, 1.0)[:, None]

    def rows(self, pi, ni, ki=None):
        m = (self.key[:, 0] == pi) & (self.key[:, 1] == ni) & self.ok
        if ki is not None:
            m &= self.klass == ki
        return np.nonzero(m)[0]

    def weights(self, paths):
        """A weight for every row such that each (path, noise, class) cell with a working level counts the same and the weights sum to 1."""
        w = np.zeros(self.base.size)
        cells = [self.rows(pi, ni, ki) for pi in paths for ni in range(len(NOISES)) for ki in range(3)]
        cells = [c for c in cells if c.size]
        for c in cells:
            w[c] = 1.0 / (len(cells) * c.size)
        return w

    def gain(self, rates, rows):
        """Mean over levels of the gain over the design's scheme, percent."""
        return float(np.mean(rates[rows] / self.base[rows] - 1) * 100)

    def col_score(self, rates, w):
        return float((w * (rates / np.where(self.ok, self.base, 1.0))).sum() - 1) * 100

    def family_rates(self, members):
        return self.shaped[:, list(members)].max(axis=1)

    def score(self, members, w):
        return float((w * self.ratio[:, list(members)].max(axis=1)).sum() - 1) * 100


def choose(d, w, size, pool=None):
    """The best family of `size` members from the pool (the uniform shape is always one). Every combination up to 4 members; beyond that, add the best one at a time, then swap while any swap helps."""
    pool = [o for o in (pool if pool is not None else range(d.ratio.shape[1])) if o != 0]
    R = d.ratio[:, pool]
    wc = w[:, None]
    if size == 2:
        return (0, pool[int((wc * np.maximum(d.ratio[:, [0]], R)).sum(axis=0).argmax())])
    if size <= 4 and len(pool) >= size - 1:
        best, fam = -1.0, None
        for combo in itertools.combinations(range(len(pool)), size - 2):
            m = np.maximum(d.ratio[:, 0], R[:, list(combo)].max(axis=1)) if combo else d.ratio[:, 0]
            sc = (wc * np.maximum(m[:, None], R)).sum(axis=0)
            k = int(sc.argmax())
            if sc[k] > best + 1e-12:
                best, fam = sc[k], (0,) + tuple(pool[c] for c in combo) + (pool[k],)
        return tuple(dict.fromkeys(fam))
    fam = list(choose(d, w, 4, pool))
    while len(fam) < size:
        fam.append(max((o for o in pool if o not in fam), key=lambda o: d.score(fam + [o], w)))
    improved = True
    while improved:
        improved = False
        for i in range(1, len(fam)):
            for o in pool:
                if o in fam:
                    continue
                trial = fam[:i] + [o] + fam[i + 1:]
                if d.score(trial, w) > d.score(fam, w) + 1e-9:
                    fam, improved = trial, True
    return tuple(fam)


def triple(d, rates, pi, ni, over=None):
    out = []
    for ki in range(3):
        rows = d.rows(pi, ni, ki)
        if not rows.size:
            out.append("n/a")
        elif over is None:
            out.append(f"{d.gain(rates, rows):+.0f}")
        else:
            out.append(f"{np.mean(rates[rows] / over[rows] - 1) * 100:+.0f}")
    return " / ".join(out)


def bits_cost(k):
    return f"{k} header bit{'s' if k > 1 else ''}, {10 * math.log10((55 + k) / 55):.2f} dB of header reach"


def report(path):
    d = Data(path)
    print(f"Peak limit's distortion: {CLIP_NAME}. Drive of a shaped format: {DRIVE_RULE}.\n")
    train = [i for i, x in enumerate(PATHS) if x[3]]
    test = [i for i, x in enumerate(PATHS) if not x[3]]
    wt, ws, wa = d.weights(train), d.weights(test), d.weights(range(len(PATHS)))
    slopes = [i for i, x in enumerate(PATHS) if ("lope" in x[0] or "sloping" in x[0].lower()) and x[2] is ONE and "receiver" not in x[0]]
    wl = d.weights(slopes)
    down = [i for i in range(len(BASE))]                       # shapes that only step down from the rule's constellation
    sets = {}
    for label, pool in (("steps down only", down), ("any candidate", None)):
        for k in (2, 4, 8):
            sets[(label, k)] = (choose(d, wt, k, pool), choose(d, ws, k, pool), choose(d, wa, k, pool))
    print(f"{len(CANDS)} candidate shapes ({len(BASE)} that only step down from the rule's constellation). {d.base.size} path, noise and level points, {int(d.ok.sum())} where the design's scheme works.\n")
    print("## Families chosen on the choosing paths only\n")
    for (label, k), (fam, _, _) in sets.items():
        print(f"- {label}, {k} members ({bits_cost(int(math.log2(k)))}): " + "; ".join(NAMES[i] for i in fam))
    print("\n## Families chosen the other way round, on the held-out paths only\n")
    for (label, k), (_, fam, _) in sets.items():
        print(f"- {label}, {k} members: " + "; ".join(NAMES[i] for i in fam))

    const2, const4 = CONST[:2], CONST[:4]
    print("\n## Mean gain over the design's scheme, percent: the mean over (path, noise, class) cells, each cell the mean over its levels\n")
    print("Sloping paths: " + "; ".join(PATHS[i][0] for i in slopes) + ".\n")
    print("| Scheme | Chosen on | Scored on choosing paths | Scored on held-out paths | Scored on the sloping paths |")
    print("|---|---|---|---|---|")
    for (label, k), (a, b, c) in sets.items():
        print(f"| {k} shapes, {label} | choosing paths | {d.score(a, wt):+.1f} | {d.score(a, ws):+.1f} | {d.score(a, wl):+.1f} |")
        print(f"| {k} shapes, {label} | held-out paths (the other way round) | {d.score(b, wt):+.1f} | {d.score(b, ws):+.1f} | {d.score(b, wl):+.1f} |")
        print(f"| {k} shapes, {label} | every path (fitted to its own test) | {d.score(c, wt):+.1f} | {d.score(c, ws):+.1f} | {d.score(c, wl):+.1f} |")
    fixed = [
        (f"all {len(BASE)} step-down candidates at once", d.family_rates(down)),
        (f"all {len(CANDS)} candidates at once", d.family_rates(range(len(CANDS)))),
        ("one constellation throughout: the rule's or one size bigger (1 bit)", d.family_rates(const2)),
        ("one constellation throughout: the rule's, one, two or three sizes bigger (2 bits)", d.family_rates(const4)),
        ("finer rate steps, 63 (1 bit), rule's constellation", d.fine[:, 1, 0]),
        ("finer rate steps, 125 (2 bits), rule's constellation", d.fine[:, 2, 0]),
        ("finer rate steps, 249 (3 bits), rule's constellation", d.fine[:, 3, 0]),
        ("63 rate steps and the rule's or one size bigger (2 bits)", d.fine[:, 1, :2].max(axis=1)),
        ("63 rate steps and the rule's to three sizes bigger (3 bits)", d.fine[:, 1, :4].max(axis=1)),
        ("125 rate steps and the rule's or one size bigger (3 bits)", d.fine[:, 2, :2].max(axis=1)),
        ("125 rate steps and the rule's to three sizes bigger (4 bits)", d.fine[:, 2, :4].max(axis=1)),
        ("249 rate steps and the rule's to three sizes bigger (5 bits)", d.fine[:, 3, :4].max(axis=1)),
        ("uniform, no rate steps, constellation by the rule", d.bounds[:, 0]),
        ("uniform, no rate steps, best single constellation", d.bounds[:, 1]),
        ("ideal loading by tone, no rate steps, design's bands", d.bounds[:, 2]),
        ("ideal loading by tone, no rate steps, any band", d.exact[:, 1]),
    ]
    for name, col in fixed:
        print(f"| {name} | nothing chosen | {d.col_score(col, wt):+.1f} | {d.col_score(col, ws):+.1f} | {d.col_score(col, wl):+.1f} |")
    bound = d.col_score(d.bounds[:, 2], wl)
    print(f"\nOn the sloping paths, as a share of the loading bound's gain ({bound:+.1f}): " + "; ".join(f"{name}: {d.col_score(col, wl) / bound * 100:.0f}%" for name, col in fixed[2:-2]) + ".")

    f4d, f8d = sets[("steps down only", 4)][0], sets[("steps down only", 8)][0]
    f2a, f4a, f8a = (sets[("any candidate", k)][0] for k in (2, 4, 8))
    cols = [("4 shapes, down only", d.family_rates(f4d)), ("8 shapes, down only", d.family_rates(f8d)),
            ("2 shapes, any", d.family_rates(f2a)), ("4 shapes, any", d.family_rates(f4a)), ("8 shapes, any", d.family_rates(f8a)),
            ("Rule's or one size bigger", d.family_rates(const2)), ("Rule's to three sizes bigger", d.family_rates(const4)),
            ("125 rate steps", d.fine[:, 2, 0]), ("63 steps and one size bigger", d.fine[:, 1, :2].max(axis=1)),
            ("Uniform, no steps, best constellation", d.bounds[:, 1]), ("Loading bound", d.bounds[:, 2]), ("Loading bound, any band", d.exact[:, 1])]
    print("\n## By path: gain over the design's scheme, percent, weak / medium / strong\n")
    print("| Noise | Path | Held out | " + " | ".join(c[0] for c in cols) + " |")
    print("|---|---|---|" + "---|" * len(cols))
    for ni, nk in enumerate(NOISES):
        for pi, (name, _, _, tr) in enumerate(PATHS):
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | {'no' if tr else 'yes'} | " + " | ".join(triple(d, c[1], pi, ni) for c in cols) + " |")

    print("\n## Share of the loading bound's gain (design's bands), percent, all levels pooled\n")
    share = [("4 shapes, down only", d.family_rates(f4d)), ("4 shapes, any", d.family_rates(f4a)), ("8 shapes, any", d.family_rates(f8a)),
             ("Rule's or one size bigger", d.family_rates(const2)), ("125 rate steps, uniform", d.fine[:, 2, 0]), ("63 steps and one size bigger", d.fine[:, 1, :2].max(axis=1)),
             ("Uniform, no steps, rule's constellation", d.bounds[:, 0]), ("Uniform, no steps, best constellation", d.bounds[:, 1])]
    print("| Noise | Path | Bound's gain | " + " | ".join(c[0] for c in share) + " |")
    print("|---|---|---|" + "---|" * len(share))
    for ni, nk in enumerate(NOISES):
        for pi, (name, *_ ) in enumerate(PATHS):
            rows = d.rows(pi, ni)
            bg = d.gain(d.bounds[:, 2], rows)
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | {bg:+.0f} | " + " | ".join(f"{d.gain(c[1], rows) / bg * 100:.0f}" for c in share) + " |")

    print("\n## What averaging across tones already recovers: rate as a share of ideal loading (no rate steps, design's bands), percent, weak / medium / strong\n")
    print("| Noise | Path | Every tone must hold the code rate alone | One constellation by the rule, one code across the tones | Best single constellation, one code across the tones |")
    print("|---|---|---|---|---|")
    for ni, nk in enumerate(NOISES):
        for pi, (name, *_ ) in enumerate(PATHS):
            cells = []
            for col in (3, 0, 1):
                out = []
                for ki in range(3):
                    rows = d.rows(pi, ni, ki)
                    if rows.size:
                        out.append(f"{np.mean(d.bounds[rows, col] / d.bounds[rows, 2]) * 100:.0f}")
                cells.append(" / ".join(out))
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | " + " | ".join(cells) + " |")

    print("\n## Shapes against the same header bits spent on plain options: gain of the shape family over the plain scheme, percent, weak / medium / strong\n")
    print("| Noise | Path | 4 shapes (any) over 125 rate steps | 4 shapes (any) over 63 steps and one size bigger | 8 shapes (any) over 63 steps and three sizes bigger |")
    print("|---|---|---|---|---|")
    for ni, nk in enumerate(NOISES):
        for pi, (name, *_ ) in enumerate(PATHS):
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | {triple(d, d.family_rates(f4a), pi, ni, d.fine[:, 2, 0])} | {triple(d, d.family_rates(f4a), pi, ni, d.fine[:, 1, :2].max(axis=1))} | {triple(d, d.family_rates(f8a), pi, ni, d.fine[:, 1, :4].max(axis=1))} |")

    print("\n## Power tilt at the transmitter, same constellation throughout, total power kept: gain over the design's scheme, percent, weak / medium / strong\n")
    print("| Noise | Path | " + " | ".join(f"{t:g} dB/oct" for t in TILTS[1:]) + " | best of the six |")
    print("|---|---|" + "---|" * len(TILTS))
    for ni, nk in enumerate(NOISES):
        for pi, (name, *_ ) in enumerate(PATHS):
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | " + " | ".join(triple(d, d.power[:, i], pi, ni) for i in range(1, len(TILTS))) + f" | {triple(d, d.power.max(axis=1), pi, ni)} |")


def margin_report(path):
    d = Data(path)
    print("## Rate against the margin: the design's scheme, percent change in rate from the 3 dB figure, weak / medium / strong\n")
    print("| Noise | Path | 0 dB | 1 dB | 2 dB | 4 dB | 5 dB | 6 dB | Cost of one dB near 3 dB |")
    print("|---|---|---|---|---|---|---|---|---|")
    for ni, nk in enumerate(NOISES):
        for pi, (name, *_ ) in enumerate(PATHS):
            cells = []
            for m in (0, 1, 2, 4, 5, 6):
                out = []
                for ki in range(3):
                    rows = np.nonzero((d.key[:, 0] == pi) & (d.key[:, 1] == ni) & (d.klass == ki) & d.ok)[0]
                    out.append(f"{np.mean(d.margins[rows, m] / d.margins[rows, 3] - 1) * 100:+.0f}" if rows.size else "n/a")
                cells.append(" / ".join(out))
            out = []
            for ki in range(3):
                rows = np.nonzero((d.key[:, 0] == pi) & (d.key[:, 1] == ni) & (d.klass == ki) & d.ok)[0]
                out.append(f"{np.mean((d.margins[rows, 2] - d.margins[rows, 4]) / 2 / d.margins[rows, 3]) * 100:.0f}" if rows.size else "n/a")
            print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | " + " | ".join(cells) + f" | {' / '.join(out)} |")
    print("\n## Size of one rate step in decibels (flat path, FM noise, full band): the level at which each step first holds\n")
    q0 = p.quality(0.0, ONE, ONE, p.noise_shape("fm"), None)
    prev = None
    line = []
    for r, eta in enumerate(p.RUNG_ETA):
        lo_db, hi_db = -40.0, 80.0
        while hi_db - lo_db > 0.01:
            mid = (lo_db + hi_db) / 2
            c = carried_all(10 ** (p.drive(eta) / 10) * q0 * 10 ** (mid / 10) * scale_for(3.0))[POS[p.constellation(eta)]].sum()
            if c >= eta * N:
                hi_db = mid
            else:
                lo_db = mid
        line.append(f"{r}: {hi_db:.1f}" + (f" (+{hi_db - prev:.1f})" if prev is not None else ""))
        prev = hi_db
    print(", ".join(line))


def loss_model():
    """The loss rate a throughput-optimal margin would accept. Rate falls by a fraction g for each decibel of margin (the margin table); a burst fails with
    probability Q((M - M50) / sigma), a normal spread of sigma dB between what the estimate promises and what the burst gets; a lost burst costs its own time
    and `extra` more burst times (the report, the turn, and the slower bursts the cap and the raised margin cause). Goodput = rate * (1 - p) / (1 + p * extra)."""
    from statistics import NormalDist
    nd = NormalDist()
    print("| Rate lost per dB of margin | Spread, dB | Extra cost of a loss, bursts | Best loss rate | Margin over the 50% point, dB | Goodput against a 2% loss rate | Against 3 dB over the 50% point | A 6.5% loss rate against 2% |")
    print("|---|---|---|---|---|---|---|---|")
    for g in (0.04, 0.09, 0.15, 0.23):
        for sigma in (0.3, 0.7, 1.5):
            for extra in (0.5, 2.0):
                good = lambda m: math.exp(-g * m) * (1 - nd.cdf(-m / sigma)) / (1 + nd.cdf(-m / sigma) * extra)
                ms = np.arange(-2.0, 8.0, 0.005)
                best = float(ms[int(np.argmax([good(m) for m in ms]))])
                m2 = -nd.inv_cdf(0.02) * sigma
                m65 = -nd.inv_cdf(0.065) * sigma
                print(f"| {g * 100:.0f}% | {sigma} | {extra} | {nd.cdf(-best / sigma) * 100:.1f}% | {best:.2f} | {(good(best) / good(m2) - 1) * 100:+.1f}% | {(good(best) / good(3.0) - 1) * 100:+.1f}% | {(good(m65) / good(m2) - 1) * 100:+.1f}% |")


def sim_check():
    """What the arithmetic recommends from today's formats on the flat path at the levels the probe's simulator runs used, at margins of 3 to 0 dB, to set beside the settled formats summ.py prints."""
    print("| Level, dB | Margin 3 dB | 2 dB | 1 dB | 0 dB |\n|---|---|---|---|---|")
    keep = p.SCALE
    for lv in (-12, -10, -8, -4, 0, 2, 5, 8, 12, 16, 20, 35):
        q = p.quality(lv, ONE, ONE, p.noise_shape("fm"), None)
        cells = []
        for m in (3, 2, 1, 0):
            p.SCALE = scale_for(m)
            t = p.today(q)
            cells.append(f"{t[0]:.2f} ({t[1] / 1000:g} kHz, step {t[2]})")
        print(f"| {lv} | " + " | ".join(cells) + " |")
    p.SCALE = keep


def drive_report():
    """The design's scheme with the five-drive ladder against the three-drive one: gain, percent, weak / medium / strong. Run with SHAPES_DRIVEMAP=five."""
    import multiprocessing as mp
    global DRIVE_MAP, DRIVES
    print(f"Peak limit's distortion: {CLIP_NAME}.\n")
    print("| Noise | Path | Five drives over three |\n|---|---|---|")
    allg = []
    with mp.Pool(int(os.environ.get("SHAPES_PROCS", "4"))) as pool:
        for nk in NOISES:
            cls = level_class(nk)
            for pi, (name, *_ ) in enumerate(PATHS):
                levels = [s for s in SWEEP if cls[s] is not None]
                r = np.array(pool.map(_drive_job, [(pi, nk, s) for s in levels]))
                out = []
                for k in KLASSES:
                    rows = [i for i, s in enumerate(levels) if cls[s] == k and r[i, 0] > 0]
                    if rows:
                        g = float(np.mean(r[rows, 1] / r[rows, 0] - 1) * 100)
                        out.append(f"{g:+.1f}")
                        allg.append(g)
                print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | {' / '.join(out)} |")
    print(f"\nMean over cells: {np.mean(allg):+.1f}")


def _drive_job(args):
    global DRIVE_MAP, DRIVES
    pi, nk, s = args
    q = p.quality(s, PATHS[pi][1], PATHS[pi][2], p.noise_shape(nk), 60.0)
    out = []
    for name, drives in (("three", (6.0, 3.0, 0.0)), ("five", (6.0, 4.5, 3.0, 1.5, 0.0))):
        DRIVE_MAP, DRIVES = name, drives
        out.append(shaped_rates(q, steps=uniform_only)[0])
    return out


# dB more that the real decoder needed with one, two and three sizes bigger at the same rate, beyond what the table says (thresholds.py, "the extra the decoder
# needs"): the mean on the flat path (0.4, 0.7) and through the Winchester curve (0.9, 2.3). Three sizes bigger was not measured: the next step of the same size is assumed.
SIZE_PENALTIES = {"flat": (0.0, 0.4, 0.7, 1.0), "slope": (0.0, 0.9, 2.3, 3.7)}
SIZE_PENALTY = SIZE_PENALTIES[os.environ.get("SHAPES_SIZE_PENALTY", "slope")]


def _size_job(args):
    pi, nk, s = args
    q = p.quality(s, PATHS[pi][1], PATHS[pi][2], p.noise_shape(nk), 60.0)
    out = []
    for up, pen in enumerate(SIZE_PENALTY):
        row = lambda lo, hi, up=up: np.full((1, hi - lo + 1), -up, dtype=int)
        out.append(shaped_rates(q, steps=row)[0])
        out.append(shaped_rates(q * 10 ** (-pen / 10), steps=row)[0])
    return out


def size_report():
    """A constellation size field (the rule's, or one to three sizes bigger, one constellation throughout) by the table, and with the bigger sizes charged what the
    real decoder was measured to need over the rule's choice. Gain over the design's scheme, percent, weak / medium / strong, and the means."""
    import multiprocessing as mp
    print(f"Peak limit's distortion: {CLIP_NAME}. Penalty for one, two and three sizes bigger: {SIZE_PENALTY[1:]} dB.\n")
    print("| Noise | Path | Rule's or one size bigger, by the table | With the measured penalty | Rule's to three sizes bigger, by the table | With the measured penalty |")
    print("|---|---|---|---|---|---|")
    cells = {k: [] for k in range(4)}
    with mp.Pool(int(os.environ.get("SHAPES_PROCS", "4"))) as pool:
        for nk in NOISES:
            cls = level_class(nk)
            for pi, (name, _, rx, tr) in enumerate(PATHS):
                levels = [s for s in SWEEP if cls[s] is not None]
                r = np.array(pool.map(_size_job, [(pi, nk, s) for s in levels]))
                base = r[:, 0]
                cols = [r[:, [0, 2]].max(axis=1), np.maximum(base, r[:, 3]), r[:, [0, 2, 4, 6]].max(axis=1), np.maximum(base, r[:, [3, 5, 7]].max(axis=1))]
                slopes = ("lope" in name or "sloping" in name.lower()) and rx is ONE and "receiver" not in name
                out = []
                for ci, col in enumerate(cols):
                    o = []
                    for k in KLASSES:
                        rows = [i for i, s in enumerate(levels) if cls[s] == k and base[i] > 0]
                        if rows:
                            g = float(np.mean(col[rows] / base[rows] - 1) * 100)
                            o.append(f"{g:+.0f}")
                            cells[ci].append((tr, slopes, g))
                    out.append(" / ".join(o))
                print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | " + " | ".join(out) + " |")
    m = lambda v, f: np.mean([g for tr, sl, g in v if f(tr, sl)])
    print("\nMeans over cells, choosing / held-out / sloping paths: " + "; ".join(
        f"{n}: {m(cells[i], lambda tr, sl: tr):+.1f} / {m(cells[i], lambda tr, sl: not tr):+.1f} / {m(cells[i], lambda tr, sl: sl):+.1f}"
        for i, n in enumerate(("one size, table", "one size, with penalty", "three sizes, table", "three sizes, with penalty"))))


RULES = (0.8, 0.75, 0.7, 0.65, 0.6, 0.55, 0.5)


def _rule_job(args):
    pi, nk, s = args
    q = p.quality(s, PATHS[pi][1], PATHS[pi][2], p.noise_shape(nk), 60.0)
    return [shaped_rates(q, steps=uniform_only, most=t)[0] for t in RULES]


def rule_report():
    """No header bits: the same 32 steps with the constellation rule's 0.8 lowered, so a bigger constellation with a stronger code comes in sooner."""
    import multiprocessing as mp
    print(f"Peak limit's distortion: {CLIP_NAME}.\n")
    print("## The constellation rule's limit on the code rate, 32 steps, no header bits: gain over the design's scheme (0.8), percent, weak / medium / strong\n")
    print("| Noise | Path | " + " | ".join(f"{t:g}" for t in RULES[1:]) + " |")
    print("|---|---|" + "---|" * (len(RULES) - 1))
    means = {t: [] for t in RULES[1:]}
    with mp.Pool(int(os.environ.get("SHAPES_PROCS", "4"))) as pool:
        for nk in NOISES:
            cls = level_class(nk)
            for pi, (name, *_ , tr) in enumerate(PATHS):
                levels = [s for s in SWEEP if cls[s] is not None]
                r = np.array(pool.map(_rule_job, [(pi, nk, s) for s in levels]))
                cells = []
                for ti, t in enumerate(RULES[1:], start=1):
                    out = []
                    for k in KLASSES:
                        rows = [i for i, s in enumerate(levels) if cls[s] == k and r[i, 0] > 0]
                        if rows:
                            g = float(np.mean(r[rows, ti] / r[rows, 0] - 1) * 100)
                            out.append(f"{g:+.0f}")
                            means[t].append((tr, g))
                    cells.append(" / ".join(out))
                print(f"| {'FM' if nk == 'fm' else 'Flat'} | {name} | " + " | ".join(cells) + " |")
    print("\nMean over cells, choosing paths then held-out paths: " + "; ".join(f"{t:g}: {np.mean([g for tr, g in v if tr]):+.1f}, {np.mean([g for tr, g in v if not tr]):+.1f}" for t, v in means.items()))


def check():
    """The uniform shape here against prize.fit; one shaped format against a slow direct sum."""
    worst = 0.0
    for nk in NOISES:
        for name, tx, rx, _ in PATHS[:8]:
            for s in (-10, 0, 10, 20, 35):
                q = p.quality(s, tx, rx, p.noise_shape(nk), 60.0)
                a = shaped_rates(q, steps=uniform_only)[0]
                b = p.fit(q, LOWS, HIGHS)[0]
                worst = max(worst, abs(a - b))
    print(f"uniform shape against prize.fit, 80 points: largest difference {worst:.2e} kbit/s")
    q = p.quality(25.0, slope(6), ONE, p.noise_shape("fm"), 60.0)
    si = next(i for i, c in enumerate(CANDS) if c[0] == "down a size at 1000 Hz and every octave above")
    fast = shaped_rates(q)[si]
    slow = 0.0
    for lo, hi in BANDS:
        n = hi - lo + 1
        st = steps_for(lo, hi)[si]
        for eta in p.RUNG_ETA:
            m = p.constellation(eta)
            bl = [int(LADDER[max(1, POS[m] - st[i])]) for i in range(n)]
            bits = float(sum(bl))
            eff = eta / m * bits / n
            d = 6.0 if eff <= 2.5 else 3.0 if eff <= 5.0 else 0.0
            if DRIVE_RULE == "capped":
                d = min(d, p.drive(eta))
            lift = N / n * 10 ** (d / 10) * scale_for(3.0)
            got = sum(float(p.carried(b, clipped(np.array([lift * q[lo + i]]), d))[0]) for i, b in enumerate(bl))
            if got >= eta / m * bits:
                slow = max(slow, eta / m * bits / TSYM / 1000)
    print(f"shape '{CANDS[si][0]}' on a 6 dB an octave slope at 25 dB: fast {fast:.4f}, direct sum {slow:.4f} kbit/s")


def tait():
    """#113: the two-Tait bench read about 32 dB at 1.5 kHz falling to about 20 dB at 7.5 kHz at full drive. Taken as level to 1.5 kHz and straight in log frequency above.
    The margins: 3 dB as the recommender starts, 0, and 7 (3 dB and about 4 dB for what a real receiver falls short of the table)."""
    db = np.interp(np.log10(HZ), np.log10([1500.0, 7500.0]), [32.0, 20.0])
    q = 10 ** (db / 10)
    keep = p.SCALE
    for margin in (3.0, 0.0, 7.0):
        p.SCALE = scale_for(margin)
        t = p.today(q, rules=False)[0]
        u = shaped_rates(q, steps=uniform_only, margin_db=margin)[0]
        s = shaped_rates(q, margin_db=margin)
        b = bounds(q, margin_db=margin)
        print(f"margin {margin:g} dB: today's formats {t:.1f} kbit/s; design's scheme {u:.1f}; best single candidate shape {s.max():.1f} ({CANDS[int(s.argmax())][0]}); uniform with no rate steps {b[1]:.1f}; ideal loading by tone {b[2]:.1f}")
    p.SCALE = keep


def step_level(q, n, eta, margin_db=3.0):
    """The level change (dB) at which a rate step on the first n tones first holds."""
    lo_db, hi_db = -60.0, 90.0
    m = POS[p.constellation(eta)]
    d = p.drive(eta)
    while hi_db - lo_db > 0.005:
        mid = (lo_db + hi_db) / 2
        if carried_all(clipped(N / n * 10 ** (d / 10) * q[:n] * 10 ** (mid / 10) * scale_for(margin_db), d))[m].sum() >= eta * n:
            hi_db = mid
        else:
            lo_db = mid
    return hi_db


def ladder_report():
    """Which rate steps a faster step in the same band beats (holds at a lower level), and the gaps in level at the changes of constellation and of drive, by band and noise shape."""
    print(f"Peak limit's distortion: {CLIP_NAME}.\n")
    print("| Noise | Top, Hz | Steps beaten by a faster one | Gap in level, dB: step 5 to 6 | 16 to 17 | 20 to 21 (drive 6 to 3 dB) | 25 to 26 (drive 3 to 0 dB) | Median gap of the other steps |")
    print("|---|---|---|---|---|---|---|---|")
    for nk, name in (("fm", "FM-shaped"), ("flat", "even")):
        q = p.quality(0.0, ONE, ONE, p.noise_shape(nk), None)
        for top in (8000, 5000, 4000, 3000, 2000, 1500, 1000):
            n = p.top_index(top) + 1
            th = [step_level(q, n, e) for e in p.RUNG_ETA]
            beaten = [r for r in range(32) if any(th[k] <= th[r] for k in range(r + 1, 32))]
            gaps = [th[r + 1] - th[r] for r in range(31)]
            rest = sorted(g for r, g in enumerate(gaps) if r not in (5, 16, 20, 25))
            print(f"| {name} | {top} | {', '.join(map(str, beaten)) or 'none'} | {gaps[5]:+.1f} | {gaps[16]:+.1f} | {gaps[20]:+.1f} | {gaps[25]:+.1f} | {rest[len(rest) // 2]:+.1f} |")


if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    cache = os.path.join(here, "shapes-cache" + ("" if CLIP is None else "-" + CLIP_NAME) + ("" if DRIVE_RULE == "follows" else "-" + DRIVE_RULE) + ".npz")
    mode = sys.argv[1] if len(sys.argv) > 1 else "report"
    if mode == "compute":
        compute(cache)
    elif mode == "report":
        report(cache)
    elif mode == "margin":
        margin_report(cache)
    elif mode == "check":
        check()
    elif mode == "simcheck":
        sim_check()
    elif mode == "lossmodel":
        loss_model()
    elif mode == "rule":
        rule_report()
    elif mode == "sizes":
        size_report()
    elif mode == "drives":
        drive_report()
    elif mode == "ladder":
        ladder_report()
    elif mode == "tait":
        tait()
