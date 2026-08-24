# Running *Jimmy Neutron: Boy Genius* (2001, PC) on Windows 11

**Status:** Working, and played through. Borderless window at desktop resolution, the 3D rendered
well above the native 640×480, true 16:9 widescreen, remappable controls with the mouse and
`SHIFT` unbound, and no crash on Alt-Tab. Verified on Windows 11 (10.0.26200), RTX 4080, dual
2560×1440 @ 120 Hz. Two known limitations are recorded in [step 6](#6-controls-widescreen-and-alt-tab-jimmyhook)
and [Troubleshooting](#troubleshooting): the wrapper's full-screen window stays above other
windows, and window-based capture crops to the game's internal resolution.

## Summary

The 2001 THQ release does not run correctly on a modern machine for several independent
reasons, each with its own fix:

| Problem | Cause | Fix |
|---|---|---|
| "CD REQUIRED" loop | A disc-presence gate scans optical drives for a marker file | 3-byte patch to the executable |
| Crash on launch | Windows auto-applies a 16-bit display shim that fights a DirectDraw wrapper | Launch with `__COMPAT_LAYER=!` |
| 640×480 exclusive fullscreen | A 2001 DirectDraw/Direct3D 7 renderer | DDrawCompat wrapper, configured below |
| Crash when you Alt-Tab back in | The engine rebuilds its display surfaces on reactivation | Hide the focus change from the game |
| 4:3 only, controls hardcoded | 2001 defaults, with no options screen for either | A small proxy DLL, `JimmyHook` |
| Character walks and spins on its own | The mouse is wired into the movement code, not optional | The same DLL, `[mouse] Mode = off` |

Nothing here distributes game files. You need your own retail CD or a dump of it. The one
third-party binary involved, DDrawCompat, is [0BSD-licensed](https://github.com/narzoul/DDrawCompat)
and downloaded from its official releases.

## What you need

- The retail CD, or a `.bin`/`.cue`/`.iso` dump of it.
- [DDrawCompat v0.7.1](https://github.com/narzoul/DDrawCompat/releases) (or newer).
- A user-writable install location. **Not** `C:\Program Files` — the game writes its saves
  and the wrapper writes its log next to the executable.
- Optional: this repository's `AweMultitool`, which can extract the disc and apply the patch
  for you.

## 1. Install the game

### Route A — extract directly, no 2001 installer

The disc is entirely an InstallShield 5 installer; every game file lives in `DATA1.CAB`
(see [installshield5-cab.md](../formats/installshield5-cab.md)). Two steps, because
extraction does not auto-chain:

```
AweMultitool archive "Jimmy Neutron.bin" -o extracted
AweMultitool archive extracted\DATA1.HDR -o "C:\Games\Jimmy Neutron"
```

That yields all 524 files. The game is fully portable — it uses relative paths only and
touches no registry key.

### Route B — run the original `SETUP.EXE`

Also fine; the result is byte-identical and the rest of this guide applies unchanged.

Either way, a fresh install is **unpatched** and has no wrapper, so steps 2 and 3 are both
required.

## 2. Remove the disc check

At startup the game walks drives `c:` through `z:`, looks for a `DRIVE_CDROM` whose root
contains `NEUTRON.ico`, and returns a plain pass/fail boolean. The result is consumed as a
bare boolean, and the routine takes no arguments, so making it report success is a
three-byte change: replace the function prologue with "return true".

| File | Routine | File offset | Original | Patched |
|---|---|---|---|---|
| `Neutron.exe` | `0x0045E860` | `0x0005E860` | `83 EC 28` | `B0 01 C3` |
| `NeutronSW.exe` | `0x0045E920` | `0x0005E920` | `83 EC 28` | `B0 01 C3` |

`83 EC 28` is `sub esp, 0x28`; `B0 01 C3` is `mov al, 1` / `ret`. Full analysis in
[docs/re/cd-check.md](../re/cd-check.md).

**With the tool:**

```
AweMultitool fix "C:\Games\Jimmy Neutron" --cd-check
```

It verifies the file hash, makes a `.orig` backup, checks the expected bytes before writing,
and re-verifies afterwards. Running it twice is safe.

**By hand:** open the file in a hex editor, go to the file offset above, confirm the bytes
are `83 EC 28`, and change them to `B0 01 C3`. Back up the executable first. Verify against
these SHA-256 hashes (both files are 1,019,904 bytes):

```
Neutron.exe     original  F5281076E1A2492F2D61F87AAE3F4544B6D0F535EBE33F9FBB6F78710FE1AEA8
                patched   5A6384DBE2EDE47E18F946C3B3FE5C4B0814D6DF49CD8405DF427F8A93815378
NeutronSW.exe   original  0BBC2A37FD1C089CD475E4CA688D2BD33E59444C4F3629A9F9135CDF765976F5
                patched   E6784AC86E80C2ECB8DE4A235EFE02F8F5DCF358AA7687AADC5577551967A6B3
```

`NeutronSW.exe` is the software-renderer build. It is not the recommended way to play — it
has no Direct3D device, so it cannot render above 640×480 — but patching it too costs
nothing and is useful for comparison.

## 3. Install DDrawCompat

Download the official release zip and copy **`ddraw.dll`** (the 32-bit one; it is the only
DLL in the archive) into the game folder, next to `Neutron.exe`. That is the whole install —
the game loads it in preference to the system DirectDraw because Windows searches the
application directory first.

## 4. Configure it

Create `DDrawCompat.ini` next to `Neutron.exe`:

```ini
# Borderless window instead of an exclusive display mode. The desktop stays at
# its own resolution and other monitors keep working.
FullscreenMode          = borderless
DisplayResolution       = desktop

# Keep the game's 4:3 shape, pillar-boxed rather than stretched.
DisplayAspectRatio      = app

# THE SHARPNESS SETTING. Render the 3D at display resolution instead of the
# game's native 640x480. On a 2560x1440 screen the aspect-corrected target is
# 1920x1440, an exact 3x.
ResolutionScale         = display(1)
ResolutionScaleFilter   = point

# Hide the multi-monitor layout from the game. Without this, the game parks its
# own window off-screen at y=32767 on a multi-monitor desktop.
CompatFixes             = singlemonitor

# Keep video-memory surfaces alive while minimized so restoring does not crash.
# Measured: with this off, the game dies on restore.
AltTabFix               = keepvidmem(1)

# Offer a 16:9 mode. Pairs with "Widescreen = 1" in controls.ini (step 6) - omit
# both if you do not want widescreen.
SupportedResolutions    = native, 640x480, 848x480

# This game is 16-bit; the hint is optional but matches what it asks for.
DesktopColorDepth       = 16

# Leave evidence if the process ever faults.
CrashDump               = mini
```

`AltTabFix` takes a single value, not a list, and `CrashDump` wants `off`/`mini`/`normal`/`full`
— an invalid value is reported in the log and silently ignored, so check the log after editing.

`ResolutionScale` is the setting that does the work. `app(1)` renders at the game's own
640×480 and merely upscales it; `display(1)` renders at the display resolution. The
difference is obvious on the diagonal edges of walls and ramps.

Do **not** set `SpriteDetection`. Upstream documents it as working only with software vertex
processing, and this game gets a hardware TnL device (`Using Direct3D device type:
IID_IDirect3DTnLHalDevice` in the log), so it cannot do what it appears to. If 2D HUD or menu
artifacts ever appear, the setting that actually applies is `SupportedDevices` — omit `tnl`
from its list to force software vertex processing.

## 5. Create the launcher

Save this as `Play Jimmy Neutron.bat` next to `Neutron.exe`, and **always launch through it**:

```bat
@echo off
taskkill /F /IM Neutron.exe   >nul 2>&1
taskkill /F /IM NeutronSW.exe >nul 2>&1

set __COMPAT_LAYER=!
start "" "%~dp0Neutron.exe"
```

Both lines matter.

**The `taskkill` lines.** The game creates its window *without* the `WS_VISIBLE` style, so a
hung copy leaves nothing on screen and nothing in the taskbar. Its very first action at
startup is `FindWindow("OMT SingleWindow")`, and if it finds one it shows "A game is already
in progress" and exits. One stuck process therefore blocks every later launch invisibly. This
is the single most confusing failure mode of this game, and clearing stale instances up front
removes it.

**`__COMPAT_LAYER=!`** disables Windows' automatic compatibility shims for this launch.
Windows applies a `DWM8And16BitMitigation` shim to 16-bit DirectDraw games, and it fights the
wrapper for control of the 16-bit display surface — producing "abnormal program termination"
on boot.

## 6. Controls, widescreen, and Alt-Tab: `JimmyHook`

The controls are hardcoded in the executable — no options screen, no config file, no registry
key. The shipped layout is:

| Action | Keys |
|---|---|
| Move / turn | Arrow keys, or the mouse |
| Fire | `ENTER` or `CTRL`, or left mouse button |
| Jump / jet pack | `INS`, `SHIFT` or `NUMPAD0`, or right mouse button |
| Gadget screen | `TAB` or `SPACE` |
| Menu / objectives / help / inventory / call Goddard | `M` / `O` / `H` / `I` / `G` |
| Quit, back, skip cutscene | `ESC` |

Mouse movement is a second *movement* control, not a camera control — see
[The mouse](#the-mouse) below.

`JimmyHook` is a small DLL in this repository (`src/native/JimmyHook`) that ships as a proxy
`dinput8.dll`. Build it and install it:

```
powershell -ExecutionPolicy Bypass -File src\native\JimmyHook\build.ps1 -Configuration Release
AweMultitool fix "C:\Games\Jimmy Neutron" --jimmyhook src\native\JimmyHook\bin\Release\dinput8.dll
```

or copy `dinput8.dll` and `controls.ini` next to `Neutron.exe` by hand. It must be the 32-bit
build — the game cannot load anything else, and would ignore it silently; `fix` checks the PE
header and refuses rather than letting that happen.

**With `controls.ini` absent it does nothing at all** — the game is bit-for-bit stock — so it is
safe to drop in and back out.

Each of the following is independently switchable in `controls.ini`.

### Remappable controls

```ini
[general]
preset = modern        ; original = stock 2001 controls; modern = WASD, SPACE to jump

[keyboard]
MoveForward  = W, UP
MoveBack     = S, DOWN
TurnLeft     = A, LEFT
TurnRight    = D, RIGHT
Jump         = SPACE, INSERT
Fire         = RETURN, CONTROL
GadgetScreen = TAB

[remap]
SHIFT = NONE           ; take a key away entirely
```

Bindings *add* rather than replace, so the arrow keys keep working alongside WASD. `NONE` in the
`[remap]` section is the only way to remove one.

The modern preset removes two: `SPACE` loses its stock second job of opening the gadget screen
(`TAB` still does that), and `SHIFT` is unbound. `SHIFT` was one of the engine's three jump keys
— it checks `INSERT`, `SHIFT` and `NUMPAD0` — which makes it impossible to hold with your left
hand without jumping.

### The mouse

```ini
[mouse]
Mode = off             ; off | steer | stock
```

The 2001 build steers the player with the mouse, and in the original it is neither optional nor
configurable. Any sideways movement turns you *instead of* the arrow keys for that frame — it is
an if/else in the per-frame controller, not an addition — and any forward movement walks you
forward. The forward threshold is a speed comparison against 40.0, which at modern frame rates
works out at well under one pixel of movement per frame. The result on a modern machine is a
character that wanders and spins whenever the mouse is nudged.

- `off` — the mouse drives nothing. It also stops the engine warping the pointer back to the
  middle of the viewport every frame.
- `steer` — sideways movement still turns you, forward movement no longer walks you. This is as
  close to mouse-look as the engine allows: the camera is a follow-cam with no yaw of its own, so
  the mouse branch writes the player's own turn accumulator — the same one the arrow keys write.
  There is no separate camera to control.
- `stock` — the 2001 behaviour.

### Surviving Alt-Tab

```ini
[compat]
SuppressFocusLoss = 1
AltTabFriendly    = 1
```

The engine rebuilds its display surfaces whenever Windows tells it the app lost focus, and that
rebuild intermittently kills the process — it dies coming *back in*, not on the way out.
`SuppressFocusLoss` hides the focus change from the game so there is nothing to rebuild. Any key
you were holding is released for you. The trade-off is that the game keeps running instead of
pausing while you are in another window; set it to `0` for the original behaviour.

`AltTabFriendly` takes the game's own window out of the always-on-top band while another
application has focus, and puts it back when you return. It does not minimize anything, so
coming back is instant and a running capture keeps working.

**Known limitation.** This only moves the game's own window. DDrawCompat's borderless
presentation window — the one the picture is actually drawn on — stays always-on-top, so on the
monitor the game is running on, windows you switch to are still covered. It cannot be moved from
inside the process: DDrawCompat hooks `FindWindow`, `FindWindowEx`, `EnumWindows`,
`EnumChildWindows`, `EnumThreadWindows`, `GetTopWindow` and `GetWindow` in order to hide its own
helper windows from the application, and it does not create this one through any import that can
be intercepted. Measured both ways — every enumerator reports zero windows of that class from
inside the process, while the identical filter run from another process finds two dozen of them
belonging to that same process. There is no DDrawCompat setting for it either. On a
multi-monitor desktop the other screens are unaffected.

### True widescreen

```ini
[video]
Widescreen = 1
Width = 848
WidescreenHud = 1
```

This is a real widescreen mode, not a stretch. The engine computes its projection from the
viewport every frame and the field of view it stores is the *vertical* one, so a wider mode
opens the view sideways and leaves the vertical framing exactly as designed — you see more at
the edges and nothing is distorted. `WidescreenHud` keeps HUD and menu sprites square.

**`Widescreen = 1` requires the matching `SupportedResolutions` line in `DDrawCompat.ini`**
(step 4). The engine matches display modes exactly and has no fallback: if `848x480` is not
offered, it selects nothing and comes up with no renderer at all. Turn both on, or neither.

Widening the field of view shows you more of levels that were authored for 4:3, so expect the
occasional missing backdrop or prop appearing at the far edges. Set `Widescreen = 0` (and drop
the `SupportedResolutions` line) if you would rather have the original framing.

## 7. Saves

`NewGame.tsk` is the pristine template. Save slots are written as `JimmyGame1.tsk` through
`JimmyGame10.tsk` next to the executable. Back them up by copying them — and note this is the
other reason to keep the game out of `C:\Program Files`.

## 8. Verify it worked

A healthy `DDrawCompat-Neutron.log` in the game folder opens with roughly:

```
Loading DDrawCompat statically from ...\DDRAW.dll
DDrawCompat version: v0.7.1
Environment variable __COMPAT_LAYER = "!"
Loading directory config file: ...\DDrawCompat.ini
Final configuration:
  [directory] CompatFixes             = singlemonitor
  [directory] DisplayAspectRatio      = app
  [directory] DisplayResolution       = desktop
  [directory] FullscreenMode          = borderless
  [directory] ResolutionScale         = display(1)
  ...
Initial display mode: 2560x1440, 32 bpp, 120 Hz
```

Every setting you wrote should appear tagged `[directory]`. Anything still marked `[default]`
was not picked up — check the spelling. The log going quiet after initialization is normal;
at the default `LogLevel = info` the wrapper logs startup and then stops.

## Troubleshooting

**Nothing happens when I launch, or "A game is already in progress" appears.**
A previous instance is still running, invisibly. Use the launcher above, or run
`taskkill /F /IM Neutron.exe` and try again. Check Task Manager for a `Neutron.exe` burning
CPU with no window.

**"Abnormal program termination" immediately on launch.**
You launched `Neutron.exe` directly instead of through the batch file, so the Windows 16-bit
shim is active. Use the launcher.

**"CD REQUIRED", or the game asks for the disc.**
The patch in step 2 is missing or was reverted by a reinstall. Re-apply it and re-check the
hashes.

**The game runs but the 3D still looks like a blurry 640×480.**
`ResolutionScale` is not taking effect. Confirm the log shows it as `[directory]`, not
`[default]`, and that you wrote `display(1)` rather than `app(1)`.

**Game window ends up somewhere strange on a multi-monitor setup.**
Add `CompatFixes = singlemonitor`. Without it the game moves its own window to y=32767. As a
stopgap you can also use Win+P → "PC screen only".

**Crash when restoring after Alt-Tab, or after pressing the Windows key.**
Two layers help here and it is worth having both. In `DDrawCompat.ini`, `AltTabFix =
keepvidmem(1)` (with it off, the game reliably dies on restore). If it still happens
intermittently, install `JimmyHook` and set `SuppressFocusLoss = 1` — that stops the engine
from ever hearing about the focus change, which is the only fix that removed it entirely here.

**The game exits a few seconds after launch, right after the loading screen.**
If you are using `JimmyHook`, this is what a broken widescreen pairing looks like: `Widescreen
= 1` without the matching `SupportedResolutions` line leaves the engine with no renderer. Check
`JimmyControls.log` and `DDrawCompat-Neutron.log` — the wrapper log will show the mode list it
offered.

**No `DDrawCompat-Neutron.log` appears at all.**
`ddraw.dll` is not next to `Neutron.exe`, or you copied the 64-bit build. The game is 32-bit.

**The character walks or spins on its own.**
That is the stock mouse control, not a fault. Install `JimmyHook` and set `[mouse] Mode = off`.

**The mouse pointer will not leave the top-left corner of the screen.**
`Mode = off` removes the engine's own per-frame recentre, which is half of it. The rest is
DDrawCompat, which keeps the physical pointer inside the application's coordinate space while
the game has focus — that space is the game's internal resolution, so on a 2560×1440 desktop the
pointer is confined to roughly the top-left 848×480. This one is not fixable from inside the
process (see the known limitation in step 6). Alt-Tab away first and the pointer is released; a
full-screen screenshot with `PrtScn` or `Win+PrtScn` needs no pointer at all.

**Streaming or recording the game shows only the top-left corner.**
Anything that captures by *window* — Discord's game share, OBS's game capture — finds the game's
own window and crops to it. That window is the game's internal resolution (848×480, or 640×480
without widescreen) sitting at the top-left of the screen, while the picture is drawn on a
separate full-screen window belonging to DDrawCompat. Share the **screen/display** rather than
the game window and it captures correctly. Resizing the game's own window to match the screen is
not a workaround — DDrawCompat derives its presentation geometry from it.

**Stuttering or a pegged CPU core.**
Try adding `FpsLimiter = flipend(60)`. Also disable Steam, Discord, and GeForce overlays and
any game-capture software — DDrawCompat explicitly does not support running alongside other
hooks and wrappers, and stacking wrappers (dgVoodoo2, DxWnd) will cause problems.

## Alternatives if this does not work on your hardware

- **dgVoodoo2** translates DirectDraw and Direct3D 7 to modern D3D. Copy `MS\x86\DDraw.dll`
  and `MS\x86\D3DImm.dll` next to the game. Its "Disable D3D TnL device" option is the
  relevant lever for this engine, and emulated VRAM must stay at or below 256 MB or D3D7-era
  titles fail to launch. Download it from Dege's site; its terms do not permit redistributing
  it bundled inside a launcher.
- **A patched `OMT2.dll`** circulates in the community (PCGamingWiki community file 2122)
  which reportedly makes the game work with no wrapper at all. It does not remove the disc
  check.
- **`NeutronSW.exe`**, the software renderer, avoids Direct3D entirely and may be more robust
  on unusual hardware — at a hard 640×480 ceiling.

## Evidence trail

- [docs/re/cd-check.md](../re/cd-check.md) — the disc gate, byte-level.
- [docs/re/display-and-windowing.md](../re/display-and-windowing.md) — why windowed mode is
  not a one-byte patch, and what the wrapper actually does.
- [docs/re/input-controls.md](../re/input-controls.md) — how the game reads the keyboard.
- [docs/formats/installshield5-cab.md](../formats/installshield5-cab.md) — the disc layout.
