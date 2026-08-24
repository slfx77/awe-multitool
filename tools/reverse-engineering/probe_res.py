import struct
import pe

DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

def load(name):
    b, base, secs = pe.load(DIR + '\\' + name)
    return name, b, base, secs

# Look for the resolution 640 (0x280) and 480 (0x1e0) as push imm32 near each other,
# and 32-bit depth 16/32. Report clusters.
def find_res(name, b, base, secs):
    print(f'===== {name}: resolution-constant clusters')
    text = next(s for s in secs if s[0] == '.text')
    lo, hi = text[3], text[3] + text[4]
    pushes = []  # (va, value)
    i = lo
    while i < hi - 5:
        if b[i] == 0x68:
            v = struct.unpack_from('<I', b, i+1)[0]
            if v in (640, 480, 320, 240, 800, 600, 1024, 768, 16, 32, 15, 24):
                pushes.append((pe.off2va(secs, base, i), v))
            i += 5
        elif b[i] == 0x6a:
            v = b[i+1]
            if v in (16, 32, 15, 24):
                pushes.append((pe.off2va(secs, base, i), v))
            i += 2
        else:
            i += 1
    # cluster consecutive pushes within 0x40 bytes
    clusters = []
    cur = []
    for va, v in pushes:
        if cur and va - cur[-1][0] > 0x40:
            clusters.append(cur); cur = []
        cur.append((va, v))
    if cur: clusters.append(cur)
    for c in clusters:
        vals = [v for _, v in c]
        if (640 in vals or 480 in vals) and len(c) >= 2:
            print('  ', hex(c[0][0]), '->', [(hex(a), v) for a, v in c])
    print()

for name in ('Neutron.exe', 'OMT2.dll'):
    _, b, base, secs = load(name)
    find_res(name, b, base, secs)
