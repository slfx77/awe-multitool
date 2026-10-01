# Imported GLB triangle counts

Implementation: AWE `9e3bfc2a7477de571a3a2c49d5b301f8a4e5c399`, with unchanged Shared submodule `527ee4adbd26a29786693e45303793f2eb584ea6`.

`ModelPreviewPreparation.FromGlb` previously summed mesh definitions once, including unused meshes. It now uses Shared's existing `SceneValidation.CountSceneTriangles`, matching the prepared-scene path: count triangle placements reachable from any declared scene, visit each node once, and deduplicate roots shared between scenes. Different nodes referencing the same mesh remain distinct placements. This is the union of declared scenes, not a count restricted to the active/default scene.

The focused fixture frames a real GLB directly, retaining a single-triangle mesh, an unused four-triangle mesh, four nodes and a nested placement. No exporter can prune those source objects before import.

| Fixture | Previous definition sum | Expected placed count |
|---|---:|---:|
| One scene; third placement unreachable | 5 | 2 |
| Two scenes; shared root plus third placement | 5 | 3 |

Four theory cases exercise both browser-first and file-export-first requests. They check the retained unused mesh, imported hierarchy/scene indices, source identity, original SHA-256, exact original array references and unchanged GLB bytes through `GetGlb` and `GetExportGlb`. The change does not rewrite, flatten or remove source data and does not alter output naming or destinations.

Validation: `ModelInstancesPortable01` builds the committed portable application with Full analysis, zero warnings and zero errors. The subsequent test-project build times out before compilation at the ordinary 4 GiB admission gate. The four new instance cases and four corrected encoded-input cases therefore remain unrun at this checkpoint. Windows refresh and actual GUI acceptance also remain pending. Consumer dependencies and canonical numerical Media retain their recorded hashes; all owned processes are terminal. This is component compilation, not clean recursive, publish or release acceptance. The [complexity record](complexity/shared-model-instance-counts.json) reviews only the changed production callable and the two new test methods, with exact committed hashes and explicit external import/adapter costs.
