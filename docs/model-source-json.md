# Source JSON export

In Models, select a model or an OMT shape, open Export, and expand Source JSON.
Save source JSON asks for an output folder and writes `<original filename>.json`,
or `<container filename>.shape-<original ordinal>.json` for an OMT shape.
The selected Granny animation is captured with the model before the picker opens.

This action uses the same normalized-document dump as `mesh dump`. It does not
require a successful preview or a supported GLB/Blender conversion. Include native
data adds the source data retained by the reader; it does not imply that every
source format feature has been decoded. Reader coverage remains in the JSON.

Source units are optional. Blank preserves unknown units; a supplied factor must
be finite and positive. Conversion format and output scale do not change the dump.
Replace existing JSON permits replacement in an external destination folder.
Existing files inside the retained source folder are protected as potential model
companions, even if they have a JSON extension. New JSON files may be saved there.

Selection changes and navigation do not change an accepted export. Cancel export
uses the pane's existing job controller. Shared streams to a temporary file and
publishes only after serialization and source retirement succeed. Failed or
canceled generation leaves an existing destination intact.
