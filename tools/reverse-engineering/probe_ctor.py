import struct
import pe

DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

# --- 1. In Neutron.exe, map IAT slot 0x48d2ac -> imported symbol name from OMT2.dll
eb, ebase, esecs = pe.load(DIR + r'\Neutron.exe')

def e_cstr(off, n=200):
    e = eb.find(b'\0', off, off+n)
    return eb[off:e].decode('latin-1') if e >= 0 else None

# parse import dir
elf = struct.unpack_from('<I', eb, 0x3c)[0]
opt = elf + 4 + 20
ddir = opt + 96 + 1*8
imp_rva, _ = struct.unpack_from('<II', eb, ddir)
off = pe.va2off(esecs, ebase, ebase + imp_rva)
slot_target = 0x48d2ac
symbol = None
i = off
while True:
    ilt, ts, fwd, name_rva, iat = struct.unpack_from('<IIIII', eb, i)
    if name_rva == 0: break
    dll = e_cstr(pe.va2off(esecs, ebase, ebase + name_rva))
    # walk IAT entries; the IAT starts at VA ebase+iat, each slot is a dword
    t_ilt = pe.va2off(esecs, ebase, ebase + ilt) if ilt else None
    slot_va = ebase + iat
    k = 0
    while True:
        entry, = struct.unpack_from('<I', eb, pe.va2off(esecs, ebase, slot_va + k*4))
        if entry == 0: break
        if slot_va + k*4 == slot_target:
            # resolve name via ILT
            e2, = struct.unpack_from('<I', eb, t_ilt + k*4) if t_ilt else (entry,)
            if not (e2 & 0x80000000):
                nm = e_cstr(pe.va2off(esecs, ebase, ebase + e2) + 2)
                symbol = (dll, nm)
        k += 1
    i += 20
print('IAT 0x48d2ac ->', symbol)

# --- 2. Find that export in OMT2.dll and disassemble its use of the bool arg
ob, obase, osecs = pe.load(DIR + r'\OMT2.dll')

def o_cstr(off, n=200):
    e = ob.find(b'\0', off, off+n)
    return ob[off:e].decode('latin-1') if e >= 0 else None

# export dir = data dir 0
oopt = struct.unpack_from('<I', ob, 0x3c)[0] + 4 + 20
oddir = oopt + 96 + 0*8
exp_rva, exp_size = struct.unpack_from('<II', ob, oddir)
eoff = pe.va2off(osecs, obase, obase + exp_rva)
nfun, = struct.unpack_from('<I', ob, eoff + 20)
nname, = struct.unpack_from('<I', ob, eoff + 24)
addr_rva, = struct.unpack_from('<I', ob, eoff + 28)
name_rva_p, = struct.unpack_from('<I', ob, eoff + 32)
ord_rva, = struct.unpack_from('<I', ob, eoff + 36)
addrs = pe.va2off(osecs, obase, obase + addr_rva)
names = pe.va2off(osecs, obase, obase + name_rva_p)
ords = pe.va2off(osecs, obase, obase + ord_rva)

target_name = symbol[1] if symbol else None
ctor_va = None
for n in range(nname):
    nrva, = struct.unpack_from('<I', ob, names + n*4)
    nm = o_cstr(pe.va2off(osecs, obase, obase + nrva))
    if nm == target_name:
        o, = struct.unpack_from('<H', ob, ords + n*2)
        frva, = struct.unpack_from('<I', ob, addrs + o*4)
        ctor_va = obase + frva
        break
print('OMediaFullscreenWindow ctor at', hex(ctor_va) if ctor_va else None, 'in OMT2.dll')

# disassemble the ctor with light annotation
def scan(b, base, secs, va, length):
    def cs(v):
        o = pe.va2off(secs, base, v)
        if o is None: return None
        e = b.find(b'\0', o, o+64)
        return b[o:e].decode('latin-1','replace') if e>=0 else None
    off = pe.va2off(secs, base, va); i = 0
    while i < length:
        p = off + i; op = b[p]; line = f'{va+i:08x}: '
        if op==0x68: imm=struct.unpack_from('<I',b,p+1)[0]; s=cs(imm); line+=f'push {imm:#x}'+(f' ; "{s}"' if s and all(32<=ord(c)<127 for c in s) else ''); i+=5
        elif op==0x6a: line+=f'push {b[p+1]:#x}'; i+=2
        elif op==0xe8: rel=struct.unpack_from('<i',b,p+1)[0]; line+=f'call {va+i+5+rel:#x}'; i+=5
        elif op==0xe9: rel=struct.unpack_from('<i',b,p+1)[0]; line+=f'jmp {va+i+5+rel:#x}'; i+=5
        elif op in (0x74,0x75,0x7e,0x7f,0x7c,0x7d,0xeb): rel=struct.unpack_from('<b',b,p+1)[0]; line+=f'j{op:#x} {va+i+2+rel:#x}'; i+=2
        elif op==0x0f and b[p+1] in (0x84,0x85): rel=struct.unpack_from('<i',b,p+2)[0]; line+=f'j0f{b[p+1]:02x} {va+i+6+rel:#x}'; i+=6
        elif op==0x8a and b[p+1]==0x44: line+=f'mov al,[esp+{b[p+3]:#x}]'; i+=4   # movzx-ish bool read
        elif op==0x84: line+=f'test {b[p+1]:#x}'; i+=2
        elif op==0xc2: line+=f'ret {struct.unpack_from("<H",b,p+1)[0]:#x}'; i+=3
        elif op==0xc3: line+='ret'; i+=1
        else: line += b[p:p+1].hex(); i+=1
        print(line)

if ctor_va:
    print('---- ctor disassembly (first 0xA0 bytes) ----')
    scan(ob, obase, osecs, ctor_va, 0xA0)
