"""Minimal reader for an OMT container's chunk directory."""
import struct, sys

def read(path):
    b = open(path, 'rb').read()
    assert b[:4] in (b'0MF2', b'0MFS', b'0MF3'), b[:4]
    ver = b[3:4]
    ho = struct.unpack_from('>I', b, 4)[0]
    p = ho
    ntypes = struct.unpack_from('>I', b, p)[0]; p += 4
    out = {}
    for _ in range(ntypes):
        t = b[p:p+4].decode('latin1'); p += 4
        n = struct.unpack_from('>I', b, p)[0]; p += 4
        rows = []
        for _ in range(n):
            cid, off, size = struct.unpack_from('>iII', b, p); p += 12
            c1, c2 = b[p], b[p+1]
            if c1 == 0xFF and c2 == 0xFF:
                p += 2
                ln = struct.unpack_from('>i', b, p)[0]; p += 4
                name = b[p:p+ln].decode('latin1'); p += ln
            else:
                ln = c1
                name = b[p+1:p+1+ln].decode('latin1') if ln else ''
                p += 1 + ln
            if ver == b'3':
                p += 1
            rows.append((cid, off, size, name))
        out[t] = rows
    return out


def read_indexed(path):
    """Return ``type -> chunk id -> (name, offset, size)`` for probe scripts."""
    return {
        chunk_type: {
            chunk_id: (name, offset, size)
            for chunk_id, offset, size, name in rows
        }
        for chunk_type, rows in read(path).items()
    }

if __name__ == '__main__':
    for path in sys.argv[1:]:
        d = read(path)
        print('==', path)
        for t, rows in d.items():
            print(f'  {t}: {len(rows)}')
