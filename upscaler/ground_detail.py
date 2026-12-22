"""Add fine ground detail to textures that a zone stretches very far (the Karanas: one 256 px picture per 300-400 units).
Each picture keeps its own colors and layout; close-up grain of grass, rock, mud or dirt is laid over it, picked by color."""
import sys, os, json; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U, numpy as np
KINDS = {'grass': ('pgrass2.bmp', 'eastkarana.s3d'), 'mud': ('drymud1.bmp', 'eastkarana.s3d'), 'rock': ('hhdrock.bmp', 'eastkarana.s3d'), 'dirt': ('justdirt.bmp', 'eastkarana.s3d')}
AMOUNT = {'grass': .85, 'mud': .85, 'rock': .62, 'dirt': .55}; SKIP = {'w1.bmp', 'wf00s.bmp', 'ele.bmp', 'hhcarv2.bmp', 'hhdcarve.bmp'}; ZONES = ('eastkarana', 'northkarana', 'southkarana', 'qey2hh1')
def gauss(a, sig):
    """blur that wraps around the edges, so tiles stay seamless"""
    h, w = a.shape[:2]; fy = np.fft.fftfreq(h)[:, None]; fx = np.fft.rfftfreq(w)[None]; k = np.exp(-2 * (np.pi * sig) ** 2 * (fy ** 2 + fx ** 2))[:, :, None]
    return np.fft.irfft2(np.fft.rfft2(a, axes=(0, 1)) * k, s=(h, w), axes=(0, 1)).astype(np.float32)
def load(m, W, h):
    """the 1024 px picture as built by the upscaler, before compression"""
    t = m['tex'][h]; s = t['scale']; o = np.load('%s/src/%s.npy' % (W, h)); big = U.png_read('%s/out/%s.png' % (W, h))[:, :, :3]; p = U.PAD * 4; return o, U.combine(o, big[p:-p, p:-p], s)
