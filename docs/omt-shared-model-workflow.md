# OMT shared model workflow

Direct OMT integration remains part of the existing model migration. The source
parsers retain fields needed by Shared `ModelDocument`. `ModelWorkflow` registers
the direct OMT reader alongside ASE. The current native/legacy preview paths remain
until rendered parity passes; their intermediate export models are not reader input.

```text
AweMultitool mesh info props.omt --omt-shape-ordinal 0 --json
AweMultitool mesh convert props.omt prop.glb --omt-shape-ordinal 0 --source-meters-per-unit 0.01
```

The ordinal addresses the original all-entry directory before name sorting, not a
FormID, chunk ID or shape-list index. For a named container, a sole shape is selected
automatically and multiple shapes require a selection. Folder conversion recursively
expands every original shape and writes `<relative stem>.shape-<ordinal>.<format>`.
Companions remain available under the retained source root; non-model files do not
reserve output names. `0.01` is an explicit example assumption,
not a verified game scale. The native Models pane captures its selected directory
ordinal and uses the same shared conversion operation as the CLI.
It names selected-shape exports `<container>.shape-<ordinal>.<format>` so two shapes
from one container can coexist in the selected destination. The CLI preserves
explicit destination filenames and the shared directory-output convention.

The opt-in source APIs reuse the existing binary layout readers:

| API | Supported source profile | Retained source state |
| --- | --- | --- |
| `OmtFile.ReadStrict` | `0MF2` container | Original names, signed IDs, directory/type/entry ordinals, extents and a complete directory-record census |
| `OmShapeFile.ParseSource` | `3DSP` shape revision 2 | Original points, normal pool, ordered polygon corners, spheres, far-clip declarations, polygon flags/sorting/user fields and exact material links |
| `OmMaterialFile.ParseSource` | Material revision 1, types 0–2 | Original inverse-alpha bits, unsigned 16-bit color channels, flags, selectors, exact texture links and complete trailer |

Span and stream entry points retain input ownership with the caller. Stream calls
restore the incoming position. Source reads reject unsupported layouts and
malformed extents, validate count/allocation limits, and honor cancellation.
Original nonfinite or zero normals and noncanonical material values remain source
data with explicit metadata; they are not claims of supported rendered behavior.
Legacy `Read`/`Parse` calls keep their existing interpretation and fallback policy.

Directory identity uses original occurrence ordinals, independent of extraction
names. Duplicate IDs remain distinct; the model adapter diagnoses ambiguous
links. Shape source geometry is not welded, mirrored or triangulated by these
parsers. Material `BytesConsumed` retains its legacy known-fields-plus-two meaning;
`Source.PayloadLength` includes the complete retained trailer.

The application-owned source reader selects exact shape occurrences and resolves
material/canvas links by both type and signed ID. Ambiguous links fail explicitly.
It constructs Shared polygon/point/corner documents in original Y-up left-handed
coordinates, including empty shapes and unused points. Verified convex planar
polygons use a checked fan; unsupported polygon geometry fails before output.
Original normal bits remain available; unusable corner directions have an explicit
derived-flat policy. Missing-material polygons retain their
NoDraw semantics; they are not automatically relabeled collision geometry.

Inspection keeps original encoded canvases without pixel decoding. Conversion uses
the existing OMT decoder and shared PNG encoder, with original bytes retained and
palette precision, color-key and pixel interpretation losses documented as a
derivation. Material source words and flags remain exact; Lambert lighting and
legacy texture combining are explicitly limited projections. Sorting, fog and
lighting interpolation are not claimed as reproduced behavior. Nonfinite opacity
and unknown render flags fail closed. Other shapes and unrecognized chunks,
including animation, remain visible in complete source coverage.

Seekable inputs use one borrowed container and bounded slices. Known-length
sequential inputs, including compressed and uncompressed InstallShield records,
use Shared temporary-file staging without closing or reopening the borrowed
source cursor. Unknown-length sequential inputs remain explicitly unsupported. Geometry admits at most 512 MiB
estimated working data and 32,768 polygons, with a 64-million-comparison convexity
limit. Material variants cap at 4096; original/derived image totals cap at
128/256 MiB. Per-image processing and shared native/census budgets remain enforced.
Full native detail retains original container bytes in bounded chunks only when
they fit the remaining shared native-payload allowance.

Actual GUI conversion, private-corpus source/rendered fidelity, broader lighting,
animation and Blender round trips remain acceptance work. Existing implementations
are retained pending those checks. WORKING-STATE records the exact built checkpoint.
