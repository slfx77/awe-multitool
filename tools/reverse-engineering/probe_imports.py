import sys, struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

def build(name):
    b, base, secs = pe.load(DIR + '\\' + name)
    def cstr(off, n=100):
        e = b.find(b'\0', off, off+n)
        return b[off:e].decode('latin-1') if e >= 0 else None
    elf = struct.unpack_from('<I', b, 0x3c)[0]
    opt = elf + 4 + 20
    ddir = opt + 96 + 1*8
    imp_rva, _ = struct.unpack_from('<II', b, ddir)
    off = pe.va2off(secs, base, base + imp_rva)
    slot_by_name = {}  # api name -> IAT slot VA
    i = off
    while True:
        ilt, ts, fwd, name_rva, iat = struct.unpack_from('<IIIII', b, i)
        if name_rva == 0: break
        dll = cstr(pe.va2off(secs, base, base + name_rva))
        t_ilt = pe.va2off(secs, base, base + (ilt or iat))
        k = 0
        while True:
            entry, = struct.unpack_from('<I', b, t_ilt + k*4)
            if entry == 0: break
            if not (entry & 0x80000000):
                nm = cstr(pe.va2off(secs, base, base + entry) + 2)
                slot_by_name[nm] = base + iat + k*4
            k += 1
        i += 20
    return b, base, secs, slot_by_name

def callers(b, base, secs, slot):
    out = []
    pat = b'\xff\x15' + struct.pack('<I', slot)
    st = 0
    while True:
        i = b.find(pat, st)
        if i < 0: break
        out.append(pe.off2va(secs, base, i))
        st = i + 1
    return out

name = sys.argv[1] if len(sys.argv) > 1 else 'OMT2.dll'
b, base, secs, slots = build(name)
print(f'===== {name}: {len(slots)} imports')
for api in ('DefWindowProcA', 'ShowWindow', 'RegisterClassA', 'RegisterClassExA',
            'SetWindowLongA', 'GetWindowLongA', 'CreateWindowExA', 'GetSystemMetrics',
            'SetWindowPos', 'MoveWindow', 'AdjustWindowRectEx', 'SetForegroundWindow',
            'GetKeyState', 'GetAsyncKeyState', 'SetWindowTextA'):
    if api in slots:
        cs = callers(b, base, secs, slots[api])
        print(f'  {api}: slot={hex(slots[api])} callers={[hex(c) for c in cs][:10]}')
