# Display and windowing

**Status:** Solved externally. The game is left unmodified; a DirectDraw wrapper supplies the
window. Verified over 3/3 clean launches on Windows 11 (10.0.26200), dual 2560x1440.

## Summary

The obvious repair — flip a flag in `Neutron.exe` so it asks for a window instead of a fullscreen
mode — does not exist to be made. The executable does not create windows and does not choose display
modes. Both happen inside `OMT2.dll`, several layers below any constant the game passes down, and
the decision is entangled with the DirectDraw cooperative level and the surface set built from it.

What works instead is intercepting DirectDraw itself. **DDrawCompat v0.7.1**, dropped in as
`ddraw.dll` with a tuned `DDrawCompat.ini`, gives a borderless window at desktop resolution *and*
raises the internal render resolution from 640x480 to 1920x1440.

## Why this is not a one-byte patch

`Neutron.exe` imports exactly **four** functions from `USER32.dll`:

| Import | Used for |
|---|---|
| `FindWindowA` | the single-instance check in `main` |
| `MessageBoxA` | the "already in progress" and disc-missing boxes |
| `PostMessageA` | asking itself to quit |
| `ShowCursor` | hiding the pointer |

No `CreateWindowEx`, no `RegisterClass`, no `SetWindowLong`, no `ShowWindow`, no message-pump calls
at all. Everything about the window arrives through the 194 symbols it imports from `OMT2.dll`. The
game cannot be patched into windowed mode because the game is not the thing that makes windows.

### The one constant that looked promising

`InitDisplay` at `0x004762B0` logs its own name, logs `OMediaFullscreenWindow()`, allocates 0x80
bytes and constructs the OMT window object:

```
004762f7:  8b 0d 44 99 50 00     mov ecx, [0x509944]       ; the supervisor
004762fd:  6a 00                 push 0                    ; <- the bool argument
004762ff:  51                    push ecx
00476300:  8b c8                 mov ecx, eax              ; this = the fresh allocation
00476302:  ff 15 ac d2 48 00     call [0x48d2ac]
0047630c:  68 e8 66 4f 00        push 0x4f66e8             ; "Window Created"
```

IAT slot `0x0048D2AC` resolves to
`??0OMediaFullscreenWindow@@QAE@PAVOMediaSupervisor@@_N@Z` —
`OMediaFullscreenWindow::OMediaFullscreenWindow(OMediaSupervisor*, bool)`. So the call really is
`OMediaFullscreenWindow(supervisor, false)`, and the `false` really is a one-byte immediate at
`0x004762FD` that could be flipped to `6A 01`.

**It was tried and reverted.** The flag does not select windowed mode; the mode is decided later,
inside the DLL, from the DirectDraw cooperative level and the surface description built against it.
Changing the constructor argument changes what the window object is told, not what the driver is
asked for, and the game still took an exclusive mode. Reverted rather than kept as a no-op, because
a patch that looks like it does something and does not is worse than no patch.

### What the DLL actually does

`OMT2.dll` imports precisely two DirectDraw entry points — `DirectDrawCreateEx` and
`DirectDrawEnumerateA` — and everything after that is COM vtable calls, invisible to a static import
scan. The window it creates for the game:

```
100f3ac9:  ff 15 4c 42 11 10    call [RegisterClassA]      ; class "OMT SingleWindow"
100f3b03:  68 00 00 00 86       push 0x86000000            ; dwStyle
100f3b08:  50                   push eax                   ; window title
100f3b09:  68 64 a0 13 10       push 0x1013a064            ; "OMT SingleWindow"
100f3b0e:  6a 08                push 8                     ; WS_EX_TOPMOST
100f3b10:  ff 15 5c 42 11 10    call [CreateWindowExA]
100f3b1e:  6a eb                push -21                   ; GWL_USERDATA
100f3b21:  ff 15 60 42 11 10    call [SetWindowLongA]      ; stash the C++ object on the HWND
```

`dwStyle` is `0x86000000` = `WS_POPUP | WS_CLIPSIBLINGS | WS_CLIPCHILDREN`. **`WS_VISIBLE`
(`0x10000000`) is not set** — the window is created invisible and shown later, if at all. That is a
static fact from the DLL, and it matches what the running process shows.

## Measured behaviour of the running game

| Fact | Value |
|---|---|
| Window class | `OMT SingleWindow` |
| Window title | `Jimmy Neutron` |
| Client size | 640 x 480 |
| Creation style | no `WS_VISIBLE` |
| Presentation window under DDrawCompat | a separate `DDrawCompatPresentationWindow`, 2560 x 1440 |

