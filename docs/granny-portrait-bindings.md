# Granny portrait bindings

The Models and Files galleries and `capture --portrait` use the same native offscreen
capture recipe. AWE resolves the source anatomy; Shared `PortraitAnatomyBinding` measures
posed landmarks and indexed region geometry, and `PortraitFraming` provides the
orthographic isometric camera. No live viewport is stored in a tile.

Granny 1 retains its authored head, eyelid, lip, neck and shoulder mapping. Its
extended hair exclusion remains unchanged. Granny 2 currently admits only the
measured Winthorp rig used by the Biologist model in the September 16, 2005 PC
Lights Camera Pants corpus. This is an application profile, not a meaning assigned
to numbered bones in the Granny format.

The profile requires the complete 33-name authored joint hierarchy, one skin and
one reachable instance of each of `[MESH] Winthorp`, `Hat`, `Glasses`, `L_Eyebrow`
and `R_Eyebrow`. Accessory geometry must have positive influences from only the
expected joint. Palette and node order may change; generated display labels and
filenames do not establish identity. Multiple actors, missing metadata and
contradictory profiles remain unsupported.

| Feature | Exact authored joint | Evidence used for the mapping |
| --- | --- | --- |
| Head | `Bone_12` | Head geometry and parent of the facial/accessory branches |
| Left/right eye anchors | `Bone_20` / `Bone_19` | Left/right eyebrow meshes and their exclusive weights |
| Upper/lower mouth anchors | `Bone_15` / `Bone_13` | Upper center / lower mouth influenced geometry |
| Hat / glasses | `Bone_17` / `Bone_18` | Corresponding meshes and their exclusive weights |
| Neck and shoulders | `Bone_11`, `Bone_21`, `Bone_22`, `Bone_26`, `Bone_27` | Hierarchy and shoulder/upper-arm influenced geometry |

The region includes the head subtree and these shoulder joints, retaining the hat
and glasses. The feature midpoint stays at the image center; framing includes the
posed region rather than guessing a percentage of full-body height. Shared rejects
degenerate or inward-facing landmarks and poses from replacement documents.

The corpus regression uses independently evaluated float32 source transforms,
not an assumed global forward axis. The rest face points approximately
`(0, 0.22174549, 0.97510458)`, a 12.8-degree upward tilt, with face anchor
`(0.04242560, 108.97148132, 26.34652710)` in source units. Model SHA-256:
`dec2abe389c3eb7387147d4f25990f6c816b8e5c4d68d67e1ccaa6c101edaf91`.
The source dump and independent calculation are recorded in canonical Shared's
`TestOutput/archive-waveform-20260914/Gr2PortraitAnatomy02/`, with dump SHA-256
`45690327ddfaa65337b645d357f6601422548d8a2bf79288111961bf3bc8b727`.

A crop does not establish that an animation is idle. The gallery retains its
registered-idle, explicit-first-clip and rest-pose distinctions. It also resolves
the measured LCP Biologist's initial NPC `idle1` through exact executable revision,
the local scene's unique NPCX declaration with no animation overrides, and this
anatomy profile. Both evidence files enter the same-read thumbnail fingerprint.
The initial pose is a repeatable representative; gameplay transitions and other
scene overrides are not simulated. Missing or incompatible optional clips preserve
rest artwork with explicit fallback metadata. Other Granny 2 sources retain rest
unless a clip is selected explicitly. See [the evidence and scope](granny2-idle-evidence.md).
CLI portraits use
the first explicitly supplied clip at `--animation-time`, or rest without a clip.
They require native rendering and supported anatomy. Unsupported gallery entries
retain the full-model fallback and its tooltip; an explicit unsupported CLI portrait
fails instead of silently substituting another crop. Existing capture defaults stay
unchanged. Native metadata retains complete authored names while historical GR2 GLB
exports retain their original metadata behavior.

The thumbnail recipe is versioned to invalidate older full-body crops. Cache budget,
source and companion fingerprints, source leases and cancellation remain unchanged.

Files resolves the same verified Granny anatomy before native capture. Its
version-3 recipe also selects verified idles from the retained catalog: Negatron’s
registered Granny 1 model membership, or the measured LCP actor’s executable and
NPC scene evidence. Matching uses source-relative paths and rejects duplicate
evidence or animation occurrences; it never opens a physical neighbor outside
the source. Executable hashing streams through 64 KiB and scene evidence is capped
at 512 KiB. Evidence, model, clip and consumed textures enter one fingerprint.

Explicit reader options keep priority. Unsupported or missing evidence retains the
existing pose; a verified clip that cannot be prepared retains rest with the
localized unavailable-idle notice. The existing one-clip and Granny 2 anatomy
checks remain. The cache includes verified role/revision, clip path and fallback
state; older full-body and default-pose entries cannot satisfy the new recipe.

Verification at `6308128` passes 123 focused cases with no skips, including actual
Negatron revision binding, LCP Files-versus-Models world-space idle vertices and
duplicate-animation rest fallback. Diagnostic cleanup `e5656f3` passes the 43
affected cases, no skips. Locked portable Release retains 14 existing warnings;
Windows Release has zero warnings/errors. No changed-file diagnostics remain.
Receipts: canonical Shared `TestOutput/archive-waveform-20260914/FilesIdleAwe*`.
The GUI was built, not launched; actual Files portrait pixels, other actor profiles
and complete migration/release acceptance remain open.
