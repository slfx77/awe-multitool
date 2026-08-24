# The disc-presence gate

**Status:** Solved and patched. Three bytes in each executable; verified against the pristine
backups and by launching the game.

## Summary

The game refuses to start without its CD in a drive. The check is one self-contained routine that
takes no arguments and returns a boolean, called from exactly one place. Overwriting its first three
bytes with `mov al, 1 ; ret` satisfies the gate permanently.

There is no copy-protection scheme here — no sector timing, no disc signature, nothing to defeat.
The routine walks the drive letters, asks Windows which ones are CD-ROMs, and looks for a file. It
is an installation-completeness check that fails on a modern machine for the mundane reason that
nobody has the disc in the drive.

## The patch

| | Neutron.exe | NeutronSW.exe |
|---|---|---|
| Routine VA | `0x0045E860` | `0x0045E920` |
| File offset | `0x5E860` | `0x5E920` |
| Original bytes | `83 EC 28` | `83 EC 28` |
| Patched bytes | `B0 01 C3` | `B0 01 C3` |

```
83 EC 28      sub esp, 0x28        ->   B0 01   mov al, 1
                                         C3      ret
```

Both executables are byte-identical in this routine; only its address differs, because
`NeutronSW.exe` (the software-renderer build) carries `0xC0` more code ahead of it.

Applied by the `AweMultitool fix` verb, which takes backups first. The original patcher is preserved
at `tools/reverse-engineering/cd-check-patch.py`.

## Why a bare `ret` is stack-correct

The routine takes no arguments. The single call site pushes nothing for it:

```
0046a587:  e8 d4 42 ff ff     call 0x45e860
0046a58c:  84 c0              test al, al
0046a58e:  75 19              jne 0x46a5a9      ; disc present -> continue
```

`sub esp, 0x28` is the first instruction, so at entry `esp` points at the return address and nothing
else. Replacing that instruction with `mov al,1 ; ret` returns before any stack adjustment has
happened, before the four `push`es that follow it, and before anything is allocated — so `ret` pops
exactly the return address the `call` pushed and `esp` is back where the caller left it. A near `ret`
(`C3`, no immediate) is right because the caller cleans up nothing: there is nothing to clean up.

Length also works out. The replacement is three bytes for a three-byte instruction, so nothing after
it shifts, no other address in the image moves, and the rest of the routine simply becomes
unreachable code rather than being destroyed.

The return value is a bare boolean: `test al, al` only looks at `AL`, so setting `AL` and leaving the
rest of `EAX` as whatever the caller had is sufficient. `B0 01` (`mov al, 1`) is the two-byte way to
do that.

## What the routine actually does

Reconstructed from the pristine `Neutron.exe`:

```
0045e860:  83 ec 28              sub esp, 0x28
0045e863:  a1 f8 47 4f 00        mov eax, [0x4f47f8]     ; the literal "c:\"
0045e868:  53 55                 push ebx / ebp
0045e86a:  8b 2d c8 d0 48 00     mov ebp, [0x48d0c8]     ; IAT slot -> GetDriveTypeA
0045e870:  56 57                 push esi / edi
0045e872:  89 44 24 10           mov [esp+0x10], eax     ; local copy of the root path
0045e876:  c6 44 24 14 00        mov byte [esp+0x14], 0
0045e87b:  b3 63                 mov bl, 'c'             ; first drive letter
0045e87d:  8d 4c 24 10           lea ecx, [esp+0x10]
0045e881:  88 5c 24 10           mov [esp+0x10], bl      ; overwrite the letter
0045e885:  51                    push ecx
0045e886:  ff d5                 call ebp                ; GetDriveTypeA("<x>:\")
0045e888:  83 f8 05              cmp eax, 5              ; DRIVE_CDROM
0045e88b:  75 5f                 jne <next drive>
0045e88d:  8d 54 24 10           lea edx, [esp+0x10]
0045e891:  68 ec 47 4f 00        push 0x4f47ec           ; "NEUTRON.ico"
0045e896:  52                    push edx
0045e897:  8d 44 24 20           lea eax, [esp+0x20]
0045e89b:  68 e4 47 4f 00        push 0x4f47e4           ; "%s%s"
0045e8a0:  50                    push eax
0045e8a1:  e8 c1 10 02 00        call <sprintf>          ; "<x>:\NEUTRON.ico"
```

