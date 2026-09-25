# Frozen legacy GLB expectations

These small GLBs preserve independent expected output from the historical application-owned `GltfModelExporter` Generic route before skinned writer retirement. They contain only synthetic test geometry, transforms, animation keys, skin weights, and generated image pixels. No game, corpus, private, or third-party asset bytes are included.

Capture used AWE commit `66e7c47b8d4dab0a91b6a542db2c6eb4a85048e6`, with Shared pinned to `2acb03ae715428f82f0d02e4499cb813b62949ae`, before removing the skinned graph writer. The exporter source blob was `ed11d2c214ab8d8d01168e8e25e5f2721def38c0`. The `net10.0|x64` capture run completed on 2026-09-25 with all 261 selected tests passing. [manifest.json](manifest.json) records the source evidence, each GLB's SHA-256 and size, and the total fixture size.

Filenames are SHA-256 fingerprints of the prepared fixture and browser/disk route, not hashes of the GLB bytes. `LegacyGltfBaseline` fingerprints actual public properties and fields in ordinal order, preserves list order, records float/double bits exactly and byte buffers as base64, and includes the internal `RequiresLegacyBindExport` flag explicitly. Distinct fixture fingerprints can produce identical legacy bytes.

The permanent test helper only reads these files. There is no capture switch, update callback, or second test exporter. Do not regenerate them with the current writer: the frozen bytes are the independent comparison for geometry, material behavior, animation keys, matrix aliases, and sampled deformation.