The game's own window is not the one on screen. DDrawCompat creates its own presentation window at
desktop size and blits into it; the game's 640x480 popup stays where the engine put it. Any tool
that goes looking for "the game window" by class name will find the wrong one, and screen-capture
against it will come back black.

## The configuration that works

`DDrawCompat.ini`, beside `Neutron.exe`. Every line below was chosen against a measurement.

### `FullscreenMode = borderless`

Removes the display-mode change entirely. The desktop stays at its own resolution, the second
monitor keeps working, and there is no mode to restore on exit — restoring one used to crash the
game on close.

### `DisplayResolution = desktop`, `DisplayAspectRatio = app`

Present at desktop resolution, pillar-boxed to keep the game's 4:3 shape rather than stretching it.

### `ResolutionScale = display(1)` — the setting that matters

This is not upscaling. It raises the **internal** render resolution: with `DisplayResolution =
desktop` and `DisplayAspectRatio = app` on a 2560x1440 screen, the aspect-corrected target is
**1920x1440**, an exact 3x of 640x480, and the 3D is rendered there.

Visually confirmed against `app(1)` (the game's own 640x480, merely scaled up) — the difference is
unmistakable on the edges of walls and ramps. This is the single largest quality improvement
available, and it is free: the game is a 2001 title on hardware that renders it thousands of times
over.

`ResolutionScaleFilter = point` keeps the remaining scale step sharp.

### `CompatFixes = singlemonitor` — required, not cosmetic

Without it, on a multi-monitor desktop, **the game parks its own window off-screen at y = 32767**
(measured). Rendering still works, because rendering goes through the wrapper's window — but
window-relative input and any tool that looks for the game window are then dealing with a window
that is nowhere. Hiding the multi-monitor layout from the game stops it.

### `AltTabFix = keepvidmem(1)`

Keeps video-memory surfaces alive while minimised, so restoring does not crash.

### `DesktopColorDepth = 16`

Optional; the game launches cleanly without it. Set because the game is a 16-bit title and the hint
matches what it asks for.

### `SpriteDetection` — deliberately not set

It is inert here. Upstream documents it as working only with software vertex processing, and this
game gets a hardware TnL device — the log says
`Using Direct3D device type: IID_IDirect3DTnLHalDevice`. Enabling it changed nothing measurable.
If 2D HUD or menu artifacts ever do appear, the setting that actually applies is `SupportedDevices`
with `tnl` omitted, forcing software vertex processing.

## Two other things the launcher must do

Neither is a display setting, but both present as display failures:

- **`__COMPAT_LAYER=!`** — clears the `DWM8And16BitMitigation` shim Windows applies to 16-bit-mode
  applications. Left on, it fights the wrapper.
- **`taskkill /F /IM Neutron.exe`** — a stale instance makes every later launch fail through the
  single-instance gate at `0x0046A4C5`, and since the window has no `WS_VISIBLE` style there is
  nothing on screen to explain it. See [cd-check.md](cd-check.md).

`Play Jimmy Neutron.bat` does both.

## Open questions

- Where inside `OMT2.dll` the windowed/exclusive decision is finally made. It is downstream of
  `SetCooperativeLevel` on the `IDirectDraw7` returned by `DirectDrawCreateEx`, which is a vtable
  call and therefore invisible to import-side scanning. Nobody needs the answer while the wrapper
  works, but it is what a native windowed mode would require.
- Whether `NeutronSW.exe` — the software-renderer build — behaves differently under the wrapper. It
  has not been run under this configuration.
- What the `bool` parameter of `OMediaFullscreenWindow` actually controls. Flipping it changed no
  observable behaviour, which is a weaker statement than knowing what it does.

## Evidence trail

- Import censuses of all three binaries from `tools/reverse-engineering/probe_exe.py`; the four
  USER32 imports of `Neutron.exe` enumerated by walking the import directory directly.
- `InitDisplay` mapped with `tools/reverse-engineering/disasm.py init`, which prints the log-string
  operands inline and makes the routine readable without a decompiler.
- IAT slot `0x0048D2AC` resolved to its `OMT2.dll` export by `probe_ctor.py`, which walks the
  export directory by ordinal.
- `RegisterClassA` / `CreateWindowExA` / `SetWindowLongA` call sites in `OMT2.dll` located by
  `probe_wndproc.py`; the style word and class-name pointer read from the push sequence immediately
  preceding the call.
- Searches for a patchable resolution constant (`probe_res.py`, `probe_res2.py`) and for any
  configuration surface — command line, `.ini`, registry (`probe_display.py`) — both came back
  empty. Those negative results are why the approach is a wrapper.
- Window class, title, size, style and the off-screen y = 32767 placement measured against the
  running process; the presentation-window size read the same way.
- `ResolutionScale` compared visually between `display(1)` and `app(1)` on the same scene.