It builds a root path from a template, walks the drive letters from `c:` upward, calls
`GetDriveTypeA` on each, and for every drive that reports `DRIVE_CDROM` (5) formats
`<drive>:\NEUTRON.ico` and tests for it. The `NEUTRON.ico` in the disc root is the marker: an
ordinary icon file, present because it is the volume icon, doing double duty as the proof of disc.

`GetDriveTypeA` is imported by both executables directly from `KERNEL32.dll` — the only two
interesting KERNEL32 imports either one has are `GetVersion` and `GetDriveTypeA`.

## Strings

| VA | Contents |
|---|---|
| `0x004F478C` | `Jimmy Neutron` — the message-box title |
| `0x004F479C` | `PLEASE INSERT THE JIMMY NEUTRON CDROM` |
| `0x004F47C4` | `CD REQUIRED` |
| `0x004F47D0` | `MEBTEMP CDRom %s` — a debug log line, `MEB` being the developer, Media Enterprises |
| `0x004F47E4` | `%s%s` — the path format |
| `0x004F47EC` | `NEUTRON.ico` — the marker file |
| `0x004F47F8` | `c:\` — the root-path template whose first byte is overwritten per drive |

Both executables carry all seven at identical addresses.

## The gate in context

`0x0046A587` is not the first gate in `main`. The one before it is the single-instance check, which
matters more in practice because it fails silently:

```
0046a4c3:  6a 00                 push 0
0046a4c5:  68 8c 53 4f 00        push 0x4f538c            ; "OMT SingleWindow"
0046a4ca:  ff 15 ec d3 48 00     call [FindWindowA]
0046a4d0:  85 c0                 test eax, eax
0046a4d2:  74 1e                jz <continue>
0046a4d4:  68 30 10 00 00       push 0x1030               ; MB_ICONEXCLAMATION | MB_SYSTEMMODAL
0046a4d9:  68 8c 47 4f 00       push 0x4f478c             ; "Jimmy Neutron"
0046a4de:  68 6c 53 4f 00       push 0x4f536c             ; "A game is already in progress"
0046a4e3:  6a 00                push 0
0046a4e5:  ff 15 f4 d3 48 00    call [MessageBoxA]
0046a4eb:  6a 00                push 0
0046a4ed:  e8 93 5b 01 00       call <exit>
```

A leftover `Neutron.exe` process therefore blocks every subsequent launch, and because the game's
window is created without `WS_VISIBLE` there is nothing on screen to explain why. Kill stale
instances before launching — `Play Jimmy Neutron.bat` does this.

## Open questions

- Whether any content actually needs the disc at runtime. Every level has loaded from the hard disk
  install in testing, but no systematic check of the CD-audio or video paths has been done.
- The remaining ~200 bytes of the routine past the `sprintf` — the failure branch that formats the
  `MEBTEMP CDRom %s` log line and raises `PLEASE INSERT THE JIMMY NEUTRON CDROM` — were not traced
  instruction by instruction, only identified by their string operands.

## Evidence trail

- Routine addresses recovered by instruction-signature search across both executables
  (`tools/reverse-engineering/probe_gates.py`), not by assuming a fixed offset — which is how the
  `0xC0` delta between the two builds was found.
- The single call site at `0x0046A587` found by scanning every `call rel32` in the image for that
  target (`probe_check.py`); there is exactly one, and no dword in the image holds the routine's
  address, so it is never called indirectly.
- Strings and their cross-references from `probe_cdcheck.py` and `probe_strings.py`.
- Patched and pristine bytes re-read from `Sample/Builds/…/DATA1/*.exe` and `Sample/Backups/*.orig`
  respectively, and confirmed to differ in exactly the three documented bytes.
- Behaviourally verified: the game launches and plays with no disc present.
