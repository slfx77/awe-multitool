# Registered Granny idles in Levels

Composed native Levels prepares placed Granny 1 actors with the same verified
installation-local IDLE registration used by Models thumbnails. The selected
model still supplies geometry, equipment, materials, textures and the rig. The
animation supplies its complete matching tracks and source timing. Both source
identities are retained in the normalized template.

The registration must match authored model membership and the installed executable
revision. Neighboring filenames, an unverified executable, an ambiguous class
association or a self-contained animation guess cannot select an idle. Without a
verified registration, the existing rest pose is retained. If a verified clip is
missing, malformed, unsupported or incompatible with the rig, the rest pose is
retained and the level warnings identify the failed clip. Cancellation still
aborts preparation; a malformed model still fails its ordinary preparation.

Each immutable template is resolved once per level preparation and shared by equal
model references. Composition gives each placement its own node, skin and animation
domains. The existing shared simultaneous timeline drives all placements and
flipbooks, including looping, pause and seeking. There is no application frame
timer. Ground placement continues to use the model's rest bounds.

Registered idle is a preview policy, not a simulation of each entity's runtime
state or scripted behavior. The public legacy level assembly and CLI export route
retain their existing static selection. Their migration remains a separate
compatibility gate.

Focused checks cover verified model/clip binding, rest fallback, cancellation,
source retirement and the actual composed Levels route. Current execution results
are recorded in canonical Shared's `WORKING-STATE.md`; adding these checks does not
establish interactive or rendered level acceptance.
