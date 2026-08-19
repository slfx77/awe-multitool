import struct, sys

def load(path):
    b = open(path, 'rb').read()
    e_lfanew = struct.unpack_from('<I', b, 0x3c)[0]
    assert b[e_lfanew:e_lfanew+4] == b'PE\0\0'
    coff = e_lfanew + 4
    nsec = struct.unpack_from('<H', b, coff+2)[0]
    optsz = struct.unpack_from('<H', b, coff+16)[0]
    opt = coff + 20
    magic = struct.unpack_from('<H', b, opt)[0]
    imagebase = struct.unpack_from('<I', b, opt+28)[0] if magic == 0x10b else struct.unpack_from('<Q', b, opt+24)[0]
    secs = []
    p = opt + optsz
    for i in range(nsec):
        name = b[p:p+8].rstrip(b'\0').decode()
        vsize, va, rawsize, raw = struct.unpack_from('<IIII', b, p+8)
        secs.append((name, va, vsize, raw, rawsize))
        p += 40
    return b, imagebase, secs

def off2va(secs, base, off):
    for name, va, vsize, raw, rawsize in secs:
        if raw <= off < raw + rawsize:
            return base + va + (off - raw)
    return None

def va2off(secs, base, va):
    rva = va - base
    for name, sva, vsize, raw, rawsize in secs:
        if sva <= rva < sva + vsize:
            return raw + (rva - sva)
    return None

if __name__ == '__main__':
    b, base, secs = load(sys.argv[1])
    print(f'imagebase 0x{base:x}')
    for s in secs:
        print(f'  {s[0]:8s} va=0x{s[1]:08x} vsz=0x{s[2]:06x} raw=0x{s[3]:08x} rsz=0x{s[4]:06x}')
    for a in sys.argv[2:]:
        off = int(a, 16)
        va = off2va(secs, base, off)
        print(f'file 0x{off:x} -> VA 0x{va:x}')
        needle = struct.pack('<I', va)
        hits = []
        start = 0
        while True:
            i = b.find(needle, start)
            if i < 0:
                break
            hits.append((i, off2va(secs, base, i)))
            start = i + 1
        for h, hv in hits:
            print(f'   referenced at file 0x{h:x} (VA 0x{hv:x})' if hv else f'   referenced at file 0x{h:x}')
