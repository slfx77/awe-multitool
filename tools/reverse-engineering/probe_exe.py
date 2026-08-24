import struct, os
import pe

D = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

def cstr(b, off, maxlen=128):
    end = b.find(b'\0', off, off + maxlen)
    return b[off:end].decode('latin-1') if end >= 0 else None

def probe(path):
    b, base, secs = pe.load(path)
    e_lfanew = struct.unpack_from('<I', b, 0x3c)[0]
    coff = e_lfanew + 4
    opt = coff + 20
    magic, = struct.unpack_from('<H', b, opt)
    subsys_off = opt + 68
    subsystem, = struct.unpack_from('<H', b, subsys_off)
    osmaj, osmin = struct.unpack_from('<HH', b, opt + 40)
    submaj, submin = struct.unpack_from('<HH', b, opt + 48)
    characteristics, = struct.unpack_from('<H', b, coff + 18)
    timestamp, = struct.unpack_from('<I', b, coff + 4)
    print(f'== {os.path.basename(path)}  size={len(b)}  timestamp={timestamp:#x}')
    print(f'   subsystem={subsystem} osver={osmaj}.{osmin} subsysver={submaj}.{submin} chars={characteristics:#06x}')
    print('   sections:', [(s[0], hex(s[1]), hex(s[2])) for s in secs])

    # import directory: data dir 1
    ddir = opt + 96 + 1 * 8
    imp_rva, imp_size = struct.unpack_from('<II', b, ddir)
    if imp_rva:
        off = pe.va2off(secs, base, base + imp_rva)
        i = off
        while True:
            ilt, ts, fwd, name_rva, iat = struct.unpack_from('<IIIII', b, i)
            if name_rva == 0:
                break
            name_off = pe.va2off(secs, base, base + name_rva)
            dll = cstr(b, name_off)
            funcs = []
            t = pe.va2off(secs, base, base + (ilt or iat))
            while True:
                entry, = struct.unpack_from('<I', b, t)
                if entry == 0:
                    break
                if entry & 0x80000000:
                    funcs.append(f'#${entry & 0xffff}')
                else:
                    fo = pe.va2off(secs, base, base + entry)
                    funcs.append(cstr(b, fo + 2))
                t += 4
            print(f'   {dll}: {len(funcs)} imports')
            interesting = [f for f in funcs if f and any(k in f for k in (
                'DirectDraw', 'Direct3D', 'DirectSound', 'DirectInput', 'DirectPlay',
                'CoCreate', 'RegOpen', 'RegQuery', 'GetDriveType', 'GetVolume',
                'mciSend', 'ChangeDisplay', 'CreateWindow', 'GetVersion', 'SetErrorMode'))]
            if interesting:
                print('      *', ', '.join(interesting))
            i += 20

for name in ('Neutron.exe', 'NeutronSW.exe', 'OMT2.dll'):
    probe(os.path.join(D, name))
    print()
