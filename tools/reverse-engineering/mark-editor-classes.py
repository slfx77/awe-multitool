"""Marks the editor-only classes in `src/AweMultitool/Assets/gam-classes.json`, in place.

An entity's `.gam` sprite is not drawn just because it names a container. The level loader —
`CEditor::ResetLevel`, `0x46e570` in `Neutron.exe` and `0x4a8ad0` in `Neutron2.exe` — walks every
object it created and hides the ones whose class raised the editor-only byte at `object+0xd0` in its
constructor. Those are the markers the designers worked with and the player never saw: triggers,
patrol points, camera nodes, checkpoints, load and start points.

The byte is what the engine tests; the container name is not. The first game hides two classes that
name `sprites.omt` and therefore slipped past a name-based filter — `C3DArrow` (canvas `arrow`) and
`C3DCheckPoint` (canvas `flag`).

Run after `extract-gam-classes.py`, like `fix-class-textures.py`: the table must exist first. Reads
the pristine `Sample/Backups/Neutron.exe.orig`, and also stamps the game identity the tool uses to
tell an install of this game from an install of its sequel.
"""
import json, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pe
from capstone import Cs, CS_ARCH_X86, CS_MODE_32

HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.path.join(HERE, "..", "..", "Sample", "Backups", "Neutron.exe.orig")
ASSET = os.path.join(HERE, "..", "..", "src", "AweMultitool", "Assets", "gam-classes.json")

EDITOR_BYTE = 0xd0
MAX_CTOR_BYTES = 0x4000

b, base, secs = pe.load(EXE)
md = Cs(CS_ARCH_X86, CS_MODE_32)
md.detail = False


def raises_editor_byte(ctor_va):
    """Whether the constructor stores 1 into [reg+0xd0].

    Both encodings occur. `C3DPickupItem` writes it through `al` (`mov eax, 1` far above the store),
    which is why this tracks the register rather than matching an immediate store alone.
    """
    off = pe.va2off(secs, base, ctor_va)
    if off is None:
        return False

    al_is_one = False
    for ins in md.disasm(b[off:off + MAX_CTOR_BYTES], ctor_va):
        if ins.mnemonic == "int3":
            break

        op = ins.op_str
        if ins.mnemonic == "mov" and op.startswith(("eax, 1", "al, 1")) and op.rstrip() in ("eax, 1", "al, 1"):
            al_is_one = True
            continue

        # Any other write to eax/al invalidates the tracked value.
        if ins.mnemonic in ("mov", "xor", "lea", "add", "sub", "movzx", "call") and op.startswith(("eax", "al")):
            al_is_one = ins.mnemonic == "call" and al_is_one

        if ins.mnemonic == "mov" and f"+ 0x{EDITOR_BYTE:x}]" in op and op.startswith("byte ptr ["):
            value = op.split(",", 1)[1].strip()
            if value == "1" or (value == "al" and al_is_one):
                return True

    return False


def main():
    with open(ASSET) as f:
        data = json.load(f)

    marked = []
    for entry in data["classes"]:
        ctor = entry.get("ctor")
        if ctor and raises_editor_byte(int(ctor, 16)):
            entry["editorOnly"] = True
            marked.append(entry["code"])
        else:
            entry.pop("editorOnly", None)

    # Classes that install their own canvas and never read the row's SpriteDatabase: the atoms and
    # the leaves, whose rows carry an icons.omt editor marker instead of the art the game draws.
    for entry in data["classes"]:
        if entry["code"] in ("3NEU", "3RED", "3LEA"):
            entry["ignoresGamSprite"] = True

    # Per-class visibility gates the assembler applies on top of InitiallyVisible.
    gates = {"3PIC": "InitallyActive", "3ANI": "InitallyVisible"}
    for entry in data["classes"]:
        if (gate := gates.get(entry["code"])) is not None:
            entry["spriteGate"] = gate

    # Classes that raise the editor byte and then show themselves again, so the flag describes how
    # they start rather than whether the player sees them. The value names the mechanism.
    #
    # C3DArrow overrides slot 0x424 of its own vtable (0x490950, RTTI .?AVC3DArrow@@) with the
    # routine at 0x40f620: it reads the RequiredTask counter, compares against ExactLevel
    # (0x40f647, equality) or RequiredLevel (0x40f670, >=), and forces the hide counter to zero on a
    # pass (0x40f65c / 0x40f685) or raises it on a failure (0x40f697). Those are the three properties
    # its InitObject registers at 0x40f518 / 0x40f532 / 0x40f54c. The hook is broadcast by
    # SetTaskLevel (0x45f990, dispatch at 0x45fbd9) to every object whose TaskName matches, so an
    # arrow re-evaluates as the story moves. Slot 0x3c4 (0x40f560) bobs it and paints it at half
    # alpha: a semi-transparent billboard over a door, not a gizmo.
    #
    # C3DCheckPoint shows the NEXT checkpoint rather than itself: slot 0x40 (0x4144c0) hides itself
    # via the hide helper 0x414b00, resolves the object its +0x520 names with FindObjectByName
    # (0x474070), checks IsA('C3DCHECKPOINT') at 0x414a76 and shows it at 0x414a83 through the show
    # helper 0x414ae0. Slot 0x40 is the generic activate, reached from 0x476080. One flag stands lit
    # at a time. (The sequel dropped this: its checkpoints are silent autosave volumes — 0x426fb0
    # logs "Point checked for number %d" and writes autosave.tsk, and no slot of its vtable shows.)
    self_shows = {"3ARR": "storyGate", "3CHK": "activation"}
    for entry in data["classes"]:
        if (how := self_shows.get(entry["code"])) is not None:
            entry["selfShows"] = how

    stamped = {
        "game": "jn1",
        "title": "Jimmy Neutron: Boy Genius",
        "executable": "Neutron.exe",
        "classes": data["classes"],
        "levelSkies": data["levelSkies"],
    }

    with open(ASSET, "w", newline="\n") as f:
        json.dump(stamped, f, indent=1)
        f.write("\n")

    print(f"{len(marked)} editor-only classes: {' '.join(sorted(marked))}")
    print(f"wrote {os.path.normpath(ASSET)}")


if __name__ == "__main__":
    main()
