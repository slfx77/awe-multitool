# Verified Granny 2 initial-idle thumbnails

The Models and Files galleries prepare the measured Biologist, NewsReporter and
BFBB SpongeBob with the engine's initial `idle1` as a repeatable cached pose.
The LCP actors use their qualified portrait crop; BFBB currently uses the whole
base model. These profiles do not establish coverage of every Granny 2 actor
or simulate current gameplay state.
Explicit animation selection remains authoritative. CLI capture defaults remain
unchanged.

## Source evidence

The September 16, 2005 PC Lights Camera Pants corpus contains `sb_lcp.exe`,
860,160 bytes, SHA-256
`c2c0d2c87ac55971c60a2741f83cabd7336c3737b512f651377d2a9aaa4d6742`.
Read-only PE mapping and x86 disassembly establish these virtual addresses:

| Address | Observed behavior |
| --- | --- |
| `0x446c20` | NPC constructor calls `0x4697c0`, which calls animation-base constructor `0x405710` |
| `0x446c3b` | `c7 81 c8 04 00 00 58 43 50 4e` assigns the NPCX class code |
| `0x4b3be0`, slot 16 | NPCX activation points to `0x46b190`; call at `0x46b1be` enters `0x407930` |
| `0x4079d6` | `68 00 f0 4a 00` pushes `idle1`; `e8 6d f2 ff ff` at `0x4079de` calls dispatcher `0x406c50` |
| `0x414e38` / `0x457498` | Base initializes player flag `+0x4e0` to zero; PCXX construction sets it to one |
| `0x406ac0` | Searches animation overrides at `this+0x68c`: condition at entry `+0`, requested key at `+0x100`, replacement at `+0x140` |
| `0x407c21–0x407c25` | ANIM field count eight exits before any override entries; later fields read 384-byte tuples |
| `0x406d66` / `0x445cc7` | Dispatch reaches `0x445a10`; cache miss calls animation loader `0x445330` |
| `0x44259e` | Model loader retains the actual loaded model path at `this+4` |
| `0x445406` | Animation loader uses `strrchr` to find the last underscore in that path, then substitutes the requested animation key |
| `0x445433` / `0x44544e` | Appends `.gr2`, then calls imported `_GrannyReadEntireFile@4` |

Initial selection requires enabled NPC state, a zero player flag and neither
`props\Models` nor `prop_model` in the model path. Subsequent runtime paths can
select other idle variants. The application does not infer this policy from a
neighboring filename or animation/skeleton compatibility alone.

The same installation's `scenes/L3D_jellyfields/JF_prof.sb5` is 27,702 bytes,
SHA-256 `78d8ac50a1a44a3326fe1531883ebbead9769568588e3a70e9459f93f00f7e6c`.
At offset 5,942 it declares NPCX v43 with source
`Models\biologist\biologist_model.GR2`; MODL is at 10,446 and ANIM at 10,462.
ANIM has field count eight, so this owner has no override tuples. The engine
path rule therefore requests `Models\biologist\biologist_idle1.gr2`.

The same revision's `scenes/L3C_jellyCon/JC_report.sb5` is 18,127 bytes,
SHA-256 `5689e2628e133395abd14a17652a101e131e1c1006a3c6c4f07b7b7f3068db91`.
It declares one NPCX v43 at offset 8,069 with source
`Models\NewsReporter\reporter_model.GR2`. MODL at 12,573 is followed by ANIM v8
at 12,589 (32 bytes, no overrides), WALK at 12,621 and IDLE at 12,627. The same
measured engine substitution requests `Models\NewsReporter\reporter_idle1.GR2`.
The production parser consumes the complete current scene before admission.
Animation SHA-256: `e4fa9174e0b83e9537cc04a4e9466e49d9dbb586c9e8187e59ce7acf59bde08d`.

## Runtime admission and ownership

`Gr2ModelIdleBinding` admits only those measured model occurrences, the exact local
executable revision and a complete local scene containing one matching NPCX v43
followed by MODL/ANIM/WALK/IDLE with ANIM count eight. It parses current scene
semantics instead of trusting the historical scene hash. The prepared animated
model must also satisfy the corresponding measured Winthorp or Reporter anatomy
profile. Each profile retains its own model, scene, clip and provenance identity.

