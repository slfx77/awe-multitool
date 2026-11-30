# Game compatibility

<!-- game-compatibility:begin -->

**The target is Supported for every applicable game build and media type, alongside the six framework milestones.** Ratings cover AWE’s normal product workflows. The inventory contains nine catalogued PC builds, one disc per title. Eight run on the AWE engine across its four generations; *Operation Krabby Patty* uses an unrelated engine and is outside the project scope. Each catalogued disc has its own row.

| Rating | Meaning |
|---|---|
| S · Supported | The build’s applicable media can be opened, viewed or played, and exported through the ordinary workflow. Representative real assets have been checked and no material gap is known within that cell’s stated scope. |
| P · Partial | At least one part works for the build. Coverage, fidelity, or verification of the end-user workflow is incomplete. For some movies the established part is discovery alone. |
| CLI | A dedicated command has verified output. The complete GUI workflow is open. |
| No | A known missing implementation prevents the workflow. |
| ? · Unverified | The available evidence is insufficient to rate this build and media type. |
| N/A | An audit of the original build establishes that it has no applicable media of this type. |

**Columns.** Archives covers browsing and extraction of the InstallShield 5 and 7 installers on every disc and of the OMT containers of generations 1 and 2. Images includes OMT canvases, loose JPEG, Targa, PNG, BMP and DDS files, and textures embedded in Granny models. Audio includes OMT `Wave` chunks, loose RIFF WAVE sounds and the voice files bound to dialogue rows. Video means the Bink movies shipped from *Employee of the Month* onward. Meshes covers OMT shapes, `.ASE` files and Granny 1 and 2 models. Actors covers the named characters, their appearances and portraits. Animation covers playback and usable export of ASE morph animation and Granny skeletal clips. Levels covers generation 1’s real-time 3D levels, the pre-rendered rooms of generations 2 and 3, and generation 4’s level files with their placed objects. Collision covers generation 1’s invisible blocking volumes, generation 2’s `GRID` rasters and generation 4’s walk grids, and their placement against the level. Scripts covers the script links in generation 1’s `.gam` levels, the script and dialogue tables of generations 2 and 3, and generation 4’s `.def` and `.txt` files. Each of the ten columns applies to at least one generation, so none is dropped. Generation 1 ships no movies, so its Video cells are N/A.

### Current work

1. **Lights, Camera, Pants! — Animation.** On the Reporter idle the reader follows the game’s Granny 2.4 DLL closely. The saved GLB places a vertex 943.849 mm from the DLL reference between two keys. The ordinary Blender and GLB writers do not yet save the complete clip. Granny playback validation (`docs/granny-playback-validation.md`, not yet committed)
2. **Battle for Bikini Bottom — Actors.** The native portrait command shows SpongeBob facing the camera in his authored outfit and initial idle; two 1920 × 1080 captures were inspected. `generate-actor-thumbnails` wrote original SpongeBob PNGs. Gallery and cache acceptance, directed gaze and deformation parity with the original runtime remain open. [Actor thumbnails](actor-thumbnail-cli.md)
3. **Lights, Camera, Pants! — Scripts and Audio.** Of 3,148 dialogue rows, 1,082 bind uniquely to their original voice file; 140 are missing, 13 ambiguous and 1,913 unsupported. The GUI played one original voice. Native checks of the export scopes, row states, source replacement and shutdown remain open. [Dialogue/audio binding](formats/dialogue-audio-binding.md) · [Scripts export](scripts-export-workflow.md)
4. **Employee of the Month, Battle for Bikini Bottom and Scooby-Doo 2 — Collision.** Each of the 394 generation-2 scenes carries two `GRID` rasters, and `scene --grid` exports each non-default raster exactly. Placing a raster over its room needs the `CAMR` projection, which has not been recovered. [Scene files](formats/awe-scene-files.md)

### Build ratings

