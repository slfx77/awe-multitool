# Granny2Oracle

A **developer-only** differential oracle that decompresses Granny 2 sections by driving the game's
own `granny2.dll`. The embedded Oodle0/Oodle1 codecs are proprietary RAD technology and remain a
**black box**: this host only calls the shipped decoder. It does not reimplement, embed, or
redistribute either codec.

## Contract

- **Not part of the shipped tool.** This project is excluded from `AweMultitool.slnx`, has no
  reference from `src/`, and exists only to produce reference bytes while developing the independent
  reader.
- **Bring your own game DLL.** Pass `granny2.dll` from your own game install at run time (or stage it
  under gitignored `tools/vendor/`). Never commit the DLL.
- **Never commit expanded output.** The output is derived game data for preservation/interoperability
  work and should remain under `TestOutput/` or another ignored scratch location.
- All known game DLLs are x86. Build the AnyCPU project normally, then run its DLL with the x86
  .NET host.

## Supported runtimes

The host detects the ABI from its exact stdcall export, not from a filename or an assumed version:

| Runtime family | Export | Observed ordinal | Formats |
|---|---|---:|---|
| Granny 2.1.0.5 | `_GrannyDecompressData@28` (7 arguments) | 86 | Oodle0 (`1`) |
| Granny 2.4.0.10 | `_GrannyDecompressData@32` (8 arguments) | 114 | Oodle0/1 (`1`, `2`) |

Both observed DLLs export `_GrannyGetCompressedBytesPaddingSize@4` (ordinals 160 and 207). The host
queries it for every format, appends that many zero bytes to the compressed buffer, and refuses an
unknown or ambiguous ABI. The eighth 2.4 argument is `FileIsByteReversed`; this tool passes false
because its file mode accepts only the corpus's little-endian Granny 2 magic.

## Build and run

```powershell
dotnet build tools/oracle/Granny2Oracle/Granny2Oracle.csproj

$dotnetX86 = "C:\Program Files (x86)\dotnet\dotnet.exe"
$oracle = "tools/oracle/Granny2Oracle/bin/Debug/net10.0/Granny2Oracle.dll"
$granny = "<game>\DATA1\granny2.dll"

& $dotnetX86 $oracle --dll $granny --padding
& $dotnetX86 $oracle --dll $granny --file input.gr2 --section 0 --output expanded-section-0.bin
```

`GRANNY2_DLL` may provide the DLL path. `--padding --format 1` queries one format; with no `--format`,
the command queries every format supported by the detected ABI.

File mode validates the 16-byte little-endian magic, exact declared file size, exact section-table
termination, selected section bounds, compression kind, and monotonic `Stop0/Stop1/Stop2`. It reads
the section record's `first16Bit`, `first8Bit`, and `expandedDataSize` as those three stops. Output is
the exact expanded section byte array plus a SHA-256 printed for differential checks.

## Framed mode

`--framed` keeps one runtime loaded for high-volume corpus gates. Standard input and output are
binary; diagnostics go only to standard error. Every field is little-endian:

```text
request  = u32 format, u32 compressedSize, u32 stop0, u32 stop1, u32 stop2,
           byte compressed[compressedSize]
response = u32 status, u32 expandedSize, byte expanded[expandedSize]
```

`status == 0` means the call completed; `status == 1` means that frame failed validation or dispatch.
The runtime API has no per-call error text, so byte equality and structural validation remain the
actual correctness gates. Frames are limited to 512 MiB per compressed or expanded buffer.
