"""Emits `src/AweMultitool/Assets/gam-classes-jn2.json` — the shipped JN2 class table.

Run the extraction chain first; this only shapes its output into the asset:

    python s1_survey.py && python s5_factory.py && python s6_rtti.py && python s7_art.py
    python s8_final.py && python s9_corpus_art.py && python s10_finish.py && python s11_span.py
    python s4.py && python mk.py
    python build-gam-classes-jn2.py

Corrections applied here, each from the adversarial verification pass (see README.md):

1.  **The `icons.omt` shape 3 binding is a false positive** and is dropped from `LOAD`, `STRT`,
    `3TRI`, `3TSP` and `3VOR`. Site `0x49d028` opens the container and calls a *virtual*
    (`call [edx+0xc8]`), not the shape fetch `0x4b2c80`, so the `3` is a method argument.
    `icons.omt` holds no `3DSh` chunks at all, so the binding could never have been satisfied.

2.  **`Canv` fetches are not shape fetches.** Two helpers were merged by the extractor: `0x4b2860`
    fetches `'Canv'` (a sprite) and `0x4b2c80` fetches `'3DSh'` (a mesh). Any binding naming a
    container that holds no shapes is re-filed as a sprite default. Every surviving shape id is
    checked against the container's own directory.

3.  **Ten compiled-in `SpriteIndex` defaults** the `mov [reg+0x594], imm32` scan attributed to no
    class. Each is corroborated by the corpus: every row of that class carries the same pair.

4.  **The editor-only flag** is what the engine actually tests before drawing a `.gam` sprite, not
    the container's name — `CEditor::ResetLevel` (`0x4a8ad0`) hides every object whose class stored
    1 into `CLocalGameObject+8`. Recorded here so the viewer can put those objects in its editor
    layer instead of the world.
"""
import hashlib, json, os, re, struct
import omtdir

OUT = os.path.dirname(os.path.abspath(__file__))
JN2 = os.path.join(
    os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")),
    "Sample", "Builds",
    "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)", "DATA1")
ASSET = os.path.join(
    OUT, "..", "..", "..", "src", "AweMultitool", "Assets", "gam-classes-jn2.json")

# Exact Neutron2.exe revision and constructor argument pairs independently read
# from the staged retail executable. Other extracted tags remain unverified.
VERIFIED_EXECUTABLE_SHA256 = "67ae58738ac508e7ec81ba4f25c8d4538ec34647383a70449c317faceefd4ceb"
VERIFIED_IDLE_REGISTRATIONS = {
    "3AIJ": ("jimmyidle.grn", "0x416f4e", "0x416af0"),
    "3CIN": ("cindyidle.grn", "0x42799f", "0x427600"),
}

# --- correction 1: the shared helper at 0x49c6a0 that fetches nothing ----------------------------
BOGUS_SHAPE_SITES = {"0x49d028"}

# --- correction 3: compiled-in SpriteIndex defaults the attribution pass missed ------------------
# code: (container, index, evidence site). Every one agrees with all of that class's corpus rows.
MISSING_SPRITE_DEFAULTS = {
    "3PAT": ("icons.omt", 6, "0x45c58d"),
    "3AIT": ("icons.omt", 9, "0x4180d9"),
    "3MCA": ("icons.omt", 7, "0x456f23"),
    "3SOU": ("icons.omt", 8, "0x470c1d"),
    "LOAD": ("icons.omt", 2, "0x48e46b"),
    "STRT": ("icons.omt", 5, "0x473853"),
    "3FAD": ("icons.omt", 9, "0x43127f"),
    "3MUS": ("icons.omt", 11, "0x458e87"),
    "3TEX": ("icons.omt", 9, "0x476905"),
    "3VOR": ("icons.omt", 1, "0x47a7df"),
    "3LEA": ("sprites.omt", 49, "0x44f17b"),  # correction 2: a Canv fetch, id 49, recorded as null
}

# --- correction 4: classes whose constructor raises the editor-only byte at object+0xd0 ----------
# Recovered by scanning each ctor for a store of 1 into [reg+0xd0]; listed rather than re-scanned
# because two of them (3SRO 0x4729d3, 3TSP 0x4775d5) sit past an int3 boundary that hides them
# from a naive per-function walk.
EDITOR_ONLY = [
    "3AIT", "3ARR", "3CAM", "3CHK", "3FAD", "3FOG", "3MCA", "3MUS", "3PAT",
    "3PIC", "3SOU", "3SRO", "3TEX", "3TRI", "3TSP", "3VOR", "LOAD", "STRT",
]

