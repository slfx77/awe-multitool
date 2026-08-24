import struct
import pe

DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

def analyze(name):
    path = DIR + '\\' + name
    b, base, secs = pe.load(path)
    print(f'===== {name}')

    # locate GetDriveTypeA import thunk by its name string, then its IAT slot
    ni = b.find(b'GetDriveTypeA\0')
    name_va = pe.off2va(secs, base, ni - 2)   # hint word precedes the name
    # the IAT slot holds the RVA of the name entry; find dword == name_va
    slot_va = None
    needle = struct.pack('<I', name_va)
    start = 0
    while True:
        i = b.find(needle, start)
        if i < 0:
            break
        rva = pe.off2va(secs, base, i)
        # IAT lives in .rdata/.idata; accept the first plausible one
        if rva:
            slot_va = rva
            break
        start = i + 1

    # find every `call [slot]` (FF 15 slot)
    sites = []
    if slot_va:
        pat = b'\xff\x15' + struct.pack('<I', slot_va)
        start = 0
        while True:
            i = b.find(pat, start)
            if i < 0:
                break
            sites.append(pe.off2va(secs, base, i))
            start = i + 1
    print(f'  GetDriveTypeA thunk at {hex(slot_va) if slot_va else "?"}; call sites: {[hex(s) for s in sites]}')

    # find the marker/CD strings and the check-routine entry signature
    # entry signature from Neutron.exe: 83 ec 28 a1 f8 47 4f 00 53 55 8b 2d
    for label, needle in [
        ('"PLEASE INSERT"', b'PLEASE INSERT THE JIMMY NEUTRON CDROM\0'),
        ('"CD REQUIRED"', b'CD REQUIRED\0'),
        ('"NEUTRON.ico"', b'NEUTRON.ico\0'),
    ]:
        i = b.find(needle)
        va = pe.off2va(secs, base, i) if i >= 0 else None
        print(f'  {label}: {hex(va) if va else "absent"}')

    # find the routine entry: sub esp,0x28 ; mov eax,[imm] ; push ebx ; push ebp ; mov ebp,[imm]
    sig = bytes.fromhex('83 ec 28'.replace(' ', ''))
    idx = 0
    hits = []
    while True:
        i = b.find(sig, idx)
        if i < 0:
            break
        # check following pattern: a1 ?? ?? ?? ?? 53 55 8b 2d
        if b[i+3] == 0xA1 and b[i+8] == 0x53 and b[i+9] == 0x55 and b[i+10] == 0x8b and b[i+11] == 0x2d:
            hits.append(pe.off2va(secs, base, i))
        idx = i + 1
    print(f'  media-check routine entry candidates: {[hex(h) for h in hits]}')
    print()

analyze('Neutron.exe')
analyze('NeutronSW.exe')
