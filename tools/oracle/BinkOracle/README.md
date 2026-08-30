# BinkOracle

A **developer-only** oracle that decodes a Bink1 texture to a PNG by driving the game's own
`binkw32.dll`. The Granny 1 models store their internal art (the `0303` record) as a single-frame RAD
Bink image (magic `BIKi`, `fmt = 4`). Bink is a proprietary RAD codec and stays **black-box**: this
tool only calls the shipped decoder — it does not reimplement, reverse, or embed it.

## Contract

- **Not part of the shipped tool.** It is excluded from `AweMultitool.slnx`, gets none of the
  AweMultitool analyzers, and is **never referenced by `src/`**. The main tool never decodes Bink.
- **The DLL is yours, from your own game install.** It is passed at run time and is **never
  committed** to this repository (put a copy under `tools/vendor/`, which is gitignored, or point at
  the DLL in the game folder directly).
- **Decoded output is never committed.** Treat the PNGs as derived from copyrighted art you extracted
  from a disc you own, for personal preservation/interop.

## How it fits the pipeline

The oracle is a **preprocessing** step, not a runtime dependency. It unpacks a model's internal Bink
texture to a loose PNG named after the art the model records (its `.bmp`/`.tga` stem from the `0200`
string pool). The existing `GrannyTextureLibrary` then resolves that loose PNG as an ordinary external
texture — so `src/` stays Bink-free while a character whose art ships only inside the `BIKi` blob
(e.g. Jimmy, whose `jimmy.bmp` is not on the disc) becomes textured.

## Use

Build with plain `dotnet build` (it is not in the solution). Run **32-bit**, because `binkw32.dll` is
x86 — use the x86 .NET host:

```powershell
$dotnet = "C:\Program Files (x86)\dotnet\dotnet.exe"
& $dotnet bin/Debug/net10.0/BinkOracle.dll input.bik output.png --dll "<game>\DATA1\binkw32.dll"
```

`input.bik` is the raw Bink payload (the `0303` record with its 12-byte `{width, height, fmt}` header
stripped — i.e. the bytes starting at `BIKi`). `--opaque` forces the alpha channel to 255 for a
texture with no meaningful alpha plane.
