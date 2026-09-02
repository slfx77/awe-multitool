import struct, glob, os, collections
from jn2paths import JN1_DATA, JN2_DATA

def parse(path):
    data = open(path, "rb").read()
    count = struct.unpack_from(">I", data, 4)[0]
    p = 8
    objects = []
    for _ in range(count):
        cls = data[p:p+4].decode("latin1")
        pc = struct.unpack_from(">I", data, p+4)[0]
        p += 8
        props = {}
        order = []
        for _ in range(pc):
            nl = data[p]; p += 1
            name = data[p:p+nl].decode("latin1"); p += nl
            t, sz = struct.unpack_from(">II", data, p); p += 8
            if t == 1:
                inner = data[p]; p += 1
                val = data[p:p+inner].decode("latin1"); p += inner
            else:
                val = data[p:p+sz]
                p += sz
            props[name] = (t, val)
            order.append(name)
        p += 4
        objects.append((cls, props, order))
    return objects

ROOTS = {'JN2': os.path.join(JN2_DATA, "gam"),
         'JN1': os.path.join(JN1_DATA, "gam")}

for game, root in ROOTS.items():
    files = sorted(glob.glob(os.path.join(root, "*.gam")), key=str.lower)
    if not files:
        print(game, 'NO FILES at', root); continue
    percls = collections.Counter()
    withdb = collections.Counter()
    dbvals = collections.defaultdict(collections.Counter)
    idxvals = collections.defaultdict(collections.Counter)
    vis = collections.defaultdict(collections.Counter)
    allprops = collections.Counter()
    for f in files:
        try: objs = parse(f)
        except Exception as e:
            print(game, f, 'FAIL', e); continue
        for cls, props, order in objs:
            percls[cls] += 1
            for n in props: allprops[n] += 1
            if 'SpriteDatabase' in props:
                withdb[cls] += 1
                db = props['SpriteDatabase'][1]
                dbvals[cls][str(db).lower()] += 1
                if 'SpriteIndex' in props:
                    t, v = props['SpriteIndex']
                    if isinstance(v, bytes) and len(v) >= 4:
                        idxvals[cls][struct.unpack_from('>i', v, 0)[0]] += 1
                if 'InitiallyVisible' in props:
                    t, v = props['InitiallyVisible']
                    vis[cls][repr(v if isinstance(v, str) else v.hex())] += 1
    print(f'=== {game}: {len(files)} files, {sum(percls.values())} objects, {len(percls)} classes')
    print(f'  classes carrying SpriteDatabase: {len(withdb)} / {len(percls)}')
    for cls in sorted(withdb, key=lambda c: -withdb[c]):
        print(f'   {cls} {withdb[cls]:5d}/{percls[cls]:<5d} db={dict(dbvals[cls].most_common(4))} idx={dict(idxvals[cls].most_common(6))} vis={dict(vis[cls].most_common(4))}')
    print('  top property names:', dict(allprops.most_common(25)))
    print()
