"""RTTI cross-check: ctor VA -> vtable -> RTTI complete-object-locator -> type name.
Also: what references the 97-record registry table, and where its '----' separators fall.
"""
import json, os, struct, collections, re
from jn2lib import *

OUT = os.path.dirname(os.path.abspath(__file__))
F = json.load(open(os.path.join(OUT, "factory_raw.json")))
cases = F["cases"]

# ---------- 1. RTTI type descriptors ----------
td_by_va = {}
for m in re.finditer(rb'\.\?AV[A-Za-z0-9_@]+@@\x00', b):
    nm = m.group(0)[4:-3].decode()
    # a MSVC TypeDescriptor is {vfptr, spare, name[]}; name starts at +8
    td_va = v(m.start() - 8)
    if td_va:
        td_by_va[td_va] = nm
print(f"type descriptors: {len(td_by_va)}")

# ---------- 2. vtable -> class name via COL ----------
# col: [signature, offset, cdOffset, pTypeDescriptor, pClassDescriptor]
vt_name = {}
for m in re.finditer(rb'', b''):  # noop
    pass
rdata = next(s for s in secs if s[0] == '.rdata')
RLO, RHI = base + rdata[1], base + rdata[1] + rdata[2]
for off in range(o(RLO), o(RHI - 4) - 20, 4):
    sig, offv, cd, ptd = struct.unpack_from('<IIII', b, off)
    if sig != 0 or ptd not in td_by_va:
        continue
    col_va = v(off)
    # find vtables whose [-4] == col_va
    needle = struct.pack('<I', col_va)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0:
            break
        va = v(i)
        if va and RLO <= va < RHI:
            vt_name[va + 4] = (td_by_va[ptd], offv)
        st = i + 1
print(f"vtables with RTTI: {len(vt_name)}")

# ---------- 3. each ctor's primary vtable store ----------
def ctor_vtables(cva, span=0x400):
    """`mov dword ptr [reg], imm32` / `mov dword ptr [reg+d], imm32` where imm is a vtable"""
    out = []
    pc = cva
    while pc < cva + span:
        ins = next(iter(dis(pc, n=1)), None)
        if ins is None:
            break
        if ins.mnemonic == 'mov' and ins.op_str.startswith('dword ptr ['):
            t = ins.op_str.split('], ')
            if len(t) == 2 and t[1].startswith('0x'):
                imm = int(t[1], 16)
                if imm in vt_name:
                    out.append((ins.address, t[0] + ']', imm, vt_name[imm]))
        if ins.mnemonic == 'ret':
            break
        pc = ins.address + ins.size
    return out

rows = {}
for code, d in sorted(cases.items()):
    cva = int(d['ctor'], 16)
    vts = ctor_vtables(cva)
    # the class's own vtable is the LAST one written to [this+0] (base ctors write theirs first)
    own = None
    for a, mem, imm, (nm, offv) in vts:
        if mem in ('dword ptr [esi]', 'dword ptr [eax]', 'dword ptr [ecx]', 'dword ptr [edi]', 'dword ptr [ebx]'):
            own = (imm, nm)
    rows[code] = dict(name=d['name'], rttiOwn=own[1] if own else None,
                      vtable=hex(own[0]) if own else None,
                      allVt=[(hex(a), mem, hex(imm), nm) for a, mem, imm, (nm, offv) in vts][:6])

agree = sum(1 for c, r in rows.items() if r['rttiOwn'] == r['name'])
print(f"RTTI agrees with the pushed name: {agree}/{len(rows)}")
for c, r in sorted(rows.items()):
    if r['rttiOwn'] != r['name']:
        print(f"  {c}: pushed={r['name']} rtti={r['rttiOwn']} vt={r['vtable']}")

json.dump(rows, open(os.path.join(OUT, "rtti_check.json"), "w"), indent=1)

# ---------- 4. the registry table ----------
REG_OFF = 0x13ca50
REG_VA = v(REG_OFF)
STRIDE = 0x24
o2 = REG_OFF
seps = []
n = 0
while True:
    code = b[o2:o2+4][::-1].decode('ascii', 'replace')
    name = b[o2+4:o2+STRIDE].split(b'\0')[0].decode('ascii', 'replace')
    if code == '----':
        seps.append((hex(v(o2)), n, name))
        o2 += STRIDE
        continue
    if not (all(0x20 <= ord(c) < 0x7F for c in code) and name.startswith('C')):
        break
    n += 1
    o2 += STRIDE
print(f"registry rows={n} sep={seps} end={hex(v(o2))}")
print("terminator bytes:", b[o2:o2+0x30].hex(' '))

# xrefs to the table
for target, label in ((REG_VA, 'table start'), (v(o2), 'table end')):
    needle = struct.pack('<I', target)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0:
            break
        va = v(i)
        if va and TEXT_LO <= va < TEXT_HI:
            print(f"  xref to {label} {target:#x} at {va:#x}: ", end='')
            print(dis_text(va - 5, n=4).replace('\n', ' | '))
        st = i + 1
