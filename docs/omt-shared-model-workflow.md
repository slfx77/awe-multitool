# OMT shared model workflow

Direct OMT integration remains part of the existing model migration. The source
parsers now retain fields needed by Shared `ModelDocument`; OMT is not yet
registered in `ModelWorkflow`, and the current native/legacy preview paths remain.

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
names. Duplicate IDs remain distinct; the future adapter must diagnose ambiguous
links. Shape source geometry is not welded, mirrored or triangulated by these
parsers. Material `BytesConsumed` retains its legacy known-fields-plus-two meaning;
`Source.PayloadLength` includes the complete retained trailer.

Next integration is the application-owned source reader: select exact shape
occurrences, construct Shared polygon/point/corner documents, map source material
state, retain original canvas payloads with explicit decoded derivations, and
register the same operation in GUI and CLI. Source coordinates and unresolved
physical units need explicit declarations. Missing-material polygons retain their
NoDraw semantics; they are not automatically relabeled collision geometry.
Unrecognized animation chunks require explicit accounting. Source/companion
ownership, rendered fidelity and consumer checks must pass before removing the
existing implementation.
