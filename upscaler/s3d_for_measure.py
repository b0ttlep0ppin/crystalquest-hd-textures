import struct, zlib
def pfs(path):
    d=open(path,'rb').read(); off,magic=struct.unpack_from('<I4s',d,0); assert magic==b'PFS '
    n=struct.unpack_from('<I',d,off)[0]; ents=[struct.unpack_from('<III',d,off+4+12*i) for i in range(n)]
    def inflate(o,size):
        out=b''
        while len(out)<size:
            c,u=struct.unpack_from('<II',d,o); out+=zlib.decompress(d[o+8:o+8+c]); o+=8+c
        return out
    files=[];names=None
    for crc,o,s in ents:
        if crc==0x61580AC9: names=inflate(o,s)
        else: files.append((o,s))
    files.sort(); N=[];p=4
    for _ in range(struct.unpack_from('<I',names,0)[0]):
        l=struct.unpack_from('<I',names,p)[0]; N.append(names[p+4:p+4+l].rstrip(b'\0').decode('latin1').lower()); p+=4+l
    return {nm:(lambda o=o,s=s: inflate(o,s)) for nm,(o,s) in zip(N,files)}
KEY=bytes([0x95,0x3A,0xC5,0x2A,0x95,0x7A,0x95,0x6A])
def wld(d):
    magic,ver,nf,x,y,hs,z=struct.unpack_from('<7I',d,0)
    strs=bytes(b^KEY[i&7] for i,b in enumerate(d[28:28+hs])); p=28+hs; fr=[]
    def name(r):
        if r>=0: return ''
        e=strs.find(b'\0',-r); e=len(strs) if e<0 else e; return strs[-r:e].decode('latin1')
    for i in range(nf):
        size,t=struct.unpack_from('<II',d,p); nr=struct.unpack_from('<i',d,p+8)[0]
        fr.append((t,name(nr),d[p+12:p+8+size])); p+=8+size
    return ver,fr