def fit(a, n): s = a.shape[0]; return a if s == n else U.shrink(a, s // n) if s > n else U.upsize(a, n // s)
class Detail:
    def __init__(s, m, W, N, kinds=None, amount=None):
        s.N = N; s.c = {}; s.d = {}; s.amt = amount or AMOUNT      # N = height of the finished picture
        for k, (n, f) in (kinds or KINDS).items():
            a = load(m, W, m['uses'][f][n])[1]; s.c[k] = a.mean((0, 1)); L = np.log(np.maximum(a, 6)); lay = []
            for rep, turn, amt in ((4, 0, 1.0), (16, 1, .55)):     # how often it repeats per picture, quarter turns, strength
                q = np.rot90(fit(a, max(N // rep, 64)), turn if a.shape[0] == a.shape[1] else 2 * turn); q = np.log(np.maximum(q, 6)); q = q - gauss(q, q.shape[0] / 28); g = q.mean(2, keepdims=True); q = g + .5 * (q - g); lay.append((np.clip(q * amt, -.9, .7), rep))
            s.d[k] = lay
    def apply(s, a, strength=1.0):
        N = s.N; b = gauss(a.astype(np.float32), a.shape[0] / 170); ks = list(s.c); C = np.array([s.c[k] for k in ks]); hue = lambda x: np.concatenate([x / (x.sum(-1, keepdims=True) + 1) * 420, x * .22], -1)
        d = ((hue(b)[:, :, None] - hue(C)) ** 2).sum(-1); w = np.exp(-(d - d.min(-1, keepdims=True)) / 90); w /= w.sum(-1, keepdims=True); w = U.upsize(w, N // a.shape[0]) if N > a.shape[0] else w
        o = np.log(np.maximum(fit(a, N), 1)).astype(np.float32)
        for i, k in enumerate(ks):
            if w[:, :, i].max() < .02: continue
            for q, rep in s.d[k]: o += strength * s.amt[k] * w[:, :, i:i + 1] * np.tile(q, (o.shape[0] // q.shape[0], o.shape[1] // q.shape[1], 1))
        o = np.exp(o); return np.clip(o * (a.mean((0, 1)) / o.mean((0, 1))), 0, 255), w     # same overall color as before

_D = {}
def build(a):
    h, name, N, W, out = a; m = build.m if hasattr(build, 'm') else setattr(build, 'm', json.load(open(W + '/manifest.json'))) or build.m
    if N not in _D: _D.clear(); _D[N] = Detail(m, W, N)
    base = load(m, W, h)[1]; o, w = _D[N].apply(base); raw = U.dds(np.concatenate([o, np.full((N, N, 1), 255, np.float32)], 2), 0); open('%s/%s_%d.dds' % (out, h, N), 'wb').write(raw)
    c = lambda x: U.shrink(x, x.shape[0] // 128).astype(np.uint8); z = lambda x: fit(x[:x.shape[0] // 8, :x.shape[0] // 8], 128).clip(0, 255).astype(np.uint8)
    return h, name, N, len(raw), {k: round(float(w[:, :, i].mean()), 2) for i, k in enumerate(KINDS)}, (c(base), c(o), z(base), z(o))
def plan(m, dens):
    """dens: folder with <zone>.txt lines "zone texture share% ... px/unit" -> {(hash, size)}, {zone file: {name: (hash, size)}}"""
    use = {}
    for z in ZONES:
        u = m['uses'][z + '.s3d']; use[z + '.s3d'] = r = {}
        for l in open('%s/%s.txt' % (dens, z)):
            _, n, share, _, d = l.split(); t = m['tex'].get(u.get(n, ''))
            if not t or n in SKIP or float(d) >= 1.4 or t['scale'] != 4 or t['kind'] != 'DXT1' or t['w'] != 256 or t['h'] != 256: continue
            r[n] = [u[n], 4096 if float(share) >= 3 else 2048]
    return use
if __name__ == '__main__' and sys.argv[1] != 'pack':
    import multiprocessing as mp, collections
    W, dens, out, big = sys.argv[1:5]; os.makedirs(out, exist_ok=True); m = json.load(open(W + '/manifest.json')); use = plan(m, dens)
    if int(big) < 4096: [q.__setitem__(1, int(big)) for r in use.values() for q in r.values()]
    json.dump(use, open(out + '/use.json', 'w')); job = {}; [job.setdefault((q[0], q[1]), n) for r in use.values() for n, q in r.items()]
    job = {k: n for k, n in job.items() if not os.path.exists('%s/%s_%d.dds' % (out, *k))}
    J = sorted(((h, n, N, W, out) for (h, N), n in job.items()), key=lambda j: (j[2], j[1])); print({z: len(r) for z, r in use.items()}, len(J), 'pictures to build', collections.Counter(j[2] for j in J), flush=True)
    with mp.Pool(6) as p: R = p.map(build, J, chunksize=max(1, len(J) // 12))
    if not R: sys.exit()
    R.sort(key=lambda r: r[1]); [print('%-20s %d %s' % (r[1], r[2], {k: v for k, v in r[4].items() if v > .02})) for r in R]
    cells = [np.pad(np.concatenate([np.concatenate(r[5][:2], 1), np.concatenate(r[5][2:], 1)], 0), ((0, 6), (0, 6), (0, 0))) for r in R]; cells += [cells[0] * 0] * (-len(cells) % 7); U.png_write(out + '/sheet.png', np.concatenate([np.concatenate(cells[i:i + 7], 1) for i in range(0, len(cells), 7)], 0))

if __name__ == '__main__' and sys.argv[1] == 'pack':
    import struct
    G, out, dst = sys.argv[2:5]; os.makedirs(dst, exist_ok=True); use = json.load(open(out + '/use.json')); size = sum(max(1, (2048 >> i) // 4) ** 2 * 8 for i in range(12)) + 128
    for f, r in use.items():
        a = U.Archive(G + '/' + f)
        for n, (h, N) in r.items():
            raw = open('%s/%s_%d.dds' % (out, h, N), 'rb').read(); assert N != 2048 or len(raw) == size, (n, len(raw), size); e = a.names[n]; e[2] = len(raw); e[3] = U.blocks(raw)
        a.write(dst + '/' + f); x, y = U.Archive(G + '/' + f), U.Archive(dst + '/' + f); bad = [] if list(x.names) == list(y.names) else ['file list']
        for n in x.names:
            p, q = x.get(n), y.get(n)
            if n in r:
                c, d = [np.asarray(U.decode(b, False)[0])[:, :, :3].astype(float).mean((0, 1)) for b in (p, q)]
                if struct.unpack_from('<II', q, 12) != (r[n][1],) * 2 or abs(c - d).max() > 4: bad.append((n, c.round(), d.round()))
            elif p != q: bad.append(n + ' changed')
        print(f, len(r), 'pictures replaced, other', len(x.names) - len(r), 'files untouched,', os.path.getsize(G + '/' + f) >> 20, '->', os.path.getsize(dst + '/' + f) >> 20, 'MB', bad or 'ok', flush=True)
