import struct
import pe

path = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1\Neutron.exe'
b, base, secs = pe.load(path)

def refs_to(va):
    needle = struct.pack('<I', va)
    out = []
    start = 0
    while True:
        i = b.find(needle, start)
        if i < 0:
            break
        rva = pe.off2va(secs, base, i)
        if rva:
            out.append(rva)
        start = i + 1
    return out

for label, va in [('PLEASE INSERT', 0x4f479c), ('MEBTEMP CDRom', 0x4f47d0)]:
    print(label, [hex(r) for r in refs_to(va)])

# GetDriveTypeA IAT slot: find import thunk address
# search .rdata for the hint/name "GetDriveTypeA"
i = b.find(b'GetDriveTypeA\0')
name_va = pe.off2va(secs, base, i - 2)
print('hint/name at', hex(name_va))
# find the IAT entry pointing at it
slot_refs = refs_to(name_va)
print('IAT/ILT entries pointing at name:', [hex(r) for r in slot_refs])
for slot in slot_refs:
    # find call [slot] = FF 15 <slot>
    needle = b'\xff\x15' + struct.pack('<I', slot)
    start = 0
    while True:
        j = b.find(needle, start)
        if j < 0:
            break
        rva = pe.off2va(secs, base, j)
        if rva:
            print(f'  call [GetDriveTypeA] at {rva:#x}')
        start = j + 1
