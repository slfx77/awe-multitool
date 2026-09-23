# AWT native Models integration candidate

Status: source implementation and portable tests authored; **unvalidated**. No SDK, native application, or graphical parity run has executed for this candidate. The existing 4 GiB build-admission requirement remains in effect. This is a bounded increment of the existing native-viewer migration, not completion of application gate 2 or the wider shared GUI program.

The candidate starts from complete application checkpoint `2cf7118eb64c173697bf0d9f890ef83b2b1a50e0` and references Shared `8215fc9b5102417b956f321f34967c82940618f9`. The separate thumbnail-cache candidate is unchanged. Native admission itself also awaits its queued SDK/native checks.

## Executable route and boundary

After the coordinated build and lock-file update are validated, launch the Windows GUI executable with:

```powershell
AweMultitool.exe --viewer-parity tests/AweMultitool.Tests/Fixtures/native-unlit-placements.ase --report fresh-report.jsonl
```

The report's parent must already exist; a report is created with `CreateNew` and cannot overwrite prior evidence. The portable executable reports that this route requires the Windows GUI and Direct3D12. Existing CLI verbs, `capture` options, WebView assets, and ordinary GUI launches retain their existing behavior.

This route opens the actual Explore folder session and Models pane. It uses the existing folder scan, companions, `AseParser`, and `AseSceneBuilder`. The same selection converter still produces GLB export output. The native presenter receives the resulting `ModelDocument`, passes it through `AseNeutralSceneAdapter`, and submits the exact resulting `SceneDocument` to `NativeSceneInput`; it never reads or decodes the GLB. Eligibility is the versioned `awt-ase-static-opaque-unlit-v1` policy:

- ASE with a single scene (including the existing derived-root case), explicit valid materials, opaque alpha mode, and unlit surfaces.
- No skeletal or morph animation, skins, implicit material fallback, missing texture references, or the adapter's existing unsupported node extensions.
- Encoded texture validation, renderer material admission, device availability, and CPU/GPU budgets remain separate checks. Failure selects the existing browser renderer after successful native cleanup. Cleanup failures remain observable.

No ordinary-launch default cutover is made. Unadmitted animation, lit/transparent material, Granny, shape, level, and GLB paths retain the browser implementation pending native parity. Existing native capture/readback is not yet a supported application API; the existing capture command remains the temporary compatible implementation.

## Reused behavior and ownership

`AseNativeModelPresenter` only connects application policy and data. Rendering uses Shared `NativeSceneView`; gestures and stationary-click classification use `NativeSceneCameraInput`; framing and navigation use Shared camera mathematics; picking and source/placement identity use the view's shared inspection controller. No AWT camera renderer, ray intersection implementation, or replacement session was added.

Selection conversion retains the existing `SharedFolderBinding` lease and links preview cancellation to that exact snapshot. The native factory acquires another lease only if invoked, with failure-safe transfer, and releases it after native retirement. Source replacement invalidates camera/click authority; per-operation guards prevent a late clear or measurement continuation from changing a newer presentation. Normal `Loaded`/`SizeChanged` measurement is awaited under cancellation; layout is never forced. Navigation preserves the camera and prepared document while stopping playback. Window cleanup uses Shared `WindowLifetime`, waits for conversion tasks, disposes input/view while mounted, and releases graphics only after successful Models cleanup.

The existing loose-file and companion readers are still path-based and not all are internally cancellation-aware. A BrowserSession lease retains resource lifetime and generation; it does **not** freeze filesystem bytes. Normalized scene arrays are copied by the existing adapter. The trace makes no byte-for-byte source/companion correspondence claim. Legacy conversion work must finish before the window can retire its retained lease.

The pilot uses the builder's right-handed Y-up coordinates with no inferred conversion to meters. It frames indexed rest bounds and uses an explicit bounded orbit/pan/dolly policy. Framing scratch payload is capped at 128 MiB; native pose/normal pair payload at 256 MiB, each encoded PNG copy at 16 MiB, retained RGBA at 256 MiB, GPU geometry at 256 MiB, GPU texture/staging at 512 MiB, and depth at 128 MiB. These are independent payload limits, not total process/driver budgets; the existing source parser and exporter are not newly bounded by this change.

## Actual evidence and missing acceptance

The JSONL trace records runtime admission, exact normalized-document reference equality, native sample/presentation revisions, acknowledged camera, input changes, source acquisition/release, geometric inspection, cleanup failures, and final graphics lease count. Its queue holds at most 256 observations and explicitly counts overload drops. Reports always mark visual parity as `not-assessed` and native readback as `not-integrated`. A prepared document or generated report is not proof that the expected pixels were presented.

Picking currently uses the shared **both-face geometric** profile and displays the original node, primitive, and triangle indices. The provider's source generation is its native request domain; the separate acquisition/admission events record the Explore generation. Duplicate labels are not identities. This increment does not assert renderer-visible occlusion, material-sidedness parity, outline highlighting, keyboard fly/walk/jump, common inspection-panel completion, source-navigation actions, or native capture. Those remain in the existing shared native-viewer milestone.

Twenty-five portable test cases are authored, not run: real ASE parser/builder/adapter geometry and duplicate placements; explicit fallback cases; independent copied buffers; cancellation; framing at three aspects and shared dolly; option parsing and unchanged capture/ASE routing; source retirement with repeated asynchronous disposal; fresh reports and bounded overload accounting. The committed fixture is synthetic authored geometry, not a private game asset.

Next validation, without lowering memory admission:

```powershell
./tools/scripts/build.ps1 -Action test -Project tests/AweMultitool.Tests/AweMultitool.Tests.csproj -Isolated -TimeoutMinutes 1
./tools/scripts/build.ps1 -Action build -Project AweMultitool.slnx -Isolated -TimeoutMinutes 1
```

Restore the new native project dependencies and commit the resulting exact lock updates only after actual restore succeeds. Run the full portable suite and clean Windows build/publish. Then use the same fixture route for actual presentation, both placements, orbit/pan/dolly, dragging without picking, resizing, pane/settings return, source replacement during preparation, language changes, and mounted close. Inspect acknowledged frame/camera fields, source release events, zero remaining graphics leases, and dropped/failure counts. Capture screenshots or supported device readback with matching source/build identities and compare to the preserved baseline. Extend checks to real opaque textured ASE fixtures before widening admission or adopting any default native route. Record every unavailable fixture/device check as outstanding.