The *Operation Krabby Patty* row is catalogued for completeness. Its engine is outside the project scope, so only the shared installer reader applies and its cells do not count toward the target. [Operation Krabby Patty](formats/awe-engine-family.md#operation-krabby-patty-is-a-different-engine) The staged *Jimmy Neutron vs. Jimmy Negatron* install is not vanilla: it holds a `DATA1\dat\debug.log` that the disc does not ship. Real-asset checks against it assert structure rather than content counts (`Sample/Catalog/catalog.md`).

<details>
<summary>Jimmy Neutron: Boy Genius (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2001-10-2, Final | P | P | P | N/A | P | ? | P | P | P | P |

</details>

<details>
<summary>Jimmy Neutron vs. Jimmy Negatron (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2002-8-28, Final | P | P | P | N/A | P | P | P | P | ? | P |

</details>

<details>
<summary>SpongeBob: Employee of the Month (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2002-9-4, Final | P | P | P | ? | P | P | P | P | P | P |

</details>

<details>
<summary>SpongeBob: Battle for Bikini Bottom (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2003-9-17, Final | P | P | P | ? | P | P | P | P | P | P |

</details>

<details>
<summary>Scooby-Doo 2: Monsters Unleashed (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2004-2-24, Final | P | P | P | ? | P | ? | P | P | P | P |

</details>

<details>
<summary>The SpongeBob SquarePants Movie (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2004-9-3, Final | P | P | P | ? | P | ? | P | P | ? | P |

</details>

<details>
<summary>SpongeBob: Lights, Camera, Pants! (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2005-9-16, Final | P | P | P | ? | P | P | P | P | ? | P |

</details>

<details>
<summary>SpongeBob: Nighty Nightmare (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2006-7-13, Final | P | P | P | ? | P | ? | P | P | P | P |

</details>

<details>
<summary>SpongeBob: Operation Krabby Patty (1 build)</summary>

| Platform | Build | Archives | Images | Audio | Video | Meshes | Actors | Animation | Levels | Collision | Scripts |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Windows | 2001-9-14, Final · out of scope | P | No | ? | ? | ? | No | ? | ? | ? | ? |

</details>

### Reading the ratings

- **Installers and containers.** The corpus test decoded every record of all nine cabinets, 18,653 in all, and matched 27 against independently installed files by SHA-256. The Windows and Linux executables listed all nine catalogs. The GUI browsing, preview and export acceptance used a synthetic cabinet; the original Boy Genius `level1.omt` passed the Files nested-shape selector. Native selector interaction and real-game visual checks remain open. [Archive behavior and acceptance](formats/archive-explore.md#acceptance-on-september-9-2026)
- **OMT and loose media.** The canvas and `Wave` readers written for the first game decoded every canvas and routed every container sound in the four OMT sequels without source changes. The loose images of the Movie and Nighty Nightmare decoded without failure. These are reader results; interactive checks of the Textures and Audio panes remain open. [Engine family](formats/awe-engine-family.md#what-already-works) · [Texture export checks](texture-export-checks.md)
- **Video.** Every disc from *Employee of the Month* onward ships Bink movies. Files classifies `.bik` as video by its name and exports original bytes. No build has a playback, poster or export check, so these cells are unverified.
- **Models and animation.** The Granny 2 census builds 958 documents from 3,143 files, with seven malformed, and reads 2,198 clips from 3,122 files, with 21 rejected. The Movie and Nighty Nightmare animation cells rest on that census alone. Saved GLB and Blender files of the measured Reporter clip report `Degraded` rows. [Granny 2](formats/granny2.md) · Granny playback validation (`docs/granny-playback-validation.md`, not yet committed)
- **Actors.** Portrait profiles cover Jimmy and Cindy in *Jimmy vs. Negatron*, SpongeBob in *Employee of the Month* and *Battle for Bikini Bottom*, and the Biologist and Reporter in *Lights, Camera, Pants!*. Other models keep full-model gallery artwork, and `generate-actor-thumbnails` reports them as unsupported. Boy Genius’s ASE characters, *Scooby-Doo 2*, the Movie and *Nighty Nightmare* have no profile. [Portrait bindings](granny-portrait-bindings.md) · [Actor thumbnails](actor-thumbnail-cli.md)
- **Levels.** Generation 1 levels assemble with placed meshes, sprites and sky. Every class that *Jimmy vs. Negatron* places is registered, which closes the class-registry gap still listed in the engine-family survey. Generations 2 and 3 composite 756 rooms. Nighty Nightmare’s 16 level files read to the byte and their objects can be inspected on the map; no 3D view of its world geometry is documented. [Level export](level-export-workflow.md) · [Scene files](formats/awe-scene-files.md) · [Generation 4 entities](formats/awe-gen4-entities.md)
- **Collision.** Generation 1 exports its invisible blocking volumes with `mesh --collision`. Generation 2 exports its authored `GRID` rasters without placing them. Generation 3 has no `GRID` record, and no other collision data has been identified, so the Movie and *Lights, Camera, Pants!* cells are unverified. Nighty Nightmare’s walk grids use the world transform recovered from `SB6.exe`. [Walk grids](formats/awe-gen4-entities.md#walk-grids)
- **Scripts.** All five table games decode 1,133 of 1,134 tables to their exact length; the exception is a save file. Generation 1 script links and generation 4 scripts and class descriptions match their censuses. GUI export was checked on fixture tables only. [Scripts export](scripts-export-workflow.md)
- ***Operation Krabby Patty*.** The disc holds loose PCX images, `.pro` actor files, WAV sounds and Smacker movies, and no OMT runtime. AWE has no PCX or `.pro` reader. Its WAV and Smacker files have not been tried.

<!-- game-compatibility:end -->

## Evidence

Drafted November 30, 2026 from documents, tests and commit messages; nothing was built or run for this draft. One line per rated cell; `?` cells have no line. Test classes are under `tests/AweMultitool.Tests/`. Document paths are relative to `docs/`. `WORKING-STATE.md` means `Multitool.Shared/WORKING-STATE.md` in the canonical Shared checkout as of this date.

### Jimmy Neutron: Boy Genius · Windows · 2001-10-2, Final

- Archives · P — `Core/Browsing/CabinetCorpusTests.EveryAvailableCabinetRetainsExactRecordPayloads` (IS5 records exact); `Core/Formats/Omt/OmtCorpusTests.EveryContainerParsesWithTheExpectedChunkCensus`; GUI nested selector on original `omt/level1.omt`, `WORKING-STATE.md:5694-5696`.
- Images · P — `Core/Formats/Canvas/CanvasCatalogTests` (1,614 canvases in 58 containers and 128 loose PNGs; header facts agree with a full decode); `OmtCorpusTests.EveryCanvasDecodesToItsDeclaredPixelCount`.
- Audio · P — `Core/Formats/Audio/WaveCorpusTests` (875 `Wave` chunks: 874 PCM, 1 MPEG; loop points inside the audio); `AudioCatalogTests.JimmyContainerCatalogueRemainsCompleteAndHasNoLoosePseudoSource`.
- Video · N/A — `formats/awe-engine-family.md:102` (generation 1 has no video).
- Meshes · P — `Core/Formats/Mesh/AseCorpusTests.EveryCharacterMeshExportsToAValidGlb` (254 files); `GltfExportCorpusTests.EveryGeometryContainerExportsToAValidGlb` (49 containers, 59,616 drawn triangles); retail `laser02.ASE` to Blender and GLB, `WORKING-STATE.md:117`.
- Animation · P — `AseCorpusTests.AnimatedMeshesCarryMorphTargetsAndAscendingKeyframes` (171 animated files); `AseNeutralSceneCorpusTests.EveryAseFileRetainsTrianglesTargetsAndAuthoredTiming`.
- Levels · P — `Core/Formats/Level/LevelAssemblyTests.Level1PlacesItsEntityMeshesAndSky` and `EveryLevelWithAnEntityFileAssemblesCleanly`; `GamCorpusTests.EveryEntityFileParsesAndConsumesItsBytesExactly`.
- Collision · P — `Core/Formats/Mesh/OmShapeCorpusTests.PolygonsWithAnUnresolvableMaterialAreTheInvisibleLayer`; `mesh --collision` includes the `BLOCKING_*` volumes, `formats/awe-engine-family.md:303-304`.
- Scripts · P — `Core/Formats/Level/GamScriptCatalogTests.TheCorpusWiringResolvesToTheKnownCounts` and `JimmyIsTheHubOfHisHomeLevel`.

### Jimmy Neutron vs. Jimmy Negatron · Windows · 2002-8-28, Final

- Archives · P — `CabinetCorpusTests` (IS5 records exact); 84 OMT containers among the 1,172 that parse, `formats/awe-engine-family.md:109,126`.
- Images · P — 2,216 canvases decode to PNG, `formats/awe-engine-family.md:109,127`.
- Audio · P — 1,033 `Wave` chunks routed, `formats/awe-engine-family.md:109,128`.
- Video · N/A — `formats/awe-engine-family.md:102` (generation 1 has no video).
- Meshes · P — `Core/Formats/Granny/GrannyCorpusTests.TheHeroCharactersExportToValidSkinnedGlb` (`jimmybase.grn`); 35 `3DSh` containers exported to glTF, `formats/awe-engine-family.md:130`.
- Actors · P — `Core/Formats/Granny/GrnPortraitBindingTests.AuthoredFaceAndShouldersFollowTheEvaluatedPose` (Jimmy and Cindy); Files portrait GUI built but not launched, `granny-portrait-bindings.md:114-121`.
- Animation · P — `Core/Formats/Granny/GrnExternalAnimationTests`; `CLI/GrannyExternalAnimationCommandTests`; `Core/Formats/Level/LevelCapturePreparationTests.FreshNativeCaptureMatchesEveryPlacedIdleInNegatronLevel`.
- Levels · P — `GamClassTableTests.EverySequelClassThePlacementDataUsesIsRegistered` (30 files, 5,317 objects, all 87 placed classes registered); `LevelAssemblyTests.EverySequelLevelAssemblesCleanly`; `Core/Operations/LevelComposedExportTests.Level3cExportsEveryPlacedGrannyClipAndJointBinding`.
- Collision · ? — `formats/awe-engine-family.md:303-304` says generation-1 collision (`mesh --collision`, the `BLOCKING_*` volumes) works, but no test or record checks it on this build.
- Scripts · P — `GamScriptCatalogTests.TheSequelWiringResolvesToItsOwnKnownCounts` (4,618 links, 4,368 resolved).

### SpongeBob: Employee of the Month · Windows · 2002-9-4, Final

- Archives · P — `CabinetCorpusTests` (IS5 records exact); 315 OMT containers parse, `formats/awe-engine-family.md:110,126`.
- Images · P — 2,808 canvases decode, `formats/awe-engine-family.md:110,127`; `Core/Formats/Bink/BinkTextureCorpusTests` (Granny 1 Bink textures).
- Audio · P — 1,906 `Wave` chunks routed, `formats/awe-engine-family.md:110,128`.
- Meshes · P — `GrannyCorpusTests.TheHeroCharactersExportToValidSkinnedGlb` (`SB_Model.grn`, 1,264 triangles, 48 joints).
- Actors · P — `Core/Formats/Granny/GrnEomPortraitBindingTests.OriginalIndexedHeadCropRetainsFullActorAndSelectedIdle`.
- Animation · P — `Core/Formats/Granny/GrnEomIdleBindingTests.OriginalCharacterPreparesIdleWithoutOverridingExplicitSelection`.
- Levels · P — `Core/Formats/Scene/SceneCorpusTests.EveryGeneration2SceneConsumesItsBytesExactly` and `EachGeneration2GameContributesItsOwnScenes`; 756 rooms composited across five games, `formats/awe-engine-family.md:135`.
- Collision · P — `SceneCorpusTests.EveryGeneration2SceneCarriesTwoWalkGrids`; exact raster export without placement, `formats/awe-scene-files.md:120-135`.
- Scripts · P — `Core/Formats/Script/ScriptTableCorpusTests.EachGameContributesItsOwnTables` (220 tables, 3,002 lines); Linux CLI table export to TSV and JSON, `modernization.md:235-237`.

### SpongeBob: Battle for Bikini Bottom · Windows · 2003-9-17, Final

- Archives · P — `CabinetCorpusTests` (IS7 records exact); 355 OMT containers parse, `formats/awe-engine-family.md:111,126`.
- Images · P — 4,153 canvases decode, `formats/awe-engine-family.md:111,127`; `Core/Formats/Granny/Gr2BinkManagedCorpusTests` (Granny 2 Bink textures).
- Audio · P — 1,281 `Wave` chunks routed, `formats/awe-engine-family.md:111,128`.
- Meshes · P — `Core/Formats/Granny/Gr2ModelCorpusTests.RepresentativeSkinnedModelsBuildAndExport` (SpongeBob, 1,264 triangles, 59 joints).
- Actors · P — native portrait CLI with two inspected 1920 × 1080 captures (`cba7489`) and `generate-actor-thumbnails` SpongeBob PNGs (`e86924ff`); GUI and cache acceptance open, `WORKING-STATE.md:834`.
- Animation · P — `SB_Idle1.GR2` replayed against the game’s Granny 2.1 DLL across 59 bones; saved-export deformation unmeasured, `granny-playback-validation.md:102-120`.
- Levels · P — `Core/Formats/Scene/SceneCompositorTests.EveryGeneration2RoomIsTheSizeOfItsOwnBackdrop` and `TheDepthOrderChangesRoomsWhoseLayersOverlap`; `SceneCorpusTests.EachGeneration2GameContributesItsOwnScenes`.
- Collision · P — `SceneCorpusTests.EveryGeneration2SceneCarriesTwoWalkGrids`; `formats/awe-scene-files.md:120-135`.
- Scripts · P — `ScriptTableCorpusTests.EachGameContributesItsOwnTables` (159 tables, 2,229 lines); `TheSaveFilesSharingTheScriptExtensionsAreRejected` (`users.sb3`).

### Scooby-Doo 2: Monsters Unleashed · Windows · 2004-2-24, Final

- Archives · P — `CabinetCorpusTests` (IS7 records exact); 418 OMT containers parse, `formats/awe-engine-family.md:112,126`; GUI scan of the 418 containers and normal close, `WORKING-STATE.md:5713-5715`.
- Images · P — 4,819 canvases decode, `formats/awe-engine-family.md:112,127`; `CLI/GrannyCommandTests.ManagedGranny2BinkExportsPinnedPixelsWithoutBeingCountedAsSkipped`.
- Audio · P — 1,061 `Wave` chunks routed, `formats/awe-engine-family.md:112,128`.
- Meshes · P — `GrannyCommandTests.DirectoryExportPreservesParentsForDuplicateModelStems`; `Gr2ModelCorpusTests.EveryCanonicalModelBuildsWithoutSemanticFallbacks` (five-game census).
- Animation · P — `Core/Formats/Granny/Gr2AnimationIntegrationTests.SnackRemainsStaticByDefaultAndAnimatesOnlyWhenExplicitlyPaired`; `GrannyCommandTests.ExplicitScaleShearOnlyAnimationIsAcceptedAndExported`; controller choices unmeasured, `granny-playback-validation.md:119-120`.
- Levels · P — `SceneCorpusTests.EachGeneration2GameContributesItsOwnScenes`; `Core/Formats/Scene/SceneFileSourceCorpusTests`; room compositor, `formats/awe-engine-family.md:135`.
- Collision · P — `SceneCorpusTests.EveryGeneration2SceneCarriesTwoWalkGrids`; `formats/awe-scene-files.md:120-135`.
- Scripts · P — `ScriptTableCorpusTests.EachGameContributesItsOwnTables` (369 tables, 2,421 lines).

### The SpongeBob SquarePants Movie · Windows · 2004-9-3, Final

- Archives · P — `CabinetCorpusTests` (IS7 records exact; generation 3 has no OMT container).
- Images · P — 2,170 loose images decode with no failures, `formats/awe-engine-family.md:134`; `SceneCompositorTests.EveryGeneration3PathResolvesToArtOnDisc`.
- Audio · P — `Core/Formats/Audio/AudioCatalogTests.LaterGamesExposeEveryLooseRiffWithARootRelativePath` (2,206 files); Linux CLI exported a Movie sound to WAVE, `modernization.md:235-237`.
- Meshes · P — `Gr2ModelCorpusTests.EveryCanonicalModelBuildsWithoutSemanticFallbacks` (census only); `Gr2Oodle0DecoderTests` and `Gr2Oodle1DecoderTests` (Movie files).
- Animation · P — `Gr2AnimationCorpusTests.EveryReadableAnimationUsesTheValidatedCurveSchemas` (census only; no Movie playback or export check found).
- Levels · P — `SceneCorpusTests.EveryGeneration3SceneReadsItsOwnPathAndCamera` and `EveryRawMovieIdleUsesItsDeclaredListAndLandsOnTheLoaderSuccessor`; `SceneCompositorTests.TheSkyIsAlwaysDrawnBehindTheSceneItBelongsTo`.
- Scripts · P — `ScriptTableCorpusTests.EachGameContributesItsOwnTables` (247 tables, 3,205 lines).

### SpongeBob: Lights, Camera, Pants! · Windows · 2005-9-16, Final

- Archives · P — `CabinetCorpusTests` (IS7 records exact).
- Images · P — `Gr2ModelCorpusTests.TrashcanRigidBindingCancelsAtBindAndExportsManagedDxt3` (256 × 256 DXT3); `Gr2BinkManagedCorpusTests`; loose `.sbg` and `.sba` verified by magic, `formats/awe-engine-family.md:246-247`.
- Audio · P — `AudioCatalogTests.LaterGamesExposeEveryLooseRiffWithARootRelativePath` (1,845 files); GUI playback of an original voice, `modernization.md:260-264`.
- Meshes · P — `Core/Formats/Mesh/Granny2StaticCorpusWriterTests.LcpTrashcanWritesStaticGlbWithoutDroppingOriginalClips`; `Gr2ModelCorpusTests.BubbleMachineUsesItsThreeLocalMaterialsAndSkipsHelpers`.
- Actors · P — `Core/Formats/Granny/Gr2PortraitBindingTests` (Biologist) and `Gr2ReporterPortraitBindingTests`; native Reporter portrait capture inspected, `granny-portrait-bindings.md:132-141`.
- Animation · P — `Gr2AnimationIntegrationTests.BiologistAnimationMapsSparseTracksByExactBoneNameAndExportsEveryChannel`; Reporter GLB 943.849 mm off between keys, `granny-playback-validation.md:3-8`; ordinary writers do not save the complete clip, `WORKING-STATE.md:117`.
- Levels · P — `SceneCorpusTests.EveryLcpDerivedChunkBelongsToItsRootSerializerChain`; `Core/Browsing/SceneBrowserCatalogTests.ShippedChaptersRetainExistingCensus`.
- Scripts · P — `ScriptTableCorpusTests.EachGameContributesItsOwnTables` (138 tables, 3,562 lines); `Core/Formats/Script/DialogueAudioCorpusTests.AllLcpDialogueTablesReportTheirResolutionCoverage`; `formats/dialogue-audio-binding.md:17-21`.

### SpongeBob: Nighty Nightmare · Windows · 2006-7-13, Final

- Archives · P — `CabinetCorpusTests` (IS7 records exact); `formats/awe-engine-family.md:157-161`.
- Images · P — 609 loose images decode with no failures, `formats/awe-engine-family.md:134`; `Gr2ModelCorpusTests.MayaColorMapUsageResolvesAsBaseColor`.
- Audio · P — `AudioCatalogTests.LaterGamesExposeEveryLooseRiffWithARootRelativePath` (247 files).
- Meshes · P — `Gr2ModelCorpusTests.RepresentativeSkinnedModelsBuildAndExport` (bonefish, 890 triangles, 13 joints).
- Animation · P — `Gr2AnimationCorpusTests.EveryReadableAnimationUsesTheValidatedCurveSchemas` (census only); `Gr2Oodle1DecoderTests` (a Nighty Nightmare file).
- Levels · P — `Core/Formats/Gen4/Gen4CorpusTests.EveryLevelFileConsumesEveryByte` and `TheLevelObjectsAndPropertiesMatchTheCensus` (16 files, 5,633 objects); commit `dc41b91` inspects every object through the shared map controls.
- Collision · P — `Gen4CorpusTests.WalkGridRendersMatchTheValueAndBoundsCensus` and `ScriptedBarricadesPinTheWorldTransformAndCollisionGroups`; `formats/awe-gen4-entities.md:61-122`; GUI export checked on a fixture, `shared-scene-grid-export.md:36-40`.
- Scripts · P — `Gen4CorpusTests.TheScriptsSplitFromProse` and `TheClassDescriptionsResolveKeysLastWins`; `Core/Browsing/Gen4ScriptBrowserCatalogTests.NightyNightmareMatchesExistingTextCensus`.

### SpongeBob: Operation Krabby Patty · Windows · 2001-9-14, Final

- Archives · P — `CabinetCorpusTests` reads every staged build’s cabinet, this IS5 disc included; nine builds, `formats/archive-explore.md:332-336`.
- Images · No — 3,548 PCX files; no PCX reader in `src/`; `formats/awe-engine-family.md:37-42`.
- Actors · No — `.pro` actor files have no reader in `src/`; `formats/awe-engine-family.md:39-42`.
