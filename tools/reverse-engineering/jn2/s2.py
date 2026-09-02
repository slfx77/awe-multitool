import struct, sys, os, re, json, collections
sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')))
import pe
from capstone import *
EXE = os.path.join(os.path.join(
    os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")),
    "Sample", "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)", "DATA1"), "Neutron2.exe")
b, base, secs = pe.load(EXE)
text = next(s for s in secs if s[0]=='.text')
TL = base+text[1]; TH = TL+text[2]; TOFF = text[3]
md = Cs(CS_ARCH_X86, CS_MODE_32); md.detail=False
# function starts = call rel32 targets
starts=set()
i=TOFF
end=TOFF+text[4]
while True:
    j=b.find(b'\xe8', i, end)
    if j<0: break
    rel=struct.unpack_from('<i', b, j+1)[0]
    va=pe.off2va(secs,base,j)+5+rel
    if TL<=va<TH: starts.add(va)
    i=j+1
starts=sorted(starts)
json.dump(starts, open('starts.json','w'))
print('func starts', len(starts))
import bisect
def fstart(va):
    k=bisect.bisect_right(starts,va)-1
    return starts[k] if k>=0 else None
def cstr(va,n=96):
    off=pe.va2off(secs,base,va)
    if off is None: return None
    e=b.find(b'\0',off,off+n)
    if e<0: return None
    try: return b[off:e].decode('ascii')
    except: return None
def fend(va):
    k=bisect.bisect_right(starts,va)
    return starts[k] if k<len(starts) else TH
def disasm(lo,hi):
    off=pe.va2off(secs,base,lo)
    code=b[off:off+(hi-lo)]
    out=[]
    for ins in md.disasm(code, lo):
        t=f'{ins.address:08x}  {ins.mnemonic} {ins.op_str}'
        m=re.search(r'0x[0-9a-f]+', ins.op_str)
        if m:
            v=int(m.group(),16)
            s=cstr(v)
            if s and len(s)>2 and all(32<=ord(c)<127 for c in s): t+=f'   ; "{s}"'
        out.append(t)
    return out
if __name__=='__main__':
    a=int(sys.argv[1],16); c=int(sys.argv[2],16) if len(sys.argv)>2 else None
    hi = a+c if c else fend(a)
    print('\n'.join(disasm(a,hi)))
