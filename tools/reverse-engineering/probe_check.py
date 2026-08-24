import struct
import pe

path = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1\Neutron.exe'
b, base, secs = pe.load(path)

def cstr(va, maxlen=128):
    off = pe.va2off(secs, base, va)
    if off is None:
        return None
    end = b.find(b'\0', off, off + maxlen)
    return b[off:end].decode('latin-1') if end >= 0 else None

def refs_to(va):
    needle = struct.pack('<I', va)
    out, start = [], 0
    while True:
        i = b.find(needle, start)
        if i < 0:
            break
        rva = pe.off2va(secs, base, i)
        if rva:
            out.append(rva)
        start = i + 1
    return out

# The routine references these data strings; show them
for va in (0x4f47c4, 0x4f47e4, 0x4f47ec, 0x4f47f8, 0x4f479c, 0x4f47d0):
    print(f'{va:#x}: {cstr(va)!r}')

print('\ncallers of the check function (0x45e860):')
for r in refs_to(0x45e860):
    print('  raw dword ref at', hex(r))
# calls are E8 rel32; scan for a call whose target is 0x45e860
target = 0x45e860
for i in range(len(b) - 5):
    if b[i] == 0xE8:
        rel = struct.unpack_from('<i', b, i + 1)[0]
        src = pe.off2va(secs, base, i)
        if src is None:
            continue
        dst = src + 5 + rel
        if dst == target:
            print(f'  call at {src:#x} -> {dst:#x}')
            ctx = b[pe.va2off(secs, base, src) - 12: pe.va2off(secs, base, src) + 10]
            print('    context:', ctx.hex(' '))

# What reads/writes the globals the routine touches?
print('\nrefs to global 0x4f47f8 (read at entry):', [hex(x) for x in refs_to(0x4f47f8)])
