# ASE appearance in composed Levels

Composed Levels prepares ASE entities directly into the shared model document,
using the same appearance builder as Models. Game-specific mesh selection,
surface donors, class textures, placement and additive-effect rules remain in
`LevelAssembler`. This replaces the legacy model intermediate for this route;
the public legacy assembly route remains available.

An immutable appearance recipe carries the optional `PNGFile` fallback and
class additive opacity. A fallback applies only when the complete mesh resolved
no image. It retains the existing material tint and alpha classification, and
each material has an independent sampler for its UV wrapping. A class additive
override retains its existing white tint and explicit opacity. The historical
class donor-fallback route still omits that override.

The composed template cache includes the mesh and appearance recipe. Two entities
with the same ASE but different `PNGFile` properties therefore receive their own
textures; equal recipes share an immutable template. This is a deliberate repair
of the composed viewer's first-texture-wins behavior. It does not change command
names, options or the legacy assembler's output.

Geometry preparation retains welding, donor precedence, source pose times and
morph targets. Cancellation is checked before and after existing synchronous
parser/library calls and within direct preparation. Source buffers remain
borrowed only during preparation; the resulting document owns its presentation
data.

`LevelAseAppearanceTests` covers the actual GAM placement path, different/equal
texture recipes, material and animation parity, source immutability and
cancellation. Current execution evidence is recorded in Shared's
`WORKING-STATE.md`; these cases do not establish complete Levels rendering parity.
