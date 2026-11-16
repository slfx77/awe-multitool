# Shared Explore milestone

This milestone adopts the shared browser shell and window-owned source session while retaining
AWE's existing format readers, maps, media previews, and command-line converters.

## Implemented behavior

- One folder source header serves Data, Maps, and Assets. Refresh publishes a new source generation.
- Data shows entity properties, scripts, and dialogue. Maps groups 3D levels, 2D scenes, and Walk
  grids. Assets groups Meshes, Textures, and Audio. Each group remembers its last selected pane.
- The seven existing controls remain in the visual tree. Navigation changes visibility, preserving
  WebView2 and native preview lifetimes. The persistent workspace is attached before its first load.
- `ExploreWorkspace` owns the shared `BrowserSession`. Lazy pane scans acquire a source lease and
  use that generation's cancellation token. Replacing a source cancels scans, prevents stale scan
  results from applying, and keeps a leased reader valid until its consumer finishes.
- Settings persists system/light/dark theme and system/English language using the shared JSON store.
  Theme changes apply immediately; language changes apply on restart. The shell labels are in an
  embedded English catalog with shared fallback. Existing detailed pane strings remain in place.
- `AweMultitool preferences [--theme system|light|dark] [--language system|en-US]` reads or changes
  that same application preference file. Omitted options only read. Invalid values do not overwrite
  existing preferences. Windows no-argument GUI launch and existing CLI verbs remain available.
- Root central package versions and lockfiles now pin Core, Media, and WinUI to
  `0.1.0-preview.20260909.4` without checked-in DLLs or project references into sibling repositories.
  The initial shell verification below used `.2`; later glTF and thumbnail adoption moved to `.4`.

## Rebuilding binaries and the Bink decoder

Current builds use the recorded `shared/Multitool.Shared` Git submodule and project
references. The prerelease-package commands in the historical section below do not
describe the current build. Use the .NET SDK selected by `global.json`, PowerShell 7,
and the Windows SDK/WinUI prerequisites recorded for a Windows candidate.

