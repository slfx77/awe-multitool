import struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

def sec_of(secs, base, va):
    rva = va - base
    for s in secs:
        if s[1] <= rva < s[1] + s[2]:
            return s[0]
    return '?'

for name in ('Neutron.exe', 'OMT2.dll'):
    b, base, secs = pe.load(DIR + '\\' + name)
    print('=====', name)
    for val in (640, 480):
        needle = struct.pack('<I', val)
        hits = []
        start = 0
        while True:
            i = b.find(needle, start)
            if i < 0:
                break
            va = pe.off2va(secs, base, i)
            if va:
                hits.append((va, sec_of(secs, base, va), b[i-1]))
            start = i + 1
        txt = [(hex(v), hex(p)) for v, s, p in hits if s == '.text']
        rdata = [hex(v) for v, s, p in hits if s in ('.rdata', '.data')]
        print(f'  {val}: total={len(hits)} .text={txt[:16]}')
        print(f'        data={rdata[:12]}')
    print()
