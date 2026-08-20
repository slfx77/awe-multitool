# Input and controls

**Status:** Path fully traced. Remapping is possible, but only from inside the process — every
input global is zero-initialised BSS, so there is nothing in the file to patch.

## Summary

Keyboard input is event-based and arrives through `OMT2.dll`, not DirectInput and not polling. The
engine pumps Win32 messages, hands each one to the game, and the game maintains its own 256-byte
key-state array indexed by the raw virtual-key code. Everything the gameplay code asks about the
keyboard is a lookup in that array.

Two consequences shape any control-remapping work:

1. The array is written **before** `TranslateMessage`/`DispatchMessageA`, so a `WndProc` subclass is
   downstream of the write and cannot change what the game recorded.
2. The array and every flag beside it live in BSS — no bytes in the executable, zeroed at load — so
   remapping must be a runtime hook. There is no static patch.

## The path, end to end

### 1. The pump: `OMediaEventManager::spend_time`, `OMT2.dll` `0x100F0DF0`

```
100f0df0:  83 ec 1c              sub esp, 0x1c              ; the MSG buffer
100f0e03:  ff 15 80 42 11 10     call [PeekMessageA]        ; anything waiting?
100f0e09:  85 c0                 test eax, eax
100f0e0b:  0f 84 a7 00 00 00     jz <no message>
100f0e1a:  8b 3d 7c 42 11 10     mov edi, [GetMessageA]
100f0e2b:  ff d7                 call edi                   ; GetMessageA(&msg, 0, 0, 0)
100f0e2d:  8b 16                 mov edx, [esi]             ; vtable
100f0e2f:  8b ce                 mov ecx, esi               ; this
100f0e33:  8d 44 24 10           lea eax, [esp+0x10]        ; &msg
100f0e37:  50                    push eax
100f0e38:  0f 95 c3              setne bl
100f0e3b:  ff 52 10              call [edx+0x10]            ; virtual filter_event(&msg)
100f0e3e:  84 c0                 test al, al
100f0e40:  75 58                 jnz <skip translate/dispatch>
100f0e73:  ff 15 c8 41 11 10     call [TranslateMessage]
100f0e7e:  ff 15 bc 41 11 10     call [DispatchMessageA]
```

`PeekMessageA` is only the non-blocking gate; the message is actually taken with `GetMessageA`, and
because that is called through a register (`call edi`) rather than the IAT, a naive `ff 15` scan for
`GetMessageA` call sites finds none. The virtual at vtable offset `+0x10` is
`?filter_event@OMediaEventManager@@MAE_NPAX@Z` —
`protected: virtual bool OMediaEventManager::filter_event(void*)`. Returning true consumes the
message: `TranslateMessage` and `DispatchMessageA` are both skipped.

**This is why subclassing the `WndProc` does not work.** A `WndProc` runs from `DispatchMessageA`,
at `0x100F0E7E`, forty bytes after the game has already been shown the message and recorded the key.

### 2. The game's listener: `Neutron.exe`, the routine ending at `0x0046A2B8`

The game overrides `?listen_to_message@OMediaApplication@@UAEXJPAX@Z` —
`void OMediaApplication::listen_to_message(long, void*)` — and calls the base implementation through
IAT slot `0x0048D270` at `0x0046A2A3` on the way out. The override ends `ret 8`, matching the
two-argument signature.

Its second argument points at a small block whose first dword is the raw Win32 `MSG*`. It switches
on `MSG.message`:

```
0046a034:  8b 46 04              mov eax, [esi+4]           ; MSG.message
0046a04b:  83 e8 1c              sub eax, 0x1c              ; WM_ACTIVATEAPP?
0046a050:  2d e4 00 00 00        sub eax, 0xe4              ; ...then WM_KEYDOWN (0x100)?
0046a057:  48                    dec eax                    ; ...then WM_KEYUP (0x101)?
```

**Key down** (`WM_KEYDOWN`, `0x100`), at `0x0046A085`:

```
0046a085:  8b 4e 08              mov ecx, [esi+8]           ; MSG.wParam
0046a093:  8b 46 0c              mov eax, [esi+0xc]         ; MSG.lParam
0046a099:  a9 00 00 00 40        test eax, 0x40000000       ; bit 30 = previous key state
0046a09e:  0f 85 ff 01 00 00     jnz <ignore>               ; auto-repeat is discarded
0046a0a4:  8a 56 08              mov dl, [esi+8]            ; MSG.wParam, low byte
0046a0ac:  88 54 24 24           mov [esp+0x24], dl         ; -> the record's +0xC field
0046a0b0:  e8 ab 02 00 00        call 0x46a360              ; keystate[vk] = 1
```

