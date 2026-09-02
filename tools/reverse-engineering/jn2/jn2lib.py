import struct, os, sys, re
from jn2paths import JN2_DATA, REVERSE_ENGINEERING_ROOT

JN2 = JN2_DATA
sys.path.insert(0, REVERSE_ENGINEERING_ROOT)
import pe
from capstone import Cs, CS_ARCH_X86, CS_MODE_32

EXE = os.path.join(JN2, "Neutron2.exe")
b, base, secs = pe.load(EXE)
text = next(s for s in secs if s[0] == '.text')
TEXT_LO = base + text[1]
TEXT_HI = TEXT_LO + text[2]
md = Cs(CS_ARCH_X86, CS_MODE_32)
md.detail = True

def o(va): return pe.va2off(secs, base, va)
def v(off): return pe.off2va(secs, base, off)

def cstr(va, maxlen=128):
    off = o(va)
    if off is None: return None
    end = b.find(b"\0", off, off + maxlen)
    if end < 0: return None
    try: return b[off:end].decode("ascii")
    except UnicodeDecodeError: return None

def func_start(va, limit=0x4000):
    """Scan back for int3/nop padding before a prologue."""
    off = o(va)
    for i in range(off, max(0, off - limit), -1):
        if b[i-1] == 0xCC and b[i-2] == 0xCC:
            return v(i)
        if b[i-1] == 0x90 and b[i-2] == 0x90 and b[i-3] == 0x90:
            return v(i)
    return None

def func_end(va, limit=0x8000):
    off = o(va)
    for i in range(off, off + limit):
        if b[i] == 0xCC and b[i+1] == 0xCC:
            return v(i)
    return None

def dis(va, n=None, end=None):
    off = o(va)
    size = (o(end) - off) if end else 0x400
    return list(md.disasm(b[off:off+size], va, count=n or 0))

def dis_text(va, end=None, n=None):
    out = []
    for ins in dis(va, n, end):
        out.append(f"{ins.address:#010x}  {ins.mnemonic:<8} {ins.op_str}")
    return "\n".join(out)
