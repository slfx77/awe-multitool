// Widescreen.
//
// The engine bakes no aspect ratio anywhere. SetDisplayMode (Neutron.exe
// 0x00476950) walks the DirectDraw mode list looking for an exact
// width/height/depth match against three 16-bit globals in .data; the window
// sizes itself from the chosen mode, the main viewport is window-relative
// (InitViewPort at 0x00476490 sets RightRelative/BottomRelative), and the
// projection aspect is a runtime fdiv of viewport height by width inside
// OMediaLayer::prepare_projection_matrix (OMT2.dll 0x1004D520). The field of
// view stored at layer+0x78 is the *vertical* one (0xAAA = 60 degrees) and only
// m[0][0] is scaled by the aspect, so widening the mode is true Hor+: vertical
// stays 60 degrees and horizontal opens from ~75 to ~92 degrees.
//
// So the whole change is: write a wider number into one global before the game
// reads it. The catch is that the match is exact and unguarded - if the mode is
// not enumerated, the loop falls through to 0x00476BCB, which skips both
// set_mode and select_renderer and leaves the game with no renderer at all.
// The DDrawCompat SupportedResolutions entry is therefore not optional, and
// this patch refuses to run unless everything it expects is exactly in place.

#include "video_patch.h"
#include "log.h"

#include <windows.h>

// Neutron.exe has no relocation directory and no ASLR, so it is always mapped
// at its preferred base. Confirmed at runtime before anything is written.
static const UINT_PTR EXE_BASE = 0x00400000;

static const UINT_PTR DEPTH_VA = 0x004F655C;   // WORD, ships as 16
static const UINT_PTR HEIGHT_VA = 0x004F655E;  // WORD, ships as 480
static const UINT_PTR WIDTH_VA = 0x004F6560;   // WORD, ships as 640

// FUN_00477F60 scales sprite width by scale_x and height by scale_y, which are
// width/640 and height/480. Widening the mode alone therefore stretches every
// HUD sprite horizontally. Pointing the width multiply at scale_y instead makes
// sprites keep their designed proportions; their positions still use scale_x,
// so anchoring is unaffected.
static const UINT_PTR HUD_INSN_VA = 0x00477F9C;     // fmul dword ptr [scale_x]
static const UINT_PTR HUD_OPERAND_VA = 0x00477F9E;  // the [0x00509A08] operand
static const BYTE HUD_EXPECTED[6] = { 0xD8, 0x0D, 0x08, 0x9A, 0x50, 0x00 };
static const DWORD SCALE_X_VA = 0x00509A08;
static const DWORD SCALE_Y_VA = 0x00509A0C;

static bool MainModuleIsNeutron()
{
    HMODULE exe = GetModuleHandleA(NULL);
    if ((UINT_PTR)exe != EXE_BASE) {
        JH_INFO("video: main module is at 0x%08X, not 0x%08X - widescreen skipped",
                (unsigned)(UINT_PTR)exe, (unsigned)EXE_BASE);
        return false;
    }
    return true;
}

static bool WritableAt(UINT_PTR va, SIZE_T len)
{
    MEMORY_BASIC_INFORMATION mbi;
    if (VirtualQuery((LPCVOID)va, &mbi, sizeof(mbi)) != sizeof(mbi)) {
        return false;
    }
    const DWORD writable = PAGE_READWRITE | PAGE_WRITECOPY |
                           PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;
    if (mbi.State != MEM_COMMIT || (mbi.Protect & writable) == 0) {
        return false;
    }
    return (UINT_PTR)mbi.BaseAddress + mbi.RegionSize >= va + len;
}

// Repoint the sprite-width multiply from scale_x to scale_y. .text is
// read-only, so this one needs VirtualProtect.
static void PatchHudAspect()
{
    const BYTE* insn = (const BYTE*)HUD_INSN_VA;
    for (int i = 0; i < 6; ++i) {
        if (insn[i] != HUD_EXPECTED[i]) {
            JH_INFO("video: HUD aspect fix skipped - unexpected bytes at 0x%08X "
                    "(found %02X, expected %02X at +%d)",
                    (unsigned)HUD_INSN_VA, insn[i], HUD_EXPECTED[i], i);
            return;
        }
    }

    DWORD old = 0;
    if (!VirtualProtect((LPVOID)HUD_OPERAND_VA, sizeof(DWORD), PAGE_EXECUTE_READWRITE, &old)) {
        JH_INFO("video: HUD aspect fix skipped - VirtualProtect failed (%lu)", GetLastError());
        return;
    }
    *(DWORD*)HUD_OPERAND_VA = SCALE_Y_VA;
    DWORD ignored = 0;
    VirtualProtect((LPVOID)HUD_OPERAND_VA, sizeof(DWORD), old, &ignored);
    FlushInstructionCache(GetCurrentProcess(), (LPCVOID)HUD_OPERAND_VA, sizeof(DWORD));

    JH_INFO("video: HUD aspect fix applied (sprite width now scales by scale_y at 0x%08X)",
            (unsigned)SCALE_Y_VA);
    JH_INFO("video: full-screen 2D (menus, loading screens) now renders 4:3 centred "
            "rather than stretched");
}

void JhApplyVideoPatch(const JhConfig& cfg)
{
    if (!cfg.widescreen) {
        return;
    }
    if (!MainModuleIsNeutron()) {
        return;
    }
    if (!WritableAt(DEPTH_VA, 6)) {
        JH_INFO("video: 0x%08X is not committed-writable - widescreen skipped",
                (unsigned)DEPTH_VA);
        return;
    }

    WORD* depth = (WORD*)DEPTH_VA;
    WORD* height = (WORD*)HEIGHT_VA;
    WORD* width = (WORD*)WIDTH_VA;

    // Only ever touch the stock values. If anything already changed them, this
    // is not the build the addresses were derived from.
    if (*width != 640 || *height != 480 || *depth != 16) {
        JH_INFO("video: unexpected startup mode %ux%ux%u (expected 640x480x16) - "
                "widescreen skipped", *width, *height, *depth);
        return;
    }

    const WORD want = (WORD)cfg.widescreenWidth;
    if (want < 640 || want > 1920 || (want % 8) != 0) {
        JH_INFO("video: Width=%u rejected (needs 640-1920 and a multiple of 8) - "
                "widescreen skipped", (unsigned)want);
        return;
    }

    *width = want;
    JH_INFO("video: widescreen on - startup mode is now %ux%ux%u (aspect %.4f, Hor+)",
            *width, *height, *depth, (double)*width / (double)*height);
    JH_INFO("video: DDrawCompat MUST enumerate %ux%u (SupportedResolutions) or the "
            "game gets no renderer at all", *width, *height);

    if (cfg.widescreenHud) {
        PatchHudAspect();
    }
}
