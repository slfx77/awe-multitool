// The remapper itself.
//
// Why the message pump and not a window procedure: OMT2's
// OMediaEventManager::spend_time (0x100F0DF0 at the preferred base) calls
// GetMessageA through its IAT, then immediately invokes a virtual
// filter_event(&msg) via `call [edx+0x10]`, and *skips* TranslateMessage /
// DispatchMessageA entirely when that filter returns true. The game's filter is
// what writes the 256-byte keystate array at 0x00509838, indexed by raw
// MSG.wParam. A WndProc subclass never sees the key at all.
//
// So the only place to intervene is between GetMessageA returning and
// filter_event reading: patch OMT2's IAT slots for GetMessageA / PeekMessageA
// and rewrite MSG.wParam in flight. TranslateMessage is hooked too, purely to
// put the original wParam back before any WM_CHAR is synthesised.
#pragma once

#include <windows.h>
#include "config.h"

// Patch the IAT slots. Safe to call more than once; later calls are no-ops once
// installation has succeeded. Returns true if the message-pump hooks are live.
bool JhInstallHooks(const JhConfig& cfg);

// Start watching for ddraw.dll so the wrapper's presentation window can be
// caught the moment it is created. Must be called at startup: by the time the
// game pumps its first message the window already exists, and the wrapper hides
// it from every window-enumeration API from inside the process.
void JhStartDdrawWatch(const JhConfig& cfg);

// True once JhInstallHooks has succeeded.
bool JhHooksInstalled();