Executable reads are capped at 860,160 bytes; scene reads at 512 KiB. Both use
Shared's same-read fingerprint and bounded reads. The scene memory parser honors
cancellation during metadata walking. Model and animation reads retain the
existing fingerprint, source lease, decoder and worker behavior. No global scene
scan or decoded model is retained by the resolver.

`ModelIdleBinding` carries application evidence through the existing thumbnail
pipeline for both GAM registrations and the measured NPC profiles. Shared still owns pose
evaluation, offscreen capture, cache scheduling and lifetime. The cache recipe
is v15 for Models and v4 for Files. Missing/corrupt/incompatible optional clips keep usable rest
geometry and display the unavailable source; explicit clip failures still fail.
Changed revisions, incomplete/ambiguous scene declarations and animation override
tuples do not authorize an automatic idle. Other Granny 2 profiles remain open.

## Acceptance

Portable revision/scene admission tests and a corpus regression are implemented.
The corpus check compares automatic and explicitly selected world geometry,
verifies cached-pose identity, removes/corrupts only temporary clip copies, and
edits temporary scene evidence without changing its length or timestamp.
At AWE **c4c8e21727411ad618939fdc194df7f013436ce9**, consuming unchanged Shared
**d3e1a1ad01227c35b8976ebbf013d23ba89d3f86**, portable Release and Windows GUI
Release pass. **195/195 focused tests pass**, zero skips/failures, including this
corpus regression, existing Granny 1/2 portrait/animation cases, evidence
admission and scene-source/cancellation checks. Receipts live in canonical Shared
`TestOutput/archive-waveform-20260914/`: `Gr2DefaultIdleAwtBuild02`,
`Gr2DefaultIdleAwtTests02`, `Gr2DefaultIdleWindowsBuild01`.

Default 4 GiB admission, isolated one-node builds and locked restore were used.
The portable build has 25 existing warnings, Windows 13, both with zero errors;
NuGet vulnerability-data lookup remains unavailable. The earlier `6adb687` source
passed 168 cases; its new test-cancellation/XML diagnostics were corrected in
`c4c8e21`. Historical receipts retain those results. Exact executable identity
and seven documented instruction spans were independently rechecked before the
implementation commit. No game process or native window was launched.

Actual native gallery interaction, broader actor profiles and full TB4 acceptance
remain open. The existing cached capture/rendering path is reused; passing
geometry and build checks does not establish new native interaction acceptance.

The Reporter extension at AWE `f34af8f` / Shared `b42af50` passes all 171 focused
AWE cases, including actual executable hashing, complete scene parsing, clip
reading, automatic-versus-explicit geometry, Models-versus-Files pose parity,
temporary missing/corrupt clips, duplicate source evidence and same-length scene
changes. Existing Biologist checks remain and pass. Shared's 64 anatomy/framing
checks pass. Locked Windows Release has zero warnings/errors; portable Release
has 40 existing warnings and no changed-file diagnostics. The native CLI capture
of the explicit verified Reporter idle succeeds with the shared face crop.
See [the portrait image and scope](granny-portrait-bindings.md). Receipts:
`ReporterPortraitAwe*`, `PortraitMouthCore*`, `ReporterNativePortraitCapture01`.

## BFBB initial idle (November 10, 2026)

The original September 17, 2003 PC engine `sb3.exe` is 659,456 bytes,
SHA-256 `78090f8c9a5408e40a12c5d9256c12688e2c6fd25b42bf4cc9e1e5d116628a07`.
Its BBPL18 constructor at `0x415b40` installs vtable `0x48d334`. The serializer
reads the character ID into `this+0x338`, constructs
`models\people\{id}\{id}_model` at `0x415f58`, then invokes virtual slot
`+0x14c` at `0x415f8c`. That slot resolves to `0x46e880`: it preloads available
`idle1` through `idle5` and dispatches literal `idle1` at `0x46e910` through
slot `+0xcc`. The shared loader at `0x460150` formats
`models\people\%s\%s_%s.gr2` from the character ID and animation key.
These are direct MSVC disassembly observations, not REA engine evidence.

