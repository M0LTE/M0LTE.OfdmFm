import numpy as np, math
import prize as p
def target(points, hz):
    hz = max(hz, 1.0)
    if hz <= max(points[0][0], 1.0): return points[0][1]
    if hz >= points[-1][0]:
        a, b = points[-2], points[-1]
        slope = (b[1]-a[1])/(math.log10(b[0])-math.log10(max(a[0],1.0)))
        return b[1] + slope*(math.log10(hz)-math.log10(b[0]))
    for i in range(1, len(points)):
        if hz <= points[i][0]:
            a, b = points[i-1], points[i]
            f = (math.log10(hz)-math.log10(max(a[0],1.0)))/(math.log10(b[0])-math.log10(max(a[0],1.0)))
            return a[1]+f*(b[1]-a[1])
def fir_power(points):
    """The power response of the test suite's 129-tap filter for a curve, on the 333 carriers, held to the target at 1 kHz."""
    n=129; half=n//2
    spec=np.zeros(n)
    for k in range(half+1):
        spec[k]=10**(max(target(points,max(1.0,k*48000.0/n)),-120)/20)
    for k in range(1,half+1): spec[n-k]=spec[k]
    taps=np.zeros(n)
    for t in range(n):
        s=sum(spec[k]*math.cos(2*math.pi*k*t/n) for k in range(n))
        at=(t+half)%n; ang=2*math.pi*at/n
        taps[at]=s/n*(0.42-0.5*math.cos(ang)+0.08*math.cos(2*ang))
    t=np.arange(n)
    g=lambda hz: abs(np.sum(taps*np.exp(-2j*math.pi*hz*t/48000)))**2
    return np.array([g(h) for h in p.HZ])/g(1000.0)*10**(target(points,1000.0)/10)
if __name__ == "__main__":
    tx = fir_power(p.READING)
    for s in (5, 20, 35):
        q = p.quality(s, tx, p.ONE, p.noise_shape("fm"), None)
        b, low = p.learned(q)
        print(f"tx-reading as the sim's filter, level {s}: learned {p.BAND_TOP[b]:.0f} | by the rules {p.fmt_today(p.today(q))} | 2k band only {p.best_rate(q,0,p.top_index(2000))} 3k band only {p.best_rate(q,0,p.top_index(3000))} | coarse {p.fmt_fit(p.fit(q, p.LOWS, p.HIGHS))} | exact {p.fmt_fit(p.fit_exact(q))}")
