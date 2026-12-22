"""AI-upscale every texture in the open zones' files.

stages: scan | prep | finish | pack
Reads the client's own files; nothing here contains EverQuest art."""
import sys, os, re, json, struct, zlib, hashlib, collections, ctypes, multiprocessing as mp
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.dirname(HERE))
import numpy as np
KEY = bytes([0x95, 0x3A, 0xC5, 0x2A, 0x95, 0x7A, 0x95, 0x6A]); NAMES = 0x61580AC9; PAD = 16; MASKED = {0x13, 0x553, 0x53}
_k = ctypes.CDLL(os.path.join(HERE, 'texkit.dll')); _p = lambda a: a.ctypes.data_as(ctypes.c_void_p)

# ---- archives
class Archive:
    def __init__(s, path):
        d = open(path, 'rb').read(); off, magic, s.ver = struct.unpack_from('<I4sI', d); assert magic == b'PFS '
        n = struct.unpack_from('<I', d, off)[0]; s.tail = d[off + 4 + 12 * n:]; s.items = []
        for i in range(n):
            crc, o, size = struct.unpack_from('<III', d, off + 4 + 12 * i); p, got = o, 0
            while got < size: c, u = struct.unpack_from('<II', d, p); p += 8 + c; got += u
            s.items.append([crc, o, size, d[o:p]])
        s.dir = next((e for e in s.items if e[0] == NAMES), None) or max(s.items, key=lambda e: e[1])
        raw = s.unpack(s.dir); names = []; p = 4
        for _ in range(struct.unpack_from('<I', raw)[0]): l = struct.unpack_from('<I', raw, p)[0]; names.append(raw[p + 4:p + 4 + l].rstrip(b'\0').decode('latin1').lower()); p += 4 + l
        s.order = sorted((e for e in s.items if e is not s.dir), key=lambda e: e[1]); assert len(names) == len(s.order); s.names = dict(zip(names, s.order))
    @staticmethod
    def unpack(e):
        out = []; p = 0; b = e[3]
        while p < len(b): c, u = struct.unpack_from('<II', b, p); out.append(zlib.decompress(b[p + 8:p + 8 + c])); p += 8 + c
        return b''.join(out)
    def get(s, n): return s.unpack(s.names[n])
    def write(s, path):
        body = [struct.pack('<I4sI', 0, b'PFS ', s.ver)]; at = 12
        for e in s.order + [s.dir]: e[1] = at; body.append(e[3]); at += len(e[3])
        body[0] = struct.pack('<I4sI', at, b'PFS ', s.ver); body.append(struct.pack('<I', len(s.items)))
        body += [struct.pack('<III', *e[:3]) for e in s.items]; open(path, 'wb').write(b''.join(body) + s.tail)
def blocks(raw):
    r = []
    for i in range(0, len(raw), 8192): c = zlib.compress(raw[i:i + 8192], 6); r.append(struct.pack('<II', len(c), len(raw[i:i + 8192])) + c)
    return b''.join(r)

def materials(a):
    """texture file name -> set of material types that use it"""
    r = {}
    for k in a.names:
        if not k.endswith('.wld'): continue
        d = a.get(k); nf, hs = struct.unpack_from('<I', d, 8)[0], struct.unpack_from('<I', d, 20)[0]; p = 28 + hs; fr = []
        for _ in range(nf): size, t = struct.unpack_from('<II', d, p); fr.append((t, d[p + 12:p + 8 + size])); p += 8 + size
        for t, b in fr:
            if t != 0x30: continue
            try:
                b5 = fr[struct.unpack_from('<I', b, 20)[0] - 1]; b4 = fr[struct.unpack_from('<I', b5[1])[0] - 1]
                if b5[0] != 5 or b4[0] != 4: continue
                fl, c = struct.unpack_from('<II', b4[1]); q = 8 + (4 if fl & 4 else 0) + (4 if fl & 8 else 0)
                for i in range(c):
                    b3 = fr[struct.unpack_from('<I', b4[1], q + 4 * i)[0] - 1][1]; l = struct.unpack_from('<H', b3, 4)[0]
                    n = bytes(x ^ KEY[j & 7] for j, x in enumerate(b3[6:6 + l])).split(b'\0')[0].decode('latin1').lower(); r.setdefault(n, set()).add(struct.unpack_from('<I', b, 4)[0] & 0xffff)
            except (struct.error, IndexError): pass
    return r

