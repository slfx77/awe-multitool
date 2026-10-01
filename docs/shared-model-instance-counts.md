# Imported GLB triangle counts

Implementation: AWE `9e3bfc2a7477de571a3a2c49d5b301f8a4e5c399`, with unchanged Shared submodule `527ee4adbd26a29786693e45303793f2eb584ea6`.

`ModelPreviewPreparation.FromGlb` previously summed mesh definitions once, including unused meshes. It now uses Shared's existing `SceneValidation.CountSceneTriangles`, matching the prepared-scene path: count triangle placements reachable from any declared scene, visit each node once, and deduplicate roots shared between scenes. Different nodes referencing the same mesh remain distinct placements. This is the union of declared scenes, not a count restricted to the active/default scene.

The focused fixture frames a real GLB directly, retaining a single-triangle mesh, an unused four-triangle mesh, four nodes and a nested placement. No exporter can prune those source objects before import.

| Fixture | Previous definition sum | Expected placed count |
|---|---:|---:|
| One scene; third placement unreachable | 5 | 2 |
| Two scenes; shared root plus third placement | 5 | 3 |

Four theory cases exercise both browser-first and file-export-first requests. They check the retained unused mesh, imported hierarchy/scene indices, source identity, original SHA-256, exact original array references and unchanged GLB bytes through `GetGlb` and `GetExportGlb`. The change does not rewrite, flatten or remove source data and does not alter output naming or destinations.

Validation: `ModelInstancesPortable01` builds the committed portable application with Full analysis, zero warnings and zero errors. Its following test compile was initially blocked by the ordinary 4 GiB memory admission; that receipt remains historical. After memory became available, `ModelInstancesTests02` passed all 19 focused cases. Test-only `38609b6` hoists constant expected arrays, removing three newly reported CA1861 warnings without changing assertions. `ModelInstancesTests03` passes the same 19 cases with zero failures/skips and 16 existing test warnings. Dependencies retain their recorded hashes.

`ModelInstancesWindows01` builds source `38609b6` with Full Release analysis, zero warnings/errors and the unchanged Shared pin. The actual `ModelInstancesGui01` native preview displays 96 triangles for eight placed boxes across seven stored mesh definitions (old sum 84). Clicking two placements of the same green mesh selects node 12/occurrence 7 and node 2/occurrence 1 with exact rasterized triangle hits. Back restores node 12. Three screenshots and structured checks are available in the [Shared visual review](../../Multitool.Shared/docs/awe-visual-review-20260930.html#model-instances). Normal closure exits 0, releases every graphics lease and reports no owner-release failures or dropped trace events.

These checks cover the changed count, original-byte ownership and synthetic native inspection. They do not establish new private-game fidelity, clean recursive restore/publish or release acceptance. The [complexity record](complexity/shared-model-instance-counts.json) reviews the changed production callable and two test methods against exact committed source hashes; generated constant-array initialization is accounted for separately.