The source-local `Scenes/bbmga01.scn3` is 44,374 bytes, SHA-256
`b43570cac0e7532bb96079291ba8b3929bc057f98df8f791d7ffc9196d1f1b38`.
The production parser consumes it completely as Generation 2; one BBPL18
record named `sb` occupies 114 bytes at offset 31,504. The resulting initial
request is `Models/People/sb/SB_Idle1.GR2` (18,116 bytes, SHA-256
`02fe65449cb3cd865d1b7d62e4707e4ca4854d728023bc296cb168fa004bbcfc`).
The selected base model has SHA-256
`27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65`.

This establishes an initial idle representative only. Later activation hooks,
script overrides, settled gameplay pose, the separately authored outfit and a
qualified face crop remain separate requirements. CLI capture keeps explicit
animation selection; automatic preparation belongs to the Models/Files
thumbnail paths. The existing LCP anatomy checks remain unchanged; the BFBB
profile requires the exact already-read base-model digest instead of inventing
a portrait anatomy binding.

### Legacy root-motion metadata

The first explicit native idle capture refused source accumulation flags `1`.
Its recognized nine-member, 124-byte group predates `RootMotion`; an absent
member was correctly not treated as a stored null pointer. An isolated x86
probe then loaded the same original clip through both original DLLs:

| Loader | Resulting group | Flags | Loop translation bits | Periodic loop | RootMotion |
| --- | --- | --- | --- | --- | --- |
| BFBB 2.1.0.5 | 9 members / 124 bytes | 1 | `00000000` on all axes | null | absent |
| LCP 2.4.0.10 | 10 members / 128 bytes | 1 | `00000000` on all axes | null | present, null |

Both processes exited zero. Source type tag is `8000000f`; clip duration is
`1.96666682` seconds. Exported descriptor offsets and sizes were checked against
`GrannyGetTotalObjectSize`. A temporary in-memory sentinel was observed through
the same root-field read and restored before any SDK call or release. The
original files were opened read-only. The BFBB DLL is SHA-256
`befa33fb43f03c6d0b9cbb302bfd7eb7efa2ba8ec682f75f63ac5cd03653570d`;
the LCP DLL is the 2.4.0.10 revision recorded in
[placement binding](granny2-native-placement-binding.md).

The later DLL also establishes the missing-member default statically:
`GetFileInfo` calls conversion at `0x5001bd13`; `0x50016c73` enables destination
initialization, and `0x50016cb2` initializes each member before source lookup.
Reference members are explicitly zero-filled through `0x50001cef` to
`0x50027570` (`rep stos`). Missing source members skip copying at `0x50016cda`
and pointer conversion at `0x5001761a` to `0x500178db`. Null is therefore a
specified conversion result, rather than an assumption about allocator memory.
The compatibility rule is limited to the observed nine-member/124-byte
layout and source type tag `8000000f`; the older 56-byte layout is not admitted.

This observation qualifies the later SDK's schema conversion, not equivalent
playback in the BFBB 2.1 engine. The existing prepared policy remains a single
unit-weight, noncycling clip with independent fixed outer placement. Raw source
member absence must remain distinct from qualified conversion defaults;
unknown metadata, signed zero, nonzero loops and referenced motion records
must retain their existing refusals. Probe source and compact results are in
`TestOutput/resume-camera-20261110/`; they are local diagnostic artifacts.

