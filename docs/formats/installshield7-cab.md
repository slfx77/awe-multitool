# InstallShield 7 cabinet (`ISc(`, major version 7)

**Status:** Solved. All 15,392 entries across the five version-7 discs in the AWE corpus extract to their
exact declared sizes.

## Summary

The five later AWE Games discs — *SpongeBob: Battle for Bikini Bottom*, *Scooby-Doo 2*, *The SpongeBob
SquarePants Movie*, *Lights, Camera, Pants!* and *Nighty Nightmare* — ship the same `ISc(` cabinet
family as *Jimmy Neutron*, but at **major version 7** rather than 5. The container is recognisably the
same format and the payload codec is identical; only the descriptor layout changed.

Read [installshield5-cab.md](installshield5-cab.md) first — everything there still applies except the
two sections called out below.

## Telling the versions apart

Both start with `ISc(`. The `u32` at 0x04 discriminates:

```
if (version >> 24) == 1:  major = (version >> 12) & 0xF
else:                     major = (version & 0xFFFF) / 100
```

| Disc | Version field | Major |
|---|---|---:|
| Jimmy Neutron, Jimmy vs. Jimmy Negatron, Employee of the Month, Operation Krabby Patty | `0x01005201` | 5 |
| Battle for Bikini Bottom, Scooby-Doo 2, SpongeBob Movie, Lights Camera Pants, Nighty Nightmare | `0x01007000` | 7 |

A version-5 reader given a version-7 header does not fail cleanly — the common header and the
directory-name table parse identically, so it produces a plausible directory list and then garbage
file descriptors. **Dispatch on the major version before reading any descriptor.**

## What is unchanged

- The common header, and the `.hdr` / `.cab` volume split.
- The cabinet descriptor fields this reader needs: `fileTableOffset` (+0x0C), `directoryCount`
  (+0x1C), `fileCount` (+0x28).
- The directory-name table: `u32 entryOffsets[directoryCount]` at the file-table base, each an offset
  (relative to that base) to a NUL-terminated name.
- **The payload codec.** Compressed data is the same `{u16 blockLength, raw DEFLATE block}` chain,
  each block an independent stream. The version-5 decoder works byte for byte.
- The flag bits (`0x01` split, `0x02` obfuscated, `0x04` compressed).

## What changed: the file descriptors

Version 5 reaches each descriptor through the same `entryOffsets` array that carries the directory
names. **Version 7 does not.** Descriptors are a flat, fixed-stride array that begins immediately
after the directory-name offsets:

```
descriptorBase = fileTableBase + fileTableOffset2      // +0x2C in the cabinet descriptor
descriptor[i]  = descriptorBase + i * 0x57             // 87 bytes, contiguous
```

`fileTableOffset2` is `directoryCount * 4` in every disc examined, which is exactly the length of the
directory-name offset array — the two tables abut.

### File descriptor (87 bytes)

```
0x00  u16       flags
0x02  u64       expandedSize
0x0A  u64       compressedSize
0x12  u64       dataOffset          // into the volume named by `volume`
0x1A  byte[16]  md5                 // of the expanded contents
0x2A  byte[16]  (zero in this corpus)
0x3A  u32       nameOffset          // relative to the file-table base
0x3E  u16       directoryIndex
0x40  byte[12]  (unread)
0x4C  u32       linkPrevious        // descriptor index
0x50  u32       linkNext            // descriptor index
0x54  u8        linkFlags           // 0x01 = LINK_PREVIOUS, 0x02 = LINK_NEXT
0x55  u16       volume              // 1 => data1.cab, 2 => data2.cab, ...
```

Three details are worth stating because each one silently corrupts the output if missed:

- **Sizes and offsets are 64-bit, not 32-bit.** Reading them as `u32` happens to work for these discs
  (nothing exceeds 4 GB) but leaves the following fields misaligned by four bytes each.
- **`nameOffset` is relative to the file-table base, not to the cabinet descriptor**, matching version
  5's convention rather than the one the field's position suggests.
- **`linkFlags & LINK_PREVIOUS` marks a de-duplicated alias**, and `unshield` follows `linkPrevious`
  to find its bytes. That traversal is unnecessary here: across all five discs, every one of the 689
  aliases carries an `dataOffset`, `expandedSize`, `compressedSize` and `volume` **identical** to its
  target's, so reading an alias in place produces the correct file. The reader therefore ignores the
  link fields, and a future reader that follows them will get the same answer.

