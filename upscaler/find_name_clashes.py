import sys,os,re,json,struct,hashlib,collections; sys.path.insert(0,sys.argv[1]); import upscale_zones as U, numpy as np; from concurrent.futures import ThreadPoolExecutor
G,LST,W,OUT,PNG=sys.argv[2:7]; m=json.load(open(W+'/manifest.json')); have={f.lower():f for f in os.listdir(G)}; IMG=('.bmp','.dds','.tga'); b=lambda n:os.path.splitext(n)[0]
T=[]; c=0
for i in range(256):
    c=i<<24
    for _ in range(8): c=((c<<1)^0x04C11DB7)&0xffffffff if c&0x80000000 else (c<<1)&0xffffffff
    T.append(c)
def crc(n):
    c=0
    for x in n.encode('latin1')+b'\0': c=((c<<8)&0xffffffff)^T[((c>>24)^x)&255]
    return c
def info(f):
    try: a=U.Archive(G+'/'+have[f])
    except Exception: return f,None
    r={}
    for k in a.names:
        if not k.endswith('.wld'): continue
        d=a.get(k); nf,hs=struct.unpack_from('<I',d,8)[0],struct.unpack_from('<I',d,20)[0]; p=28+hs
        for _ in range(nf):
            size,t=struct.unpack_from('<II',d,p); q=d[p+12:p+8+size]; p+=8+size
            if t==3:
                n=struct.unpack_from('<I',q)[0]; o=4
                for _ in range(max(1,n)):
                    if o+2>len(q): break
                    l=struct.unpack_from('<H',q,o)[0]; s=bytes(x^U.KEY[j&7] for j,x in enumerate(q[o+2:o+2+l])).split(b'\0')[0].decode('latin1').lower(); o+=2+l
                    if s: r.setdefault(s,k)
    order=[e[0] for e in a.items if e is not a.dir]
    return f,dict(img={n:(e[2],hashlib.md5(e[3]).hexdigest()) for n,e in a.names.items() if n.endswith(IMG)},refs=r,crcok=all(crc(n)==e[0] for n,e in a.names.items()),sorted=order==sorted(order),dirpos=[e is a.dir for e in a.items].index(True)-len(a.items))
gl=[]
for l in open(LST).read().split(): l=l.lower(); gl+=[l] if l in have else [l+'.s3d'] if l+'.s3d' in have else []
gl=list(dict.fromkeys(gl)); zones=collections.defaultdict(list)
for f in m['uses']: zones[re.match(r'(.+?)(_2_obj|_obj2|_obj|_chr2|_chr|_2)?\.s3d$',f)[1]].append(f)
rank=lambda f:0 if f.endswith('_obj2.s3d') else 1 if '_obj' in f else 2 if '_chr2' in f else 3 if '_chr' in f else 4
extra={}
for z in zones:
    e=[]; t=have.get(z+'_chr.txt')
    if t:
        for l in open(G+'/'+t,encoding='latin1').read().split('\n')[0:]:
            for x in l.strip().lower().split(',')[1:]+l.strip().lower().split(',')[:1]:
                for s in ('.s3d','_chr.s3d','.eqg'):
                    if x and x+s in have: e.append(x+s)
    extra[z]=list(dict.fromkeys(e))
allf=list(dict.fromkeys(gl+[f for z in zones for f in zones[z]+extra[z]]))
with ThreadPoolExecutor(10) as p: D={f:i for f,i in p.map(info,allf) if i}
print('startup',len(gl),'zone files',sum(map(len,zones.values())),'extra',{z:e for z,e in extra.items() if e and z in('warrens','citymist')})
print('crc rule matches in all zone files:',all(D[f]['crcok'] for z in zones for f in zones[z]),' sorted by crc:',collections.Counter(D[f]['sorted'] for z in zones for f in zones[z]),'dir entry position',collections.Counter(D[f]['dirpos'] for z in zones for f in zones[z]))
G0={}
for f in gl:
    for n,v in (D.get(f) or dict(img={}))['img'].items(): G0.setdefault(b(n),(f,n,v))
todo=[]; chrn=chrt=0
for z,fs in sorted(zones.items()):
    seen=dict(G0)
    for f in extra[z]:
        for n,v in (D.get(f) or dict(img={}))['img'].items(): seen.setdefault(b(n),(f,n,v))
    for f in sorted(fs,key=rank):
        refs={b(n) for n in D[f]['refs']}
        for n,v in D[f]['img'].items():
            k=b(n)
            if '_chr' in f: chrt+=k in refs
            if k in seen and seen[k][2][1]!=v[1] and k in refs:
                if '_chr' in f: chrn+=1
                else: todo.append((f,n,v[0],seen[k][0],seen[k][1],seen[k][2][0]))
        for n,v in D[f]['img'].items(): seen.setdefault(b(n),(f,n,v))
        # does another file of this zone lean on this file's copy?
for t in todo:
    z=next(z for z in zones if t[0] in zones[z]); lean=[f for f in zones[z] if f!=t[0] and b(t[1]) in {b(x) for x in D[f]['refs']} and b(t[1]) not in {b(x) for x in D[f]['img']}]; print(*t, 'LEANS '+str(lean) if lean else '')
print(len(todo),'zone/object textures replaced by another file; monsters',chrn,'of',chrt); json.dump(todo,open(OUT,'w'))
json.dump(sorted({b(n) for f in D for n in D[f]['img']}|{b(n) for f in D for n in D[f]['refs']}),open(PNG,'w'))
