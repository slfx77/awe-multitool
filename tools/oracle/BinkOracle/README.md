# BinkOracle

A **developer-only** oracle that decodes a Bink1 texture to a PNG by driving the game's own
`binkw32.dll`. The Granny 1 models store their internal art (the `0303` record) as a single-frame RAD
Bink image (magic `BIKi`, normally `fmt = 4`; two corpus records use the alpha-bearing `fmt = 5`).
This oracle keeps the proprietary RAD implementation **black-box**: it only calls the shipped
decoder and does not reimplement, reverse, or embed that DLL. AweMultitool separately contains an
in-process, LGPL-attributed decoder for the narrow `BIKi` profile used here; it neither links to nor
depends on this oracle.

## Contract

- **Not part of the shipped tool.** It is excluded from `AweMultitool.slnx`, gets none of the
  AweMultitool analyzers, and is **never referenced by `src/`**. The main decoder does not load or
  redistribute `binkw32.dll`.
- **The DLL is yours, from your own game install.** It is passed at run time and is **never
  committed** to this repository (put a copy under `tools/vendor/`, which is gitignored, or point at
  the DLL in the game folder directly).
- **Decoded output is never committed.** Treat the PNGs as derived from copyrighted art you extracted
  from a disc you own, for personal preservation/interop.

## How it fits the pipeline

The oracle is a **developer-only differential reference**, not a runtime dependency. The explicit
corpus gate compares the in-process decoder with the pixels returned by the game's own DLL without
committing either game bytes or decoded art. Its one-shot PNG mode remains useful for manual
inspection, but normal Granny texture loading now decodes the embedded `BIKi` stream directly.

## Use

Build with plain `dotnet build` (it is not in the solution). Run **32-bit**, because `binkw32.dll` is
x86 — use the x86 .NET host:

```powershell
$dotnet = "C:\Program Files (x86)\dotnet\dotnet.exe"
& $dotnet bin/Debug/net10.0/BinkOracle.dll input.bik output.png --dll "<game>\DATA1\binkw32.dll"
```

`input.bik` is the raw Bink payload (the `0303` record with its 12-byte `{width, height, fmt}` header
stripped — i.e. the bytes starting at `BIKi`). The oracle reads the BIK header's alpha flag: streams
without an alpha plane become opaque, while an alpha-bearing stream preserves even an entirely-zero
(fully transparent) plane. `--opaque` explicitly overrides that behavior and forces alpha to 255.

## Differential-test mode

`--framed` keeps the x86 process and proprietary DLL loaded while a corpus test compares many
textures. Standard input and output use this little-endian binary protocol; diagnostics go only to
standard error:

```text
request  = u32 payloadSize, byte[payloadSize] BIKi file
response = u32 status, u32 width, u32 height, u32 rgbaSize, byte[rgbaSize] RGBA
```

Status zero is success. The host validates the `BIKi` magic, exact declared file size, one-frame
contract, dimensions, and decoded dimensions before returning pixels. This mode is developer-only
and must receive trusted corpus bytes: the shipped proprietary decoder is not a safe parser for
attacker-controlled input.
