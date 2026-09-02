# AWE Games formats: `.gam`, `.tsk`, and the `mCTy` chunk

**Status:** all three are solved. Every `.gam` parses to its exact byte length with its trailing
checksum verified, all three 2001-era `.tsk` files account for every byte, and every `mCTy` chunk
in all 100 containers parses exactly. What remains open is listed at the end — semantics of a few
fields the shipped binaries provably never read.

## Summary

Three formats in *Jimmy Neutron: Boy Genius* are **not** part of Open Media Toolkit. They are AWE
Games' own layer on top of it, and no public documentation of any kind exists for them — the OMT
v2.5.0 SDK contains no `.gam`, no `.tsk`, and no `mCTy`. Everything below was recovered from the
shipped data.

`mCTy` sits alongside genuine OMT chunk types in the directory, but nothing in the shipped game
registers or reads it: the four `OMediaDataBase::register_object()` call sites in `Neutron.exe`
(`0x40e29a`, `0x42fd0e`, `0x4436a6`, `0x475f04`, all through IAT slot `0x48d1b0`) register exactly
`Canv`, `3DSh`, `3DMa`, `A3dm` and `Wave` — never `mCTy`. It is output of the AWE authoring tool
that the game only carries.

All three are big-endian, matching the OMT container they live beside.

---

## `.gam` — level and entity data

35 files, `gam/Level*.gam`, `gam/VR0*.gam`, holding 3,299 objects across 93 class codes and 244
distinct property names. All 35 parse to their exact byte length.

```
char[4]  levelId          // 'LEV1', 'LV1A', 'VR01' — the level's own id, not a constant magic
u32      objectCount

repeat objectCount:
    char[4]  classCode    // '3JIM', '3TRE', '3PIC', …
    u32      propertyCount
    repeat propertyCount:
        u8    nameLength
        char  name[nameLength]
        u32   type
        u32   size
        byte  value[...]  // see the table; type 1 stores 1 + size bytes, everything else stores size
    u32      checksum     // additive, over the value words — see below
```

Three things here are easy to get wrong, and each one desynchronises the whole stream:

- **The four-character header is per level, not a magic.** There is nothing constant to validate
  against; the structure parsing cleanly to the end of the file is the only check available.
- **The second word is an object count, not a byte size.** Objects are grouped and self-delimiting;
  they are not a flat property stream to be re-segmented at each `ObjectTag`.
- **Every object ends with a checksum word.** A 32-bit wrapping sum of the raw big-endian value
  word of every type 2, 3, 4 and 6 property — strings contribute nothing, floats are summed as
  their IEEE bit pattern, not their numeric value. It reproduces all 3,299 trailers in the corpus
  exactly, and the four property-less `3DAI` stubs carry `0x00000000`, the empty sum.

