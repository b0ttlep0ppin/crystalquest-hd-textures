"""Rename clashing material, sprite and bitmap names inside zone files (first letter only, so nothing moves).
usage: fix_materials.py <EQ folder> <clashes.json> <names in use.json> <out folder>   (after fix_names.py, which renames the picture files)"""
import sys, os, json, struct, collections; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U, numpy as np
KIND = {3: 'bitmap', 4: 'sprite', 0x30: 'material'}
def table(d):
    hs = struct.unpack_from('<I', d, 20)[0]; a = np.frombuffer(bytes(d[28:28 + hs]), np.uint8); return (a ^ np.resize(np.frombuffer(bytes(U.KEY), np.uint8), hs)).tobytes(), 28 + hs
def frags(d):
    st, p = table(d); out = []
    for _ in range(struct.unpack_from('<I', d, 8)[0]):
        size, t = struct.unpack_from('<II', d, p); r = struct.unpack_from('<i', d, p + 8)[0]; out.append((t, -r if r < 0 else 0, p)); p += 8 + size
    return st, out
def name(st, o): return st[o:].split(b'\0', 1)[0].decode('latin1')
def fix(src, dst, want, used):
    """want: {(wld, kind, NAME)}; returns {(wld, kind, old): new}"""
    a = U.Archive(src); done = {}
    for k in sorted({w for w, _, _ in want}):
        d = bytearray(a.get(k)); st, F = frags(d); off = collections.defaultdict(set)
        for t, o, p in F:
            if o: off[o].add(t)
        for t, o, p in F:
            if not o or t not in KIND: continue
            n = name(st, o); key = (k, KIND[t], n.upper())
            if key not in want or o in {v[1] for v in done.values() if v[2] == k}: continue
            assert off[o] == {t}, (n, off[o])                       # nothing else uses this text
            c = next(c for c in 'qxzjy0123456789' if (c + n[1:]).lower() not in used); used.add((c + n[1:]).lower()); c = c.upper() if n[0].isupper() else c
            d[28 + o] = ord(c) ^ U.KEY[o & 7]; done[key] = (c + n[1:], o, k)
        a.names[k][3] = U.blocks(bytes(d)); assert a.names[k][2] == len(d)
    a.write(dst); return done
def check(src, dst, want, done):
    a, b = U.Archive(src), U.Archive(dst); bad = []
    if list(a.names) != list(b.names) or [e[0] for e in a.items] != [e[0] for e in b.items]: bad.append('file list')
    for n in a.names:
        x, y = a.get(n), b.get(n); o = {28 + v[1] for v in done.values() if v[2] == n}
        if len(x) != len(y): bad.append(n + ' size'); continue
        if x != y and set(np.flatnonzero(np.frombuffer(x, np.uint8) != np.frombuffer(y, np.uint8)).tolist()) != o: bad.append(n + ' changed elsewhere')
        if x == y and o: bad.append(n + ' not changed')
        if n.endswith('.wld'):
            st, F = frags(y); left = {(n, KIND[t], name(st, o_).upper()) for t, o_, _ in F if o_ and t in KIND} & want
            if left: bad.append(('still there', left))
    return bad
if __name__ == '__main__':
    G, C, used, O = sys.argv[1], json.load(open(sys.argv[2])), set(json.load(open(sys.argv[3]))), sys.argv[4]; os.makedirs(O, exist_ok=True); R = collections.defaultdict(set)
    for f, k, t, n, o, own in C:
        if t == 'file' or not own: print('left alone (its picture is in the other file):' if not own else 'picture name, use fix_names.py:', f, t, n, '<', o); continue
        R[f].add((k, t, n))
    tot = collections.Counter()
    for f in sorted(R):
        done = fix(G + '/' + f, O + '/' + f, R[f], used); bad = check(G + '/' + f, O + '/' + f, R[f], done); tot.update(k[1] for k in done)
        print(f, ', '.join('%s>%s' % (k[2], v[0]) for k, v in done.items() if k[1] == 'material') or ', '.join('%s>%s' % (k[2], v[0]) for k, v in done.items()), 'PROBLEMS %s' % bad if bad or len(done) != len(R[f]) else 'ok')
    print(len(R), 'files', dict(tot))
