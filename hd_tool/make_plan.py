"""Write data/plan.txt: what the HD tool does to each zone file beyond the plain upscale. Names and checksums only, no EverQuest art.
usage: make_plan.py <original zones> <second (stock) copy> <finished HD files> <work folder> <karana use.json> <stretch use.json> <out>
Zones already in <out> that aren't in this work folder are kept, so one new zone can be added on its own.
lines: plan|number|program version needed  grain|group|file|picture|strength  end|files  file|name  known|md5  pic|old|new  wld|wldname|OLD|NEW  detail|group|name|w|h  even|name"""
import sys, os, json, hashlib, collections, struct, time; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'upscaler'))
import upscale_zones as U, fix_materials as M, fix_names as N, numpy as np
from concurrent.futures import ThreadPoolExecutor
O, B, G, W, K, S, OUT = sys.argv[1:8]; m = json.load(open(W + '/manifest.json')); kar, st = json.load(open(K)), json.load(open(S)); md = lambda p: hashlib.md5(open(p, 'rb').read()).hexdigest()
EVEN = set('gukw1a1 gukw1a2 gukw1b1 gukw1bl gukstone1 gukc1 gukcobble2 gukf1 gukf1a'.split())
PROGRAM = 1                                                         # raise this together with ZoneList.Program when a zone needs a newer program
GRAIN = [('karana', 'eastkarana.s3d', 'pgrass2.bmp', '.85'), ('karana', 'eastkarana.s3d', 'drymud1.bmp', '.85'), ('karana', 'eastkarana.s3d', 'hhdrock.bmp', '.62'), ('karana', 'eastkarana.s3d', 'justdirt.bmp', '.55'),
         ('frontiermtns', 'frontiermtns.s3d', 'overgrass01a.bmp', '.75'), ('frontiermtns', 'frontiermtns.s3d', 'frnmtrockd.bmp', '.7'), ('frontiermtns', 'frontiermtns.s3d', 'frnmtrockb.bmp', '.7'), ('frontiermtns', 'frontiermtns.s3d', 'rkmt01a.bmp', '.7'),
         ('trakanon', 'frontiermtns.s3d', 'frnmtrockd.bmp', '.8'), ('emeraldjungle', 'emeraldjungle.s3d', 'ejcliff1.bmp', '.5'), ('skyfire', 'skyfire.s3d', 'lava001.bmp', '.8')]      # where close-up grain comes from
def names_in(d): st_, F = M.frags(d); return {o: M.name(st_, o) for t, o, p in F if o and t in M.KIND}
def one(f):
    war = f.startswith('warrens'); src = (B if war else O) + '/' + f; a, g = U.Archive(src), U.Archive(G + '/' + f); L = ['file|' + f]; note = []
    known = {md(B + '/' + f)} | (set() if war else {md(O + '/' + f)}); L += ['known|' + h for h in sorted(known)]
    pairs = list(zip(a.names, g.names)); assert len(a.names) == len(g.names); ren = {o: n for o, n in pairs if o != n}; back = {n: o for o, n in pairs}
    L += ['pic|%s|%s' % r for r in ren.items()]; nw = 0
    for k in a.names:
        if not k.endswith('.wld'): continue
        x, y = a.get(k), g.get(k); assert len(x) == len(y)
        if x == y: continue
        p, q = names_in(x), names_in(y); assert p.keys() == q.keys(); d = sorted({(p[o], q[o]) for o in p if p[o] != q[o]}); L += ['wld|%s|%s|%s' % (k, *r) for r in d]; nw += len(d)
        z = bytearray(y)                                           # undo everything we know about: must give the original back
        for o in p:
            if p[o] != q[o]: z[28 + o] = x[28 + o]
        for (i, t), (_, u) in zip(N.refs(x), N.refs(y)): z[i:i + len(t)] = x[i:i + len(t)]
        if bytes(z) != x: note.append(k + ' has other changes')
    for grp, use in (('karana', kar), ('stretch', st)):
        for n, v in use.get(f, {}).items():
            if struct.unpack_from('<I', g.get(n), 12)[0] != v[1]: continue      # listed, but the finished file kept the plain picture
            L.append('detail|%s|%s|%d|%d' % (grp, back[n], v[1] if grp == 'karana' else v[2], v[1]))
    if f.startswith('guk'): L += ['even|' + n for n in a.names if n.rsplit('.', 1)[0] in EVEN]
    return f, L, len(ren), nw, note
fs = sorted(m['uses'])
with ThreadPoolExecutor(8) as p: R = list(p.map(one, fs))
blocks = {}
if os.path.exists(OUT):
    for l in open(OUT).read().split('\n'):
        k, _, v = l.partition('|')
        if k == 'file': cur = blocks.setdefault(v, [])
        if k not in ('plan', 'grain', 'end', ''): cur.append(l)
kept = len(set(blocks) - {r[0] for r in R}); blocks.update({r[0]: r[1] for r in R}); L = [l for f in sorted(blocks) for l in blocks[f]]
L = ['plan|%s|%d' % (time.strftime('%Y%m%d%H%M', time.gmtime()), PROGRAM)] + ['grain|' + '|'.join(g) for g in GRAIN] + L + ['end|%d' % len(blocks)]
open(OUT, 'w', newline='\n').write('\n'.join(L) + '\n'); print(len(R), 'files made,', kept, 'kept; renamed pictures', sum(r[2] for r in R), 'wld names', sum(r[3] for r in R)); print('notes', [(r[0], r[4]) for r in R if r[4]]); c = collections.Counter(l.split('|')[0] for r in R for l in r[1]); print(dict(c), os.path.getsize(OUT))
