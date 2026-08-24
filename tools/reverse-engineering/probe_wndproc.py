import struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

b, base, secs = pe.load(DIR + r'\OMT2.dll')
text = next(s for s in secs if s[0] == '.text')
TLO, THI = base + text[1], base + text[1] + text[2]

def cstr(va, n=80):
    o = pe.va2off(secs, base, va)
    if o is None: return None
    e = b.find(b'\0', o, o+n)
    return b[o:e].decode('latin-1', 'replace') if e >= 0 else None

# resolve import thunk address for a given API name
def import_slot(api):
    ni = b.find(api.encode() + b'\0')
    if ni < 0: return None
    name_va = pe.off2va(secs, base, ni - 2)
    needle = struct.pack('<I', name_va)
    st = 0
    while True:
        i = b.find(needle, st)
        if i < 0: return None
        rva = pe.off2va(secs, base, i)
        sec = None
        for s in secs:
            if s[1] <= (rva-base) < s[1]+s[2]: sec = s[0]
        if sec in ('.rdata', '.idata', '.data'):
            return rva
        st = i + 1

def callers_of_slot(slot):
    out = []
    if not slot: return out
    pat = b'\xff\x15' + struct.pack('<I', slot)
    st = 0
    while True:
        i = b.find(pat, st)
        if i < 0: break
        out.append(pe.off2va(secs, base, i))
        st = i + 1
    return out

for api in ('DefWindowProcA', 'ShowWindow', 'SetCooperativeLevel', 'RegisterClassA',
            'RegisterClassExA', 'SetWindowLongA', 'CreateWindowExA', 'GetSystemMetrics'):
    slot = import_slot(api)
    calls = callers_of_slot(slot)
    print(f'{api}: slot={hex(slot) if slot else None} calls={[hex(c) for c in calls][:8]}')
