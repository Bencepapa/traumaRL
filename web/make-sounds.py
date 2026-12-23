#!/usr/bin/env python3
"""Synthesizes the TraumaRL web sound effects (TraumaRL has none of its own) into
<out>/sound/*.wav: short, made here, no third-party assets. Each effect is a mix of
filtered noise (the crack, the blast) and falling tones (the body).
Names are the ones the game sends (RvipInput.Sound).   python3 web/make-sounds.py web/dist"""
import math, os, random, struct, sys, wave

RATE = 22050
out = os.path.join(sys.argv[1] if len(sys.argv) > 1 else '.', 'sound')
os.makedirs(out, exist_ok=True)
rnd = random.Random(4)


def noise(dur, start, end, decay, low=0.0):
    """White noise through a low-pass that closes from start to end Hz; low: cut below this many Hz."""
    n, y1, y2, bass, res = int(RATE * dur), 0.0, 0.0, 0.0, []
    for i in range(n):
        t = i / n
        k = 1 - math.exp(-2 * math.pi * start * (end / start) ** t / RATE)
        y1 += k * (rnd.uniform(-1, 1) - y1)
        y2 += k * (y1 - y2)
        bass += (1 - math.exp(-2 * math.pi * low / RATE)) * (y2 - bass) if low else 0
        res.append((y2 - bass) * math.exp(-decay * i / RATE))
    return res


def tone(start, end, dur, decay, kind='sine', curve=1.0, vibrato=0.0):
    n, ph, res = int(RATE * dur), 0.0, []
    for i in range(n):
        t = i / n
        f = start * (end / start) ** (t ** curve) * (1 + vibrato * math.sin(2 * math.pi * 28 * i / RATE))
        ph += f / RATE
        s = math.sin(2 * math.pi * ph)
        if kind == 'square': s = 0.6 * math.tanh(4 * s)
        if kind == 'saw': s = 0.8 * (2 * (ph % 1) - 1)
        res.append(s * math.exp(-decay * i / RATE))
    return res


def mix(*parts):
    """parts: (volume, delay in seconds, samples)"""
    n = max(int(d * RATE) + len(s) for _, d, s in parts)
    res = [0.0] * n
    for v, d, s in parts:
        at = int(d * RATE)
        for i, x in enumerate(s): res[at + i] += v * x
    return res


def write(name, samples, peak=0.8):
    top = max(abs(s) for s in samples) or 1
    n, fade = len(samples), int(RATE * 0.008)
    data = []
    for i, s in enumerate(samples):
        edge = min(1.0, (i + 1) / (RATE * 0.001), (n - i) / fade)
        data.append(int(math.tanh(1.5 * s / top) / math.tanh(1.5) * peak * edge * 32000))
    with wave.open(os.path.join(out, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE)
        w.writeframes(struct.pack('<%dh' % n, *data))


# weapons
write('fire', mix((1, 0, noise(0.22, 9000, 500, 26)), (0.8, 0, tone(320, 60, 0.14, 24))))
write('rifle', mix(*[(1 - 0.12 * k, 0.065 * k, mix((1, 0, noise(0.13, 8000, 900, 38)), (0.6, 0, tone(260, 80, 0.09, 34)))) for k in range(3)]))
write('shotgun', mix((1, 0, noise(0.42, 7000, 220, 12)), (1, 0, tone(170, 38, 0.26, 13)), (0.18, 0.27, noise(0.05, 6000, 3000, 60, 900)), (0.2, 0.35, noise(0.05, 7000, 3500, 60, 900))))
write('laser', mix((1, 0, tone(2100, 240, 0.24, 11, 'saw', 0.6)), (0.5, 0, tone(1060, 120, 0.24, 11, 'square', 0.6)), (0.25, 0, noise(0.08, 9000, 4000, 40, 1500))))
write('enemyfire', mix((0.8, 0, tone(1300, 330, 0.13, 20, 'square', 0.7)), (0.6, 0, noise(0.12, 5000, 900, 32))))
write('throw', noise(0.2, 700, 2600, 9, 300))
# what they do
write('hit', mix((1, 0, noise(0.11, 4200, 500, 38)), (0.7, 0, tone(210, 80, 0.1, 26)), (0.25, 0, tone(1750, 1500, 0.09, 45))))
write('miss', mix((1, 0, noise(0.09, 8000, 3000, 45, 1500)), (0.35, 0.01, tone(3100, 1700, 0.16, 20))), 0.6)
write('hurt', mix((1, 0, tone(190, 62, 0.24, 13, 'square')), (0.8, 0, noise(0.16, 2200, 250, 20))))
write('kill', mix((0.9, 0, noise(0.42, 5000, 160, 10)), (0.8, 0, tone(420, 42, 0.36, 9, 'saw', 0.7)), (0.3, 0.05, tone(1500, 260, 0.2, 14, 'square', 1, 0.12))))
write('explosion', mix((1, 0, noise(1.0, 3600, 70, 4.5)), (1, 0, tone(110, 26, 0.7, 5)), (0.5, 0.01, noise(0.08, 9000, 2000, 40))))
write('emp', mix((0.7, 0, tone(90, 1500, 0.16, 2, 'saw')), (0.7, 0.15, tone(1500, 70, 0.5, 6, 'square', 0.6, 0.18)), (0.4, 0.15, noise(0.4, 7000, 700, 8, 600))))
# the station
write('alarm', mix(*[(1, 0.17 * k, tone([820, 610][k % 2], [820, 610][k % 2], 0.16, 3, 'square')) for k in range(4)]), 0.6)
write('pickup', mix((0.8, 0, tone(740, 740, 0.09, 20)), (1, 0.06, tone(1110, 1110, 0.18, 16)), (0.2, 0.06, tone(2220, 2220, 0.14, 24))), 0.6)
write('elevator', mix((1, 0, tone(70, 125, 0.9, 1.6, 'saw', 1, 0.02)), (0.35, 0, noise(0.9, 500, 900, 2)), (0.45, 0.72, tone(880, 880, 0.45, 8)), (0.3, 0.72, tone(1320, 1320, 0.45, 9))), 0.6)
write('death', mix((1, 0, tone(300, 48, 1.3, 2.2, 'saw', 0.7, 0.03)), (0.7, 0, noise(0.9, 2500, 90, 4)), (0.6, 0.35, tone(95, 32, 0.9, 3))))
write('win', mix(*[(0.8, 0.12 * k, tone(f, f, 0.5 + 0.2 * (k == 3), 6)) for k, f in enumerate([523, 659, 784, 1047])]), 0.6)
