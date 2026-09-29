# Native animated transmission adoption

AWE runtime adoption `3de7d42`, tested at `da60d70`, pins canonical Shared
`31605bc`. Models, retained GLB preparation, thumbnails and native capture now
accept static transmission with independently animated texture transforms.
The implementation lives in Shared; this application checkpoint adds the exact
pin and five production-adapter cases, without duplicating rendering or parsing.

The original GLB bytes remain the export source, including after the physical
file changes. Equal image/sampler bindings in base and transmission roles retain
separate animation targets. Zero-factor maps, UV1 overrides, node translation,
alpha and rest transforms remain intact. No browser fallback is used by these
verified inputs. Scalar transmission-factor animation remains unsupported.

Locked portable Release and Windows Release pass at `da60d70 / 31605bc`, with
14 existing portable warnings and zero Windows warnings/errors. No changed-file
diagnostics. All 53 affected cases are covered: 48 existing cases pass in Tests01;
the five new cases pass in Tests02 after correcting the fixture's assumption that
the importer omits its default material. The corrected assertion identifies the
material actually referenced by geometry.

Actual AWE native offscreen capture passes five commands and seven pixel checks:
rest, initial frame, transmission-map shift, base-map shift and repeated initial
frame. Literal white/black/cyan patches match and repeated/rest images are equal.
Every command uses the public version-one view state and the same unchanged GLB.
These are separate CLI sessions, not interactive seeking evidence. Shared's
mounted GPU probe separately checks in-session seeking and rest restoration.

Receipts: canonical Shared `TestOutput/archive-waveform-20260914/`
`AnimatedTransmissionAweBuild01/02`, `Tests01/02`, `Gui01`, `Capture01`.
They preserve exact source/pin, actual payload hashes and earlier test failures.
See Shared `docs/animated-transmission-materials.md` for source contracts,
independent GLB/Blender output, package version 11 and remaining rendering limits.

No private-game corpus, interactive GUI pass, Linux/macOS run or publish is
claimed. Remaining AWE capability, portrait, lifecycle, quality and release gates
stay open; AWE remains the active consumer before NMT. Other consumer pins are
unchanged. No backups or publication were created.
