"""List zone/object materials, sprites, bitmaps and texture files that share a name with something loaded earlier
but show a different picture. EQ keeps the first one loaded (startup files, zone _obj, _chr, then the zone).
usage: find_material_clashes.py <EQ folder> <startup_files.txt> <manifest.json> <clashes out.json> <names in use out.json> [folder of rebuilt files to check in place of the live ones]"""
import sys, os, re, json, struct, hashlib, collections; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upscale_zones as U, numpy as np
from concurrent.futures import ProcessPoolExecutor
G, LST, MAN, OUT, USED = sys.argv[1:6]; NEW = sys.argv[6] if len(sys.argv) > 6 else ''; m = json.load(open(MAN)); have = {f.lower(): f for f in os.listdir(G)}; IMG = ('.bmp', '.dds', '.tga')
base = lambda n: os.path.splitext(n)[0].lower(); K8 = np.frombuffer(bytes(U.KEY), np.uint8)
def dec(b): a = np.frombuffer(b, np.uint8); return (a ^ np.resize(K8, len(a))).tobytes() if len(a) else b''
def info(f):
    try: a = U.Archive(NEW + '/' + f if NEW and os.path.exists(NEW + '/' + f) else G + '/' + have[f])
    except Exception: return f, None
    img = {base(n): hashlib.md5(e[3]).hexdigest() for n, e in a.names.items() if n.endswith(IMG)}; rows = []; names = set()
    for k in a.names:
        if not k.endswith('.wld'): continue
        d = a.get(k); nf, hs = struct.unpack_from('<I', d, 8)[0], struct.unpack_from('<I', d, 20)[0]; st = dec(d[28:28 + hs]); p = 28 + hs; F = [None]
        for _ in range(nf):
            size, t = struct.unpack_from('<II', d, p); r = struct.unpack_from('<i', d, p + 8)[0]
            F.append((t, st[-r:].split(b'\0')[0].decode('latin1').upper() if r < 0 else '', d[p + 12:p + 8 + size])); p += 8 + size
        pic = {}; sp = {}
        for i, x in enumerate(F):
            if not x: continue
            t, n, b = x; names.add(n)
            if t == 3:
                fs = []; o = 4
                for _ in range(max(1, struct.unpack_from('<I', b)[0])):
                    if o + 2 > len(b): break
                    l = struct.unpack_from('<H', b, o)[0]; s = base(dec(b[o + 2:o + 2 + l]).split(b'\0')[0].decode('latin1')); o += 2 + l
                    if s: fs.append(s)
                pic[i] = tuple(img.get(s, '?' + s) for s in fs); rows.append((k, 'bitmap', n, pic[i])); [rows.append((k, 'file', s, (img.get(s, '?' + s),))) for s in fs]
        for i, x in enumerate(F):
            if x and x[0] == 4:
                fl, c = struct.unpack_from('<II', x[2]); o = 8 + (4 if fl & 4 else 0) + (4 if fl & 8 else 0); sp[i] = sum((pic.get(q, ()) for q in struct.unpack_from('<%dI' % c, x[2], o)), ()); rows.append((k, 'sprite', x[1], sp[i]))
        for i, x in enumerate(F):
            if x and x[0] == 0x30:
                r = struct.unpack_from('<i', x[2], 20)[0]; s = F[r] if 0 < r < len(F) else None; q = struct.unpack_from('<I', s[2])[0] if s and s[0] == 5 else 0; rows.append((k, 'material', x[1], sp.get(q, ()) + (x[2][4:8].hex(),)))
    return f, dict(rows=rows, img=img, names=names)
if __name__ == '__main__':
    gl = []
    for l in open(LST).read().split(): l = l.lower(); gl += [l] if l in have else [l + '.s3d'] if l + '.s3d' in have else []
    gl = list(dict.fromkeys(gl)); zones = collections.defaultdict(list)
    for f in m['uses']: zones[re.match(r'(.+?)(_2_obj|_obj2|_obj|_chr2|_chr|_2)?\.s3d$', f)[1]].append(f)
    rank = lambda f: 0 if f.endswith('_obj2.s3d') else 1 if '_obj' in f else 2 if '_chr2' in f else 3 if '_chr' in f else 4
    with ProcessPoolExecutor(6) as p: D = {f: i for f, i in p.map(info, list(dict.fromkeys(gl + [f for z in zones for f in zones[z]])), chunksize=4) if i}
    G0 = {}; [G0.setdefault((t, n), (f, c)) for f in gl if f in D for _, t, n, c in D[f]['rows'] if n]
    out = []; mon = collections.Counter()
    for z, fs in sorted(zones.items()):
        seen = dict(G0)
        for f in sorted(fs, key=rank):
            for k, t, n, c in dict.fromkeys(D[f]['rows']):
                if not n: continue
                o = seen.get((t, n))
                if o and o[0] != f and o[1] != c:
                    if '_chr' in f: mon[t] += 1
                    else: out.append((f, k, t, n, o[0], not any(str(x).startswith('?') for x in c)))
            for k, t, n, c in D[f]['rows']: seen.setdefault((t, n), (f, c))
    json.dump(out, open(OUT, 'w')); json.dump(sorted({n.lower() for f in D for n in D[f]['names']} | {b for f in D for b in D[f]['img']}), open(USED, 'w'))
    print('clashes', collections.Counter(x[2] for x in out), '| monsters', dict(mon))
    for f in sorted({x[0] for x in out}): print(f, '; '.join('%s %s<%s' % (t[0], n, o.replace('.s3d', '')) for g, k, t, n, o, _ in out if g == f and t in ('material', 'file')) or [x[2:] for x in out if x[0] == f][:4])
