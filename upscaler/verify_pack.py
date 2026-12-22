"""Check every rebuilt zone file against its original. usage: verify_pack.py <work folder>"""
import sys, os, json, struct, collections, multiprocessing as mp
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import upscale_zones as U; import numpy as np
def small(rgba): h, w = rgba.shape[:2]; n = 8; return np.array([[rgba[y * h // n:max((y + 1) * h // n, y * h // n + 1), x * w // n:max((x + 1) * w // n, x * w // n + 1)].reshape(-1, 4).mean(0) for x in range(n)] for y in range(n)])
def check(a):
    src, new, use, tex = a; o, n = U.Archive(src), U.Archive(new); bad = []; c = collections.Counter(); f = os.path.basename(src)
    if [e[0] for e in o.items] != [e[0] for e in n.items] or list(o.names) != list(n.names) or o.unpack(o.dir) != n.unpack(n.dir) or o.tail != n.tail: bad.append((f, 'file index differs'))
    for k in o.names:
        x, y = o.get(k), n.get(k); t = tex.get(use.get(k, ''))
        if len(y) != n.names[k][2]: bad.append((f, k, 'size field'))
        if not t or not t['scale']:
            c['kept identical'] += x == y
            if x != y: bad.append((f, k, 'should not change'))
            continue
        h, w = struct.unpack_from('<II', y, 12); mips = struct.unpack_from('<I', y, 28)[0]; five = y[84:88] == b'DXT5'; need = 128 + sum(((max(w >> i, 1) + 3) // 4) * ((max(h >> i, 1) + 3) // 4) * (16 if five else 8) for i in range(mips))
        if (w, h) != (t['w'] * t['scale'], t['h'] * t['scale']) or need != len(y) or mips != max(w, h).bit_length(): bad.append((f, k, 'bad header', w, h, mips)); continue
        p, _ = U.decode(x, t['masked']); q, _ = U.decode(y, t['masked']); s, r = small(p.astype(np.float32)), small(q.astype(np.float32)); see = s[:, :, 3] > 200
        if t['masked'] or t['kind'] == 'DXT5':
            if abs(s[:, :, 3] - r[:, :, 3]).mean() > 12: bad.append((f, k, 'cutout changed', round(float(abs(s[:, :, 3] - r[:, :, 3]).mean()))))
        if see.any() and abs(s[see][:, :3] - r[see][:, :3]).mean() > 8: bad.append((f, k, 'color changed', round(float(abs(s[see][:, :3] - r[see][:, :3]).mean()))))
        c['upscaled'] += 1
    return f, bad, c
if __name__ == '__main__':
    W = sys.argv[1]; m = json.load(open(W + '/manifest.json')); jobs = [(m['paths'][f], W + '/pack/' + f, u, {h: m['tex'][h] for h in set(u.values())}) for f, u in m['uses'].items()]; tot = collections.Counter(); bad = []
    with mp.Pool(12) as p:
        for f, b, c in p.imap_unordered(check, jobs): tot += c; bad += b
    print(len(jobs), 'files', dict(tot), 'problems', len(bad)); [print('  ', *b) for b in bad[:25]]; print(collections.Counter(b[2] if len(b) > 2 else b[1] for b in bad))
