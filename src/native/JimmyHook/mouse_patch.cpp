// The mouse.
//
// The 2001 build steers the player with the mouse as well as the keyboard, and
// on a modern machine that is not a feature - it is why the character wanders
// and spins on its own the moment anything nudges the mouse.
//
// Neutron.exe 0x0046A460 is get_mouse_delta(short* dx, short* dy). It reads the
// cursor, subtracts the viewport centre, stores the two deltas, and recentres:
//
//   0046a46d  call 0x476d70        ; cursor position -> two locals
//   0046a472  call 0x476dd0        ; viewport centre X = (right-left)/2
//   0046a477  mov  edx, [esp+8]
//   0046a47b  sub  eax, edx        ; dx = centreX - cursorX          <-- patched
//   0046a481  mov  word [edx], ax  ; *dx
//   0046a484  call 0x476df0        ; viewport centre Y
//   0046a489  mov  ecx, [esp+0xc]
//   0046a48d  sub  eax, ecx        ; dy = centreY - cursorY          <-- patched
//   0046a493  mov  word [ecx], ax  ; *dy
//   0046a496  call 0x476db0        ; recentre the cursor
//
// Ten call sites read it. The three that matter are the per-frame player
// controllers at 0x0041A6DC, 0x0043991D and 0x0043A13C. All three have the same
// shape; 0x0043991D is representative:
//
//   0043992e  fild  dword [esp+0x18]   ; (float)dx
//   00439932  fcom  dword [0x48d914]   ; against 0.0f
//   0043993d  je    0x439a4b           ; dx != 0 -> MOUSE turns, arrows ignored
//   00439943  cmp   byte [0x50985d]    ; dx == 0 -> keystate[VK_LEFT]
//   00439966  cmp   byte [0x50985f]    ;            keystate[VK_RIGHT]
//   ...
//   00439a4b  fmul  dword [esp+0x90]   ; the mouse branch: yaw += dx * dt
//
// so any horizontal mouse movement *replaces* the arrow keys for that frame -
// it is an if/else, not an addition. Immediately afterwards the same routine
// divides dy by the frame time and compares it against 40.0f (0x0049FAD4) as a
// second "walk forward" trigger, ORed with keystate[VK_UP]. At 60 fps that
// threshold works out at well under one pixel of movement per frame.
//
// Zeroing the two deltas at the source switches all ten call sites off at once,
// with no need to touch three near-identical controller routines, and leaves
// the trailing recentre call intact so the cursor still stays parked in the
// middle of the window.
//
// Steer mode zeroes only dy: the mouse still turns the player, and since the
// camera is a follow-cam that tracks the player's facing, turning the player is
// as close to mouse-look as this engine gets. There is no separate camera yaw
// to drive - the mouse branch above writes the player's own turn accumulator,
// the same one the arrow keys write.

#include "mouse_patch.h"
#include "log.h"

#include <windows.h>

// Neutron.exe has no relocation directory and no ASLR, so it is always mapped
// at its preferred base. Confirmed at runtime before anything is written.
static const UINT_PTR EXE_BASE = 0x00400000;

struct Patch {
    UINT_PTR    va;
    int         len;           // bytes compared, and bytes written
    BYTE        expected[6];   // what must already be there
    BYTE        replacement[6];
    const char* what;
};

// Each entry checks six bytes and writes `len`. Six is enough to be sure which
// build is mapped: NeutronSW.exe holds `01 C3 66 A1 40 99` and
// `FF C8 00 00 83 C4` at these same addresses, so it fails the comparison and is
// left alone rather than corrupted.
enum { PATCH_X = 0, PATCH_Y, PATCH_RECENTRE };

static const Patch kPatches[] = {
    // `sub eax, edx` -> `xor eax, eax`. Same length, so nothing downstream
    // shifts; the `mov word [reg], ax` that follows then stores zero.
    { 0x0046A47B, 2,
      { 0x2B, 0xC2, 0x8B, 0x54, 0x24, 0x14 },
      { 0x31, 0xC0 },
      "horizontal delta (turning)" },

    { 0x0046A48D, 2,
      { 0x2B, 0xC1, 0x8B, 0x4C, 0x24, 0x18 },
      { 0x31, 0xC0 },
      "vertical delta (walking forward)" },

    // The tail call that warps the cursor back to the middle of the viewport,
    // every frame. Harmless while the mouse still drives something - it is what
    // stops the delta running away - but with both deltas zeroed it does
    // nothing except pin the pointer inside the game's 848x480 rectangle in the
    // corner of the screen, so it cannot reach anything else on the desktop.
    { 0x0046A496, 5,
      { 0xE8, 0x15, 0xC9, 0x00, 0x00, 0x83 },
      { 0x90, 0x90, 0x90, 0x90, 0x90 },
      "per-frame cursor recentre" },
};

static bool Apply(const Patch& p)
{
    const BYTE* insn = (const BYTE*)p.va;
    for (int i = 0; i < 6; ++i) {
        if (insn[i] != p.expected[i]) {
            JH_INFO("mouse: %s NOT patched - unexpected bytes at 0x%08X "
                    "(found %02X, expected %02X at +%d)",
                    p.what, (unsigned)p.va, insn[i], p.expected[i], i);
            return false;
        }
    }

    DWORD old = 0;
    if (!VirtualProtect((LPVOID)p.va, p.len, PAGE_EXECUTE_READWRITE, &old)) {
        JH_INFO("mouse: %s NOT patched - VirtualProtect failed (%lu)",
                p.what, GetLastError());
        return false;
    }
    memcpy((void*)p.va, p.replacement, p.len);
    DWORD ignored = 0;
    VirtualProtect((LPVOID)p.va, p.len, old, &ignored);
    FlushInstructionCache(GetCurrentProcess(), (LPCVOID)p.va, p.len);

    JH_INFO("mouse: %s disabled at 0x%08X", p.what, (unsigned)p.va);
    return true;
}

void JhApplyMousePatch(const JhConfig& cfg)
{
    // Look mode is camera_hook.cpp's job. It detours the same function, and the
    // byte patches below would zero the very deltas it needs.
    if (cfg.mouseMode == JH_MOUSE_STOCK || cfg.mouseMode == JH_MOUSE_LOOK) {
        return;
    }

    HMODULE exe = GetModuleHandleA(NULL);
    if ((UINT_PTR)exe != EXE_BASE) {
        JH_INFO("mouse: main module is at 0x%08X, not 0x%08X - mouse left stock",
                (unsigned)(UINT_PTR)exe, (unsigned)EXE_BASE);
        return;
    }

    // The vertical axis goes in both non-stock modes. The horizontal one, and
    // with it the recentre that keeps the horizontal delta bounded, only goes
    // when the mouse is switched off entirely - in steer mode the recentre is
    // load-bearing.
    bool ok = Apply(kPatches[PATCH_Y]);
    if (cfg.mouseMode == JH_MOUSE_OFF) {
        ok = Apply(kPatches[PATCH_X]) && ok;
        ok = Apply(kPatches[PATCH_RECENTRE]) && ok;
    }

    if (!ok) {
        JH_INFO("mouse: this is not the build these offsets came from - "
                "the game keeps its 2001 mouse behaviour");
        return;
    }

    if (cfg.mouseMode == JH_MOUSE_OFF) {
        JH_INFO("mouse: Mode=off - the mouse drives nothing and the pointer is free "
                "to leave the window");
    } else {
        JH_INFO("mouse: Mode=steer - the mouse turns the player (the camera follows); "
                "it no longer walks you forward");
    }
}