**Key up** (`WM_KEYUP`, `0x101`), at `0x0046A05E`, is the same shape without the auto-repeat test,
calling `0x0046A380` (`keystate[vk] = 0`).

### 3. The state array

Four-instruction leaf functions, all reading the VK byte at `+0xC` of the record the caller filled
in one instruction earlier from `MSG.wParam`:

| VA | Effect |
|---|---|
| `0x0046A360` | `keystate[vk] = 1` (ignores vk 0) |
| `0x0046A380` | `keystate[vk] = 0` |
| `0x0046A3A0` / `0x0046A3B0` | Fire flag `= 1` / `= 0` |
| `0x0046A3C0` / `0x0046A3D0` | Jump flag `= 1` / `= 0` |
| `0x0046A3E0` | test-and-clear: returns `keystate[vk]`, then zeroes it |

`0x0046A3E0` is the edge-triggered read — "was this key pressed since I last asked" — and has 18
call sites across the gameplay code. The Fire and Jump setters are reached through a jump table at
`0x0046A2BC`, dispatched on the OMT message code (`0x9B`) rather than on a Win32 message.

## Memory map

```
0x00509834   1 byte     Fire flag
0x00509838   256 bytes  VK key-state array, indexed by MSG.wParam & 0xFF
0x00509938   2 bytes    unrelated word, initialised to 100
0x0050993A   1 byte     Jump flag
```

The array's extent is not inferred — it is explicitly cleared at startup:

```
00469eb6:  b9 40 00 00 00        mov ecx, 0x40              ; 64 dwords
00469ebb:  33 c0                 xor eax, eax
00469ebd:  bf 38 98 50 00        mov edi, 0x509838
00469ec5:  f3 ab                 rep stosd                  ; 256 bytes zeroed
00469ec7:  89 35 44 99 50 00     mov [0x509944], esi        ; the OMT supervisor
00469ecd:  66 c7 05 38 99 50 00  mov word [0x509938], 100
```

64 dwords is exactly 256 bytes, so the array spans `0x00509838`–`0x00509937` and the flags sit
immediately outside it on both sides.

| Modifier | Address | Note |
|---|---|---|
| Shift | `0x00509848` | `= 0x509838 + VK_SHIFT (0x10)` |
| Ctrl | `0x00509849` | `= 0x509838 + VK_CONTROL (0x11)` |

### What each index is actually used for

Every absolute reference into the array was enumerated, which gives the complete stock binding
without guessing. The one worth calling out is Jump: it is a three-way OR, and the same triple of
reads appears at four sites — `0x004378DD`/`E6`/`EF`, `0x0041D471`/`7E`/`8B`,
`0x004215C4`/`CC`/`D4` and `0x0042A775`/`7E`/`87`.

| Action | Indices | Count of read sites |
|---|---|---|
| Turn left / right | `0x25` / `0x27` | 9 each |
| Forward / back | `0x26` / `0x28` | 12 / 11 |
| Jump | `0x2D` INSERT, `0x10` SHIFT, `0x60` NUMPAD0 | 6 / 10 / 6 |
| Fire | `0x0D` RETURN, `0x11` CONTROL | 18 / 11 |
| Gadget screen | `0x09` TAB, `0x20` SPACE | 3 / 16 |
| Menu / back | `0x1B` ESCAPE | 17 |

`SHIFT` being a jump key rather than a modifier is the reason the shipped `controls.ini` unbinds
it: there is no way to hold it for anything else. Nothing reads index `0x07`, which is what makes
it usable as the hook's "unbound" sentinel.

**Shift and Ctrl are ordinary array entries, not a modifier bitfield.** OMT does maintain one —
`?get_command_keys_status@OMediaInputEngine@@UAEGXZ` is exported by `OMT2.dll` — but `Neutron.exe`
does not import it. Of the 194 symbols the game takes from `OMT2.dll`, **not one has `key` or `Key`
in its name.** The game reads its own array and nothing else, so `0x509849` behaves exactly like
`0x50984A` would; there is no separate modifier state to keep consistent when remapping.

Likewise `omsg_KeyDown` / `omsg_KeyUp`: neither name appears anywhere in either binary, and the game
subscribes to no OMT key message. Its key handling is entirely its own, hung off
`listen_to_message`.

