import sys, struct
import pe

path = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1\Neutron.exe'
b, base, secs = pe.load(path)

def cstr(va, n=64):
    off = pe.va2off(secs, base, va)
    if off is None: return None
    e = b.find(b'\0', off, off+n)
    return b[off:e].decode('latin-1', 'replace') if e >= 0 else None

def dump(va, length):
    off = pe.va2off(secs, base, va)
    out = []
    for i in range(0, length, 16):
        chunk = b[off+i:off+i+16]
        annot = ''
        # annotate any dword that is a printable-string pointer or a push imm
        out.append(f'{va+i:08x}  ' + chunk.hex(' '))
    return '\n'.join(out)

# Annotated linear scan: mark push imm32 that point to strings, and call rel32 targets
def scan(va, length):
    off = pe.va2off(secs, base, va)
    i = 0
    while i < length:
        p = off + i
        op = b[p]
        line = f'{va+i:08x}: '
        if op == 0x68:  # push imm32
            imm = struct.unpack_from('<I', b, p+1)[0]
            s = cstr(imm)
            line += f'push {imm:#x}' + (f'  ; "{s}"' if s and all(32<=ord(c)<127 for c in s) else '')
            i += 5
        elif op == 0x6a:  # push imm8
            line += f'push {b[p+1]:#x}'
            i += 2
        elif op == 0xe8:  # call rel32
            rel = struct.unpack_from('<i', b, p+1)[0]
            line += f'call {va+i+5+rel:#x}'
            i += 5
        elif op == 0xe9:
            rel = struct.unpack_from('<i', b, p+1)[0]
            line += f'jmp {va+i+5+rel:#x}'
            i += 5
        elif op in (0x74,0x75,0x7e,0x7f,0x7c,0x7d,0xeb):
            rel = struct.unpack_from('<b', b, p+1)[0]
            line += f'jcc/{op:#x} {va+i+2+rel:#x}'
            i += 2
        elif op == 0x0f and b[p+1] in (0x84,0x85,0x8e,0x8f,0x8c,0x8d):
            rel = struct.unpack_from('<i', b, p+2)[0]
            line += f'jcc/0f{b[p+1]:02x} {va+i+6+rel:#x}'
            i += 6
        elif op == 0xa1:  # mov eax,[imm32]
            imm = struct.unpack_from('<I', b, p+1)[0]
            line += f'mov eax,[{imm:#x}]'
            i += 5
        elif op == 0xff and b[p+1] == 0x15:
            imm = struct.unpack_from('<I', b, p+2)[0]
            line += f'call [{imm:#x}]'
            i += 6
        else:
            line += b[p:p+1].hex()
            i += 1
        print(line)

what = sys.argv[1] if len(sys.argv) > 1 else 'init'
if what == 'init':
    print('==== InitDisplay ~0x476280..0x476400')
    scan(0x4762b0, 0x360)
elif what == 'start':
    print('==== startup ~0x46a480..0x46a600')
    scan(0x46a480, 0x180)
elif what == 'raw':
    print(dump(int(sys.argv[2],16), int(sys.argv[3],16)))
