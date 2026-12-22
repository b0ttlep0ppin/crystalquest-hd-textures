# texels per world unit, per texture, area weighted, from the zone's own meshes
import sys,struct,json,collections; sys.path.insert(0,sys.argv[1]); import numpy as np; from s3d_for_measure import *
zp,man,zone=sys.argv[2:5]; a=pfs(zp); k=[x for x in a if x.endswith('.wld') and 'light' not in x and 'object' not in x][0]; ver,fr=wld(a[k]())
KEY=bytes([0x95,0x3A,0xC5,0x2A,0x95,0x7A,0x95,0x6A]); u=json.load(open(man)); T=u['tex']; U=u['uses'][zone]
print(k,'ver',hex(ver),collections.Counter(t for t,_,_ in fr).most_common(12))
def tex(mi):
    b=fr[mi][2]; s5=struct.unpack_from('<I',b,20)[0]
    if not s5: return None
    b=fr[s5-1][2]; s4=struct.unpack_from('<I',b,0)[0]; b=fr[s4-1][2]; fl,n=struct.unpack_from('<II',b,0); p=8+(4 if fl&4 else 0)+(4 if fl&8 else 0); s3=struct.unpack_from('<I',b,p)[0]; b=fr[s3-1][2]; l=struct.unpack_from('<H',b,4)[0]; return bytes(c^KEY[i%8] for i,c in enumerate(b[6:6+l])).split(b'\0')[0].decode('latin1').lower()
R=collections.defaultdict(list)
for t,n,b in fr:
    if t!=0x36: continue
    fl,mat=struct.unpack_from('<II',b,0); cen=np.array(struct.unpack_from('<3f',b,20)); nv,nt,nn,nc,np_,nvp,npt,nvt,s9,sc=struct.unpack_from('<10H',b,72); p=92
    v=np.frombuffer(b,'<i2',nv*3,p).reshape(-1,3)/float(1<<sc)+cen; p+=nv*6
    if ver==0x15500: uv=np.frombuffer(b,'<i2',nt*2,p).reshape(-1,2)/256.; p+=nt*4
    else: uv=np.frombuffer(b,'<f4',nt*2,p).reshape(-1,2).astype(float); p+=nt*8
    p+=nn*3; col=np.frombuffer(b,'u1',nc*4,p).reshape(-1,4); p+=nc*4; po=np.frombuffer(b,'<u2',np_*4,p).reshape(-1,4)[:,1:]; p+=np_*8+4*nvp
    pt=[struct.unpack_from('<HH',b,p+4*i) for i in range(npt)]; ml=fr[mat-1][2]; c=struct.unpack_from('<I',ml,4)[0]; mats=struct.unpack_from('<%dI'%c,ml,8); q=0
    if nt<nv: continue
    for cnt,mi in pt:
        f=po[q:q+cnt]; q+=cnt; nm=tex(mats[mi]-1)
        if nm not in U: continue
        t_=T[U[nm]]; A=v[f]; e1=A[:,1]-A[:,0]; e2=A[:,2]-A[:,0]; B=uv[f]*[t_['w'],t_['h']]; d1=B[:,1]-B[:,0]; d2=B[:,2]-B[:,0]
        area=np.linalg.norm(np.cross(e1,e2),axis=1)/2; ta=abs(d1[:,0]*d2[:,1]-d1[:,1]*d2[:,0])/2; ok=area>1e-3
        # stretch: singular values of the uv->world map
        for i in np.where(ok)[0]:
            n_=np.cross(e1[i],e2[i]); x=e1[i]/(np.linalg.norm(e1[i]) or 1); y=np.cross(n_/np.linalg.norm(n_),x); W=np.array([[e1[i]@x,e2[i]@x],[e1[i]@y,e2[i]@y]]); D=np.array([[d1[i][0],d2[i][0]],[d1[i][1],d2[i][1]]])
            try: s=np.linalg.svd(D@np.linalg.inv(W),compute_uv=False)
            except Exception: continue
            R[nm].append((area[i],s[0],s[1],col[f[i]][:,:3].mean() if nc>=nv else -1))
tot=sum(x[0] for r in R.values() for x in r); print('texture  share%  orig texels/unit sharp dir / soft dir (area-median)   worst10% soft dir   light')
for n,r in sorted(R.items(),key=lambda z:-sum(x[0] for x in z[1])):
    r=np.array(r); o=np.argsort(r[:,2]); w=np.cumsum(r[o,0])/r[:,0].sum(); med=r[o,2][np.searchsorted(w,.5)]; p10=r[o,2][np.searchsorted(w,.1)]; o2=np.argsort(r[:,1]); w2=np.cumsum(r[o2,0])/r[:,0].sum(); m1=r[o2,1][np.searchsorted(w2,.5)]
    print('%-18s %5.1f  %6.2f %6.2f   %6.2f   %5.0f'%(n,100*r[:,0].sum()/tot,m1,med,p10,np.average(r[:,3],weights=r[:,0])))
