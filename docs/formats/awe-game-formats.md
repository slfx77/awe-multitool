# AWE Games formats: `.gam`, `.tsk`, and the `mCTy` chunk

**Status:** `.gam` is solved — all 35 files parse to their exact byte length. `.tsk` and the `mCTy`
instance records remain open.

## Summary

Three formats in *Jimmy Neutron: Boy Genius* are **not** part of Open Media Toolkit. They are AWE
Games' own layer on top of it, and no public documentation of any kind exists for them — the OMT
v2.5.0 SDK contains no `.gam`, no `.tsk`, and no `mCTy`. Everything below was recovered from the
shipped data.

`mCTy` is registered with the OMT object database at runtime via `OMediaDataBase::register_object()`,
which is why it appears alongside genuine OMT chunk types in the directory.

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
    u32      trailer      // four opaque bytes, see below
```

Three things here are easy to get wrong, and each one desynchronises the whole stream:

- **The four-character header is per level, not a magic.** There is nothing constant to validate
  against; the structure parsing cleanly to the end of the file is the only check available.
- **The second word is an object count, not a byte size.** Objects are grouped and self-delimiting;
  they are not a flat property stream to be re-segmented at each `ObjectTag`.
- **Every object ends with four bytes beyond its last property.** Their values are neither
  float-like nor index-like and differ between objects that are otherwise identical, so their
  meaning is unknown — but consuming them is what makes all 35 files land exactly on their end.

Value types:

| Code | Meaning | Encoding | Uses |
|---:|---|---|---:|
| 1 | string | `u8 length` then that many characters; `size` repeats the length | 22,505 |
| 2 | flags | four packed bytes | 3,295 |
| 3 | float | IEEE-754 32-bit, big-endian | 26,965 |
| 4 | enumeration | 32-bit, big-endian | 4 |
| 6 | word | 32-bit, big-endian | 31,275 |

Type 6 carries integers, booleans and four-character codes alike: `ObjectID` holds `'3TRE'` where
`SpriteIndex` holds a chunk number. Type 2 appears only on `RotateToDest`, exactly once per object;
type 4 only on `LightType`, four times in the whole game.

**A parser must fail loudly on an unrecognised type code rather than skipping the record** — the
stream is self-describing only as far as `size`, and silently tolerating unknowns would hide real
gaps in this table.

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

**Level skies.** Each level-loader function pushes its sky container beside its own: outdoor
loaders carry a three-way `nightsky.omt`/`dusksky.omt`/`bluesky3.omt` choice switched on a
time-of-day value, interiors and the VR rooms none, `level5` its alien sky and `level7` (plus the
rocket trip levels `level1d`–`1f`) `space.omt`. The sky is ordinary `3DSh` geometry the engine keeps
centred on the camera, which is why a viewer must exclude it from framing and draw it without depth.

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

Header `LV1B`. References `.gam` filenames (`level1b.gam`) and object tags (`LIBBY`, `BENNY`,
`SCENE`, `CLONE`, `KITTY1`, `HYDRANT1`, `REACTOR`, `STARTEXP`).

`Neutron.exe` shows the family: `NewGame.tsk`, `RestartLevel.tsk`, and `JimmyGame%d.tsk` for save
slots 1–10. Only `NewGame.tsk` ships on the disc; the rest are written at runtime.

The internal record layout is not yet confirmed. This is the lowest-value format in the game and is
deliberately last in the work queue.

---

## `mCTy` — game class-type registry

One chunk per `.omt` file, 99 in total. It records which OMT classes the file instantiates and how
many of each.

```
u16  formatVersion = 5
u32  classCount
repeat classCount:
    char[4]  type            // matches a directory chunk type, e.g. 'Canv', 'Wave'
    u16      classVersion
    u32      classId
    u16      instanceCount
    byte     instanceRecord[9][instanceCount]
```

The trailing byte of each 9-byte instance record is a sequential index (`0, 1, 2, …`); the remaining
eight bytes are zero in every file examined, so their purpose is unknown.

Verified against `icons.omt` (declares 12 `Canv`, directory holds 12), `sounds.omt` (4 `Wave`), and
`musicvr01.omt` (1 `Wave`).

`mCTy` is redundant with the directory for extraction purposes — a reader can ignore it — but it is
worth parsing as a consistency check.

---

## Open questions

- The eight leading bytes of each `mCTy` instance record.
- The four trailing bytes of each `.gam` object record.
- `.gam` type codes other than 1, 2, 3, 4 and 6 (none observed, but the space is clearly larger).
- `.tsk` record layout.
- Which of the three time-of-day skies each outdoor level actually shows during play; the tables
  carry the daytime default.
- Why `3RCK` answers to two names: the class registry calls it `C3DRocket`, but its own
  constructor at `0x43d090` logs `C3DYOKIANSHIP()`. The corpus tags (`rocket`, `rocket2`,
  `rocket3` — the launch-pad props) match the registry, so it reads like a reused or renamed
  class. Only the label is in doubt; the constructor's art binding is unaffected.

## Evidence trail

- All structure recovered by direct analysis of the retail disc `J_NeutronPC.bin`; the files were
  decompressed in memory out of `DATA1.CAB` and parsed from first principles.
- Confirmed absent from the OMT v2.5.0 LGPL sources by exhaustive grep — these are genuinely
  undocumented formats, and this file is, as far as can be determined, their only description.
- Backstop if the empirical reconstruction proves insufficient: `OMT2.dll` exports 1358 decorated
  MSVC C++ symbols across 138 classes, so Ghidra will auto-name the library from its export table and
  the game's `register_object()` call sites can be read directly.
