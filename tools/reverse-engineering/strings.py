import re, sys, os

def strings(path, minlen=4):
    b = open(path, 'rb').read()
    out = []
    # ascii
    for m in re.finditer(rb'[\x20-\x7e]{%d,}' % minlen, b):
        out.append((m.start(), m.group().decode('latin-1')))
    return b, out

if __name__ == '__main__':
    path = sys.argv[1]
    pat = re.compile(sys.argv[2], re.I) if len(sys.argv) > 2 else None
    b, ss = strings(path)
    for off, s in ss:
        if pat is None or pat.search(s):
            print(f'{off:08x}  {s}')
