// controls.ini parsing.
//
// The output is one flat table: physical virtual-key code -> the virtual-key
// code the 2001 engine expects. Anything not mentioned maps to itself, so an
// absent or empty controls.ini is exactly the stock game.
#pragma once

#include <windows.h>

// Target for a key that should do nothing at all. 0x07 is unassigned in the
// virtual-key space and, more to the point, Neutron.exe never reads
// keystate[0x07] - every index the game does read was enumerated from the
// binary. Sending a key here is how an unbind is expressed: the engine still
// records the press, in a slot nothing looks at.
#define JH_VK_UNBOUND 0x07

// What the mouse is allowed to drive. See mouse_patch.cpp for why the stock
// behaviour is a problem on a modern machine.
enum JhMouseMode {
    JH_MOUSE_STOCK = 0,  // 2001 behaviour: mouse steers AND walks
    JH_MOUSE_STEER,      // horizontal only - the mouse turns you, the camera follows
    JH_MOUSE_OFF,        // the mouse drives nothing; keyboard only
};

struct JhConfig {
    bool present;            // controls.ini was found and opened
    bool identity;           // every entry maps to itself -> hook is a no-op
    int  logLevel;           // JH_LOG_*
    BYTE map[256];           // map[physicalVk] = engineVk
    int  remapCount;         // number of non-identity entries
    int  unbindCount;        // how many of those are unbinds (-> JH_VK_UNBOUND)
    bool suppressFocusLoss;  // hide WM_ACTIVATEAPP from the game (see input_hook.cpp)
    bool altTabFriendly;     // yield the always-on-top band while unfocused (see input_hook.cpp)
    int  mouseMode;          // JhMouseMode (see mouse_patch.cpp)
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
