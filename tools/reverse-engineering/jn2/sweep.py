import os, pickle, re
import rt

HERE = os.path.dirname(os.path.abspath(__file__))

def sweep(e, tag):
    cache = os.path.join(HERE, f'sweep_{tag}.pkl')
    if os.path.exists(cache):
        return pickle.load(open(cache, 'rb'))
    o0 = e.off(e.tlo)
    n = e.thi - e.tlo
    data = e.b[o0:o0+n]
    lines = []
    pos = 0
    while pos < n:
        got = 0
        for ins in e.md.disasm(data[pos:], e.tlo + pos):
            lines.append((ins.address, ins.mnemonic, ins.op_str, len(ins.bytes)))
            got += len(ins.bytes)
        if got == 0:
            pos += 1
        else:
            pos += got
    pickle.dump(lines, open(cache, 'wb'))
    return lines

def grep(lines, pat):
    rx = re.compile(pat)
    return [l for l in lines if rx.search(l[1] + ' ' + l[2])]

if __name__ == '__main__':
    jn2, jn1 = rt.load2()
    for tag, e in (('jn2', jn2), ('jn1', jn1)):
        L = sweep(e, tag)
        print(tag, len(L), 'instructions')
