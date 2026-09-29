# Shared programmable rendering adoption

AWE's canonical checkout at `C:\dev\Multitool\AweMultitool` adopts Shared
`7825bd3ba90de156231973fe7021d28e438a86a1` through its recorded submodule.
The measured application source is `9ec200a77ac9aa2dafd3de8ba3a6b88841ef6937`:
`5694cf3` updates the pin and solution, and `9ec200a` records the resolved lock
file. These measurements belong to branch `migration/foundation-pin`; they are
not evidence that `main` has advanced to that checkpoint.

Models, Levels, Files previews and native captures already delegate rendering to
Shared. Their production `SceneRenderer` now uses the extracted shader compiler,
pipeline ownership, declared pass execution, owned descriptor ranges and
submission-aware upload retirement. AWE retains its existing source, scene and
portrait adapters. Sample-preserving transmission and thumbnail revision v7
arrive through the same renderer, without application shader copies.

Shared also exposes `ResourceResidencyCache` for exact-entry publication,
replacement and charged retirement. Its external shader sample exercises that
contract. AWE's production world caches do not yet use it; availability and sample
coverage do not complete application world-cache migration or broader Bethesda
renderer extraction.

## Verified application evidence

Receipts are retained under canonical Shared's ignored
`TestOutput/archive-waveform-20260914`. All runs used the existing 4 GiB admission
default. The following receipts use the `RenderingFoundationAwe` prefix:

| Receipt suffix | Result |
| --- | --- |
| `Restore01` | Solution restore succeeded at `5694cf3`; its lock change was committed in `9ec200a` before the builds. |
| `Build01` | Portable Release succeeded with 40 existing warnings and zero errors. |
| `Tests01` | All 138 focused fidelity, morph, timeline and native-preparation cases passed; zero failures or skips. |
| `GuiBuild01` | Windows Release succeeded with zero warnings or errors. |
| `SceneCapture01` | Production native CLI captured the checked-in ASE fixture and Jimmy Neutron `doors.omt`, shape ordinal 6; both exited zero. |
| `PortraitCapture01` | Production native CLI captured NewsReporter with explicit `reporter_idle1.GR2`, time zero, at 512 by 512; exit zero. |
| `GuiStartup01` | The AWE window reached native `Presented` state for the ASE fixture and closed normally with exit zero. |

The Reporter PNG is byte-identical to `MultisampleAweNativeCapture01`:
SHA-256 `E5FEFCDBF13A80C06761830ABBD428649D4F70219F2215656452CDCA3DD187C2`.
The startup receipt's `parity.jsonl` records `native-source-released`,
`native-disposed`, `native-graphics-released` with `remainingLeases: 0`,
`window-owners-released` with an empty failure list, and zero dropped trace events.
Its `process.json` identifies the same built application and Shared pin.
The supplemental `payload-and-retirement.json` records ten actual payload hashes
and five shader/lifetime notices that match the pinned source byte-for-byte.
The build resolves the patched SharpGLTF project from its Release output. This is
built-payload evidence; no public recursive checkout or release publish was tested.

## Compatibility and remaining work

AWE does not parse the embedded `multitoolFidelity` carrier; the new bounded
schema-2 summary requires no application reader change. Its CLI still consumes
the complete fidelity report. Existing AWE adapters do not declare exclusive draw
layers. If they begin doing so, `AweGltfTimelineMetadata.Apply` and
`AweGlbTimelineReader.RequireCanonicalMapping` must use the writer's actual clip
mapping, including fully omitted clips, instead of counting original standard
channels. Current timeline regression cases pass with the adopted pin.

The startup trace establishes native presentation and cleanup, not physical GUI
visual parity. Keyboard navigation, camera interaction, pane transitions and
folder/archive replacement during active work still require interaction checks.
Broader scene and portrait fidelity, remaining browser retirement, production
world-cache integration, platform publishes and full migration acceptance remain
open. The prior [antialiasing evidence](shared-native-antialiasing.md) and
[viewer lifetime record](model-viewer-retention-v1.md) retain their original scope.
