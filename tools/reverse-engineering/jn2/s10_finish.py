"""Merge the corpus-driven art evidence into art.json and write factory.json's notes."""
import json, os, collections

OUT = os.path.dirname(os.path.abspath(__file__))
art = json.load(open(os.path.join(OUT, "art.json")))
ca = json.load(open(os.path.join(OUT, "corpus_art.json")))
fac = json.load(open(os.path.join(OUT, "factory.json")))
pal = json.load(open(os.path.join(OUT, "palette.json")))

for code, d in art.items():
    c = ca.get(code)
    d['corpusArt'] = ({'props': c['_props'],
                       'grn': sorted(c.get('.grn', {})),
                       'ase': sorted(c.get('.ase', {})),
                       'omt': sorted(c.get('.omt', {})),
                       'png': sorted(c.get('.png', {}))} if c else None)
    d['grannyBound'] = bool(d['granny']) or bool(c and c.get('.grn'))
    d['dataDrivenArt'] = bool(c)

# artKind refinement: a class whose rows carry .grn properties is granny-bound at runtime
for code, d in art.items():
    if d['artKind'] != 'granny' and d['corpusArt'] and d['corpusArt']['grn']:
        d['artKind'] = 'granny'
        d['grannyBound'] = True

json.dump(art, open(os.path.join(OUT, "art.json"), "w"), indent=1)

for c in fac['classes']:
    c['artKind'] = art[c['code']]['artKind']
    c['grannyBound'] = art[c['code']]['grannyBound']

sec = collections.Counter(r[1] for r in pal)
fac['paletteSectionCounts'] = {str(k): v for k, v in sorted(sec.items())}
fac['notes'] = (
 "FACTORY. Every .gam entity in JN2 is created by ONE function, __fastcall-ish "
 "CreateObjectFromCode(fourCC) at 0x4912d0..0x49590a (file 0x912d0..0x9590a). It takes the "
 "big-endian fourCC in eax ([esp+0x14] on entry) and MSVC lowered the switch to a binary search: "
 "interior nodes are `3D <fourCC>` (cmp eax,imm32) + jg/je, leaf chains are `2D <fourCC>` "
 "(sub eax,imm32) followed by `83 E8 <delta>` runs, so 11 codes never appear literally and must be "
 "recovered by accumulating the deltas. 162 codes reach a creation block; the default arm at "
 "0x4957dd pushes \"ERROR: Creating invalid object\" (0x53dcbc). Each block is uniform: "
 "`push <sizeof>; call 0x4b3aa0 (operator new); add esp,4; mov [esp+0x1c],eax; mov [esp+0x14],<classId>; "
 "cmp eax,ebx; je skip; push 1; mov ecx,eax; call <ctor>` and then falls into a shared registration "
 "tail that does `push \"<CClassName>\"; lea esi,[eax+0xC0]; push <sizeof>; jmp 0x4958ef` -> "
 "call 0x463890.  So the ctor VA, the sizeof, a dense engine class id (0..177, unique across all 162) "
 "and a printable class-name literal all come straight out of the block. C3DSphere's two codes 3SPH "
 "(id 4) and 3SPR (id 5) share one tail at 0x493e03, so both really do construct C3DSphere. "
 "All 87 corpus class codes are covered; the 27 the earlier census called 'missing' were never missing "
 "from the factory at all. "
 "IDENTITY. Each ctor installs its own vtable; the vtable's [-4] slot is an MSVC RTTI "
 "CompleteObjectLocator whose type descriptor gives .?AVC3DXxx@@. RTTI agrees with the name literal "
 "for 160/162 cases; the two disagreements are 3PTE (literal \"CPtero\", RTTI C3DPtero - RTTI and the "
 "palette both say C3DPtero, so C3DPtero is used) and MELE/CMENUELEMENT which has no RTTI'd vtable. "
 "The 'class' field below is the RTTI name where one exists. "
 "THE 97-RECORD TABLE. It is not a registry and it is not the factory: it is the third section of a "
 "single {char[4] fourCC, char[32] name} array of stride 0x24 that actually starts at 0x53c618 "
 "(file 0x13c618) and ends with an 0xFFFFFFFF sentinel at 0x53d7f4. The array has three sections "
 "separated by '----'/'-------' rows: 24 character/AI classes (0x53c618..0x53c954), 4 Neutron-family "
 "classes (0x53c99c..0x53ca08), then the 97 alphabetical C3DArrow..C3DYokDoor rows at 0x53ca50 that "
 "the earlier census mistook for the whole table - 125 rows in all. Anchoring at 0x53ca50 is what hid "
 "the other 28 codes. Its purpose is a name->fourCC lookup: the loop at 0x4a6cae/0x4a9dfa walks it with "
 "stride 0x24 until -1, strcmp's the name field (call 0x4c4520) against a requested name, and passes the "
 "matching fourCC to the factory (call 0x4912d0 at 0x4a6d01) - an editor/console 'create object by name' "
 "palette layered over the same factory. Ten palette names are stale relative to the ctor/RTTI names "
 "(3FOG C3DFog vs C3DFogTrigger, 3SPR C3DSprite vs C3DSphere, 3SCR C3DScreen vs C3DLabScreen, "
 "3SUB C3DSub vs C3DMiniSub, 3TRO C3DTrophy vs C3DVRTrophy, 3MCA C3DMultiCutScene vs "
 "C3DMultiCutSceneCamera, 3SWN C3DDoorSwing vs C3DSwingDoor, 3SAI C3DSailboat vs C3DSailBoat, "
 "LOAD C3DLoadLevel vs CLoadLevel, 3SPH's row is right but its factory case shares C3DSphere with 3SPR). "
 "A further table of the same shape sits immediately after it at 0x53d818: 30 rows of "
 "{level fourCC, 'levelN.gam'} (LEV1->Level1.gam .. VR02->VR02.gam), also -1 terminated. "
 "EXTRAS. 38 factory codes are not in the palette: the per-level CLevelNNGame classes "
 "(LEV1/LV1A/L1_A/L5B1/LV2B/LV4A-D/LV5A-F/LEV6/LV6A/LEV7/VR01/VR02/LPRO), engine primitives "
 "3POL/3SKY/3TER/3VEH/3WHE/3CUB/3SHA/3SHO/3SBB/3WBL/3EPR/3DAI/3GOD, and the UI/logic classes "
 "MELE/TRIG/TRIT/WAYP. None of them occur in the .gam corpus. "
 "The only palette row with no factory case is 3CML/C3DCamel (row at 0x53cbdc): the immediate '3CML' "
 "occurs nowhere in .text, so the class was cut before ship - it is the single entry in 'unmatched'. "
 "ART. See art.json, keyed by the same codes."
)
json.dump(fac, open(os.path.join(OUT, "factory.json"), "w"), indent=1)

k = collections.Counter(d['artKind'] for c, d in art.items() if d['corpusRows'])
print("corpus artKinds:", dict(k))
print("granny-bound (any evidence):", sorted(c for c, d in art.items() if d['grannyBound']))
print("granny-bound corpus classes:", sorted(c for c, d in art.items() if d['grannyBound'] and d['corpusRows']))
print("classes:", len(fac['classes']), "unmatched:", len(fac['unmatched']))
