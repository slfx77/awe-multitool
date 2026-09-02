import sys, struct, re
from jn2paths import JN1_EXE, JN2_EXE, REVERSE_ENGINEERING_ROOT

sys.path.insert(0, REVERSE_ENGINEERING_ROOT)
import pe
from capstone import *

JN2 = JN2_EXE
JN1 = JN1_EXE

class Exe:
    def __init__(self, path):
        self.path = path
        self.b, self.base, self.secs = pe.load(path)
        t = next(s for s in self.secs if s[0] == '.text')
        self.tlo = self.base + t[1]
        self.thi = self.tlo + t[2]
        self.md = Cs(CS_ARCH_X86, CS_MODE_32)
        self.md.detail = True
    def off(self, va): return pe.va2off(self.secs, self.base, va)
    def va(self, off): return pe.off2va(self.secs, self.base, off)
    def cstr(self, va, n=128):
        o = self.off(va)
        if o is None: return None
        e = self.b.find(b'\0', o, o+n)
        if e < 0: return None
        try: return self.b[o:e].decode('ascii')
        except: return None
    def findstr(self, s):
        """all VAs of the null-terminated ascii string s"""
        pat = s.encode() + b'\0'
        out = []
        i = 0
        while True:
            i = self.b.find(pat, i)
            if i < 0: break
            if i == 0 or self.b[i-1] == 0 or not (32 <= self.b[i-1] < 127):
                v = self.va(i)
                if v: out.append(v)
            i += 1
        return out
    def xrefs(self, va):
        """places where the dword va appears (immediate refs)"""
        needle = struct.pack('<I', va)
        out = []
        i = 0
        while True:
            i = self.b.find(needle, i)
            if i < 0: break
            v = self.va(i)
            if v: out.append((i, v))
            i += 1
        return out
    def code_xrefs(self, va):
        return [(o, v) for o, v in self.xrefs(va) if self.tlo <= v < self.thi]
    def dis(self, va, n=60, end=None):
        o = self.off(va)
        data = self.b[o:o+ (n*8 if end is None else self.off(end)-o)]
        out = []
        for ins in self.md.disasm(data, va):
            out.append(ins)
            if end is None and len(out) >= n: break
            if end is not None and ins.address >= end: break
        return out
    def fmt(self, ins):
        s = f'{ins.address:08x}  {ins.bytes.hex():<20} {ins.mnemonic} {ins.op_str}'
        # annotate imms that look like strings
        for m in re.finditer(r'0x[0-9a-f]{6,8}', ins.op_str):
            v = int(m.group(0), 16)
            t = self.cstr(v, 64)
            if t and len(t) >= 3 and all(32 <= ord(c) < 127 for c in t):
                s += f'   ; "{t}"'
                break
        return s
    def show(self, va, n=60, end=None):
        for ins in self.dis(va, n, end):
            print(self.fmt(ins))
    def funcstart(self, va, back=0x600):
        """scan backwards for a plausible prologue"""
        o = self.off(va)
        best = None
        for i in range(o-back, o):
            if self.b[i:i+3] == b'\x55\x8b\xec' or self.b[i:i+1] == b'\x55' and self.b[i+1:i+3] == b'\x8b\xec':
                best = i
        return self.va(best) if best else None
    def prev_int3_boundary(self, va, back=0x2000):
        o = self.off(va)
        for i in range(o, o-back, -1):
            if self.b[i-1] == 0xCC and self.b[i] in (0x55, 0x53, 0x56, 0x57, 0x8b, 0x83, 0x81, 0x6a, 0x51, 0xa1, 0xb8):
                return self.va(i)
        return None

jn2 = None
jn1 = None
def load2():
    global jn2, jn1
    jn2 = Exe(JN2); jn1 = Exe(JN1)
    return jn2, jn1
