"""JN2 entity factory: byte-pattern scan of the compare tree at 0x4912d0..0x49590a.

MSVC lowered the fourCC switch to a binary search of `3D <fourCC>` (cmp eax, imm32)
nodes; the leaves of each subtree are lowered to `2D <fourCC>` (sub eax, imm32)
followed by `83 E8 <delta>` chains.  Every equal edge lands on a creation block:

    push <sizeof>            ; 68 imm32
    call 0x4b3aa0            ; operator new
    add esp,4
    mov [esp+0x1c], eax
    mov [esp+0x14], <classId>
    cmp eax, ebx / je skip
    push 1 ; mov ecx,eax ; call <ctor>
    ...
    push <"CClassName">      ; the class's own name string
    lea esi,[eax+0xc0]       ; the C3DObject subobject at +0xC0
    push <sizeof>
    jmp 0x4958ef             ; shared registration tail -> call 0x463890

The default arm is `push "ERROR: Creating invalid object"` at 0x4957dd.
"""
import json, os, struct, collections
from jn2lib import *

OUT = os.path.dirname(os.path.abspath(__file__))
FACTORY = 0x4912d0
FEND = 0x49590b
OPNEW = 0x4b3aa0


def code_of(imm):
    try:
        s = struct.pack('>I', imm & 0xFFFFFFFF).decode('ascii')
    except Exception:
        return None
    return s if all(0x21 <= ord(c) < 0x7F for c in s) else None


def ins_at(va):
    return next(iter(dis(va, n=1)), None)


def equal_target(va):
    """From the instruction after a cmp/sub, find where the equal case goes."""
    for _ in range(4):
        ins = ins_at(va)
        if ins is None:
            return None, None
        m, ops = ins.mnemonic, ins.op_str
        if m == 'je':
            return int(ops, 16), 'je'
        if m == 'jne':
            return ins.address + ins.size, 'jne-fallthrough'
        if m in ('jg', 'jl', 'ja', 'jb', 'jge', 'jle', 'jae', 'jbe'):
            va = ins.address + ins.size
            continue
        if m in ('mov', 'lea', 'nop'):
            va = ins.address + ins.size
            continue
        return None, None
    return None, None


lo, hi = o(FACTORY), o(FEND)
cases = {}       # code -> dict
for i in range(lo, hi - 5):
    op = b[i]
    if op not in (0x3D, 0x2D):
        continue
    imm = struct.unpack_from('<I', b, i + 1)[0]
    c = code_of(imm)
    if not c:
        continue
    ins = ins_at(v(i))
    if ins is None or ins.size != 5 or ins.mnemonic not in ('cmp', 'sub'):
        continue
    chain = [(v(i), imm, c, ins.mnemonic)]
    if op == 0x2D:
        # follow the delta chain: 83 E8 <i8> / 2D <i32> / 48 (dec eax)
        pc = v(i) + 5
        bias = imm
        for _ in range(8):
            t, kind = equal_target(pc)
            if t is None:
                break
            j = ins_at(pc)
            while j is not None and j.mnemonic not in ('je', 'jne'):
                pc = j.address + j.size
                j = ins_at(pc)
            if j is None:
                break
            pc = j.address + j.size
            if j.mnemonic == 'jne':
                break
            nxt = ins_at(pc)
            if nxt is None:
                break
            if nxt.mnemonic == 'sub' and nxt.op_str.startswith('eax, '):
                t2 = nxt.op_str[5:]
                d = int(t2, 16) if t2.startswith('0x') else int(t2)
            elif nxt.mnemonic == 'dec' and nxt.op_str == 'eax':
                d = 1
            else:
                break
            bias = (bias + d) & 0xFFFFFFFF
            cc = code_of(bias)
            if cc:
                chain.append((nxt.address, bias, cc, 'sub'))
            pc = nxt.address + nxt.size
    for cva, val, cc, kind in chain:
        tgt, ek = equal_target(cva + (5 if kind != 'dec' else 1)
                               if cva == v(i) or kind == 'sub' else cva + 5)
        # recompute properly: the jcc follows the compare instruction
        ci = ins_at(cva)
        tgt, ek = equal_target(cva + ci.size)
        if tgt is None:
            continue
        cases.setdefault(cc, dict(cmpVa=hex(cva), block=hex(tgt), edge=ek, form=kind))

print(f"cases: {len(cases)}")


def block_info(bva):
    """Walk a creation block, following one unconditional jmp into a folded tail."""
    size = ctor = classid = None
    name = namestr_va = None
    tailjmp = None
    pc = bva
    prev = None
    hops = 0
    steps = 0
    while steps < 90:
        steps += 1
        ins = ins_at(pc)
        if ins is None:
            break
        m, ops = ins.mnemonic, ins.op_str
        if m == 'call' and ops.startswith('0x'):
            d = int(ops, 16)
            if d == OPNEW:
                if prev is not None and prev.mnemonic == 'push':
                    try:
                        size = int(prev.op_str, 16) if prev.op_str.startswith('0x') else int(prev.op_str)
                    except ValueError:
                        pass
            elif ctor is None and TEXT_LO <= d < TEXT_HI:
                ctor = d
        elif m == 'mov' and ops.startswith('dword ptr [esp + 0x14], ') and classid is None:
            t = ops.split(', ')[-1]
            try:
                iv = int(t, 16) if t.startswith('0x') else int(t)
            except ValueError:
                iv = None
            if iv is not None and iv != 0xFFFFFFFF:
                classid = iv
        elif m == 'push' and ops.startswith('0x') and name is None:
            s = cstr(int(ops, 16), 64)
            if s and s.startswith('C') and len(s) > 3:
                name, namestr_va = s, int(ops, 16)
        elif m == 'jmp' and ops.startswith('0x'):
            t = int(ops, 16)
            if t == 0x4958ef:
                tailjmp = t
                break
            if hops < 2 and FACTORY <= t < FEND:
                hops += 1
                pc = t
                prev = ins
                continue
            break
        elif m == 'ret':
            break
        prev = ins
        pc = ins.address + ins.size
    return dict(size=hex(size) if size else None,
                ctor=hex(ctor) if ctor else None,
                classId=classid, name=name,
                nameVa=hex(namestr_va) if namestr_va else None,
                folded=hops > 0)


for c, d in cases.items():
    d.update(block_info(int(d['block'], 16)))

json.dump({"factoryVa": hex(FACTORY), "factoryEnd": hex(FEND),
           "operatorNew": hex(OPNEW), "defaultArm": "0x4957dd",
           "defaultString": cstr(0x53dcbc),
           "registrationTail": "0x4958ef -> call 0x463890",
           "cases": {k: cases[k] for k in sorted(cases)}},
          open(os.path.join(OUT, "factory_raw.json"), "w"), indent=1)

S = json.load(open(os.path.join(OUT, "survey.json")))
corpus, registry = S["corpus"], S["registry"]
print("with ctor:", sum(1 for d in cases.values() if d['ctor']))
print("with name:", sum(1 for d in cases.values() if d['name']))
print("corpus missing:", sorted(set(corpus) - set(cases)))
print("registry missing:", sorted(set(registry) - set(cases)))
print("extras:", sorted(set(cases) - set(corpus) - set(registry)))
for c in sorted(cases):
    d = cases[c]
    print(f"{c} {d['block']:>10} {str(d['size']):>7} ctor={str(d['ctor']):>10} id={d['classId']} "
          f"{d['name']}  reg={registry.get(c,'-')} n={corpus.get(c,0)} {'FOLDED' if d['folded'] else ''}")