A subsequent [BFBB 2.1 pose comparison](granny-playback-validation.md#battle-for-bikini-bottom-against-the-original-21-dll)
measured all 59 bones of this model and idle against the original 2.1 DLL at six distinct clocks.

The focused portable batch passes **212 cases, zero failures/skips**, including
the original BFBB model/idle through physical Models and retained Files sources.
Both preparations must carry actual native Granny2Srt tracks and yield finite,
nonempty matching geometry. Existing LCP originals pass; duplicate source/clip
rejection, cancellation, fingerprint changes and unqualified motion refusals
remain covered. The locked Fast portable build passes with 20 existing warnings
and zero errors. The locked Fast Windows build passes with 51 existing warnings
and zero errors. Two actual native CLI captures at 1920x1080, at clip times zero
and one second, exit zero and show the initial idle moving with the face visible.
The separate outfit is absent from this base-model check. GUI acceptance, a
qualified BFBB face crop, complete actor appearance and animated export fidelity
remain open. The unchanged Shared pin is `1776b376`.

### Authored initial outfit (source investigation, November 10, 2026)

The same complete BBPL18 `sb` record supplies a separate outfit field at
record bytes 72 through 103. Its bounded NUL-terminated value is `outfit1`.
Bytes after the terminator contain unrelated padding, so zero-filled padding
is not a valid admission requirement. The engine serializer reads this
32-byte field at `0x415edc` through `0x415ee9` into the actor's `this+0x400`.
After loading the base and initial idle, `0x415fa3` through `0x415fd5` checks
that the outfit string is nonempty, formats `models\people\%s\%s_model`
(string at `0x499c74`) from actor ID `sb` and the authored outfit, and calls
virtual slot `+0x118`. BBPL vtable `0x48d334` resolves that slot to `0x45f1a0`.
The loader appends `%s.omt` (`0x49c338`) and `%s.gr2` (`0x49c330`), then calls
`GrannyReadEntireFile` at `0x45f20c` and `GrannyGetFileInfo` at `0x45f21d`.
These are static MSVC disassembly observations from the same hashed engine,
not REA engine evidence or a runtime capture.

The selected original is `Models/People/sb/outfit1_Model.GR2`, 32,248 bytes,
SHA-256 `450af7786f3b8ba981b901ea1258a853e590d252f19ca82b92c63a5cbcb920f6`.
Its original sibling `outfit1_Model.omt` is 93,838 bytes, SHA-256
`3f5bc9c50d836383349b0da1864893989522d1d1390ca5a6cac6d8057a9cb089`.
This establishes the serialized initial selection only; later gameplay or
script changes, complete animated outfit deformation and automatic thumbnail
integration remain unqualified. The existing explicit outfit composition
path retains original meshes, inverse binds and exact joint-name mapping;
no new anatomy, outfit geometry or runtime equivalence is inferred here.

### Explicit outfit preview admission (November 10, 2026)

The existing explicit outfit-plus-idle native capture initially refused admission:
the generic estimate reserved about 12.5 GiB for these inputs. The original body,
idle and outfit occupy 58,292 / 18,116 / 32,248 encoded bytes and declare
106,108 / 26,020 / 46,192 expanded bytes respectively. A preview with a
caller-retained read lifetime now observes complete bounded headers and reserves
eight times the larger encoded/expanded extent for each actual read role, plus
the existing derived geometry, animation, image and companion budgets. This
case requires about 6.501 GiB including the unchanged Shared execution reserve.
Every actual read must retain the same source object, exact occurrence, encoded
extent and section header; expansion is checked before decompression. Unknown
or unsupported headers keep the generic estimate. Exports and previews without
a caller-retained lifetime retain their previous admission path.

Locked Fast portable and Windows builds pass with 20 and 51 warnings respectively,
zero errors. The focused batch covers 187 distinct cases: the initial run passed
183 of 185; two old cursor-count assumptions were corrected to distinguish
header preflight from payload reads, with 39 affected cases then passing,
including two added cleanup cases. No tests are skipped. Existing dependency
advisories and unrelated diagnostics remain open.

The actual native CLI captures in
`TestOutput/resume-camera-20261110/bfbb-native-outfit1-admitted-idle-t0.png`
and `bfbb-native-outfit1-admitted-idle-t1.png` are 1920 by 1080, exit zero,
and show the shirt, tie and pants following the body at zero and one second.
They exercise explicitly selected originals and the existing prepared deformation
policy. Automatic outfit selection, thumbnail integration, GUI acceptance,
original-runtime deformation parity and animated-file export fidelity remain open.

### Automatic initial appearance (November 11, 2026)

November 16 caption follow-up: model details and the native animation selector show
the admitted filename (for example, `SB_Idle1.GR2`). Successful thumbnail help is
one source path. Typed retained source identities and export clip names remain
unchanged. Shared `7728388c` supplies immutable display labels and preserves
existing animation binding callers. Full portable/Windows/tests compilation and
49 focused AWE cases pass with no new changed-line diagnostics or skipped cases;
11 Shared label cases also pass. The maintained original BFBB GUI journey passes
exact captions, Play advancing twice, Pause holding below the endpoint, outfit
retention, refresh, collapsed navigation/details and normal shutdown. The prior
2560x1392 window inspection shows the actor and thumbnail. Original-game pixel
parity and persistent cache-hit proof remain open.

November 16 follow-up (`1905975`): Models now distinguishes Source default from
explicit Bind pose. Converted exports use the successfully prepared appearance,
including the admitted default outfit and idle or its verified fallback. Raw
source dumps retain explicit options. The earlier export limitation below is
historical. Full portable/Windows/tests compilation and 61 focused cases pass.
The owned-process GUI journey passes pose switching, outfit retention across
navigation, source refresh/reset and normal shutdown; window-only inspection
shows the actor and thumbnail with the inspector collapsed. This does not close
animation playback, original-engine pixel parity or persistent cache-hit proof.

The measured BFBB profile now carries the bounded `outfit1` declaration into
the existing retained-source thumbnail operation. Source-default animation and
outfit are separate choices: selecting a clip or rest leaves the authored outfit
available, and an explicit outfit leaves the registered idle available. No
unrecognized outfit name is guessed. The exact base-model revision is checked
before composition changes its format and provenance.

Automatic idle failure is handled inside one caller-owned model read and cache.
An absent, ambiguous or invalid automatic idle can produce the complete outfit
in the rest pose. The operation retains that unavailable-idle identity for cache
invalidation. Required outfit failure, explicit clip failure and unfinished
reader retirement prevent publication; none permits body-only fallback. All
original source owners remain borrowed until their read resources retire.

Models and Files previews and thumbnails now use the same retained operation.
Ordinary native CLI capture also selects the qualified initial appearance without
requiring an outfit or animation path. Explicit `--bind-pose` keeps the outfit
and suppresses automatic idle; it is Granny-only and conflicts with explicit
animation selection. Source exports continue to compose only explicitly selected
outfits. Original-corpus operation cases use the existing corpus without copying
payloads to disk.

Locked Fast portable and Windows builds pass with 20 and 51 warnings respectively,
zero errors. The focused run passed 363 of 365 cases; two existing tests reused a
single-use read cache across independent reads. After giving each read its own
cache without changing the assertions, all seven cases in that class pass. This
qualifies 365 distinct affected cases, with no skips. The corrected test assembly
build has 20 warnings and zero errors. The small seven-case rerun used a 512 MiB
managed-heap cap and 2 GiB commit admission instead of the compiler's 4 GiB gate;
compiler and production model admission policies remain unchanged. Logs are in
`TestOutput/resume-appearance-20261111`. A final resource-text correction clarifies
the preview/export distinction and passes JSON validation; it does not change
the compiled behavior exercised by this batch.

Native CLI captures of `72bef91` completed on November 11 without explicit
animation, outfit or source-root options. The zero- and one-second captures both
returned exit code zero and produced 1920 by 1080 PNGs in
`TestOutput/resume-appearance-20261111`:

- `bfbb-default-native-t0.png`: 164,296 bytes, SHA-256
  `ca5d09f19bce1a0b49143f56f8428e87b23ad69237f1d110d07f1c9505d52232`.
- `bfbb-default-native-t1.png`: 166,525 bytes, SHA-256
  `4c3e4e9b95cbd934925adac6fec745bfd45cbea46d25d25bae5afba29d435fba`.

Each is byte-identical to its earlier explicitly selected outfit-plus-idle
capture at the same time; adjacent stdout/stderr logs record the native runs.
This qualifies the automatic initial appearance for these source captures. This
slice does not qualify actual GUI/cache behavior, later scripted outfit changes,
anatomy cropping, original-runtime deformation equivalence or animated exports.
