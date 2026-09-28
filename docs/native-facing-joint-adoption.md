# Native camera-facing joint adoption

AWE adopts Shared 397bfcaf786593e220966c94aee683396adee7b8, including bounded
camera-facing joint skin deformation, coherent directions, rendering, picking and
framing. ModelPreviewPreparation and NativeGlbAdmission now use the public Shared
ValidatePose entry point while retaining prepared-material checks. Lazy browser
and file writers still validate their own output capabilities; unsupported typed
presentation is retained and reported rather than silently stripped.

The new fixtures exercise direct Shared-scene preparation, thumbnail admission,
exact presented skin positions, writer boundaries, explicit compatibility output,
reflection-policy retention and cancellation. These establish the application's
contract path. Current game readers still author legacy facing declarations; these
fixtures do not establish game-source or engine visual parity. Shared rejects
mesh-level skin facing, sky joints and off-scene camera-dependent joints. The
Windows renderer separately rejects AuthoredFront skin culling.

Shared Core 82, Media 56 and portable native 51 selected cases pass. The matching
Windows gallery payload passes 16 real GPU cases plus mounted source retirement:
31 query batches, 256 assertions, including camera-only joint updates, restored
geometry and alternating pose buffers. This does not substitute for AWE GUI or
corpus acceptance.

AWE source a4e34c0 passes portable Release (37 existing warnings, none in changed
files), all 161 selected native-admission/preparation/thumbnail/export/CLI cases,
and Windows GUI Release with zero warnings/errors. Receipts are
FacingSkinAweBuild01, FacingSkinAweTests01 and FacingSkinAweGui01. The GUI payload
hashes are retained beside its build receipt. This component compiled the AWE GUI;
it did not launch or claim interactive game-source parity.
No CLI options, output fields, game readers, browser fallbacks or export algorithms
are changed by this adoption. Broader application migration and release gates remain
open. Receipts live under canonical Shared TestOutput/archive-waveform-20260914.
