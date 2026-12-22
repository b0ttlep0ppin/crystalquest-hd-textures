"""Rebuild chosen textures with even_detail, repack the zone files that use them, and check the result.

usage: even_apply.py <work folder> <folder with the original zone files> <texture name> ..."""
import sys, os, json; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U, even_detail as E, verify_pack as V, numpy as np
from concurrent.futures import ThreadPoolExecutor
W, B, names = sys.argv[1], sys.argv[2], set(sys.argv[3:]); m = json.load(open(W + '/manifest.json')); T = m['tex']
pick = {u[n] for f, u in m['uses'].items() if f.startswith('guk') for n in u if n in names}
def one(h):
    t = T[h]; q = U.PAD * 4; o = np.load(W + '/src/%s.npy' % h); assert t['scale'] and t['kind'] != 'DXT5' and o[:, :, 3].min() == 255, t; c = U.combine(o, U.png_read(W + '/out/%s.png' % h)[q:-q, q:-q], t['scale']); e = E.even(c)
    open(W + '/dds/%s.dds' % h, 'wb').write(U.dds(np.concatenate([e, np.full(e.shape[:2] + (1,), 255.)], 2).astype(np.float32), 0)); return t['names'][0], round(E.unevenness(c), 1), round(E.unevenness(e), 1)
with ThreadPoolExecutor(6) as p: print(list(p.map(one, pick)))
for f in [f for f, u in m['uses'].items() if pick & set(u.values())]:
    print(U.pack_one((B + '/' + f, W + '/pack/' + f, m['uses'][f], W))); g, bad, c = V.check((B + '/' + f, W + '/pack/' + f, m['uses'][f], {h: T[h] for h in set(m['uses'][f].values())})); print('  check', g, dict(c), 'problems', bad)
