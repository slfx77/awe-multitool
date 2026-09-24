# Granny Bink texture support

Encoding 3 uses a headerless wavelet texture stream, distinct from Granny 1's
BIKi video container. Production preparation uses managed code for both entropy
revisions: subformat bit 0 selects an alpha plane, bit 1 selects scaled RGB,
and bit 2 selects the newer byte range coder and adaptive model. Unknown bits
remain unsupported. Native runtime DLLs are developer-only reference tools.

The application supplies this game codec through its existing texture preparation
path. Shared continues to own the normalized images, viewers, native rendering
and exporters. External texture precedence and explicit application callbacks
remain unchanged; absent or unsupported authored images retain preparation
requirements. Inspection still preserves original bytes without decoding pixels.

Each mip is admitted before output allocation. Dimensions are limited to 65,536
per axis and the output/temporary working set to 256 MiB by default; the existing
aggregate decoded-mip budget also applies. Larger images reconstruct on a
16-pixel grid and crop to visible dimensions. Images with at most 256 pixels use
the stored RGB/RGBA bypass. Entropy alphabets are bounded to 8,192 symbols.
Cancellation is checked in entropy operations, bands, rows and pixel conversion.
The old arithmetic stream permits one terminal zero word for bounded lookahead;
raw bits never read outside their declared stream. No source-controlled scratch
size is used directly as an allocation request.

The older entropy, wavelet and color pipeline adapt MIT-licensed
`Stitchuuuu/granny-ro-js` revision
`955189e060bf38270cbc3ea8cba610e98c7f62dc`. The newer entropy implementation is
owned 0BSD code based on local binary observations. See
[third-party notices](../THIRD-PARTY-NOTICES.md) for attribution and the distributed
license. Neither proprietary SDK code nor game assets are distributed.

## Evidence and remaining acceptance

At AWE `93aeec0` / Shared `f01a27d`, Release portable compilation and 122 focused
tests pass. Every one of the 1,453 staged encoding-3 textures matches the local
Granny 2.4.0.10 runtime byte for byte: 603 subformat-0, 568 subformat-4 and 282
subformat-5 textures. These fixtures have one authored mip each. The pinned
opaque/alpha hashes and SpongeBob's skinned production preparation also pass.
The first test run exposed terminal arithmetic lookahead and was retained; the
bounded correction is in `93aeec0`.

At `a877395` / `f01a27d`, portable Release and 37 additional focused cases pass
without skips. Raw 3×2 bypasses for every subformat 0–7 and scaled-RGB variants
2/7 of the pinned streams match the native runtime. All 1,480 supported textures
decode and export through the production path; companion precedence and the
Biologist embedded texture pass. These checks complement the earlier complete
Bink byte comparison rather than rerunning it.

Thumbnail recipe v12 uses the selected Granny animation's first clip at zero,
matching the native Models default. Its tooltip distinguishes that selection
from a verified idle registration. Same-read animation/texture identities and
the updated appearance profile invalidate earlier cached artwork. Granny 2
face anchors remain unimplemented; its fallback framing is explicitly full-model.

Windows GUI Release passes at `3d33291` / `f01a27d`. Its one new analyzer warning
is corrected by the catalog property type change in `8c0751e`; that final rebuild
timed out at the default 4 GiB gate before compilation. Native textured captures
and the warning-cleanup build remain pending.
Rendered actor parity, additional codec revisions,
broader platform acceptance and the remaining modernization milestones are not
established by matching texture bytes. Private fixtures remain external to Git.
Current receipts and subsequent results are tracked in canonical Shared's
`WORKING-STATE.md` and `TestOutput/archive-waveform-20260914/Gr2BinkManaged*`.
