import struct, glob, os, collections
from jn2paths import JN2_DATA
import omtdir

JN2 = JN2_DATA
rows=[]
attrs=collections.Counter()
for omt_path in sorted(glob.glob(os.path.join(JN2,"omt","*.omt"))):
    d=open(omt_path,"rb").read()
    try: dirs=omtdir.read_indexed(omt_path)
    except Exception: continue
    for cid,(nm,off,size) in sorted(dirs.get("Canv",{}).items()):
        b=d[off:off+size]
        magic=b[:4].decode("latin1","replace"); attr=struct.unpack_from(">I",b,4)[0]
        doTrans=struct.unpack_from(">h",b,22)[0]
        attrs[(magic,attr,bool(doTrans))]+=1
        if any(k in nm.lower() for k in ("tree","leaf","leaves","palm","bush","cact")):
            rows.append((os.path.basename(omt_path),cid,nm,magic,hex(attr),bool(doTrans)))
print("magic/attr/doTransparent census:", dict(attrs))
print()
for r in rows: print(r)
