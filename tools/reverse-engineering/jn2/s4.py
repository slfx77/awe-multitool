import sys,struct,re,json,bisect
sys.argv=['x','0']
exec(open('s2.py').read().split("if __name__")[0])
def vt(va,slot):
    off=pe.va2off(secs,base,va)
    return struct.unpack_from('<I',b,off+slot)[0]
# find all ctors: functions pushing "CLEVEL..." uppercase name
pat=re.compile(rb'CLEVEL[0-9A-Z_]{1,20}\x00')
ctors=[]
FN=[x for x in starts if 0x486000<=x<0x48f000]+[0x48f000]
for k in range(len(FN)-1):
    lo,hi=FN[k],FN[k+1]
    L=disasm(lo,hi)
    up=[m.group(1) for m in (re.search(r'; "(CLEVEL[0-9A-Z_]+)"$',t) for t in L) if m]
    if not up: continue
    # level code push
    code=None
    for t in L:
        m=re.search(r'push 0x([0-9a-f]{8})$',t)
        if m:
            bs=struct.pack('<I',int(m.group(1),16))[::-1]
            try:
                s=bs.decode('ascii')
                if re.fullmatch(r'[A-Z0-9_]{4}',s) and (s.startswith('L') or s.startswith('VR')): code=s
            except: pass
    vtb=None
    for t in L:
        m=re.search(r'mov dword ptr \[esi\], 0x([0-9a-f]+)$',t)
        if m: vtb=int(m.group(1),16)
    ctors.append((lo,up[0],code,vtb))
out=[]
for lo,name,code,vtb in ctors:
    ig=vt(vtb,0xb4) if vtb else None
    omts=[];sel=False;skycls=False
    if ig:
        j=bisect.bisect_right(starts,ig)
        hi=starts[j] if j<len(starts) else ig+0x400
        L=disasm(ig,hi)
        for t in L:
            m=re.search(r'; "(.*\.omt)"$',t)
            if m and m.group(1) not in [o[1] for o in omts]: omts.append((t[:8],m.group(1)))
            if 'call' in t and '+ 0x16c]' in t: sel=True
            if re.search(r'push 0x33534b59$',t): skycls=True
    out.append(dict(ctor=hex(lo),cls=name,code=code,vtable=hex(vtb) if vtb else None,
                    initgame=hex(ig) if ig else None,sel=sel,sky3=skycls,omts=omts))
for o in out:
    print(f"{o['code']} {o['cls']:20} ctor={o['ctor']} vt={o['vtable']} InitGame={o['initgame']} {'SEL' if o['sel'] else '   '} {[x[1] for x in o['omts']]}")
json.dump(out,open('loaders.json','w'),indent=1)