# Classes that install their own canvas and never read the row's SpriteDatabase/SpriteIndex. Their
# .gam values are stale editor markers (icons.omt id 4, the canvas named 'sprite').
IGNORES_GAM_SPRITE = ["3NEU", "3RED", "3LEA"]

# Classes that raise the editor byte and then show themselves again, so the flag is a starting state
# rather than a verdict. The value names the mechanism the viewer has to reason about.
#
# C3DArrow overrides slot 0x42c of its own vtable (0x4ce0c8) with 0x420710: it reads the counter its
# RequiredTask names (0x420724), matches ExactLevel at [this+0x5f8] or reaches RequiredLevel at
# [this+0x5f4], and calls ShowSprite (0x420743 / 0x42075f) or HideSprite (0x42076b). Its InitObject
# at 0x4205d0 registers exactly those three properties. Slot 0x3c0 (0x420640) bobs it with an fsin.
#
# The sequel's C3DCheckPoint is deliberately NOT here. The first game chained its checkpoints, each
# showing the next; this one dropped that. Its own overrides (slot 0x40 = 0x426fb0) log
# "Point checked for number %d" and write autosave.tsk, and no slot of its vtable reaches ShowSprite
# — the flags became invisible autosave volumes whose sprites.omt canvas is a leftover editor icon.
SELF_SHOWS = {"3ARR": "storyGate"}

# Per-class visibility gates beyond InitiallyVisible, each a property the class's CreateSprite
# tests. Recorded so the viewer can apply the engine's rule rather than guessing.
SPRITE_GATES = {
    "3PIC": {"property": "InitallyActive", "hiddenWhen": 0, "site": "0x45ed2c"},
    "3SRO": {"property": "InitiallyVisible", "hiddenWhen": 0, "site": "0x472b7e"},
    "3TSP": {"property": "InitiallyVisible", "hiddenWhen": 0, "site": "0x4777b2"},
    "3LIO": {"property": "Activated", "hiddenWhen": 0, "site": "0x4507e0"},
    "3ANI": {"property": "InitallyVisible", "hiddenWhen": 0, "site": "0x420020"},
}


def containers():
    """Chunk ids per type for every container in the install, for validating bindings."""
    out = {}
    omt = os.path.join(JN2, "omt")
    for name in os.listdir(omt):
        if not name.lower().endswith(".omt"):
            continue
        try:
            d = omtdir.read(os.path.join(omt, name))
        except Exception:
            continue
        out[name.lower()] = {t: {row[0] for row in rows} for t, rows in d.items()}
    return out


def rest_pose(files, suffixes):
    """The likeliest rest pose: a '...base' or '...stop' name, else the shortest."""
    if not files:
        return None
    def rank(name):
        stem = os.path.splitext(name)[0].lower()
        for i, suffix in enumerate(suffixes):
            if stem.endswith(suffix):
                return (i, len(name), name.lower())
        return (len(suffixes), len(name), name.lower())
    return sorted(files, key=rank)[0]


def verified_idle_registrations(code, art_entry, executable_sha256):
    """Retain only independently verified IDLE argument pairs from the exact executable revision.

    This preserves the extractor's tag/file/site evidence without deriving roles
    from filenames or treating every recovered registration as verified.
    """
    expected = VERIFIED_IDLE_REGISTRATIONS.get(code)
    if executable_sha256 != VERIFIED_EXECUTABLE_SHA256 or expected is None:
        return []
    mesh, site, function = expected
    matches = [row for row in art_entry.get("animations", [])
               if (row.get("anim"), row.get("mesh"), row.get("site"), row.get("fn")) ==
               ("IDLE", mesh, site, function) and not row.get("sharedWith")]
    if len(matches) != 1:
        raise ValueError(f"{code}: verified IDLE registration is missing or ambiguous in art.json")
    row = matches[0]
    return [{"tag": row["anim"], "file": row["mesh"], "site": row["site"],
             "function": row["fn"], "verified": True}]