# ---- pictures (rows stay in file order throughout)
def decode(b, masked):
    """-> RGBA array, source kind"""
    if b[:4] == b'DDS ':
        h, w = struct.unpack_from('<II', b, 12); cc = b[84:88] if b[80] & 4 else b''
        if cc not in (b'DXT1', b'DXT5'): return None, 'other'
        o = np.zeros((h, w, 4), np.uint8); buf = np.frombuffer(b, np.uint8, offset=128).copy(); _k.dxt_decode(_p(buf), w, h, int(cc == b'DXT5'), _p(o)); return o, cc.decode()
    if b[:2] == b'BM' and struct.unpack_from('<H', b, 28)[0] == 8 and struct.unpack_from('<I', b, 30)[0] == 0:
        off = struct.unpack_from('<I', b, 10)[0]; w, h = struct.unpack_from('<ii', b, 18); q = 14 + struct.unpack_from('<I', b, 14)[0]; st = (w + 3) & ~3
        e = np.frombuffer(b, np.uint8, min(1024, off - q) // 4 * 4, q).reshape(-1, 4); pal = np.zeros((256, 3), np.uint8); pal[:len(e)] = e[:, 2::-1]
        ix = np.frombuffer(b, np.uint8, st * abs(h), off).reshape(abs(h), st)[:, :w]
        if h < 0: ix = ix[::-1]
        o = np.dstack([pal[ix], np.where((ix == 0) & masked, 0, 255).astype(np.uint8)]); return o, 'BMP8'
    return None, 'other'
def png_write(path, a):
    h, w, _ = a.shape; raw = np.concatenate([np.zeros((h, 1), np.uint8), a.reshape(h, -1)], 1).tobytes(); ch = lambda t, d: struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d))
    open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + ch(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + ch(b'IDAT', zlib.compress(raw, 1)) + ch(b'IEND', b''))
def png_read(path):
    d = open(path, 'rb').read(); p = 8; z = []
    while p < len(d):
        n, t = struct.unpack_from('>I4s', d, p)
        if t == b'IHDR': w, h, bit, ct = struct.unpack_from('>IIBB', d, p + 8); assert bit == 8
        if t == b'IDAT': z.append(d[p + 8:p + 8 + n])
        p += 12 + n
    c = {2: 3, 6: 4}[ct]; raw = np.frombuffer(zlib.decompress(b''.join(z)), np.uint8).copy(); o = np.zeros((h, w, c), np.uint8); _k.unfilter(_p(raw), h, w * c, c, _p(o)); return o[:, :, :3]
_M = {}
def grow(n, s):
    """wrapping bicubic resize matrix, n -> n*s"""
    if (n, s) not in _M:
        m = np.zeros((n * s, n), np.float32); f = lambda t: ((1.5 * t - 2.5) * t * t + 1) if t < 1 else (((-.5 * t + 2.5) * t - 4) * t + 2) if t < 2 else 0
        for i in range(n * s):
            c = (i + .5) / s - .5; b = int(np.floor(c))
            for j in range(b - 1, b + 3): m[i, j % n] += f(abs(c - j))
        _M[n, s] = m
    return _M[n, s]
