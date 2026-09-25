# Native source-record inspection

Models and Levels use the shared native viewport's **Open Source** command to
show the picked object's original normalized node record in a native property
inspector. Models reuses its Details pane; Levels has an initially collapsed
Details pane. Opening it retains the camera, animation and selected asset.

The shared resolver maps the current inspection target through the retained
composition's node ranges. Repeated placements of one mesh remain distinct,
even when their names and source labels match. Composer-created helper nodes
have no original record and are rejected. Source strings are displayed as data;
they are not interpreted as file paths or navigation authority.

The shared presentation shows the original local transform, child references,
mesh/material summaries, skin palette, provenance and bounded metadata. It
keeps the picked placement's inspection domain and target. Captions localize
live; source identifiers and numeric values remain invariant. It does not copy
vertex buffers or create another source owner.

The command checks the current native request, exact document and selection.
Existing preview cancellation clears the property document when the source or
selection is replaced. Pane navigation suspends its presentation without
creating another preview. Panel widths and collapse state remain session-only.

Shared resolver/presentation tests cover direct and composed models, duplicate
placements, stale domains, malformed references, cancellation and metadata
bounds. Windows compilation checks the consumer bridge. Interactive command,
keyboard/focus and localization acceptance remain separate from those checks.
This increment does not complete game-specific record navigation or the full
scene/map migration gate.
