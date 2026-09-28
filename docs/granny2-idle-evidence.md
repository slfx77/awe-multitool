# Verified LCP NPC idle thumbnail

The Models and Files galleries prepare the measured Biologist and NewsReporter
with the engine's initial `idle1` as a repeatable cached portrait pose. These are
two supported profiles, not
coverage of every Granny 2 actor or a simulation of current gameplay state.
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
