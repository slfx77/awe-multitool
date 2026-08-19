# InstallShield 5 cabinet (`ISc(`)

**Status:** Solved. All 524 files in `DATA1.CAB` extract to their exact declared sizes.

## Summary

The *Jimmy Neutron: Boy Genius* CD contains no playable game tree — the disc is entirely an
InstallShield 5 installer, and every game asset lives inside `DATA1.CAB`, indexed by `DATA1.HDR`.
This is **not** a Microsoft cabinet; it shares neither magic nor structure with `.cab`.

Note the split: `DATA1.HDR` carries the descriptor and file table, `DATA1.CAB` carries the file data.
Both start with the same common header. A reader given either path should locate its sibling by stem.

## File identity

| | |
|---|---|
| Magic (offset 0) | `ISc(` — bytes `49 53 63 28`, i.e. `0x28635349` little-endian |
| Version field | `0x01005201`; major version = `(version >> 12) & 0xF` = **5** |
| Byte order | Little-endian throughout |

## Common header

```
0x00  u32  signature              // 'ISc('
0x04  u32  version
0x08  u32  volumeInfo
0x0C  u32  cabDescriptorOffset    // 0x200 in this build
0x10  u32  cabDescriptorSize
0x14  u32  dataOffset
```

## Cabinet descriptor

At `cabDescriptorOffset`; the fields below are relative to that base.

```
+0x0C  u32  fileTableOffset       // relative to cabDescriptorOffset
+0x1C  u32  directoryCount
+0x28  u32  fileCount
```

## File table

Absolute base = `cabDescriptorOffset + fileTableOffset`. Every offset in this section is relative to
that base.

```
u32 entryOffsets[directoryCount + fileCount]

entries [0, directoryCount)                    -> NUL-terminated directory name
entries [directoryCount, directoryCount+fileCount) -> file descriptor
```

### File descriptor (42 bytes)

```
0x00  u32  nameOffset       // relative to the file-table base; NUL-terminated name
0x04  u32  directoryIndex
0x08  u16  flags
0x0A  u32  expandedSize
0x0E  u32  compressedSize
0x26  u32  dataOffset       // into DATA1.CAB
```

Flags:

| Bit | Meaning |
|---|---|
| `0x01` | file is split across volumes |
| `0x02` | file data is obfuscated |
| `0x04` | file data is compressed |

Every file in this build has flags `0x04` exactly — compressed, not split, not obfuscated — so no
deobfuscation pass is required.

## File data

For a compressed file, read from `dataOffset` in `DATA1.CAB` and decode a chain of independently
deflated blocks until `expandedSize` bytes have been produced:

```
repeat:
    u16   blockLength
    byte  block[blockLength]      // raw DEFLATE (no zlib header; windowBits = -15)
```

**Each block is an independent DEFLATE stream.** They do not share a sliding window — treating the
chain as one continuous stream silently corrupts everything after the first block. Concatenate the
decompressed output of each block.

Uncompressed files (flags without `0x04`) are a plain byte range of length `expandedSize`.

## Corpus

524 files in 5 directories:

| Directory | Files | Expanded |
|---|---:|---:|
| *(root)* | 7 | 3.9 MB |
| `ASE` | 254 | 59.4 MB |
| `png` | 128 | 2.4 MB |
| `omt` | 100 | 142.5 MB |
| `gam` | 35 | 1.9 MB |

## Evidence trail

- Recovered by direct analysis of `DATA1.HDR` / `DATA1.CAB` read out of the raw MODE1/2352 disc image
  `J_NeutronPC.bin` (LBA 49994 and 668 respectively).
- Validated: all 524 files decode to byte counts exactly equal to their declared `expandedSize`,
  including `readme.txt`, which was checked for readable content, and all 100 `.omt` files, which
  subsequently parse as valid `0MF2` containers.
- Independent implementations exist for cross-checking: `unshield` (C) and `SabreTools.Serialization`
  (C#, successor to `UnshieldSharp`). Neither is a dependency here.
