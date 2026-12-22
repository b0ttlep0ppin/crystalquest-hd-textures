"""Same close-up grain as ground_detail.py, for stretched surfaces outside the Karanas.
usage: stretch_detail.py build <upscale work folder> <EQ folder> <out> | pack <EQ folder> <out> <new files folder> [stretch lists folder]"""
import sys, os, re, json, struct; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U, ground_detail as R, numpy as np
F = 'frontiermtns.s3d'
GROUPS = [(F, r'(frnmtrock|overgrass|rkmt|frdrg|frlrg|tr2_)', dict(grass=('overgrass01a.bmp', F), rock=('frnmtrockd.bmp', F), stone=('frnmtrockb.bmp', F), moss=('rkmt01a.bmp', F)), dict(grass=.75, rock=.7, stone=.7, moss=.7)),
          ('trakanon.s3d', r'ejcliff1\.', dict(cliff=('frnmtrockd.bmp', F)), dict(cliff=.8)),
          ('emeraldjungle.s3d', r'ejcliff1\.', dict(cliff=('ejcliff1.bmp', 'emeraldjungle.s3d')), dict(cliff=.5)),
          ('skyfire.s3d', r'lava00\d\.', dict(lava=('lava001.bmp', 'skyfire.s3d')), dict(lava=.8))]
_D = {}; _M = {}
def build(a):
    g, n, h, W, out = a; m = _M.setdefault(W, None) or _M.__setitem__(W, json.load(open(W + '/manifest.json'))) or _M[W]
    base = R.load(m, W, h)[1]; N = base.shape[0] * 2
    if (g, N) not in _D: _D.clear(); _D[g, N] = R.Detail(m, W, N, GROUPS[g][2], GROUPS[g][3])
    o, w = _D[g, N].apply(base); raw = U.dds(np.concatenate([o, np.full(o.shape[:2] + (1,), 255, np.float32)], 2), 0); open('%s/%s_%d.dds' % (out, h, N), 'wb').write(raw)
    return g, n, h, N, o.shape[1], {k: round(float(w[:, :, i].mean()), 2) for i, k in enumerate(GROUPS[g][2])}
if __name__ == '__main__':
    if sys.argv[1] == 'build':
        import multiprocessing as mp
        W, G, out = sys.argv[2:5]; os.makedirs(out, exist_ok=True); m = json.load(open(W + '/manifest.json')); J = []; odd = []
        for g, (f, rx, _, _) in enumerate(GROUPS):
            live = U.Archive(G + '/' + f).names
            for n, h in m['uses'][f].items():
                if not re.match(rx, n): continue
                t = m['tex'][h]; ok = n in live and t['scale'] == 4 and t.get('kind') == 'DXT1' and max(t['w'], t['h']) == 256 and np.load('%s/src/%s.npy' % (W, h))[:, :, 3].min() == 255
                J.append((g, n, h, W, out)) if ok else odd.append((f, n, t['w'], t['h'], t.get('kind'), t['scale']))
        print(len(J), 'pictures; skipped', odd, flush=True)
        with mp.Pool(5) as p: r = p.map(build, J, chunksize=max(1, len(J) // 10))
        use = {}; [use.setdefault(GROUPS[g][0], {}).__setitem__(n, [h, N, w]) for g, n, h, N, w, _ in r]; use['skyfire_obj.s3d'] = dict(use['skyfire.s3d'])      # it loads first and holds the same lava, so both need the new one
        json.dump(use, open(out + '/use.json', 'w')); print({f: len(u) for f, u in use.items()}); print([(n, k) for g, n, _, _, _, k in r if g or n[-5] == 'd'])
    else:
        G, out, dst = sys.argv[2:5]; os.makedirs(dst, exist_ok=True); use = json.load(open(out + '/use.json'))
        if len(sys.argv) > 5:                                       # folder of measure_stretch lists: keep only what is really stretched
            for f in [f for f in use if os.path.exists(sys.argv[5] + '/' + f[:-4] + '.txt')]:
                d = {l.split()[1]: float(l.split()[4]) for l in open(sys.argv[5] + '/' + f[:-4] + '.txt')}; use[f] = {n: v for n, v in use[f].items() if d.get(n, 9) < 1.9 or n.startswith('lava')}
        for f, r in use.items():
            a = U.Archive(G + '/' + f)
            for n, (h, N, w) in r.items():
                raw = open('%s/%s_%d.dds' % (out, h, N), 'rb').read(); size = 128 + sum(max(1, (N >> i) // 4) * max(1, (w >> i) // 4) * 8 for i in range(12)); assert len(raw) == size, (n, len(raw), size); e = a.names[n]; e[2] = len(raw); e[3] = U.blocks(raw)
            a.write(dst + '/' + f); x, y = U.Archive(G + '/' + f), U.Archive(dst + '/' + f); bad = [] if list(x.names) == list(y.names) else ['file list']
            for n in x.names:
                p, q = x.get(n), y.get(n)
                if n in r:
                    c, d = [np.asarray(U.decode(b, False)[0])[:, :, :3].astype(float).mean((0, 1)) for b in (p, q)]
                    if struct.unpack_from('<II', q, 12) != (r[n][1], r[n][2]) or abs(c - d).max() > 8: bad.append((n, c.round().tolist(), d.round().tolist()))
                elif p != q: bad.append(n + ' changed')
            print(f, len(r), 'pictures replaced, other', len(x.names) - len(r), 'untouched,', os.path.getsize(G + '/' + f) >> 20, '->', os.path.getsize(dst + '/' + f) >> 20, 'MB', bad or 'ok', flush=True)