def main():
    factory = json.load(open(os.path.join(OUT, "factory.json")))
    art = json.load(open(os.path.join(OUT, "art.json")))
    skies = json.load(open(os.path.join(OUT, "skies.json")))
    executable = os.path.join(JN2, "Neutron2.exe")
    with open(executable, "rb") as source:
        executable_length = os.fstat(source.fileno()).st_size
        executable_sha256 = hashlib.file_digest(source, "sha256").hexdigest()
    have = containers()

    editor_only = set(EDITOR_ONLY)
    ignores = set(IGNORES_GAM_SPRITE)
    classes, notes = [], []

    for row in sorted(factory["classes"], key=lambda r: r["code"]):
        code = row["code"]
        a = art.get(code, {})
        entry = {
            "code": code,
            "class": row["class"],
            "ctor": row["ctorVa"],
        }

        # Shape bindings, after dropping the false positive and anything the container cannot serve.
        for shape in a.get("omtShapes", []):
            if shape.get("site") in BOGUS_SHAPE_SITES or shape.get("shapeId") is None:
                continue
            held = have.get(shape["container"].lower(), {})
            if shape["shapeId"] not in held.get("3DSh", set()):
                if held:  # a container we have and can check: this is not a shape fetch
                    notes.append(
                        f"{code}: {shape['container']}#{shape['shapeId']} is not a 3DSh chunk, dropped")
                    continue
            entry["omt"] = shape["container"]
            entry["omtIndex"] = shape["shapeId"]
            break

        if (mesh := rest_pose(a.get("ase", []), ("stop",))) is not None:
            entry["ase"] = mesh
        if (aseAll := a.get("ase")):
            entry["aseFiles"] = sorted(aseAll, key=str.lower)

        # Granny: the engine's own skinned meshes. 'base' is the bind pose the animations drive.
        if (grn := rest_pose(a.get("granny", []), ("base", "stop"))) is not None:
            entry["grn"] = grn
            entry["grnFiles"] = sorted(a["granny"], key=str.lower)

        registrations = verified_idle_registrations(code, a, executable_sha256)
        if registrations:
            if any(registration["function"] != entry["ctor"] for registration in registrations):
                raise ValueError(f"{code}: verified animation constructor differs from the class table")
            entry["animationRegistrations"] = registrations

        # The compiled-in sprite default, corrected.
        sprite = None
        if code in MISSING_SPRITE_DEFAULTS:
            container, index, _site = MISSING_SPRITE_DEFAULTS[code]
            sprite = (container, index)
        else:
            for candidate in a.get("spriteDatabase", []):
                if candidate.get("defaultSpriteIndex") is not None:
                    sprite = (candidate["container"], candidate["defaultSpriteIndex"])
                    break
        if sprite is not None:
            entry["sprite"] = sprite[0]
            entry["spriteIndex"] = sprite[1]

        if code in editor_only:
            entry["editorOnly"] = True
        if code in ignores:
            entry["ignoresGamSprite"] = True
        if (gate := SPRITE_GATES.get(code)) is not None:
            entry["spriteGate"] = gate["property"]
        if (how := SELF_SHOWS.get(code)) is not None:
            entry["selfShows"] = how

        classes.append(entry)

    known = {row["code"] for row in classes}
    for code in sorted((editor_only | ignores | set(SELF_SHOWS) | set(SPRITE_GATES)) - known):
        notes.append(f"{code}: flagged but absent from the factory")

    level_skies = {
        stem.lower(): sky
        for stem, sky in skies["levelSkies"].items()
        if sky is not None
    }

    # JN2 reuses one container across several entity files (Level5d/5e -> level5.omt), so the
    # <stem>.gam / <stem>.omt pairing that holds in JN1 is not enough here.
    level_containers = {
        stem.lower(): per["levelContainer"]
        for stem, per in skies["evidence"]["perLevel"].items()
        if per.get("levelContainer")
    }

    asset = {
        "game": "jn2",
        "title": "Jimmy Neutron vs. Jimmy Negatron",
        "executable": "Neutron2.exe",
        "executableSha256": executable_sha256,
        "executableLength": executable_length,
        "classes": classes,
        "levelSkies": level_skies,
        "levelContainers": level_containers,
    }

    with open(ASSET, "w", newline="\n") as f:
        json.dump(asset, f, indent=1)
        f.write("\n")

    print(f"{len(classes)} classes -> {os.path.normpath(ASSET)}")
    print(f"  with a shape   : {sum(1 for c in classes if 'omt' in c)}")
    print(f"  with an .ase   : {sum(1 for c in classes if 'ase' in c)}")
    print(f"  with a .grn    : {sum(1 for c in classes if 'grn' in c)}")
    print(f"  with a sprite  : {sum(1 for c in classes if 'sprite' in c)}")
    print(f"  editor-only    : {sum(1 for c in classes if c.get('editorOnly'))}"
          f", of which self-showing: {sum(1 for c in classes if c.get('selfShows'))}")
    print(f"  level skies    : {len(level_skies)}, containers: {len(level_containers)}")
    for note in notes:
        print("  note:", note)


if __name__ == "__main__":
    main()