## Why remapping must be a runtime hook

Every address above lies in `.data` **past the section's raw size**:

| Section | RVA | Virtual size | Raw size |
|---|---|---|---|
| `.data` | `0x000EC000` | `0x001AB618` | `0x0000C000` |

`0x00509834` is at RVA `0x0011D834`, far beyond the `0x0000C000` bytes the file actually contains.
That is BSS: uninitialised data with no bytes in the image, zero-filled by the loader. There is
nothing to edit. A static patch cannot preset a key binding, cannot relocate the array, and cannot
add an indirection — the storage does not exist until the process does.

The remaining static option would be rewriting the dispatch code itself, which means editing the
switch at `0x0046A034` and the two call sites, in both executables, with no room to grow. A runtime
hook is both easier and reversible.

That hook is being built at `src/native/JimmyHook` — a 32-bit DLL loaded into the game process. It
is the implementation of this document; its own design and internals are documented with it.

## The mouse

The mouse is a movement control, not a camera control, and it is not optional in the stock build.

`get_mouse_delta` at `0x0046A460` takes two `short*` out-parameters. It reads the cursor, subtracts
the viewport centre, stores both deltas, and warps the cursor back to the centre:

```
0046a46d:  e8 fe c8 00 00     call 0x476d70    ; cursor position -> two locals
0046a472:  e8 59 c9 00 00     call 0x476dd0    ; viewport centre X = (right-left)/2
0046a477:  8b 54 24 08        mov edx, [esp+8]
0046a47b:  2b c2              sub eax, edx     ; dx = centreX - cursorX
0046a481:  66 89 02           mov [edx], ax
0046a484:  e8 67 c9 00 00     call 0x476df0    ; viewport centre Y
0046a48d:  2b c1              sub eax, ecx     ; dy = centreY - cursorY
0046a493:  66 89 01           mov [ecx], ax
0046a496:  e8 15 c9 00 00     call 0x476db0    ; recentre the cursor
```

Ten call sites read it. Three are the per-frame player controllers — `0x0041A6DC`, `0x0043991D`
and `0x0043A13C` — and all three have the same shape. Taking `0x0043991D`:

```
0043992e:  db 44 24 18        fild dword [esp+0x18]    ; (float)dx
00439932:  d8 15 14 d9 48 00  fcom dword [0x48d914]    ; against 0.0f
0043993d:  0f 84 08 01 00 00  je 0x439a4b              ; dx != 0 -> the mouse branch
00439943:  38 1d 5d 98 50 00  cmp byte [0x50985d], bl  ; dx == 0 -> keystate[VK_LEFT]
00439966:  38 1d 5f 98 50 00  cmp byte [0x50985f], bl  ;            keystate[VK_RIGHT]
...
00439a4b:  d8 8c 24 90 00 00  fmul dword [esp+0x90]    ; yaw += dx * dt
00439a52:  88 9e e6 06 00 00  mov byte [esi+0x6e6], bl ; clear "turning by keyboard"
00439a58:  d8 86 d4 06 00 00  fadd dword [esi+0x6d4]   ; the same accumulator the arrows write
```

Two things follow. First, the mouse **replaces** the arrow keys for a frame rather than adding to
them — it is an if/else. Second, the branch writes `[esi+0x6d4]`, the player's own turn
accumulator, which is exactly what the `LEFT`/`RIGHT` branches at `0x00439A1B`/`0x00439A33` write.
There is no separate camera yaw anywhere in the path: the camera is a follow-cam that tracks the
player's facing, so "steer with the mouse" and "control the camera" are the same operation, and a
free-look independent of the character is not something the engine has an axis for.

Immediately after, the vertical delta becomes a second walk-forward trigger:

```
00439a5e:  0f bf 44 24 20     movsx eax, word [esp+0x20]  ; dy
00439a69:  d9 05 24 d9 48 00  fld dword [0x48d924]        ; 1.0f
00439a6f:  d8 b4 24 90 00 00  fdiv dword [esp+0x90]       ; / dt
00439a8d:  da 4c 24 18        fimul dword [esp+0x18]      ; * dy   -> a speed
00439a86:  a0 5e 98 50 00     mov al, [0x50985e]          ; keystate[VK_UP]
00439aae:  d8 1d d4 fa 49 00  fcomp dword [0x49fad4]      ; against 40.0f
```

Dividing by the frame time is what makes this so intrusive on modern hardware: at 60 fps the
threshold of 40.0 is met by less than one pixel of movement per frame.

