# three.js viewer runtime

These files are vendored from the official `three@0.185.1` npm package (release r185) so the model
viewer works offline. Keep the core and addon files on one release; `GLTFLoader` imports both utility
modules directly.

| Repository file | npm package source |
|---|---|
| `three.module.min.js` | `build/three.module.min.js` |
| `three.core.min.js` | `build/three.core.min.js` |
| `controls/OrbitControls.js` | `examples/jsm/controls/OrbitControls.js` |
| `loaders/GLTFLoader.js` | `examples/jsm/loaders/GLTFLoader.js` |
| `utils/BufferGeometryUtils.js` | `examples/jsm/utils/BufferGeometryUtils.js` |
| `utils/SkeletonUtils.js` | `examples/jsm/utils/SkeletonUtils.js` |
| `LICENSE` | `LICENSE` |

After an update, verify the relative module closure and run a Windows `capture` smoke test. A clean
publish is important: npm archives use reproducible 1985 timestamps, so an old incremental output
directory can otherwise retain a newer-dated bundle from the prior release.