### Multi-volume payloads

Version-7 discs split the payload across `data1.cab` and `data2.cab`, and `volume` names the volume
holding a given file. A payload that ran past the end of its volume would continue at the next
volume's first-file offset, read from that volume's own header.

**No file in this corpus does**, so that structure was never verified against real bytes, and the
reader does not guess at it — a payload that would overrun its volume raises `NotSupportedException`
naming the file rather than silently decoding from an unverified offset.

## The obfuscation pass

No file in this corpus sets flag `0x02`, so the deobfuscator is likewise untested here. For
completeness, the transform is a keystream over the byte position:

```
for i, b in enumerate(bytes):
    v = rotate_right_8(b ^ 0xD5, 2) - (seed % 0x47)
    seed += 1
```

## Corpus

| Disc | PVD date | Entries | Directories | Expanded |
|---|---|---:|---:|---:|
| Battle for Bikini Bottom | 2003-09-16 | 1,202 | 48 | 492 MB |
| Scooby-Doo 2: Monsters Unleashed | 2004-02-23 | 1,680 | 81 | 557 MB |
| The SpongeBob SquarePants Movie | 2006-05-24 | 6,109 | 306 | 684 MB |
| Lights, Camera, Pants! | 2005-09-16 | 4,658 | 397 | 683 MB |
| SpongeBob: Nighty Nightmare | 2007-05-08 | 1,743 | 124 | 479 MB |

Two of those PVD dates record a re-press rather than a build: the SpongeBob Movie disc's `data1.cab`
is dated 2004-09-03 and Nighty Nightmare's 2006-07-13.

**Entries are not files.** Several cabinets declare a path more than once — Battle for Bikini Bottom
twice, Nighty Nightmare three times, always installer scaffolding such as a repeated `setup.inx` or a
zero-length entry with a corrupt name — so the later write lands on the earlier one and the tree ends
up marginally smaller than the entry count.

**None of these discs carries copy protection.** All five game executables have ordinary
`.text`/`.rdata`/`.data`/`.rsrc` sections with no packer or protector segment, the cabinets decode
with no protection layer in the way, and the Scooby-Doo 2 redump submission records "Copy Protection:
None found". No SafeDisc emulation is needed to build a corpus from any of them.

## Evidence trail

- Derived from `data1.hdr` on the Battle for Bikini Bottom disc with no reference implementation
  consulted. The descriptor stride was fixed by the arithmetic — the region between
  `fileTableOffset2` and the first name string is 0x19878 bytes for 1,202 files, exactly 87 each — and
  the field offsets by locating the MD5 of the empty string
  (`d41d8cd98f00b204e9800998ecf8427e`) at +0x1A in the first descriptor, which is a zero-length
  InstallShield engine placeholder.
- Validated: 1,202 / 1,680 / 6,109 / 4,658 entries extract with zero failures, every payload inflating
  to exactly its declared `expandedSize`. The results were then checked semantically — all 773 `.omt`
  containers on the two discs that still use them parse as valid `0MF2` streams, 2,113 `.sbg` files
  carry JPEG magic, 4,049 `.sbv` files carry `RIFF`, and all 1,117 `.sba` files are valid Targa
  headers.
- Cross-validated: the `Is7CabArchive` implementation in this repository was diffed against the
  independent Python reconstruction by MD5 over those four discs — **13,570 payload-bearing files,
  every one byte-identical**. The C# reader additionally emits the 56 zero-length InstallShield
  engine placeholders the reference skipped.
- Held up on unseen data: the *Nighty Nightmare* disc surfaced after the format was written and the
  reader shipped, and extracted all 1,743 entries correctly on first contact with no changes. Its
  payload was independently corroborated against a circulating repack of an installed copy — every
  shared file byte-identical, the disc a strict superset by exactly the 32 installer-scaffolding
  files the repack omits.
- Independent implementations exist for cross-checking: `unshield` (C) and
  `SabreTools.Serialization` (C#). Neither is a dependency here, and neither was consulted while
  deriving the layout above.
