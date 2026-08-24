import struct
import pe

path = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1\Neutron.exe'
b, base, secs = pe.load(path)
text = next(s for s in secs if s[0] == '.text')
TLO, THI = base + text[1], base + text[1] + text[2]

def cstr(va, n=96):
    off = pe.va2off(secs, base, va)
    if off is None: return None
    e = b.find(b'\0', off, off+n)
    return b[off:e].decode('latin-1') if e >= 0 else None

def refs_to(va):
    out, start = [], 0
    needle = struct.pack('<I', va)
    while True:
        i = b.find(needle, start)
        if i < 0: break
        rva = pe.off2va(secs, base, i)
        if rva and TLO <= rva < THI: out.append(rva)
        start = i + 1
    return out

def fn_start(va, back=0x400):
    # walk backward to a prologue 55 8B EC or int3 padding boundary
    off = pe.va2off(secs, base, va)
    for i in range(off, off-back, -1):
        if b[i] == 0x55 and b[i+1] == 0x8b and b[i+2] == 0xec:
            return pe.off2va(secs, base, i)
        # ret + padding boundary
        if b[i-1] == 0xc3 and b[i] == 0xcc:
            return pe.off2va(secs, base, i+1)
    return None

# strings of interest in the display init
for label, va in [('SetDisplayMode', 0x4f6860), ('OMediaFullscreenWindow()', 0x4f66f8),
                  ('Window Created', 0x4f66e8), ('InitDisplay()', 0x4f6714),
                  ('OMT SingleWindow', 0x4f538c), ('..DirectX', 0x4f66c8)]:
    rs = refs_to(va)
    print(f'{label} @ {va:#x}: refs {[hex(r) for r in rs]}')
    for r in rs:
        fs = fn_start(r)
        print(f'    ref {r:#x} in fn {hex(fs) if fs else "?"}')

# GetCommandLineA thunk usage
i = b.find(b'GetCommandLineA\0')
name_va = pe.off2va(secs, base, i - 2)
print('\nGetCommandLineA name @', hex(name_va))
# find the IAT slot (dword == name_va) then call [slot]
for s in range(len(b)-4):
    pass
# simpler: find FF 15 xx where xx points to a dword holding name_va
slot = None
needle = struct.pack('<I', name_va)
st = 0
cands = []
while True:
    j = b.find(needle, st)
    if j < 0: break
    cands.append(pe.off2va(secs, base, j))
    st = j+1
print('  name referenced at:', [hex(c) for c in cands if c])
