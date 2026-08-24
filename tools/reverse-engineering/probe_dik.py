import struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'
b, base, secs = pe.load(DIR + r'\Neutron.exe')
text = next(s for s in secs if s[0] == '.text')
lo, hi = text[3], text[3] + text[4]

DIK = {0xC8:'DIK_UP',0xD0:'DIK_DOWN',0xCB:'DIK_LEFT',0xCD:'DIK_RIGHT',
       0x39:'DIK_SPACE',0x1C:'DIK_RETURN',0x01:'DIK_ESCAPE',0x2A:'DIK_LSHIFT',
       0x1D:'DIK_LCTRL',0x38:'DIK_LALT',0xC9:'DIK_PGUP',0xD1:'DIK_PGDN',
       0x11:'DIK_W',0x1E:'DIK_A',0x1F:'DIK_S',0x20:'DIK_D',0x10:'DIK_Q',0x12:'DIK_E'}

# find pushes / cmp / mov of the arrow scan codes and report context + containing hints
targets = [0xC8, 0xD0, 0xCB, 0xCD]
def scan_for(code):
    out = []
    # push imm32: 68 code 00 00 00
    p32 = b'\x68' + struct.pack('<I', code)
    # push imm8: 6a code
    p8 = bytes([0x6a, code])
    # cmp/mov forms with imm8 often: 3c code (cmp al), 83 f8 code (cmp eax,imm8) - code>0x7f won't be imm8-cmp cleanly
    for pat, kind in [(p32, 'push32'), (p8, 'push8')]:
        st = lo
        while True:
            i = b.find(pat, st, hi)
            if i < 0: break
            out.append((pe.off2va(secs, base, i), kind))
            st = i + 1
    return out

for code in targets:
    hits = scan_for(code)
    print(f'{DIK[code]} ({code:#x}): {[(hex(v),k) for v,k in hits]}')

# Also: the game likely calls an OMT2 key-query fn. Find the most common call target
# immediately after a push of one of these codes.
print('\n-- call targets right after an arrow-code push --')
from collections import Counter
after = Counter()
for code in targets:
    for va, kind in scan_for(code):
        off = pe.va2off(secs, base, va)
        step = 5 if kind == 'push32' else 2
        j = off + step
        # skip a possible mov ecx/register load (8b/8d ...) up to ~12 bytes to find E8 or FF15
        for _ in range(16):
            if b[j] == 0xe8:
                tgt = pe.off2va(secs, base, j) + 5 + struct.unpack_from('<i', b, j+1)[0]
                after[hex(tgt)] += 1; break
            if b[j] == 0xff and b[j+1] in (0x15,0x50,0x51,0x52,0x53,0x56,0x57,0xd0,0xd1,0xd2,0xd3):
                after[f'indirect@{hex(pe.off2va(secs,base,j))}'] += 1; break
            j += 1
print(after.most_common(10))
