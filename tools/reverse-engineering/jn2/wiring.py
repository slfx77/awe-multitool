"""JN2 wiring census: which text properties carry entity tags."""
import struct, glob, os, json, collections

JN2 = os.path.join(
    os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")),
    "Sample", "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)", "DATA1")
OUT = os.path.dirname(os.path.abspath(__file__))

def parse(path):
    data = open(path, "rb").read()
    count = struct.unpack_from(">I", data, 4)[0]
    p = 8
    objects = []
    for _ in range(count):
        cls = data[p:p+4].decode("latin1")
        pc = struct.unpack_from(">I", data, p+4)[0]
        p += 8
        props = []
        for _ in range(pc):
            nl = data[p]; p += 1
            name = data[p:p+nl].decode("latin1"); p += nl
            t, sz = struct.unpack_from(">II", data, p); p += 8
            if t == 1:
                inner = data[p]; p += 1
                val = data[p:p+inner].decode("latin1"); p += inner
            else:
                val = data[p:p+sz]; p += sz
            props.append((name, t, val))
        p += 4
        objects.append((cls, props))
    return objects

files = sorted(glob.glob(os.path.join(JN2, "gam", "*.gam")), key=str.lower)
levels = []          # (stem, filename, objects)
for f in files:
    levels.append((os.path.splitext(os.path.basename(f))[0].lower(),
                   os.path.basename(f), parse(f)))

# tag index per level (first wins, case-insensitive)
tagidx = []
for stem, fn, objs in levels:
    d = {}
    for j, (cls, props) in enumerate(objs):
        tag = next((v for (n, t, v) in props if n == "ObjectTag" and t == 1), "")
        if tag:
            d.setdefault(tag.lower(), j)
    tagidx.append(d)
all_tags = set()
for d in tagidx:
    all_tags |= set(d)
stem_to_level = {stem: i for i, (stem, fn, o) in enumerate(levels)}

JN1_VOCAB = {s.lower() for s in """ActivateBy ActivateButton ActivateObject ActivateObject0 ActivateObject1
ActivateObject2 ActivateObject3 ActivateObject4 CallObjectTag Next NextButton NextTrigger PickupLink
StartTrigger SwitchObject ToggleObject TalkTrigger0 TalkTrigger1 TalkTrigger2 TalkTrigger3 TalkTrigger4
CameraTarget CameraTarget0 CameraTarget1 CameraTarget2 CameraTarget3 CameraTarget4 CameraTarget5
CameraTarget6 CameraTarget7 AINewPos AIPatrol AITarget FaceObject IsA NextPatrolPoint PatrolPoint
PlayerControlled StartPoint TargetName""".split()}

SENTINEL_CANDIDATES = ("none", "null", "default", "nothing", "n/a", "na", "no", "-", "--",
                       "empty", "0", "unused", "notused", "nil", "void", "x")

# ---- per-property statistics ----
stats = collections.defaultdict(lambda: {
    "total": 0, "blank": 0, "sentinelish": collections.Counter(),
    "own": 0, "cross": 0, "nowhere": 0, "distinct": collections.Counter(),
    "nowhere_vals": collections.Counter(), "classes": collections.Counter(),
})

for li, (stem, fn, objs) in enumerate(levels):
    for j, (cls, props) in enumerate(objs):
        levelname = next((v for (n, t, v) in props if n == "LevelName" and t == 1), "")
        for (n, t, v) in props:
            if t != 1:
                continue
            s = stats[n]
            s["total"] += 1
            s["classes"][cls] += 1
            val = v.strip()
            if not val:
                s["blank"] += 1
                continue
            lv = val.lower()
            if lv in SENTINEL_CANDIDATES:
                s["sentinelish"][lv] += 1
                continue
            s["distinct"][val] += 1
            if lv in tagidx[li]:
                s["own"] += 1
            elif lv in all_tags:
                s["cross"] += 1
            else:
                s["nowhere"] += 1
                s["nowhere_vals"][val] += 1

rows = []
for name, s in stats.items():
    nonsent = s["own"] + s["cross"] + s["nowhere"]
    rows.append({
        "property": name, "text_occurrences": s["total"], "blank": s["blank"],
        "sentinelish": dict(s["sentinelish"]), "nonsentinel": nonsent,
        "own": s["own"], "cross": s["cross"], "nowhere": s["nowhere"],
        "own_pct": round(100.0 * s["own"] / nonsent, 1) if nonsent else 0.0,
        "match_pct": round(100.0 * (s["own"] + s["cross"]) / nonsent, 1) if nonsent else 0.0,
        "distinct_values": len(s["distinct"]),
        "top_nowhere": s["nowhere_vals"].most_common(8),
        "top_values": s["distinct"].most_common(5),
        "classes": s["classes"].most_common(6),
        "in_jn1_vocab": name.lower() in JN1_VOCAB,
    })
rows.sort(key=lambda r: (-r["nonsentinel"], r["property"]))
json.dump(rows, open(os.path.join(OUT, "propstats.json"), "w"), indent=1)

print(f"levels={len(levels)} objects={sum(len(o) for _,_,o in levels)} distinct_text_props={len(rows)} tags={len(all_tags)}")
print(f"{'property':28} {'occ':>5} {'blank':>5} {'nonS':>5} {'own':>5} {'cross':>5} {'now':>5} {'own%':>6} {'any%':>6} jn1")
for r in rows:
    if r["nonsentinel"] == 0 and not r["in_jn1_vocab"]:
        continue
    print(f"{r['property']:28} {r['text_occurrences']:5} {r['blank']:5} {r['nonsentinel']:5} "
          f"{r['own']:5} {r['cross']:5} {r['nowhere']:5} {r['own_pct']:6} {r['match_pct']:6} "
          f"{'Y' if r['in_jn1_vocab'] else ''}")
