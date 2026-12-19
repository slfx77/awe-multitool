# Command-line reference

Generated from the help of AweMultitool _     __        __  _____   
    / \    \ \      / / | ____|  
   / _ \    \ \ /\ / /  |  _|    
  / ___ \    \ V  V /   | |___   
 /_/   \_\    \_/\_/    |_____|  
                                 
  __  __           _   _     _   _                     _ 
 |  \/  |  _   _  | | | |_  (_) | |_    ___     ___   | |
 | |\/| | | | | | | | | __| | | | __|  / _ \   / _ \  | |
 | |  | | | |_| | | | | |_  | | | |_  | (_) | | (_) | | |
 |_|  |_|  \__,_| |_|  \__| |_|  \__|  \___/   \___/  |_|
                                                         
0.1.0-alpha.2. Every command takes `--help` for its options.

On Windows the program opens its window when it is started without a command; any command keeps it on the command line. On Linux it is command line only.

```
AweMultitool [command] [options]
```

## Commands

| Command | Arguments | Description |
| --- | --- | --- |
| `archive` | `<input>` | Extract an InstallShield cabinet or OMT container |
| `archive-browse (asset-browse)` | `<input>` | Browse folder files, cabinet, OMT or disc image records and export explicit identities as JSON |
| `carve` | `<input>` | Recover deleted assets from OMT free space |
| `omt` | `<input>` | Inspect OMT container structure |
| `canvas` | `<input>` | Decode game images to PNG |
| `audio` | `<input>` | List or extract WAVE sounds and explicitly included original encoded candidates |
| [`mesh`](#mesh) | `<input>` | Export OMT level and prop geometry to glTF (.glb) |
| `ase` | `<input>` | Export 3ds Max ASCII meshes (.ASE) to glTF (.glb) |
| `gam` | `<input>` | Inspect level entity placement (.gam) |
| `script` | `<input>` | Decode script and dialogue tables |
| `dialogue-audio` | `<input>` | Resolve LCP PC scene dialogue/audio identities as JSON |
| `scene` | `<input>` | Read scene files and chapter indexes |
| `entity` | `<input>` | Read generation-4 level files, class descriptions and scripts |
| `granny` | `<input>` | Read Granny 1/2 models and export them as glTF, with optional explicit animation |
| `capture` | `<input>` | Render a level, source model, or glTF binary to a PNG without the GUI |
| `generate-actor-thumbnails` | `<game-install>` | Generate PNG portraits of supported actors from an installed game, without opening the GUI. |
| `capabilities` |  | List registered portable operations and their requirements as JSON |
| `preferences` |  | Show or change application-wide theme and language preferences |
| `fix` | `<gamedir>` | Prepare an installed Jimmy Neutron: Boy Genius to run on Windows 11 |

## mesh

Export OMT level and prop geometry to glTF (.glb)

| Command | Arguments | Description |
| --- | --- | --- |
| `mesh formats` |  | List registered model readers, unit policies and conditional writer admission |
| `mesh info` | `<input>` | Inspect a model through the shared model workflow |
| `mesh dump` | `<input>` | Write the normalized model document as JSON without decoding pixels or running writers |
| `mesh validate` | `<input>` | Validate normalized model structure without decoding pixels or running writers |
| `mesh fidelity` | `<input>` | Resolve model writer admission without writing a model |
| `mesh convert` | `<input> <output_path>` | Convert models through the shared GLB or Blender writer |
| `mesh package` | `<input> <output_path>` | Prepare a Blender import ZIP without requiring or launching Blender |
