# Native frustum culling adoption

September 28, 2026. AWE `08412655035d60173971ad36028b8a74c62836b0`
pins Shared `0f3fd157a566c1974dce8cdd491fb9ebe608b3bd`.

Models and Levels use the existing shared native renderer. It now skips ordinary
posed draws whose indexed bounds are wholly outside the actual camera clip volume.
Camera-only updates reuse bounds; pose changes invalidate them. Sky, billboards
and camera-facing skins remain conservatively submitted. Source nodes, inspection
identities, exports, transparent ordering and game adapters are unchanged.

The canonical main checkout passes locked Windows Release with 23 existing
warnings, no errors and no changed-runtime diagnostics. The actual executable
opened its existing `--viewer-parity` route on the compressed DDS GLB fixture;
the native quad rendered, highlighted on click, and reported a rasterized hit at
node 0 / occurrence 0 / primitive 0 / triangle 0. PID 44148 remains open for review.

Shared's independent 26-placement GPU fixture submits two draws and matches its
two-placement reference byte for byte; picking retains occurrence 24. This is
synthetic shared-renderer evidence, not a private AWE level benchmark.

Receipts and eight assembly hashes are under canonical Shared
`TestOutput/archive-waveform-20260914/FrustumAweGui01/`. Shared policy, retained
limits and GPU receipts are in `docs/native-frustum-culling.md` in canonical Shared.
Private level performance, camera-dependent culling, wider lifecycle acceptance
and remaining migration/release gates are still open.
