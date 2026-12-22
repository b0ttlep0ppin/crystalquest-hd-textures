"""Give clashing textures in zone files a unique name of the same length, so no earlier-loaded file replaces them.

EQ matches textures by name without the .bmp/.dds ending and keeps the first one loaded: startup files, then the
zone's _obj files, then the zone itself. Example: bothunder_chr's rock2.dds replaced the Warrens' rock2.bmp walls.
usage: fix_names.py <EQ folder> <todo.json: [[file, texture, ...], ...]> <names_in_use.json> <out folder>"""
import sys, os, struct, json, collections; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U
from concurrent.futures import ThreadPoolExecutor
base = lambda n: os.path.splitext(n)[0]; TAB = []
for i in range(256):
    c = i << 24
    for _ in range(8): c = ((c << 1) ^ 0x04C11DB7) & 0xffffffff if c & 0x80000000 else (c << 1) & 0xffffffff
    TAB.append(c)
def crc(n):
    c = 0
    for x in n.encode('latin1') + b'\0': c = ((c << 8) & 0xffffffff) ^ TAB[((c >> 24) ^ x) & 255]
    return c
def refs(d):
    """yield (offset of encoded text, decoded text) for every texture name in a wld"""
    nf, hs = struct.unpack_from('<I', d, 8)[0], struct.unpack_from('<I', d, 20)[0]; p = 28 + hs
    for _ in range(nf):
        size, t = struct.unpack_from('<II', d, p); q, end = p + 12, p + 8 + size; p = end
        if t != 3: continue
        n = struct.unpack_from('<I', d, q)[0]; o = q + 4
        for _ in range(max(1, n)):
            if o + 2 > end: break
            l = struct.unpack_from('<H', d, o)[0]; yield o + 2, bytes(x ^ U.KEY[j & 7] for j, x in enumerate(d[o + 2:o + 2 + l])); o += 2 + l
def fix(src, dst, ren):
    a = U.Archive(src); hits = collections.Counter(); names = dict(a.names); wl = {}
    for k in [k for k in a.names if k.endswith('.wld')]:
        d = bytearray(a.get(k))
        for o, t in list(refs(d)):
            s = t.split(b'\0')[0].decode('latin1').lower()
            if base(s) in ren:
                new = ren[base(s)].encode('latin1'); d[o:o + len(new)] = bytes(x ^ U.KEY[j & 7] for j, x in enumerate(new)); hits[s] += 1
        if bytes(d) != a.get(k): wl[k] = bytes(d)
    for k, d in wl.items(): a.names[k][3] = U.blocks(d); assert a.names[k][2] == len(d)
    raw = bytearray(U.Archive.unpack(a.dir)); p = 4
    for _ in range(struct.unpack_from('<I', raw)[0]):
        l = struct.unpack_from('<I', raw, p)[0]; n = raw[p + 4:p + 4 + l].rstrip(b'\0').decode('latin1').lower()
        if base(n) in ren and not n.endswith('.wld'):
            nn = ren[base(n)] + n[len(base(n)):]; raw[p + 4:p + 4 + len(nn)] = nn.encode('latin1'); a.names[n][0] = crc(nn)
        p += 4 + l
    a.dir[3] = U.blocks(bytes(raw)); assert a.dir[2] == len(raw)
    d = a.dir; at = a.items.index(d); rest = sorted((e for e in a.items if e is not d), key=lambda e: e[0]); hi = sum(e[0] < d[0] for e in rest)
    a.items = rest[:hi] + [d] + rest[hi:]; a.write(dst); return hits
def check(src, dst, ren):
    a, b = U.Archive(src), U.Archive(dst); back = {v: k for k, v in ren.items()}; bad = []
    m = {n: (back[base(n)] + n[len(base(n)):] if base(n) in back else n) for n in b.names}
    if sorted(m.values()) != sorted(a.names): bad.append('names')
    for n, o in m.items():
        x, y = a.get(o), b.get(n)
        if n.endswith('.wld'):
            X, Y = [t for _, t in refs(x)], [t for _, t in refs(y)]; z = bytearray(y)
            for (q, t), (_, u) in zip(refs(x), refs(y)): z[q:q + len(t)] = x[q:q + len(t)]
            if bytes(z) != x: bad.append(n + ' differs outside texture names')
            for t, u in zip(X, Y):
                s, w = [v.split(b'\0')[0].decode('latin1').lower() for v in (t, u)]
                if w != (ren[base(s)] + s[len(base(s)):] if base(s) in ren else s): bad.append((s, w))
        elif x != y: bad.append(n + ' picture changed')
        if crc(n) != b.names[n][0]: bad.append(n + ' checksum')
    k = [e[0] for e in b.items if e is not b.dir]
    if k != sorted(k): bad.append('order')
    return bad
if __name__ == '__main__':
    G, todo, used, O = sys.argv[1], json.load(open(sys.argv[2])), set(json.load(open(sys.argv[3]))), sys.argv[4]; os.makedirs(O, exist_ok=True); R = collections.defaultdict(dict)
    for f, n, *_ in todo:
        k = base(n); new = next(c + k[1:] for c in 'qxzjy0123456789' if c + k[1:] not in used); used.add(new); R[f][k] = new
    def one(f): h = fix(G + '/' + f, O + '/' + f, R[f]); return f, h, check(G + '/' + f, O + '/' + f, R[f])
    with ThreadPoolExecutor(6) as p:
        for f, h, bad in p.map(one, R): print(f, R[f], 'references', sum(h.values()), 'PROBLEMS' if bad else 'ok', bad or '')