The adapted Bink decoder is compiled into the AWE executable. A modified decoder is
used by rebuilding AWE; replacing a separate Bink DLL does not replace this code.
Its source and retained notices are identified in
[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md#ffmpeg-bink-video-decoder).

For each binary distribution, provide a matching source record that identifies:

- The exact AWE commit, every recursive submodule commit, and any additional source
  changes used to produce the binary. Include the modified source, not just a list
  of changes or a link to a moving branch. A repository archive that omits submodule
  contents is not the complete build input.
- The application and pinned Shared source, including the Bink files and their
  dependencies, embedded resources, project files, `global.json`, `Directory.*.props`
  and targets, analyzer configuration, committed package lock files, and build
  scripts. Record package sources and any additional build inputs required by the
  tested recipe; keep genuine imported license and notice files with these sources.
- The tested SDK/toolchain versions, operating system, framework, runtime identifier,
  configuration and build/publish options, plus hashes of the delivered binaries
  and corresponding source artifact. Identify where recipients obtain that exact
  source alongside the binary; a statement that source exists in this repository
  does not by itself identify the source used for a particular executable.

In a source checkout at that recorded AWE commit, initialize its recorded submodules
with `git submodule update --init --recursive`, without `--remote`. Check
`git rev-parse HEAD` and `git submodule status --recursive` against the source record
before making a decoder change. Retain any recipient changes separately from the
original source identity. Game assets, proprietary game DLLs and private corpus
directories are not build inputs and must not be added to the source delivery.

Run the existing build wrapper from the repository root. `AnalyzerProfile=Fast`
remains available for development builds with locked restore; it does not replace
Full analysis for publication. For example, on Windows:

```powershell
./tools/scripts/build.ps1 -Action build -Project src/AweMultitool/AweMultitool.csproj -Framework net10.0-windows10.0.26100.0 -Configuration Release -AnalyzerProfile Fast -Isolated -MaxNodes 1 -Property RestoreLockedMode=true
```

For the portable CLI, run this source build in PowerShell on Linux:

```powershell
./tools/scripts/build.ps1 -Action build -Project src/AweMultitool/AweMultitool.csproj -Framework net10.0 -Configuration Release -AnalyzerProfile Fast -Isolated -MaxNodes 1 -Property RestoreLockedMode=true,EnableWindowsTargeting=true
```

`EnableWindowsTargeting` permits restoration of the declared Windows targets; the
selected build target is the portable CLI. These builds include their own locked
restore. Do not rewrite package locks or drop declared frameworks to make restore
pass. A failed restore remains a rebuild issue against the recorded inputs.

Full Windows and Linux publications have since passed at their recorded source
checkpoints. Sonar is no longer a pending prerequisite for these commands. The
coordinator still requires `AnalyzerProfile=Full` for publishing; existing warning
remediation and manual review obligations remain separate.

### Recorded Full Windows publication

The retained November 11 runner
`TestOutput/resume-canonical-pin-20261111/run-windows-delivery.ps1` used SDK 10.0.401
and the following command from the application root. `-Action publish` performed
the locked restore; this command did not reuse Fast output or disable restore.
Its successful logs and source/PDB/notice checks remain in that batch's
`windows-delivery/` directory. The output below identifies the historical run;
use a new output directory for a later candidate rather than overwriting it.

```powershell
./tools/scripts/build.ps1 -Action publish `
    -Project src/AweMultitool/AweMultitool.csproj -Framework net10.0-windows10.0.26100.0 `
    -Configuration Release -AnalyzerProfile Full -MaxNodes 1 -CompilerParallel $false `
    -Isolated -CompilerHeapCapGB 4 -MinFreeGB 1 -MinCommitHeadroomGB 6 -TimeoutMinutes 45 `
    -Property 'RestoreLockedMode=true','PublishDir=C:/dev/Multitool/_local-delivery-20261111/AweMultitool/win-x64/'
```

### Recorded Full Linux source build and publication

The November 12 `source-linux-20261112-final1` source-only run used AWE
`fa93cdb65230932cfd334184ce774016517cddc5`, Shared
`aa09b4681ecf97c73556b745c62dfd53ffae4c98`, SDK 10.0.401 and Ubuntu 24.04.
The retained validation script has SHA-256
`baeda29a6b39f24abc1d6d68a3aa0e339fefd53ea19f07504e68b065e111053c`.
Its `awt-dialogue` phase restored the complete test/application graph first, then
built and published without another restore. The essential commands were:

```bash
# Run within the prepared combined source root containing awt/ and NuGet.Config.
compiler_serial="$PWD/awt/shared/Multitool.Shared/build/compiler-serial.rsp"
dotnet restore awt/tests/AweMultitool.Tests/AweMultitool.Tests.csproj \
    --locked-mode --configfile "$PWD/NuGet.Config" -p:Configuration=Release \
    -p:AnalyzerProfile=Full -p:EnableWindowsTargeting=true \
    -p:UseSharedCompilation=false -p:BuildInParallel=false \
    -p:RestoreAdditionalProjectSources= -m:1 -nodeReuse:false
build=(-c Release -m:1 -nodeReuse:false -p:UseSharedCompilation=false
    -p:BuildInParallel=false -p:AnalyzerProfile=Full
    "-p:RestoreConfigFile=$PWD/NuGet.Config" --no-restore
    -p:EnableWindowsTargeting=true "-p:CompilerResponseFile=$compiler_serial")
dotnet build awt/tests/AweMultitool.Tests "${build[@]}"
dotnet publish awt/src/AweMultitool "${build[@]}" -f net10.0 -r linux-x64 \
    --self-contained true -o "$PWD/publish/awt"
```

Here `compiler_serial` selects AWE's captured `build/compiler-serial.rsp`, byte-identical
to the first captured copy selected by the retained runner. Its preparation verifies the archive and captured files and
creates `NuGet.Config` with the captured local source-built Win2D packages plus
NuGet.org. It uses a source-only package cache, disables node reuse/shared
compilation, and preserves the source snapshot and locks. These are prepared-layout
commands, not instructions to omit configuration or use a moving package/source pin.
Private game assets are external test inputs, not requirements for compiling AWE.

The recorded restore passes neither a target-framework override nor a global RID
or self-contained override. The complete committed graph supplies the Linux RID
assets; the subsequent `--no-restore` publication selects `net10.0`/`linux-x64` and
self-contained output. Do not propagate a new global RID into dependency restores
or rewrite locks to suppress a mismatch. Preserve the existing publication and
select a fresh prepared/output directory for a new run.

The selected Linux executable is SHA-256
`3a6756fa1c0c56e3a8371dced520c07a41f9412cec780b510b5db7dce0bec82a`.
Its existing dialogue-audio result matches the original and refuses overwrite.
`APPLICATION-SOURCE.md` beside that local delivery identifies the retained common
archive and exact source selection. Today's newer `f4c2cbae4a5a4e37f62f01a791e610e8f9cb8210`
source is not included in that historical binary or qualified by its receipts.

Keep the readable `LICENSE`, `THIRD-PARTY-NOTICES.md`, `LICENSES/` and contributed
`notices/` files from the publish output with the executable. Single-file publishing
does not make the executable alone the complete distribution. Include these rebuild
instructions in the matching source delivery and record any platform-specific
adjustments actually required by the qualified build.

The November 15 modified-Bink demonstration passes for this retained source
selection. A diagnostic change in `BinkPlaneDecoder.CropPlane` clears decoded rows;
an application-only Full `net10.0` rebuild reuses the restored dependency graph
with `--no-restore -p:BuildProjectReferences=false` and the configuration/serial
compiler properties above. Build: 108.97s, 3206 warnings, zero errors.
The public `granny <carbase.grn> --textures <directory> --verbose` route exports
one 128x128 BIKi texture. The rebuilt decoder changes all 16,384 pixels. Restoring
the exact source and 47 application/compiler outputs reproduces the baseline PNG
byte-for-byte. The selected published executable was not replaced. The ordinary
log and three small images are retained under Shared's
`TestOutput/quality-20261115/awe-bink-replacement/`.

Matching-source results remain bound to this historical checkpoint. A later
selected binary needs its own matching source, notice and platform binding;
this demonstration does not qualify newer source or settle component terms.

## Building and validation

The September 9, 2026 candidate used local Shared prerelease packages. These historical
commands supplied the package directory as an additional restore source:

```powershell
./tools/scripts/build.ps1 -Isolated -Property 'RestoreAdditionalProjectSources=C:/path/to/Multitool.Shared/TestOutput/packages' -BuildArgs '-v:minimal'
dotnet tests/AweMultitool.Tests/bin/Release/net10.0/AweMultitool.Tests.dll --progress off
dotnet tests/AweMultitool.Tests/bin/Release/net10.0/AweMultitool.Tests.dll --progress off --explicit on --filter-class '*AudioCatalogTests' '*CanvasCatalogTests' '*ScriptTableCorpusTests' '*Gen4CorpusTests' '*ExploreWorkspaceTests' '*PreferencesCommandTests' '*LatestOnlyJobTests'
./tools/scripts/test-explore-smoke.ps1 -Folder 'C:/path/to/installed/game'
```

The build wrapper serializes compilation through the machine-wide build lock. On Windows the
solution builds the portable `net10.0` CLI and `net10.0-windows10.0.26100.0` WinUI targets.

Verified on Windows on 2026-09-09:

- Full solution build: portable CLI and Windows WinUI targets succeeded, zero errors. The final
  build reports one existing `S108` empty-catch warning in `Core/Formats/Audio/AudioCatalog.cs:50`.
- Default suite: 329 passed, zero failed; 186 explicit corpus tests were not selected.
- Focused source/session/settings and audio/texture/dialogue/grid corpus run: 38 passed, zero
  failed, zero skipped, using the available private `Sample` fixture junction.
- Regression coverage checks leased source replacement, refresh generation, invalid/canceled
  source preservation, stale worker suppression, preference persistence and validation, CLI routing,
  and embedded shell strings.
- A follow-up portable build and the 38-test focused suite verified that a throwing retirement
  callback cannot dispose a newly published source or leave its displayed folder stale.
- Windows UI Automation smoke: no-argument startup/navigation passed. A second run using the
  Employee of the Month fixture visited all seven panes, returned to the remembered Meshes pane,
  verified one source picker, refreshed the startup folder, and closed the application successfully.
- The Windows executable's `preferences --help` route exited zero and printed the CLI command help.

Local evidence is ignored under `TestOutput/modernization`: `windows-build-final.log`,
`default-tests.log`, `explore-corpus-tests.log`, `gui-smoke.log`, `gui-noargs-smoke.log`, and
`windows-cli-help.log`. No game assets are checked in.

## Remaining program work

The Explore source header currently opens folders. Existing CLI cabinet/disc extraction remains
available; direct archive opening in Explore still needs an archive-backed source adapter and
format catalogs that consume entry streams. No archive picker is presented by this milestone.

Folder tri-state batch selection, a combined asset gallery, additional dialogue/audio profiles, shared
renderer/media adapters, complete pane localization, additional language catalogs, accessibility
polish, and full playback/export interaction checks remain later stages. Existing animation/export
behavior is preserved, including explicit Granny 2 animation selection and normalized model
conversion. This milestone does not alter game binaries, native hook code, or corpus contents.

The original shared-shell milestone was built and tested on Windows. Later Linux and dialogue
acceptance are recorded below. macOS execution, broad animation coverage, and complete theme
contrast review remain unverified.

## Linux acceptance of shared packages and glTF

On September 9, 2026, the final shared `.4` snapshot built and published on Ubuntu 24.04 x64
under WSL2 with .NET SDK 10.0.400/runtime 10.0.11. The default portable suite passed 330 tests
(186 explicitly filtered); a focused skinned/glTF corpus, Granny 1/2 model/animation and shared
Explore/preferences/job suite passed 43 tests with zero failures or skips. The two suites overlap.
One existing `S108` AudioCatalog warning remained at that point.

The trimmed self-contained Linux executable exported a Jimmy Neutron level to one GLB with
141 meshes and 47 PNGs, an Employee of the Month table to 26 TSV rows plus JSON, and a Movie
sound to mono WAVE at 22,050 Hz with 87,455 frames. The Linux executable SHA-256 was
`69e6467a3e5f13391df760130c1a489f0d6eedd9f185354317a7c04f25cda678`.
This precedes the later dialogue changes. Exact source/package hashes and commands are recorded
in the companion shared repository's `docs/linux-validation.md`, with ignored evidence under
`TestOutput/linux-acceptance/acceptance-20260909-awt-v4`.

## Scene dialogue/audio milestone

The portable `dialogue-audio` operation and Scripts details use one resolver for the LCP PC
`Dialogue/<scene>.sbt` / `VO/<scene>/...sbv` layout. It retains original table/row identity,
all four binding fields, source-relative paths, and original SHA-256 hashes. Missing and
ambiguous bindings are explicit; unsupported naming schemes do not fall back to basename guesses.
An explicit `--row` can export a unique match, atomically and without overwriting existing output.
The preview offers Play/Pause/Stop and cancels obsolete work when the row or source changes.
Audio changes after resolution require refresh. Each player owns its own cache directory, and
late platform callbacks cannot mutate a replacement player. The existing AudioCatalog malformed
input catch now explains its intent, resolving the earlier `S108` warning.

The profile, source/line conventions, corpus limitations and original fixture hashes are documented
in [dialogue/audio binding](formats/dialogue-audio-binding.md). Final verification on September 9,
2026 passed:

- Windows full solution build: zero warnings and zero errors, covering portable CLI, WinUI and tests.
- Windows default suite: 337 passed, zero failed, 187 explicit corpus cases not selected. A separate
  dialogue run passed all eight cases with no skips, including the available 99-table private corpus:
  3,148 rows comprise 1,082 unique matches, 140 missing, 13 ambiguous and 1,913 unsupported.
- Windows GUI-target executable: `dialogue-audio --row 1` emitted directly parseable JSON. UI Automation
  resolved the original voice and observed platform playback advance to `00:01 / 00:02`; selecting
  the missing second voice disabled playback, and refreshing the source cleared the preview.
- Ubuntu 24.04 x64 under WSL2, SDK 10.0.400: all eight final dialogue cases passed without skips.
  Portable build and trimmed self-contained publish completed with zero warnings and errors.
  The published executable emitted valid JSON, exported the original mono 22,050 Hz WAVE with
  49,338 frames, verified its exact SHA-256, and refused a second export to the same destination.
  Its SHA-256 is `b72f1ac74afe63ad58891c729a9da37c06b6710aa156478634082fa982c90415`.

The first Linux executable check exposed the existing ASCII startup banner before the JSON report.
The command entry point now suppresses that banner for `dialogue-audio`; the fresh final Linux
snapshot and Windows executable check verified the correction. The earlier Linux run also passed
16 dialogue and existing audio catalog/command cases; the final run focuses on the eight changed
feature cases. These runs overlap and are not additive test coverage.

Reproduce the focused Windows checks after the build with:

```powershell
dotnet tests/AweMultitool.Tests/bin/Release/net10.0/AweMultitool.Tests.dll --progress off --explicit on --filter-class '*DialogueAudioResolverTests' '*DialogueAudioCorpusTests'
./tools/scripts/test-dialogue-smoke.ps1 -Folder 'C:/path/to/fixture' -Screenshot 'C:/path/to/preview.png'
```

The GUI fixture contains the original `Dialogue/BM_Front.sbt` and only its first original voice
`VO/BM_Front/BM_Frontaaa.sbv`, so the second row exercises a missing voice. Evidence is ignored
under `artifacts/modernization`: `dialogue-final-build.log`, `dialogue-default-tests-final.log`,
`dialogue-tests-final.log`, `dialogue-windows-cli.json`, `dialogue-gui-smoke-final.log`, and
`dialogue-preview-final.png`. Shared `docs/linux-validation.md` records Linux source hashes,
commands and evidence under `TestOutput/linux-acceptance/acceptance-20260909-awt-dialogue-v2`.

Script export also captures its source root before the folder picker, keeping an already selected
export independent of later browsing changes. Linux checks did not exercise an audio device;
Windows playback progression is platform evidence, not semantic listening or lip-sync verification.
macOS, other games' voice layouts, and full dialogue localization remain unverified or unsupported.

## Local Windows publish acceptance

On September 9, 2026, the verified Release GUI target published into a fresh local directory
using `--no-build --no-restore`, after current source/configuration and assembly/PDB source
checksums were verified. Publish completed without warnings or errors. The compressed
self-contained `win-x64` executable retains compile target 26100 and minimum Windows version
17763; GUI trimming was not enabled. Its SHA-256 is
`24745b79df8750f5713a2276650c579e5747b7d041731b822da0635317667652`.

The actual published executable passed no-argument startup, shared Explore navigation, source
refresh, and existing CLI routing. All seven panes were visited, and published dialogue playback,
missing-voice handling, and JSON line inspection passed. Third-party notices and license texts
remain beside the application bundle. All owned GUI
processes closed after verification. The companion shared repository records commands, source
and binary hashes, exact options, and limits in `docs/windows-publish-awt-otv.md`, with ignored
evidence under `TestOutput/windows-publish-awt-otv-v1`. This was a local development publish on
the current Windows host, not a public release or certification of every supported OS version.

## InstallShield archive Explore increment

The next accepted source adapter opens an InstallShield cabinet without extracting the installation.
Data and Assets share exact record identities, filtering and persistent checked selection, with
standalone image/WAVE previews and selected original export. Native folder panes remain available;
archive Maps, model companions, dialogue binding and nested browsing are explicit unsupported cases.
See [archive source behavior and limits](formats/archive-explore.md).

Windows builds passed with zero warnings/errors; the default suite passed 351 tests with 188 explicit
cases unselected. The focused Windows and Linux suites each passed 19/19 without skips, including
18,653 exact record reads across nine cabinets and 27 independent installed-file hash comparisons.
Windows GUI selection, preview/playback, export, refresh and folder/archive switching passed.
The actual Windows executable and trimmed Linux published binary each passed 14 JSON/selection/export
checks, including all nine real catalogs. The Linux binary SHA-256 is
`392666f6516a9524788a95a2f82635679529ea8c38d97717aad440ab3632e502`.

Linux used a fresh snapshot and NuGet cache, full-framework/RID `--locked-mode` restore, and
`--no-restore` build/publish. Both committed lock files remained byte-identical throughout. Source
and binary hashes, exact commands and platform limits are recorded in shared `docs/linux-validation.md`.
The archive GUI evidence applies to this Windows build output; the earlier published Windows bundle
above predates this increment. No public release was produced.
