# Third-party notices

Versioned NuGet license and notice texts are provided under `LICENSES/nuget/`.
`LICENSES/nuget/NOTICE-SOURCES.json` records their package versions, origins and
content hashes. Referenced Shared notices remain readable under `notices/`;
their terms and provenance remain separate from the owned application license.

## Win2D

The Windows GUI uses the source-built Win2D package
`Microsoft.Graphics.Win2D` `1.4.0-multitool.source.x64.20261024.2` from the pinned
Shared feed. The GUI includes its license, notice, and upstream revision under
`notices/Win2D/`.

## Shared PS2 texture addressing

The pinned Shared Media package uses address composition written from the GS
User's Manual in the October 23, 2026 replacement. The published Media notices
record the current implementation and retain the earlier imported kernels'
provenance under `notices/Slfx77.Multitool.Media/Images/`.

## Shared model writers

The pinned `Multitool.Shared` source supplies the GLB writer and optional Blender
writer. Shared notices are distributed under `notices/`. The Blender integration
script is owned 0BSD code; Blender itself is a separately installed external tool
and is not distributed with this application. The source and distribution terms
for imported dependencies remain in their corresponding notices.

## SixLabors.ImageSharp

[SixLabors.ImageSharp 3.1.12](https://github.com/SixLabors/ImageSharp) remains an explicit
private test dependency for independent image oracles and fixtures. Production image decoding,
encoding and header inspection use the pinned Shared implementation; the application no longer
references ImageSharp. Copyright belongs to Six Labors and contributors. Preserve the versioned
upstream license and notice under `LICENSES/nuget/` and its provenance in
`LICENSES/nuget/NOTICE-SOURCES.json`; test-only use does not erase those terms or historical evidence.

## FFmpeg Bink video decoder

The BIKi texture decoder files `BinkBundles.cs`, `BinkDsp.cs`, `BinkDsp.Tables.cs`,
`BinkHuffmanTables.cs`, `BinkHuffmanTree.cs`, and `BinkPlaneDecoder.cs` in
`src/AweMultitool/Core/Formats/Bink/` adapt portions of FFmpeg's
`libavcodec/bink.c`, `libavcodec/binkdata.h`, and `libavcodec/binkdsp.c` at revision
[`818cecc6e1afab932cf4d40ef0d7b8cd40311a17`](https://github.com/FFmpeg/FFmpeg/tree/818cecc6e1afab932cf4d40ef0d7b8cd40311a17).
Those portions are licensed under the GNU Lesser General Public License, version 2.1 or (at your
option) any later version. The adapted source files retain the applicable copyright, provenance,
license, warranty, and SPDX notices. The complete license is provided in
`LICENSES/LGPL-2.1-or-later.txt`; the corresponding modified source is included in this repository.

The original FFmpeg Bink decoder is copyright (c) 2009 Konstantin Shishkov. FFmpeg and its
contributors do not endorse this project.

This decoder is compiled into the AWE executable. Modifying it requires rebuilding
the application from the matching source; replacing an external Bink DLL does not
replace this implementation. The source repository's `docs/modernization.md`, under
"Rebuilding binaries and the Bink decoder", describes the required source inputs
and rebuild procedure. A binary distribution must identify its exact corresponding
source and tested rebuild instructions; this notice alone does not identify or
qualify a particular distributed binary.

## Granny Oodle0 decoder

`src/AweMultitool/Core/Formats/Granny/Gr2Oodle0Decoder.cs` adapts the clean-room implementations in
`Rasetsuu/blendergranny` and `Stitchuuuu/granny-ro-js`. The complete MIT notices and pinned source
revisions are retained in that source file.

## Granny Oodle1 decoder

`src/AweMultitool/Core/Formats/Granny/Gr2Oodle1Decoder.cs` adapts the Granny Oodle1 decompression
algorithm from [`carbonenginejs/format-gr2`](https://github.com/carbonenginejs/format-gr2),
`src/core/oodle1.js`, at revision `c88e9c63016b30cb021e7f204ba7af6f6f58b2d7`. CarbonEngineJS
marks that file as a Boost-licensed port from `nwn2mdk`; its project-level contributions use this
MIT license:

> MIT License
>
> Copyright (c) 2026 cppctamber / CarbonEngineJS contributors
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files (the "Software"), to deal in the Software without restriction,
> including without limitation the rights to use, copy, modify, merge, publish, distribute,
> sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or
> substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
> NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
> DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
> OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

CarbonEngineJS traces the algorithm to the `gr2_decompress` implementation in
[`Arbos/nwn2mdk`](https://github.com/Arbos/nwn2mdk), attributed there to berenm and distributed under
the Boost Software License 1.0. The referenced file is `nwn2mdk-lib/gr2_decompress.cpp`; its latest
source-changing revision is `2e11e0d2a765d0e60f974f31846efdd220fd48ef`:

> Boost Software License - Version 1.0 - August 17th, 2003
>
> Permission is hereby granted, free of charge, to any person or organization obtaining a copy of
> the software and accompanying documentation covered by this license (the "Software") to use,
> reproduce, display, distribute, execute, and transmit the Software, and to prepare derivative
> works of the Software, and to permit third-parties to whom the Software is furnished to do so, all
> subject to the following:
>
> The copyright notices in the Software and this entire statement, including the above license
> grant, this restriction and the following disclaimer, must be included in all copies of the
> Software, in whole or in part, and all derivative works of the Software, unless such copies or
> derivative works are solely in the form of machine-executable object code generated by a source
> language processor.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
> NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE, TITLE AND
> NON-INFRINGEMENT. IN NO EVENT SHALL THE COPYRIGHT HOLDERS OR ANYONE DISTRIBUTING THE SOFTWARE BE
> LIABLE FOR ANY DAMAGES OR OTHER LIABILITY, WHETHER IN CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Granny animation-curve evaluation

`src/AweMultitool/Core/Formats/Granny/Gr2AnimationCurve.cs` adapts the degree-one and degree-two
Granny curve evaluation routines from
[`carbonenginejs/format-gr2`](https://github.com/carbonenginejs/format-gr2),
`src/core/curves.js`, at revision `c88e9c63016b30cb021e7f204ba7af6f6f58b2d7`. The adapted
component is copyright (c) 2026 cppctamber / CarbonEngineJS contributors and is licensed under the
MIT License. The complete CarbonEngineJS MIT permission and warranty notice is reproduced in the
Granny Oodle1 section above and retained in the adapted source file.

`src/AweMultitool/Assets/mesh-viewer.html` carries a second, JavaScript adaptation of the
degree-two routine (`evaluateQuadratic`), made through `Gr2AnimationCurve.EvaluateQuadratic`. The
page retains the same attribution and the complete MIT notice beside that routine.

## Granny Bink texture decoder

The old-format entropy, plane and wavelet implementation under
`src/AweMultitool/Core/Formats/Granny/Textures/` adapts `GrannyTextureIGC.js`,
`igc-arith.js`, `igc-plane.js`, `igc-idwt.js`, `igc-pipeline.js` and `igc-yuv.js`
from [Stitchuuuu/granny-ro-js](https://github.com/Stitchuuuu/granny-ro-js/tree/955189e060bf38270cbc3ea8cba610e98c7f62dc),
revision `955189e060bf38270cbc3ea8cba610e98c7f62dc`. Copyright (c) 2026 Stitchuuuu
<stitchuuuu@icloud.com>, MIT. The complete upstream license, including its
additional attribution sections, is distributed in `LICENSES/granny-ro-js-MIT.txt`.
The C# adaptation preserves those terms. The independently implemented newer
entropy classes and interface contracts are owned application code under 0BSD.
No proprietary Granny runtime, game texture, or SDK source is distributed.

## three.js (Windows model viewer)

`src/AweMultitool/Assets/three/` holds files vendored from the `three@0.185.1` npm package
(three.js release r185), copyright (c) 2010-2026 three.js authors, under the MIT License:
`three.module.min.js`, `three.core.min.js`, `controls/OrbitControls.js`, `loaders/GLTFLoader.js`,
`utils/BufferGeometryUtils.js` and `utils/SkeletonUtils.js`. The folder's `README.md` maps each
file to its path in the npm package, and its `LICENSE` is the package's complete license text.
The Windows application project marks the folder, the license file included, as content copied
with `Assets/mesh-viewer.html`, which loads these files for the model viewer.

## Application icon

`src/AweMultitool/Assets/AppIcon.png`, the skateboard and wrench (the same file as Neversoft Multitool's), was
made by the project's author from royalty-free clip art that asks for no attribution. It holds no game material.

## Facts recovered from the games

Four small tables of facts about the games are embedded in the program. They hold no pictures, sounds, models or
code from the games, only names and numbers the program needs to read files the user supplies:

- `src/AweMultitool/Assets/ase-classes.json` (26,401 bytes), `gam-classes.json` (12,492 bytes) and
  `gam-classes-jn2.json` (31,185 bytes): for Jimmy Neutron: Boy Genius and its sequel, each object class's
  four-character code, class name and constructor address, and the `.ase` mesh and texture names the class uses,
  read from the games' executables (`Neutron.exe`) and data by the scripts in `tools/reverse-engineering/`.
- `src/AweMultitool/Assets/scene-records.json` (4,477 bytes): the length of each kind of scene record by code and
  version, solved against the game data by `tools/reverse-engineering/scene-record-table.py`.

The games, their executables and their data files are not included; the tables are useful only beside the user's
own copy.