def upsize(a, s): return np.einsum('ij,jkc->ikc', grow(a.shape[0], s), np.einsum('ij,kjc->kic', grow(a.shape[1], s), a.astype(np.float32), optimize=True), optimize=True)
def shrink(a, s): h, w, c = a.shape; return a.reshape(h // s, s, w // s, s, c).mean((1, 3))
def blur(a):
    for ax in (0, 1): a = sum(k * np.roll(a, i, ax) for i, k in zip(range(-2, 3), (.0625, .25, .375, .25, .0625)))
    return a
def bleed(o):
    """spread the picture's colors under its see-through parts so no key color leaks into edges"""
    a = o[:, :, 3] >= 128
    if a.all() or not a.any(): return o[:, :, :3]
    c = o[:, :, :3].astype(np.float32); c[~a] = 0; k = a.astype(np.float32)
    for _ in range(24):
        n = sum(np.roll(k, s, x) for x in (0, 1) for s in (1, -1)); t = sum(np.roll(c * k[..., None], s, x) for x in (0, 1) for s in (1, -1)); new = (k == 0) & (n > 0)
        if not new.any(): break
        c[new] = t[new] / n[new][:, None]; k[new] = 1
    c[k == 0] = c[a].mean(0); return c.astype(np.uint8)
def dds(rgba, mode):
    h, w, _ = rgba.shape; lv = []; a = rgba.astype(np.float32); cover = (a[:, :, 3] >= 128).mean(); H, W = h, w
    while True:
        u = np.clip(a + .5, 0, 255).astype(np.uint8)
        if mode == 1 and lv and 0 < cover < 1:                 # keep leaves as full at a distance as up close
            t = np.quantile(a[:, :, 3], 1 - cover); u[:, :, 3] = np.where(a[:, :, 3] >= max(t, 1), 255, 0)
        u = np.ascontiguousarray(u); buf = np.zeros(((W + 3) // 4) * ((H + 3) // 4) * (16 if mode == 5 else 8), np.uint8); _k.dxt_encode(_p(u), W, H, mode, _p(buf)); lv.append(buf.tobytes())
        if W == 1 and H == 1: break
        if H > 1: a = (a[0:H // 2 * 2:2] + a[1:H // 2 * 2:2]) / 2; H = H // 2
        if W > 1: a = (a[:, 0:W // 2 * 2:2] + a[:, 1:W // 2 * 2:2]) / 2; W = W // 2
    head = struct.pack('<4s7I44x', b'DDS ', 124, 0xA1007, h, w, len(lv[0]), 0, len(lv)) + struct.pack('<II4s5I', 32, 4, b'DXT5' if mode == 5 else b'DXT1', 0, 0, 0, 0, 0) + struct.pack('<5I', 0x401008, 0, 0, 0, 0)
    assert len(head) == 128; return head + b''.join(lv)
def combine(o, big, s):
    """AI result + the original's true colors and a little of its own grain"""
    src = bleed(o).astype(np.float32); big = big.astype(np.float32)
    if s == 2: big = shrink(big, 2)
    diff = src - shrink(big, s); low = blur(diff); return np.clip(big + upsize(low, s) + .35 * upsize(diff - low, s), 0, 255)
def finish(o, big, s, kind, masked):
    rgb = combine(o, big, s); see = o[:, :, 3].min() < 255
    if kind == 'DXT5': mode = 5; al = np.clip(upsize(o[:, :, 3:], s), 0, 255)
    elif see and masked: mode = 1; al = np.where(upsize(o[:, :, 3:], s) >= 127.5, 255, 0)
    else: mode = 0; al = np.full(rgb.shape[:2] + (1,), 255)
    return dds(np.concatenate([rgb, al.astype(np.float32)], 2), mode)

# ---- stages
def zone_files(G, zones):
    rx = re.compile(r'^(%s)(_.*)?\.s3d$' % '|'.join(map(re.escape, zones))); return sorted(f for f in os.listdir(G) if rx.match(f.lower()))
def scan_one(path):
    a = Archive(path); m = materials(a); r = []
    for n in a.names:
        if n.endswith(('.bmp', '.dds')): b = a.get(n); r.append((n, hashlib.md5(b).hexdigest(), sorted(m.get(n, ())), b[:128]))
    return os.path.basename(path), r
def size_of(h): return struct.unpack_from('<II', h, 12)[::-1] if h[:4] == b'DDS ' else (struct.unpack_from('<i', h, 18)[0], abs(struct.unpack_from('<i', h, 22)[0]))
def scan(pool, paths):
    uses, tex = {}, {}
    for (f, r), p in zip(pool.imap(scan_one, paths), paths):
        uses[f] = {}
        for n, h, m, head in r:
            uses[f][n] = h; t = tex.setdefault(h, dict(w=size_of(head)[0], h=size_of(head)[1], mats=[], at=[p, n], names=[])); t['mats'] = sorted(set(t['mats']) | set(m)); t['names'] = sorted(set(t['names']) | {n})[:4]
    for t in tex.values():
        big = max(t['w'], t['h']); t['scale'] = 0 if min(t['w'], t['h']) < 16 or big <= 16 or big > 512 else 2 if big > 256 else 4; t['masked'] = bool(MASKED & set(t['mats'])) or not t['mats']
    return dict(uses=uses, tex=tex)
def prep_one(a):
    path, items, work = a; ar = Archive(path); r = {}
    for h, n, masked in items:
        o, kind = decode(ar.get(n), masked)
        if o is None: r[h] = 'other'; continue
        r[h] = kind; np.save('%s/src/%s.npy' % (work, h), o); png_write('%s/in/%s.png' % (work, h), np.pad(bleed(o), ((PAD, PAD), (PAD, PAD), (0, 0)), 'wrap'))
    return r
def finish_one(a):
    h, t, work = a; o = np.load('%s/src/%s.npy' % (work, h)); big = png_read('%s/out/%s.png' % (work, h)); q = PAD * 4
    assert big.shape == ((t['h'] + 2 * PAD) * 4, (t['w'] + 2 * PAD) * 4, 3), (h, big.shape)
    open('%s/dds/%s.dds' % (work, h), 'wb').write(finish(o, big[q:-q, q:-q], t['scale'], t['kind'], t['masked'])); return h
def pack_one(a):
    src, dst, use, work = a; ar = Archive(src); n = 0; done = {}
    for name, h in use.items():
        p = '%s/dds/%s.dds' % (work, h)
        if os.path.exists(p): raw = open(p, 'rb').read(); done.setdefault(h, blocks(raw)); e = ar.names[name]; e[2] = len(raw); e[3] = done[h]; n += 1
    ar.write(dst); return os.path.basename(dst), n, len(use), os.path.getsize(dst)
def main():
    stage, work = sys.argv[1:3]; [os.makedirs(work + '/' + d, exist_ok=True) for d in ('src', 'in', 'out', 'dds', 'pack')]; J = work + '/manifest.json'
    with mp.Pool(12) as pool:
        if stage == 'scan':
            G, zones, alt = sys.argv[3], [l.strip() for l in open(sys.argv[4]) if l.strip()], sys.argv[5]      # alt = folder with untouched Warrens files
            paths = [(alt if f.lower().startswith('warrens') else G) + '/' + f for f in zone_files(G, zones)]; m = scan(pool, paths); m['paths'] = {os.path.basename(p): p for p in paths}; json.dump(m, open(J, 'w'))
            print(len(paths), 'files', len(m['tex']), 'different textures', collections.Counter(t['scale'] for t in m['tex'].values()))
        m = json.load(open(J)); T = m['tex']
        if stage == 'prep':
            g = collections.defaultdict(list); [g[t['at'][0]].append((h, t['at'][1], t['masked'])) for h, t in T.items() if t['scale']]
            for r in pool.imap_unordered(prep_one, [(p, i, work) for p, i in g.items()]):
                for h, k in r.items(): T[h]['kind'] = k
            for t in T.values():
                if t.get('kind') == 'other': t['scale'] = 0
            json.dump(m, open(J, 'w')); print(collections.Counter(t.get('kind', 'kept as is') for t in T.values()))
        if stage == 'finish':
            todo = [(h, t, work) for h, t in T.items() if t['scale'] and not os.path.exists('%s/dds/%s.dds' % (work, h)) and os.path.exists('%s/out/%s.png' % (work, h))]
            print('finished', sum(1 for _ in pool.imap_unordered(finish_one, todo, 8)), 'of', sum(1 for t in T.values() if t['scale']))
        if stage == 'pack':
            r = pool.starmap(lambda *a: a, []) if 0 else list(pool.imap_unordered(pack_one, [(m['paths'][f], work + '/pack/' + f, u, work) for f, u in m['uses'].items()]))
            print('packed', len(r), 'files,', sum(x[1] for x in r), 'of', sum(x[2] for x in r), 'textures replaced,', sum(x[3] for x in r) >> 20, 'MB'); print('largest', [(x[0], x[3] >> 20) for x in sorted(r, key=lambda x: -x[3])[:6]])
if __name__ == '__main__': main()
