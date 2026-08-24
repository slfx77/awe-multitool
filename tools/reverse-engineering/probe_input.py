import struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'
b, base, secs = pe.load(DIR + r'\OMT2.dll')

VK = {0x25:'VK_LEFT',0x26:'VK_UP',0x27:'VK_RIGHT',0x28:'VK_DOWN',0x20:'VK_SPACE',
      0x0D:'VK_RETURN',0x1B:'VK_ESCAPE',0x11:'VK_CONTROL',0x10:'VK_SHIFT',0x12:'VK_MENU',
      0x09:'VK_TAB',0x08:'VK_BACK',0x21:'VK_PRIOR',0x22:'VK_NEXT',0x23:'VK_END',0x24:'VK_HOME',
      0x2D:'VK_INSERT',0x2E:'VK_DELETE'}
for c in range(0x30,0x5b): VK[c] = chr(c)   # 0-9 A-Z
for i in range(1,25): VK[0x6f+i] = f'VK_F{i}'  # F keys approx

def label(v): return VK.get(v, hex(v))

def scan(va, length, tag):
    off = pe.va2off(secs, base, va); i = 0
    print(f'---- {tag} @ {va:#x}')
    while i < length:
        p = off + i; op = b[p]; line = f'{va+i:08x}: '
        if op == 0x68:
            imm = struct.unpack_from('<I', b, p+1)[0]; line += f'push {label(imm)}'; i += 5
        elif op == 0x6a:
            line += f'push {label(b[p+1])}'; i += 2
        elif op == 0xe8:
            rel = struct.unpack_from('<i', b, p+1)[0]; line += f'call {va+i+5+rel:#x}'; i += 5
        elif op == 0xff and b[p+1] == 0x15:
            imm = struct.unpack_from('<I', b, p+2)[0]
            nm = 'GetAsyncKeyState' if imm == 0x10114270 else hex(imm)
            line += f'call [{nm}]'; i += 6
        elif op == 0xe9:
            rel = struct.unpack_from('<i', b, p+1)[0]; line += f'jmp {va+i+5+rel:#x}'; i += 5
        elif op in (0x74,0x75,0x7e,0x7f,0x7c,0x7d,0xeb,0x72,0x73,0x76,0x77):
            rel = struct.unpack_from('<b', b, p+1)[0]; line += f'j{op:#x} {va+i+2+rel:#x}'; i += 2
        elif op == 0x0f and b[p+1] in (0x84,0x85,0x8c,0x8d,0x8e,0x8f):
            rel = struct.unpack_from('<i', b, p+2)[0]; line += f'j0f{b[p+1]:02x} {va+i+6+rel:#x}'; i += 6
        elif op == 0xc3:
            line += 'ret'; i += 1
        else:
            line += b[p:p+1].hex(); i += 1
        # only print interesting lines
        if any(k in line for k in ('push ','call','j','ret')):
            print(line)
        i = i

scan(0x100f3ee0, 0xE0, 'GetAsyncKeyState caller A (0x100f3f12)')
print()
scan(0x100f5300, 0xE0, 'GetAsyncKeyState caller B (0x100f5337)')
