# Compact Explore navigation

The window now uses native left navigation. An expanded Explore group contains
the shared Data, Maps and Assets items. Maps owns 3D levels, 2D scenes and Walk
grids; Assets owns Meshes, Textures and Audio. Selecting a group returns to its
remembered native pane. Domain items are created once, and navigation changes
only the visibility of the existing controls.

The horizontal destination buttons and the second row of domain buttons are
removed. One compact source toolbar provides folder, archive and refresh
commands, with localized accessible names/tooltips and a trimmed source path.
Application settings use the native Settings destination and contain only theme
and language. Source changes update Explore capabilities and previews while
keeping Settings selected when it is active.

Folder-only domain items and Maps are hidden for archive sources. Archive Data
and Assets retain their catalog, checked selection and preview behavior. Returning
to a folder restores the domain items and their remembered choices. Source
retirement still stops old audio and uses the existing window-owned session and
preview disposal paths.

The empty legacy source rows in Scripts and Scenes no longer reserve vertical
space. Meshes shows a contextual path for an explicitly opened model; the shared
folder path is displayed only in the source toolbar. Model conversion and preview
backend implementations are unchanged by this navigation increment.

Data retains its three resizable columns. Their minimum widths now allow a
900-pixel window to show the detail pane, and source-toolbar margins no longer
add invisible width around the native pane layout.

Stable navigation automation identities are:

| Destination | Automation identity |
| --- | --- |
| Application navigation | `Application.Navigation` |
| Explore | `Navigation.Explore` |
| Shared destinations | `Explore.data`, `Explore.maps`, `Explore.assets` |
| Map panes | `Explore.maps.Levels`, `Explore.maps.Scenes`, `Explore.maps.Gen4` |
| Asset panes | `Explore.assets.Models`, `Explore.assets.Textures`, `Explore.assets.Audio` |
| Application settings | `Navigation.Settings` |
| Source commands | `Explore.OpenFolder`, `Explore.OpenArchive`, `Explore.Refresh` |
| Source path | `Explore.SourcePath` |
| Preference controls | `Settings.Theme`, `Settings.Language` |

The final Windows GUI build containing the five-file ASE portability correction
and coordinated shared `.10` packages passed with no warnings or errors. A fresh
single-file publish was tested, with its executable hash and matching build PDB
recorded. The PDB verified 322 source files and separately listed 55 generated
virtual documents; all 433 captured source/project inputs remained unchanged.

Native Explore automation passed 50 checks covering all seven panes, repeated
view selection, parent-view memory, direct Explore selection, Settings, and
keyboard Enter while the owned window held foreground focus. At 900 by 700
pixels, every source command and the complete Data detail pane remain accessible.
Light and Dark settings were exercised and the original System preference was
restored. Refresh followed immediately by Settings retained that destination.

The real `3Darrow.ASE` fixture appears as Cursor through the authored `C3DCursor`
class mapping. Its native preview displays 28 triangles, one texture and three
frames. The companion-dependent `bennywalk.ASE` preview displays 496 triangles,
one texture and five frames, although that source contains no texture-coordinate
rows. Both previews paused and resumed, with visibly different captured poses.
A Settings round trip retained the selected Benny model and walk animation.
These are native integration checks, not frame-by-frame fidelity comparisons.
The supplied startup folder used a Windows case alias; physical source filenames
remained exact. Explicit single-file ASE aliases and case-only collisions are
covered by the 62 focused portable tests, which passed on Windows and Linux.

Archive acceptance used the same published executable and passed duplicate
identities, filtering, checked export selection, image and WAVE preview,
stop-on-leave, four byte-identical original exports, refresh, and folder/archive
replacement. Source changes retained Settings and correctly hid or restored Maps.
Each receipt identifies the tested executable and the archived compiled assembly.
Three earlier automation failures remain recorded: unverified input, a popup
selection timing issue, and WinUI control-view enumeration stopping at WebView.
The final harness verifies text/menu state and uses the raw accessibility tree
for controls following the embedded viewer. Its screenshot guard verifies the
owned top-level window while admitting that window's embedded child renderer.
No application change was needed for these harness corrections.

The category-filter audit found no category button strip in AWT. Texture depth
and size already use dropdowns, with a transparency checkbox. Other asset lists
use text filtering. Camera modes, Wireframe, Animate and Loop are rendering or
transport controls; the native sidebar children select distinct domain views.

Exact pre-edit source copies and an implementation manifest are retained in the
companion shared repository under `TestOutput/pending-navigation/awt/`, alongside
`native-ase-portability-v10/final-acceptance.json`. Earlier build and automation
receipts remain historical evidence. This pass
does not change package pins, locks, public packages, media adapters or original
application checkouts.
