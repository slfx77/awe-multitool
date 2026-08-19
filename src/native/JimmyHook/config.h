// controls.ini parsing.
//
// The output is one flat table: physical virtual-key code -> the virtual-key
// code the 2001 engine expects. Anything not mentioned maps to itself, so an
// absent or empty controls.ini is exactly the stock game.
#pragma once

#include <windows.h>

struct JhConfig {
    bool present;            // controls.ini was found and opened
    bool identity;           // every entry maps to itself -> hook is a no-op
    int  logLevel;           // JH_LOG_*
    BYTE map[256];           // map[physicalVk] = engineVk
    int  remapCount;         // number of non-identity entries
    bool suppressFocusLoss;  // hide WM_ACTIVATEAPP from the game (see input_hook.cpp)
    bool widescreen;         // ask DirectDraw for a 16:9 mode (see video_patch.cpp)
    int  widescreenWidth;    // the width to ask for; height stays 480
    bool widescreenHud;      // keep HUD sprites square in the wider mode
};

// Fill `cfg` with the identity mapping (stock behaviour).
void JhConfigDefaults(JhConfig& cfg);

// Parse `iniPath` on top of the defaults. Returns false if the file could not
// be opened, in which case `cfg` is left as the identity mapping.
bool JhConfigLoad(JhConfig& cfg, const char* iniPath);

// Human-readable name for a virtual-key code, e.g. "W", "UP", "SHIFT".
// Returns a pointer into a small rotating pool of static buffers, so up to four
// calls in one expression each keep their own result. Not thread safe: logging
// only.
const char* JhVkName(BYTE vk);
