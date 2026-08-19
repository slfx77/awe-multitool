# DDrawCompat

The DirectDraw/Direct3D7 wrapper this project ships next to the game to get it running on a modern
desktop. It is what makes the 2001 build present in a borderless window at desktop resolution
instead of taking an exclusive 640x480 16-bit display mode.

| | |
|---|---|
| Version in use | **v0.7.1** |
| Upstream | <https://github.com/narzoul/DDrawCompat> |
| Release | <https://github.com/narzoul/DDrawCompat/releases/tag/v0.7.1> |
| Licence | **0BSD** (BSD Zero Clause License) |
| Installed as | `ddraw.dll` beside `Neutron.exe`, with `DDrawCompat.ini` |

## Licence

0BSD, verified against the upstream repository's `LICENSE.txt`. It is a public-domain-equivalent
permissive licence: use, modify and redistribute for any purpose, with **no attribution requirement
and no notice-retention requirement**. Nothing in it constrains how this repository ships or
documents the wrapper. Recording it here anyway is the point of this file — a vendored binary with
no provenance note is the thing that goes wrong later.

## The binary is deliberately not committed

`.gitignore` excludes every `.dll`, `.exe` and `.zip` under `tools/`, so `ddraw.dll` cannot be added
here by accident. It is redistributable under 0BSD; it is left out because a wrapper DLL tracked in
a source repository is a supply-chain surface, and because the checked-in copy would drift from
upstream silently. Download it from the release link above.

The working copy lives in the game directory alongside a tuned `DDrawCompat.ini`. Both are covered
by the `Sample/` ignore rule, and neither is this project's to redistribute in place.

## Configuration

The settings that matter, and why, are in
[`docs/re/display-and-windowing.md`](../../../docs/re/display-and-windowing.md). The short version is
that `FullscreenMode = borderless` fixes the mode-change problem, `ResolutionScale = display(1)`
genuinely raises the internal render resolution rather than upscaling, and
`CompatFixes = singlemonitor` stops the game parking its own window off-screen on a multi-monitor
desktop.

Upstream option reference: <https://github.com/narzoul/DDrawCompat/wiki/Configuration>