The turn rate tells the same story — the keyboard branch multiplies `dt` by 100.0 (`0x0048D96C`)
while the mouse branch multiplies `dt` by the raw pixel delta, so the two were tuned against each
other on a machine running far slower than anything today.

`0x0046A400` is the capture toggle, called from 41 sites at state transitions: on, it calls
`OMediaMouseCursor::hide`, saves the cursor position to `0x0050993E`/`0x00509940`, recentres, and
sets a flag at `0x0050993C`; off, it restores the saved position and calls
`OMediaMouseCursor::force_show`. The game itself never calls `ClipCursor` — neither executable
imports it, and neither does `OMT2.dll`. Any confinement beyond the per-frame recentre comes from
the DirectDraw wrapper, which does import it.

`src/native/JimmyHook/mouse_patch.cpp` disables this by zeroing the two deltas at the source,
which switches off all ten call sites at once rather than editing three near-identical
controllers.

## Open questions

- Whether OMT's `filter_event` implementation is what dispatches to `listen_to_message`, or whether
  the two are reached independently. `filter_event` at `0x100F0E3B` runs before
  `TranslateMessage`/`DispatchMessageA`, and the game's `listen_to_message` override receives the
  raw `MSG`, so the ordering conclusion holds either way — but the link between them is inferred,
  not traced.
- What OMT message code `0x9B` is. It gates the jump table at `0x0046A2BC` that sets the Fire and
  Jump flags, so those two are not driven from `MSG.wParam` the way the array is.
- The two `GetAsyncKeyState` sites in `OMT2.dll` (`0x100F3F12`, `0x100F5337`) belong to the engine's
  own input engine. Whether either runs during gameplay in this game has not been established.
- Gamepad. `OMT2.dll` imports `DirectInput8Create` from `DINPUT8.dll`, but the game imports
  nothing from that side of the engine; the DirectInput path is likely dead here. (The mouse does
  not go through it either — see above; it is polled through `GetCursorPos` behind the OMT
  cursor object.)
- What drives `[0x00509AC4]`, the third term in the fire test at `0x00466CB0` alongside the fire
  flag and `keystate[VK_UP]`.
- The remaining seven `get_mouse_delta` call sites. `0x0046C4E7`, `0x0046C5DE` and `0x0046C752`
  sit in a routine gated on `keystate[VK_CONTROL]` and look like a debug fly-camera; the rest
  have not been attributed.

## Evidence trail

- Import and export directories walked directly (not by string search): `Neutron.exe`'s 194 imports
  from `OMT2.dll` enumerated and filtered for key-related names, giving zero; `OMT2.dll`'s 1358
  exports searched for `KeyDown`/`KeyUp` (zero) and `command_key` (two, neither imported).
- IAT slot `0x0048D270` resolved to `?listen_to_message@OMediaApplication@@UAEXJPAX@Z`, which is
  what identifies the containing routine and explains its `ret 8`.
- `spend_time` at `0x100F0DF0` disassembled from the pristine `OMT2.dll`; `PeekMessageA`,
  `TranslateMessage` and `DispatchMessageA` call sites confirmed against the import table by
  `tools/reverse-engineering/probe_wndproc.py`, and `GetMessageA` found as a register-indirect call
  because its IAT slot is loaded into `edi` at `0x100F0E1A`.
- Array extent read from the `rep stosd` at `0x00469EBD`, not assumed from the modifier offsets.
- BSS classification from the PE section table: virtual size `0x1AB618` against raw size `0xC000`,
  computed per address by `pe.py`'s section walk.
- The DirectInput hypothesis tested and rejected by `probe_dik.py` (scan-code search, no dominant
  key-query call target) and `probe_input.py` (the OMT-side `GetAsyncKeyState` sites, unreferenced
  by the game).
- All static facts read from `Sample/Backups/*.orig`, the pristine copies — the installed
  executables carry the disc-check patch.
- The keystate index census and the `get_mouse_delta` caller list were produced by scanning
  `.text` for absolute references to `0x00509838+vk` and for `call rel32` targets, not by string
  search; the disassembly quoted above is Capstone output at those addresses.
- The mouse patch sites were checked against `NeutronSW.exe` as well. It holds different bytes at
  the same addresses (`01 C3 66 A1 40 99` and `FF C8 00 00 83 C4`), so the hook's byte comparison
  rejects that build rather than corrupting it — the two executables share data addresses but not
  code addresses.