Value types. The codec is one shared `read_class` at `0x473b30` (vtable slot `+0x004` in all 204
entity vtables; the editor's `write_class` is compiled in too, at `0x473960`, slot `+0x008`). It
dispatches on the type through seven-entry jump tables guarded by `cmp eax, 6 / ja` (`0x473bc7`
known-property path, `0x473d0a` unknown-property path), so **0–6 is the entire type space**, and
the engine's own names for the codes come from its error strings:

| Code | Engine name | Encoding | Uses |
|---:|---|---|---:|
| 0 | `EDIT_NONE` | no payload; `size` must be 0 | 0 |
| 1 | `EDIT_ALPHA` | `u8 length` then that many characters; `size` repeats the length | 22,505 |
| 2 | `EDIT_BOOL` | 32-bit, big-endian; the boolean is the last byte | 3,295 |
| 3 | `EDIT_FLOAT` | IEEE-754 32-bit, big-endian | 26,965 |
| 4 | `EDIT_SPECIFIC` | 32-bit, big-endian | 4 |
| 5 | — | no payload; `size` unchecked | 0 |
| 6 | `EDIT_LONG` | 32-bit, big-endian | 31,275 |

Type 6 carries integers, booleans and four-character codes alike: `ObjectID` holds `'3TRE'` where
`SpriteIndex` holds a chunk number. Type 2 appears only on `RotateToDest`, exactly once per object;
type 4 only on `LightType`, four times in the whole game, every value zero — on the wire types 4
and 6 are identical, and `EDIT_SPECIFIC` is an editor distinction the file does not encode.

Codes 0 and 5 carry nothing: both writer cases jump to one shared body at `0x4739c7`, which emits
size 0 and no value, and neither reader case consumes anything past the size. Neither is ever
registered — the ~316 `AddProperty` sites in `.text` use only 1, 2, 3, 4 and 6, matching the
shipped data. Code 5 has no name string anywhere in the binary; sharing `EDIT_NONE`'s writer reads
like an editor-only pseudo-type, but that is inference. (A trap for anyone re-running that census:
`AddProperty` takes a fourth argument, always `push 0`, ahead of the type — a naive three-push
pattern match eats the previous registration's trailing zero and reports phantom type-0 sites.)

`EDIT_BOOL` is not a packed byte quartet. The reader uses `operator>>(int&)` and writes the full
dword to the member address the class registered — for `RotateToDest` an unaligned byte member at
`this+0x0A` (`0x470427`), so the write also captures three neighbouring bytes. The file's last byte
is the boolean (3,094 false, 201 true); the leading three are struct spill taking 50 distinct
values. That garbage is summed into the checksum like everything else, and the corpus still
verifies — confirmation the sum is over the stored words verbatim.

One more registration subtlety: the type is per class, not per name. `DeactivateInv` is registered
as type 6 on some classes (218 objects) and as type 1 on others (23 objects, each a one-character
string) — an importer building a global name→type map mis-parses those 23.

**A parser must fail loudly on a type code outside 0–6.** The engine does not: both default paths
log `ERROR: invalid type reading variable %s in object %s` and continue *without* skipping `size`
bytes, desynchronising the rest of the stream — its only symptom the checksum failing. (Another
fingerprint for matching this codec in other AWE titles: the reader's type-1 length-mismatch error
at `0x4f6348` says "…EDIT_ALPHA **writing** variable…" even though it fires during load.)

### The trailing word is a checksum

`CEditor::LoadGame` reads only the fourCC of each object and hands the stream to `read_class`,
which zeroes an accumulator (`xor ebp, ebp` at `0x473b54`) and, after each type 2/3/4/6 property,
adds the freshly decoded 32-bit word to it (`add ebp, […]` at `0x473c4f`, `0x473c6e`, `0x473c89`,
`0x473cb2`, and their unknown-property twins). Type 1 has no add, and types 0 and 5 read nothing.
When the property loop ends it reads one more big-endian long (`0x473e54`) and compares
(`cmp ebp, eax`, `0x473e5c`); a mismatch logs

    ERROR: Cheat warning: Invalid FILE checksum

(string `0x4f6188`) and loading continues — the value is never stored and has no other consumer.
`write_class` mirrors it exactly, so a tool that rewrites a `.gam` must recompute the word or the
game will log that warning on every touched object. Type 4's participation is proven by the
disassembly alone: all four corpus values are zero, so the data cannot distinguish summing
{2,3,4,6} from {2,3,6}.

### What a `.gam` can resolve on its own

Every object carries `ObjectTag`, `ObjectID`, `PositionX/Y/Z`, `RotationX/Y/Z`, `TaskName` and
`Debug`; four of the 3,299 are empty stubs with no properties at all. Positions are in the same
world coordinates as the container's geometry, so they need the same Z negation on import.

Two property pairs point at real data rather than at engine internals:

- `SpriteDatabase` + `SpriteIndex` — a sibling `.omt` filename and a **chunk id** inside it (not a
  directory position). 2,648 objects carry one. `sprites.omt` and `permanenticons.omt` hold world
  art; `icons.omt` holds editor markers for logic objects that were never drawn in the game.
- `SoundDatabase` + `SoundIndex` — the same arrangement for `Wave` chunks.

`SpriteSize` is the billboard's height in world units, measured about the entity's position rather
than from its base. A `3TRE` with `SpriteSize` 500 at y = 564 spans 314 to 814, and its trunk mesh
tops out at 350 — the canopy overlaps the trunk by the width of a branch. This holds across every
tree in level1: bottoms land between 294 and 325 against trunk tops near 350, which no other
anchoring convention reproduces.

Sprite references resolve completely, with a single exception: `C3DLEAVES` in `Level1.gam` asks
`icons.omt` for chunk 45, and that container holds only ids 0 to 11. It is an editor marker, so
nothing visible is lost.

**`.gam` rarely names a mesh.** 78 objects carry a direct reference — `OmtDatabase` + `OmtIndex`
(a container and a `3DSh` chunk id: the doors, `C3DOmtObj` and `C3DAIOmtObj`) or `ASEFile` (15
objects, mostly doors, optionally with a `PNGFile` skin). For everything else, entity geometry
comes from the C++ class behind the fourCC, and the binding lives only in `Neutron.exe` — see the
next section.

Two entity files have no matching container: `Level3B.gam` and `Level3E.gam`, four objects each.

### The wiring between entities

Beyond art, an object's text properties carry the scripting layer: the tags of other entities.
Exactly forty property names do this — the census that established the list matters, because the
look-alikes carry other vocabularies entirely (`TargetAnim0`–`7`, `WaitAnim` and `ActivateAnim`
name animation clips, `RequiredTask` a task):

- **Triggers and activation** — `ToggleObject`, `ActivateObject` (+`0`–`4`), `ActivateBy`,
  `ActivateButton`, `NextTrigger`, `StartTrigger`, `Next`, `NextButton`, `SwitchObject`,
  `TalkTrigger0`–`4`, `PickupLink`, `CallObjectTag`.
- **Camera sequences** — `CameraTarget` and `CameraTarget0`–`7`.
- **AI movement and attention** — `NextPatrolPoint`, `PatrolPoint`, `AIPatrol`, `AINewPos`,
  `AITarget`, `FaceObject`, `StartPoint`, `TargetName`, `PlayerControlled`, `IsA`.

Across the 35 files these carry 2,579 references once the placeholders are set aside — `none`
(5,645 occurrences corpus-wide), `NULL` (161), the empty string, and `default` (122), which is
`NextTrigger`'s "chain ends here": it appears only on that property and no entity in the game
carries it as a tag. Tag matching must be case-insensitive — the same files write `JIM1`, `Jim1`
and `jim1` for one entity — and under that rule 2,430 resolve inside their own level, the only
lookup the running game can perform. Jimmy is the hub: 57 references in `Level1.gam` alone point
at `JIM1`.

Of the rest, 70 resolve in another level and 79 in no level's data — but only a minority of those
are stale. 39 name `c3dgoddard`: no `.gam` row places Goddard (every Goddard-ish row is a trigger
or waypoint *about* him), because he is spawned in code beside Jimmy — one of the three
"load only one" classes — so those references are live wiring a data-only resolver cannot see.
Around twenty are typos and renames the near-miss is obvious for (`fyoy1`→`fyok1`,
`carashpod`→`crashpod`, `zap2`→`azap2`); `NextPatrolPoint` values `SCAN` and `WAIT` look like
engine keywords in `default`'s family, unverified; and only the last ~15 are genuinely cut — a
`crashsmoke` effect, trimmed patrol waypoints, camera targets never placed. One `LOAD` in
`level4.gam` even carries `StartPoint level1.gam`, a filename where a spawn tag belongs.
The cross-level ones are mostly the door idiom: a `LOAD` object pairs `LevelName level2b.gam` with
`StartPoint startlv2b`, and the start point lives in the destination file. A resolver should try
the level the object's own `LevelName` names before searching everywhere — `startlv2b` exists only
in `Level2b.gam`, but `yoke4` (a `Level3.gam` door) exists in several levels and only the
`LevelName` hint picks `level1e.gam` correctly.

`GamScriptCatalog` implements this resolution for the Scripts tab, and its corpus tests pin every
count above. It also classifies what a failed lookup means: `c3dgoddard` references are reported as
resolving to the code-spawned class rather than dangling, the patrol values (`SCAN`, `WAIT`,
`AIPatrol turn`) as suspected keywords, and only the remaining 35 as genuinely stale.

### The entity class tables inside `Neutron.exe`

Three structures in the executable finish what the data alone cannot say. All three are recovered
by `tools/extract-gam-classes.py` and ship as `src/AweMultitool/Assets/gam-classes.json`.

**The class registry** (VA `0x4f2928`): an array of `{char[4] code, char[32] name}` records at
stride 0x24, 121 of them plus one `----` separator. This is the engine's own mapping from a
`.gam` fourCC to its class — `3PHO` → `C3DPhoneBooth`, `3ROK` → `C3DRock`, `LOAD` →
`C3DLoadLevel`. Codes never appear in the binary as strings; the factory compares them as
big-endian integers.

**The Neutron pickups never declare their own art.** All 294 `C3DNeutron` (`3NEU`) and 70
`C3DRedNeutron` (`3RED`) collectibles carry `SpriteDatabase: icons.omt, SpriteIndex: 4` — their
*editor placement icon*. A viewer that trusts the declaration files every atom in the game under
the editor-marker layer and shows none of them. The real art is compiled into the classes: both
constructors (`0x4329a0`, `0x43c370`) bind `sprites.omt` canvases 0–12 at half opacity — ids 0–7
are the `bneu0000`–`bneu0007` idle spin, ids 8–12 the `neut0009`–`neut0013` collection burst — and
the red variant is the same art tinted (1.0, 0.2, 0.2). The spin rate comes from the sprite base's
`update_logic` (`0x441f70`): 20 angle units per millisecond around the 16384-unit circle, one
revolution every 819 ms. `LevelAssembler` places the eight idle frames as a flipbook the viewer
cycles; the burst frames are the pickup's death and a level view never shows them.

**`scooter.omt` is cut content, and its wheel really does sit at the origin.** The container holds
the Goddard-scooter body (`goddard01`) plus a single `wheel` shape authored around (0, 0, 0) — a
parts kit, not an assembled model. Its owner is `C3DJeep` (code `3JEE`, constructor `0x4211a0`),
which binds `omt\scooter.omt` as its database and stops there: no `.gam` in the game places a
`3JEE`, and the class's code contains no wheel positioning — no second wheel instance, no axle
offsets. A viewer that shows the wheel inside the deck is showing exactly what shipped; there is
no faithful assembly to recover because the vehicle was never finished.

**Constructor art.** The entity factory (a `cmp eax, '<code>'` compare tree around VA `0x45a600`,
lowered to `sub eax` deltas for nearby codes) yields each class's constructor, and the constructor
names its compiled-in art:

```
push "phone.omt" ; call strdup ; mov [this+4A8], eax    ; the class's container
... 6A 06 ; push eax ; call load                        ; the 3DSh chunk id inside it
```

18 classes load a container shape this way — the phone booth (`phone.omt` shape 0), rocks
(`objectslevel5a.omt` shape 10, `rock03`), trash cans (`objects.omt` shape 4, `trash02`), the
merry-go-round, sailboat, turrets. 54 more register `.ASE` meshes instead and join the table in
`ase-classes.json`. Classes with neither are logic objects with no body.

**Level skies, and what picks the time of day.** Each level-loader function (vtable slot `+0xb4`)
pushes its sky container beside its own; the sky is ordinary `3DSh` geometry the engine keeps
centred on the camera, which is why a viewer must exclude it from framing and draw it without
depth. The three-way `bluesky3.omt`/`dusksky.omt`/`nightsky.omt` choice is a virtual call, not a
global: the loader calls `vtbl+0x15c` and switches on 0/1/2. Every level and VR class inherits one
implementation of that slot from `CJimmyGame`, at `0x44df50`, whose entire body is
`GetTask("SCENE")` against two constants — **below 250 is day, 250–319 dusk, 320 and up night**.
There is no other time-of-day state: the sky is a pure function of the `scene` story counter,
which starts at 30, is advanced by exact-equality-guarded story handlers (the dusk step is Judy's
`230 → 250` at `0x42b5cb`, the night step Sheen's `310 → 320` at `0x43fceb`), and rides the `.tsk`
save (`LoadTask`'s `SetTask` call at `0x460ce2` is the one unconstrained writer). The choice is
made once, at level load — pushing `scene` past a threshold changes nothing until a level is
re-entered.

Only five loaders consult the getter; the sky-name string references partition all 27 level
classes exactly:

| Levels | Sky | What is actually seen |
|---|---|---|
| `level1`, `level2`, `level2b`, `level4` | three-way | `level1` shows all three across a playthrough (its gates span 65–320). `level2`/`level2b`'s authored content tops out at scene 280/260 — day and dusk; night only if the player backtracks after 320, which nothing in the data evidences. `level4` runs 180–380: all three. |
| `level4c` | three-way | night only — its content is gated `RequiredLevel` 460–480, so the day and dusk arms never execute. |
| `level3`, `3a`–`3e`, `level4a`, `level4d` | hard-coded `nightsky.omt` | night, unconditionally — no branch at all. |
| `level5` | `skylevel5.omt` | the alien sky, no time of day. |
| `level7`, `level1d`–`1f` | `space.omt` | space, no time of day. |
| `level1a/1b/1c`, `level2a`, `level4b`, `level5a/5b`, `level6/6a`, the VR rooms | none | interiors create no sky element. |

That is the story on screen: Retroville is daylit for the first two thirds, turns to dusk when
Judy's scene at 250 ends, and is night from 320 — when the Yokian ship arrives, the parents are
taken (`level4c`, 460–480), and the rescue plays out. One authoring quirk: `level4a` (the Candy
Bar) hard-codes `nightsky` at `0x4530c2` although its own content (`C3DHUGH`) is gated
`RequiredLevel 100` — authored for a daylight visit. A related dead end: the level byte `+0x5b4`,
set to 1 by shared init and cleared only inside the five three-way night branches, has no reader
anywhere — abandoned "is daylight" state.

The extraction table records what a viewer should draw: `nightsky.omt` for the eight hard-coded
levels, the daytime `bluesky3.omt` default for the three-way levels — except `level4c`, recorded
as `nightsky.omt` because only its night arm is reachable.

### `3RCK` is `C3DRocket`; the `C3DYOKIANSHIP` label is a copy-paste leftover

The class registry row at `0x4f3540` calls `3RCK` `C3DRocket`, but its constructor at `0x43d090`
logs `C3DYOKIANSHIP()`. The registry is right, and the compiler itself says so: the binary carries
MSVC RTTI, and every vtable that constructor installs resolves to the type descriptor
`.?AVC3DRocket@@` at `0x4f08a8` — while `C3DYokianShip` (fourCC `3YSH`, registry `0x4f39c0`, ctor
`0x44b7d0`) is a separate type at `0x4f1898` and the flyable `C3DRocketShip` a third at `0x4f0920`.

The stray name has a mechanical cause: `C3DRocket`'s constructor is an instruction-for-instruction
clone of `C3DYokianShip`'s, and the two lines the programmer forgot to edit are exactly the two
carrying the class name — the IsA-chain string `"C3DYOKIANSHIP"` and the trace line
`"C3DYOKIANSHIP()"`, each a single pooled literal referenced only by the two constructors, so the
source text really was shared. Everything edited says rocket: the fourCC push (`0x43d157`), the
allocation label `"C3DRocket"` at the factory site `0x45be42`, and the art — `objects.omt` `3DSh`
id 15, which the directory names **`Rocket`**. (The lookup is by the record's stored id, not its
directory position — `C3DMERRYGO`'s index 16 resolves to `RideSpin` by id where position 16 is
`Swing`.) Five other lines differ, all mundane: sizes `0x9cc`/`0x9ac`, and a `700.0f` member only
the Yokian copy sets. The class's own overrides are launch-pad code: an exhaust emitter at
`0x43d380` cycling the ten `C3DNewSmokePuff` children the ctor builds. Which source file was typed
first is not provable; a cut Yokian ship reusing the slot is ruled out by the art and the RTTI.

The one non-cosmetic consequence: `IsA` (`0x470380`) is a `strstr` over the accumulated class-name
chain, so a `3RCK` object *fails* `IsA("C3DROCKET")` — those four tests only ever match
`C3DRocketShip` and `C3DRocketFuel`, whose names contain the substring — and *falsely passes*
`IsA("C3DYOKIAN")` (tested at `0x4178d0`, `0x42fe73`, `0x44a0e0`). Whether that false positive is
reachable in play is open: eight of the nine `3RCK` rows spawn with `InitiallyVisible 0`, but
`level1e.gam`'s carries the −1 "class default" sentinel, and `C3DRocket`'s constructor default has
not been read. (`3YSH` itself is placed 11 times: four rows each in `Level1D` and `Level1F`, one
each in `Level7`, `level4` and `level4c` — one `Level1D` row is even tagged `C3DYOKIANSHIP`.)

**The sky rides the camera on all three axes, in its own render layer.** The sky is a `C3DSky`
(`3SKY`, ctor `0x463110`), created by each level loader in code — no `.gam` places one — with its
element position hard-set to (0, 0, 0) (`0x4506f9`). `InitObject` (`0x4632e0`) links it into a
dedicated layer whose flags (`0x287`, set in `InitLayers` at `0x4767c0`) clear colour and depth,
disable both z-test and z-write, and enable a **custom view matrix**. Every frame, `0x47e58c`
rebuilds that matrix from the camera's three negated angle words alone and explicitly zeroes the
translation — camera *position* never enters the sky pass. The net effect: the container origin
coincides with the eye on X, Y **and** Z, the authored vertex offsets become offsets from the
camera, and no viewpoint can ever leave the box. The layer's far clip is 1,000,000 units, its
materials are set fullbright (`set_color` with emissive 1.0 at `0x463500`), and its textures are
clamped, not wrapped (`0x4626f0`).

**And nothing in the executable animates it.** `C3DSky`'s `update_logic` slot forwards straight to
`OMedia3DMorphAnim::update_logic`, which without animation frames draws the shape statically; the
sky containers hold only `0HDR`/`3DMa`/`3DSh`/`Canv`/`mCTy` chunks — one static shape each; and
the only per-frame code touching the sky layer is the camera-angle matrix rebuild, with no time
term. The `sky1`–`sky3` → `…alt` canvas swap in `C3DSky` is dead code: no shipped sky container
has materials with those names. Note this is a statement about the sky specifically — the game
*does* animate other textures, by the mechanism in the next section, and `C3DSky` simply does not
use it.

The "does the sky rotate?" question has come up repeatedly, so here is the exhaustive answer. Three
independent searches all come back negative: the per-frame matrix at `0x47e58c` reads nothing but
the camera's three angle words and has no time term or accumulator; the level's sky-element member
(`level+0x5b0`) is touched only inside level-init functions, with the handful of reads elsewhere
belonging to unrelated classes that reuse the offset; and the sky-layer global (`0x509a38`) is
referenced only by level init setting its background colour, by the debug *Fill Mode* console
command, and by that same matrix rebuild. No cloud object exists to move independently either —
no container holds a cloud shape, material or canvas, no class is a cloud, and no `.gam` places
one. The clouds are painted into the sky container's own texture.

**Why the clouds nevertheless appear to move in play.** The sky carries no parallax — its origin is
pinned to the eye — so it never shifts when the player walks, but it *does* sweep across the view
whenever the camera turns. In a third-person game the camera is almost always rotating slightly as
it trails the character, and the visible result is drifting clouds. Reproducing the camera-relative
sky therefore reproduces the motion; nothing extra needs animating. Any rotation one *sees* in game is the camera-relative sky itself —
clouds with no parallax read as the sky turning during any curved movement. Sky choice is
per-level and time-of-day (`bluesky3.omt` day / `dusksky.omt` dusk / `nightsky.omt` night, tints
white, (1.0, 0.9, 0.9), (0.7, 0.7, 0.8); `skylevel5.omt` for level5, `space.omt` for level7 and
the rocket-trip levels).

**Animated textures exist, and they are frame flipbooks — never UV scrolling.** The engine cannot
scroll a texture: `OMedia3DMaterial` carries only a canvas pointer, an address mode and a colour
operation — no UV offset and no texture matrix — and the DirectX renderer sets no texture
transform, only `D3DTSS_TEXCOORDINDEX`. Nor does the animation come from data: the whole corpus
holds just five chunk types (`0HDR`, `Canv`, `3DMa`, `3DSh`, `Wave`, plus `mCTy`), with no
animation-definition chunk anywhere, so `OMediaCanvasAnim` is never instantiated.

What the game does instead is register several loose PNGs into indexed texture slots on the class
and swap between them. The idiom is identical in every case — a `vtbl+0xf0(slot, "name.png")`
load followed by `vtbl+0xfc(slot, 6, 1)`:

| Class | Frames | Loaded at |
|---|---|---|
| `C3DHydrant` (`3HYD`) | `whydrant0000`–`0003` | `0x420fb9`–`0x42101c` |
| `C3DTesla` | `tesla0000`–`0003` | `0x445ad3`–`0x445b36` |
| shrink ray | `ray0000`–`0002` | `0x44004e`–`0x440090` |

So the hydrant's spraying water really is an animated texture — four frames cycling, which reads
as flowing water. `ray0003.png` ships but is never referenced, so the ray runs on three frames.
A handful of classes swap between two stills the same way (`powerline01/02`, `yray1/yray2`) and
`C3DLabScreen` cycles five (`screen0`–`screen4`, `0x42bde9`–`0x42be2d`); the `…talk` variants
(`comandertalk`, `yoksoldtalk`, `yokcaptntalk`) are speech states rather than animation.

The tool does not yet cycle these mesh textures — it binds the first frame. All three animated
effects are `InitiallyVisible: 0` props hidden until a script reveals them, so the omission is
invisible in a default level view. The frame *rate* is not yet pinned: it lives behind the
`vtbl+0xfc` configure call, whose constant `6` is identical across all three effects.

**"Dome" is the wrong word for `bluesky3`, and the difference is visible.** It is a closed box
roughly 107,000 × 106,000 units across, walls from y −4,833 to 14,301 and a lid above that; its
floor is not cloud at all but an aerial photograph of the Retroville suburbs that the downtown
block floats over. Drawing it where the container places it — rather than around the camera — puts
a wall between the viewpoint and the level as soon as you move off centre, and since the sky is
drawn without depth the whole level paints straight through it. It reads exactly like a z-buffer
failure and is not one. The viewer therefore re-centres the sky on the camera in X, Y and Z every
frame, exactly as the engine's rotation-only view matrix does; the horizon photo stays its
authored distance below the eye however high or low the camera flies.

---

## The story counter and entity gates

The game runs its whole story on named **tasks**, and one of them — `scene` — carries a single
integer that rises from 1 to about 550 across the six levels (level1 plays out around 75–255,
level2 around 110–460, level5 up to 530). Story beats move it directly: the handler at
`0x436685` in `Neutron.exe` reads the `SCENE` task's level on picking up a `SCOOTERPART`-tagged
object, and if it is exactly 100, sets it to 108.

Every `.gam` object gates its own existence on its task's counter through three word properties,
and the exact semantics are the decompiled check at `0x40e340` (the `TaskNotify` virtual, slot
`+0x424`, of the mesh-entity family):

```
if ExactLevel != -1:    visible  ⇔  progress == ExactLevel
elif RequiredLevel == -1:  visibility untouched — spawn state stands
else:                   visible  ⇔  RequiredLevel <= progress
                                    and (RemoveLevel == -1 or progress < RemoveLevel)
```

`InitiallyVisible` is not part of that check. It is consumed once, at spawn (`0x40e7b0`), as a
**three-state override of the class's default**: `0` force-hides, `1` force-shows, and `−1` — the
format's usual not-set sentinel — leaves the object at whatever its class constructor decided.
Most classes default visible; the script-summoned ones (see below) default hidden, and a `−1`
keeps them that way.

The pickup family (`3PIC`, `3ANI`) overrides `TaskNotify` with its own gate at `0x45f2b0`: same
`ExactLevel`-then-`RequiredLevel` shape, but **no `RemoveLevel`**, and it only runs while the item
is uncollected. The divergence is immaterial for shipped data — not one of the 389 pickups in the
corpus declares `RemoveLevel` or `InitiallyVisible` — so a single implementation of the check
above reproduces both families. Gates fire at level start too: the game-manager refresh at
`0x4601c0` walks every entity, re-broadcasting its task through `SetTask` (`0x45f990`), so a
`RequiredLevel` above the current counter hides the object before the first frame.

So a level is really many levels overlaid: the same `.gam` stages every story moment at once, and
the counter picks which population exists. A viewer that places everything shows all moments
simultaneously — duplicate props, mutually exclusive scene dressing, characters that never coexist.
`LevelAssemblyOptions.StoryProgress` applies the gate above; `LevelAssembler.StoryGates` lists the
values at which a level's population actually changes, which is what the Levels tab's story picker
offers. Pinned by `StoryProgressFiltersTheLevelPopulation`.

The property names were located by their `push` sites (`RequiredLevel` at six registration sites,
`ExactLevel` five, `RemoveLevel` two), which bind them to object members `+0x578/+0x57c/+0x580`;
the reader is shared by every entity class through the common registrar at `0x40d3c0`.

---

## Script props and the `hidden` placeholder

The corpus holds exactly one placeholder canvas: `sprites.omt` chunk 106, literally named
`hidden` — a floating silver "?". Thirty-eight `3PIC` quest items across ten levels wear it as
both their live art *and* their `PickedUpIndex` after-collection art (a real collectible pairs the
two, e.g. `fishbowl` → `fishbowl2`). The class makes the name literal:
`C3DPickupItem::PostLoad` (`0x436200`) ends in a `switch (SpriteIndex)` whose `case 106` calls
`hide(1)` unconditionally, and every show path in the class is guarded by `SpriteIndex != 106` —
a "?" item is never drawn, but stays touch-collectable for the script that owns it.

Two more spawn-time mechanisms hide pickups the gate fields cannot see:

- **`InitallyActive`** (the game's own spelling): `0` hides *and* disables the item until a
  trigger's `ToggleObject`/`ActivateObject` calls its Activate virtual (`+0x428`, `0x4360b0`)
  with 1. This is how `gcan`, `gdish`'s partner `diam`, and `foil` wait for their cutscenes in
  level1b.
- **`RequiredPicNum` / `ReqPicNumAmount` gate collection, not visibility**: `CanPickup`
  (`0x436830`) refuses the touch — playing `NeedMoreSound` — until the global per-type counter
  (`0x4f7db8`, indexed by `PIC_NUMBER`, 0–28) holds the required amount, then consumes it. An
  empty fishbowl is visible from level start; it just cannot be taken until you carry fish.

Collection writes a save-persistent registry (`0x4f8438`, 4200 ints indexed by the runtime
`PickupIndex`): 1 = gone, 2 = swapped to `PickedUpIndex` art; `PostLoad` replays it on revisits.
`C3DAnimatedSprite` (`3ANI`) has its own pair: `Activated` `0` hides at spawn and
`InitallyVisible` (sic — this class misspells it) overrides with an explicit `0`/`1`
(`0x40ef70`); its displayed canvas is `Sprite1`, not `SpriteIndex`.

Beyond the pickups, one property hides bodies the same way. `InitiallyVisible: 0` makes the
spawn-time check at `0x40e7b0` hide the object outright, and when the object declares neither
`RequiredLevel` nor `ExactLevel` there is no gate that can ever bring it back — only a trigger's
`ToggleObject`. Twenty-four entities corpus-wide are in that state, and they are exactly the
things a player meets only mid-cutscene: the two teleport flashes in Jimmy's lab, the tractor
beams in `Level3D`/`Level5b`/`level5`/`level6`, the launch-pad rockets (`rocket`, `rocket2`,
`rocket3`), the shrink ray, the lab's dinosaur and three plants, the hydrant water effects.

`LevelAssembler` applies all of this in `HiddenAtSpawn`: placeholder-art and `InitallyActive=0`
pickups, unactivated `3ANI` sprites, and ungated `InitiallyVisible: 0` bodies are dropped from the
world layer, reappearing only with `IncludeEditorIcons` — the authoring view — exactly like the
icon layer itself.

### A `3ROC` row is not a placement

Thirty-two levels carry a `3ROC` row, and none of them puts a rocket in the world. The entity
loader — `CEditor::LoadGame` at `0x46e170` — has a **"load only one"** rule: before creating an
object it calls `IsAlreadyLoaded` (`0x46e6a0`), and if an instance of that class already exists it
streams the row's properties onto *that* object rather than spawning a second one. Exactly three
classes opt in, by setting the byte at `base+0xc9` in their constructors: `C3DJimmy`
(`0x42275a`), `C3DGoddard` (`0x41c9c0`) and `C3DRocketShip` (`0x43d9f9`).

`C3DJimmy`'s constructor builds the rocket itself at `0x42243f` and **hides it immediately** at
`0x422481`. Jimmy is object 0 in all 35 entity files and the rocket, where present, is object 1 —
so by the time the `3ROC` row is read the rocket already exists, hidden, and the row only
configures it. Nothing at load undoes that: `InitiallyVisible` is −1, which the spawn check at
`0x40e7b0` ignores, so the hide counter stays at 1. Only "Activating Rocket" (`0x42944d`) reveals
it, and that teleports it to Jimmy; "Deactivating Rocket" (`0x4284fb`) hides it again.

The row's coordinates are therefore stale editor state, not a placement — which is why 30 of the
32 sit at one of two copy-pasted spots. `LevelAssembler` drops `3ROC` rows from the world layer.

### Effects blend additively, and that is where "black is alpha" comes from

`C3DObject::SetAlpha` (`0x40e4a0`) walks every polygon of an entity's current shape and rewrites
its material: diffuse becomes `(1, 1, 1, alpha)`, source blend becomes `SRCALPHA`, destination
blend becomes **`ONE`** on the hardware renderer, and the material is flagged for the renderer's
second pass. Additive blending is what makes these effects' black backgrounds disappear — the
tractor beam's texture is a quarter pure black, the shrink ray's five sixths.

Three classes call it unconditionally while constructing, so their art is additive from the moment
it exists: `C3DTractorBeam` at 0.5 (`0x446526`), `C3DHydrant` at 0.3 (`0x421084`) and
`C3DLightCone` at 0.5 (`0x42d709`). `C3DTesla` and `C3DJimmy` also call it, but from scripted fades
rather than setup — and Jimmy's resets to zero — so neither is additive at spawn.

The second-pass layer draws depth-tested but without writing depth, sorted back to front
(`OMediaLayer.cpp`; the game's flags are set in `InitLayers` at `0x4767c0`). glTF has no additive
mode, so the exporter writes `BLEND` plus a `blend: "add"` material extra and the viewer restores
the real state. A file opened in another glTF viewer therefore shows a translucent effect rather
than an exactly additive one.

Two details worth keeping straight, because both look like this mechanism and are not:

- The `.gam` `SecondPass` property (read at `0x40e7b0`, handler `0x40e5e0`) sets `SRCALPHA` /
  `INVSRCALPHA` — ordinary alpha blending, not additive. 16 objects use it.
- A material whose `alpha_channel` is non-zero gets the same ordinary alpha blend applied at load
  (`0x477c30`, called right after every `3DSh` chunk). 39 of the corpus's 2,183 materials are
  genuinely translucent this way — the water, lava and ice surfaces, and the VR room's coloured
  blocks.

Finally, the `3DMa/ray` material and `Canv/yray1` canvas sitting in `level4c.omt` are **leftovers
no polygon references**, and the canvas declares neither a colour key nor alpha. The beam's real
art is the loose `yray1.png`/`yray2.png`.

### Why the rocket looks unsuppressed if you only read its own class

Everything inside `C3DRocketShip` says the rocket should be visible, which is what makes the "load
only one" rule above easy to miss. Recorded here so the search is not repeated:

- **Its own routines never hide it.** Neither the constructor (`0x43d840`), `InitObject`
  (`0x43dd10`) nor `PostLoad` (`0x43db10`) contains a `hide` call. The only ones in the whole
  translation unit (`0x43df26`, `0x43e1d7`, `0x43e1e0`) belong to the collision handler and hide
  the *projectile that strikes the rocket*. Its `TaskNotify` (`0x43ebb0`) actively *shows* it.
- **`LIBBY` is a dead task.** The string at `0x4f094c` has exactly three references: the
  constructor copying it in as the default `TaskName` (`0x43d956`), the class's own broadcast slot
  (`0x43ea51`), and `CTASKLIST` registering it at 0 (`0x45f7db`). No code path ever sets it, so the
  30 rows gated `RequiredLevel: 0` on `LIBBY` are gated on a counter that never moves.
- **The class never broadcasts.** Where most entities put `SetTask(TaskName, GetTask(TaskName))` in
  virtual slot `+0x420`, `C3DRocketShip` overrides it with `0x43ea50` — `push "LIBBY"; call
  GetTask; pop ecx; ret`, reading the task and discarding it. `SetTask` (`0x45f990`) being the only
  caller of `TaskNotify`, no rocket ever receives a gate check.

The hide is in `C3DJimmy`'s constructor instead, and the `.gam` row never creates an object at all.
`C3DJimmy`'s touch handler does test `IsA("C3DROCKETSHIP")` and install a pilot at `0x422dec`, but
that path is dead too: it bails at `0x422da6` whenever Jimmy already owns a rocket, which he always
does.

`PostLoad`'s real job is overwriting `MaxHeight` per level (1500 for level 1, 2300 for level 2,
1700 for the level-3 family, 2700 for level 4, 3700 for `level4c`, 3900 for level 5 and `VR02`),
which means the `MaxHeight` in the `.gam` is stale data the game ignores — as are the row's
coordinates.

**Tasks are per-name, not one counter.** `CTASKLIST`'s constructor (`0x45f790`) starts every task
at 0 except `SCENE`, which starts at 30, and gates read whichever task their `TaskName` selects —
`clone`, `LIBBY`, `scene` and the rest are independent. The tool's single-counter `StoryProgress`
model is therefore an approximation: it is exact for the `scene`-gated majority and treats other
tasks as if they moved in step.

---

## `.tsk` — task / save state

**Solved.** A flat, fixed-shape OMT stream — big-endian, no chunk headers, no directory, nothing
optional. Every field is written by `TaskGameSave` (`0x45fee0`) and read back in the same order by
`TaskGameLoad` (`0x4603f0`); a third routine at `0x460210` reads only the five header fields to
populate the save-slot menu. The family is `NewGame.tsk` (ships on disc), `RestartLevel.tsk` and
`JimmyGame%d.tsk` for slots 1–10, written at runtime. All three files present on this machine
parse to their exact byte lengths (17,185 / 17,189 / 17,192).

Strings are `OMediaStreamOperators::operator<<(char*)`: one unsigned length byte, then that many
raw bytes — no terminator, 255 maximum.

```
char[4]   levelCode          // 'LV1B', 'LEV7' …, read as a big-endian long
float32   health             // 20.0 in NewGame.tsk
int16     pickupCount
int32     score
int32     levelOrdinal
int32     objectState[4200]  // per-object "consumed" counters, indexed by persistent index
int32     itemCount[29]      // inventory counters
str       spawnTag           // where Jimmy is placed on load
str       (discarded)        // round-trips to disc, value never reaches the game
str       returnGam
str       returnTag
float32   posX, posY, posZ
int32     page0Active[9]     // HUD item flags, page 0 — raw values, applied unconditionally
int32     page1Active[10]    // page 1, same
int32     taskCount
repeat taskCount:
    str    taskName
    int32  taskValue
```

Field names other than `score` (nailed by its `%6.0d` format string) are inferred from HUD and
menu use. `levelCode` maps to a `.gam` through the switch at `0x460635`: `LEV1`–`LEV8` →
`level1.gam`–`level8.gam`, plus `LV1A`–`LV1F`, `LV2A`/`LV2B`, `LV3A`–`LV3E`, `LV4A`–`LV4D`,
`LV5A`/`LV5B`, `LV6A` and `VR01`–`VR08` — 36 codes. `objectState` is bounded at exactly 4200
(`cmp eax, 0x1068` at `0x435b3e`); non-zero means the object is consumed and hides itself on load.
`itemCount` streams the first dword of each 8-byte slot at `0x4f7db8`; on load each is cleared and
re-activated only if positive, whereas the two HUD flag runs are applied as-is with no test — a
rewriter must preserve that asymmetry. The second string is genuinely dead: the loader copies
string 1 into both of Jimmy's two tag fields, reads string 2 into a scratch buffer, and overwrites
it with string 3 before anything looks at it.

`taskCount` is 12 in every file seen — the complete story-task roster (`MOM`, `LIBBY`, `BENNY`,
`SCENE`, `DINO`, `CLONE`, `KITTY1`–`3`, `HYDRANT1`/`2`, `REACTOR`), each record fed straight to
`SetTask` (`0x45f990`). `STARTEXP` is not a task; it is the spawn tag. `NewGame.tsk` in full is:
level `LV1B` at `STARTEXP`, health 20, nothing scored or consumed, position
(470.597, 609.242, −87.763), one HUD item lit, and `SCENE` = 30 — exactly the value `CTASKLIST`'s
constructor hard-codes.

The 2002 sequel's eleven `.tsk` files (all 21,260 bytes) are a revised format — strings first,
opening `08 "DUMMY   "`, a raw fourCC, the `.gam` name and a save-name field. This layout consumes
17,030 of their bytes and stops; treat it as a separate, unsolved revision.

---

## `mCTy` — game class-type registry

One chunk per `.omt` file, 100 in total (99 in `omt/` plus `alpha.omt` in the payload root). It
records which OMT classes the file instantiates, and which chunk of each.

```
u16  formatVersion = 5
u32  classCount
repeat classCount:
    char[4]  type            // matches a directory chunk type, e.g. 'Canv', 'Wave'
    u16      classVersion    // 1 in all 198 class blocks
    u16      unknownA        // 0 in 164 blocks, 1 in 34
    u32      instanceCount
    repeat instanceCount:
        i32       chunkId    // the directory chunk id, big-endian
        OmString  name       // empty (one 0x00 byte) in 6,680 of 6,827 records
        u32       flags
```

The class-block header is **12 bytes** and the instance record is variable-length — 4 + the
encoded `OmString` + 4, which is 9 bytes only when the name is empty. An earlier reading described
a fixed 9-byte record of "eight zero bytes plus a sequential index"; that parse framed the records
four bytes late (the written 12-byte header cannot produce it), leaving the low byte of the
big-endian `chunkId` where the record's last byte appears to be. The ascending byte is `chunkId`,
and the ids are the directory's, not `0, 1, 2, …` — in 34 of the 198 class blocks they are a
permutation rather than a run (`level1a.omt` opens its `3DMa` block with id 120; `level1b.omt`
lists `Canv` 820 and 825 mid-run).

Under this layout all 100 chunks parse exactly, and in every class block the record id set equals
the directory's id set for that type. The old fixed-9-byte model desynchronises on the four
`voice*.omt` files whose records carry a non-empty name — the literal string `"Wave"`, 147 records
across `voiceretroland` (57), `voicedowntown` (45), `voicemiscellaneous` (29) and
`voicephonebooth` (16), each 13 bytes. `voicephonebooth.omt` is the clean demonstration: class
block `57 61 76 65 00 01 00 01 00 00 00 10` (`Wave`, 16 instances), first record
`00 00 00 00 | 04 57 61 76 65 | 00 01 00 00`, and sixteen 13-byte records land on the payload end
to the byte.

`flags` takes three values: `0x00000000` (6,623 records), `0x00010000` (203) and `0x00000001`
(once). Its meaning cannot be recovered from the game: the fourCC `mCTy` appears nowhere in
`Neutron.exe`, `NeutronSW.exe` or `OMT2.dll` — not as a string, and not as the immediate a
`push`/`mov` would leave — while the sibling codes do (`push 'Canv'` at `0x40e2a3`,
`push '3DSh'` at `0x40e2b3`). Positively: the four `register_object` call sites register exactly
`Canv`, `3DSh`, `3DMa`, `A3dm` and `Wave`, so no class in the shipped binaries registers or
serialises `mCTy` and its payload is never parsed — it is authoring-tool output. Usually exactly
one record per class block carries `0x00010000`, but `VR01.omt` sets it on all 120 of its `3DMa`
records, and it tracks neither record position, nor chunk offset, nor `unknownA`. One honest
ambiguity: header bytes +8..+9 are zero in all 198 blocks, so `u16 unknownA; u32 count` and
`u32 unknownA; u16 count` are byte-identical on this corpus.

**32 of the 100 chunks carry stale bytes after the last record** — up to 1,287 in `level2.omt`.
They are leftovers, not fields: `musicvr.omt` declares one `Wave` and the 72 bytes after its
record are eight more well-formed records, ids 1–8, from a version of the file that held nine
sounds. `OMediaFormattedStream::write` only ever grows a chunk (`setsize` fires only when a write
would pass the current end), so rewriting with fewer bytes leaves the old tail in place. A reader
must stop after `classCount` blocks and ignore the remainder.

`mCTy` is redundant with the directory for extraction purposes — a reader can ignore it — but it
is worth parsing as a consistency check.

---

## The sequel reads the same bytes and means something else

*Jimmy Neutron vs. Jimmy Negatron* (2002) ships the same `.gam` format down to the byte: its 30
files and 5,317 objects parse under this document's rules with every additive checksum verifying,
and the property-name vocabulary overlaps heavily. What does **not** carry over is everything the
format leaves to the executable, and that is most of what a viewer needs.

**The class table is a different table.** Of the 87 classes the sequel places, 53 share a fourCC with
the first game and 34 are new — `3GRT` (`C3DGreenThingie`, 545 rows, the sequel's most-placed
object), `3ELE`, `3GRO` (`C3DGrannyObj`), `3FOG`, `3BUG`. Reading its levels with the first game's
table leaves a third of them unidentified and risks the wrong art for the rest, so the tool carries
one table per game and picks by install — see `tools/reverse-engineering/jn2/README.md` for how the
sequel's is recovered, which is not how the first game's is.

**Its characters are Granny.** The first game's people are `.ASE` meshes; the sequel binds `.grn`
models in its constructors — `jimmybase.grn` for `C3DJimmy`, `nummeybase.grn` for `C3DAIGranny` —
and ships 389 of them. A class's `.ASE`, where it still has one, is usually a prop: Jimmy's remaining
three are his stratosphere bubble and two more like it. Level assembly shares each imported mesh,
material and texture, but clones its full node graph and skin for every placed entity: joint indices
name concrete nodes and cannot be shared beneath two placement parents. The Granny Y-up correction
stays above the cloned skeleton, so bind deformation—not rigid vertex baking—keeps characters upright.

**Its loaders are per level, not per container.** `Bonus01.omt` is populated by `Promotion.gam`,
`level5.omt` serves `Level5`, `Level5d` and `Level5e`, and `Level5f.gam` draws on `level5c.omt`
through a class that inherits its parent's `InitGame`. The `<stem>.omt` beside `<stem>.gam` pairing
that always holds in the first game is not enough here. The shipped corpus has 26 valid
entity/container scenarios over 22 distinct containers. Four of the 30 entity files map to an absent
base container: `Level2`, `Level3b`, `Level4c`, and `Template`. The tool therefore carries both paths
as an explicit scenario; an ambiguous container cannot silently discard another population, and the
unrelated shipped `promotion.omt` is never paired with `Promotion.gam`.

**Time of day survives, but mostly as authored variants.** The three-way selector is the same
function shape at `0x483bf0`, reading the same `SCENE` counter at the same 250 and 320 thresholds,
and four level classes still call it. The rest hard-code one sky — and where the first game switched
`level1` between three skies at runtime, the sequel ships `level1_a`, `level1_b` and `level1_c` as
three separate classes with `wintersky`, `dusksky` and `nightsky` baked in.

### The engine hides markers by class, not by container

This is the one that changes what both games look like. A `.gam` object's sprite is drawn only if
its class did **not** raise the editor-only byte at `object+0xd0` in its constructor:
`CEditor::ResetLevel` (`0x46e570` in the first game, `0x4a8ad0` in the sequel) walks every object the
level created and hides the flagged ones. The branch that would spare them tests `CEditor+0x8c`,
which is written exactly once in either executable — to 0 — so in the shipped games they are hidden
unconditionally.

The first game let this be mistaken for a container rule, because its marker classes all keep their
art in `icons.omt` and `permanenticons.omt`. The sequel does not: `C3DCheckPoint` draws
`sprites.omt` canvas 206, named `Checkpoint`, out of the same world database that holds the tree
canopies. Filtering by container name draws all 296 of its checkpoint flags.

Twelve classes are flagged in the first game and eighteen in the sequel.

**Raising the byte is a starting state, not a verdict.** A class that shows itself again afterwards
is world art, and three mechanisms do exactly that.

The first is `CreateSprite`, which is why pickups are drawn in both games despite raising the same
byte: `C3DPickupItem` re-shows unless `InitallyActive` is 0 or its canvas is the `hidden`
placeholder, and `C3DSpriteObject` and `C3DTransportEffect` re-show on `InitiallyVisible`.

The second is the story gate, and `C3DArrow` is its one user. The class overrides a slot of its own
vtable — `0x40f620`, slot `0x424` of vtable `0x490950`, whose RTTI is `.?AVC3DArrow@@`; `0x420710`,
slot `0x42c` of `0x4ce0c8` in the sequel — with a routine that reads the counter its `RequiredTask`
names, then forces its hide counter to zero when `ExactLevel` matches or `RequiredLevel` is reached,
and raises it again when neither holds. Those are precisely the three properties its `InitObject`
registers. `SetTaskLevel` (`0x45f990`) broadcasts the hook to every object whose `TaskName` matches
the task being set, from 71 call sites, so an arrow re-evaluates as the story moves. Slot `0x3c4`
(`0x40f560`) bobs it and paints it at half alpha. Arrows are the markers over doors the player can
enter: semi-transparent, animated, and appearing when the story says so. Of the first game's 47
rows, 28 are drawn from level entry and most of the rest as `SCENE` crosses their threshold; three
are dead from a designer typo that left `RequiredTask` at `none` beside a `RequiredLevel` of 115 or
140.

The third mechanism is activation, and it is why `C3DCheckPoint` differs between the two games. In
the first, slot `0x40` (`0x4144c0`) hides the checkpoint the player just passed, resolves the object
its `+0x520` names through `FindObjectByName` (`0x474070`), checks `IsA("C3DCHECKPOINT")` and shows
*that* one (`0x414a83`): the flags are real, and exactly one stands lit at a time. The sequel dropped
the chain. Its checkpoints are silent autosave volumes — `0x426fb0` logs `Point checked for number
%d` and writes `autosave.tsk` — and no slot of its vtable reaches `ShowSprite`, which leaves the
`sprites.omt` canvas its rows name as a leftover editor icon. So the first game's 22 flags are world
art and the sequel's 296 are not, from the same class code and the same container.

Three further classes ignore the row's sprite entirely and install their own canvas: the two atom
pickups and `C3DLeaves`.

The practical consequence for a viewer is narrower than the flag alone suggests. Reading the byte as
a verdict hides content the player met; reading the container name gets the first game right by luck
and the sequel wrong. What the flag actually needs is the answer to "and does anything show it
again" — one of `CreateSprite`, the story gate, or another object — recorded per class.

## Open questions

The six questions this section used to hold are answered in their sections above (the `mCTy`
record layout, the `.gam` checksum and full type table, the `.tsk` layout, the time-of-day sky
selector, and the `3RCK`/`C3DYOKIANSHIP` label). What remains:

- The `mCTy` per-record `flags` word, the per-class `unknownA`, and why four `voice*.omt` files
  store the literal `"Wave"` as record names when the directory holds real ones. Provably not
  closable from this game: no shipped binary parses the chunk.
- What the AWE editor used `.gam` type codes 0 (`EDIT_NONE`) and 5 for. Both are accepted and
  payload-free; neither is ever registered or written.
- The sequel's revised `.tsk` (eleven files, 21,260 bytes, strings-first header).
- Whether `level2`/`level2b` are ever seen at night in a normal playthrough — authored gates end
  at scene 280/260, so night there requires a backtrack the data neither forces nor forbids.
- Whether the `3RCK` `IsA("C3DYOKIAN")` false positive is reachable: `level1e.gam`'s rocket row
  carries `InitiallyVisible` −1, and `C3DRocket`'s constructor visibility default at `0x43d090`
  has not been read.
- What `C3DSphere` (`3SPH`, two rows in the sequel) draws. Its constructor reaches no art binding
  any scan can see, and it shares a creation tail with `C3DSprite`.
- Whether the patrol keywords are keywords. `NextPatrolPoint` takes `SCAN`, `WAIT` and `FREEZE`,
  `SendGoddardTo` takes `wait` and `follow`, and no level holds any of them as a tag — but the
  patrol lookup has not been disassembled to find the `strcmp` that would prove it.

## Evidence trail

- All structure recovered by direct analysis of the retail disc `J_NeutronPC.bin`; the files were
  decompressed in memory out of `DATA1.CAB` and parsed from first principles.
- Confirmed absent from the OMT v2.5.0 LGPL sources by exhaustive grep — these are genuinely
  undocumented formats, and this file is, as far as can be determined, their only description.
- Backstop if the empirical reconstruction proves insufficient: `OMT2.dll` exports 1358 decorated
  MSVC C++ symbols across 138 classes, so Ghidra will auto-name the library from its export table and
  the game's `register_object()` call sites can be read directly.
