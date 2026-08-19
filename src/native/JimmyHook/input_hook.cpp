#include "input_hook.h"
#include "iat.h"
#include "log.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef BOOL(WINAPI* PFN_GetMessageA)(LPMSG, HWND, UINT, UINT);
typedef BOOL(WINAPI* PFN_PeekMessageA)(LPMSG, HWND, UINT, UINT, UINT);
typedef BOOL(WINAPI* PFN_TranslateMessage)(const MSG*);

static PFN_GetMessageA      s_realGetMessage = NULL;
static PFN_PeekMessageA     s_realPeekMessage = NULL;
static PFN_TranslateMessage s_realTranslateMessage = NULL;

static bool s_installed = false;
static BYTE s_map[256];
static bool s_seenPhysical[256];
static bool s_suppressFocusLoss = false;

static volatile LONG s_keyMsgCount = 0;
static volatile LONG s_rewriteCount = 0;

// ---------------------------------------------------------------------------
// Keystate probe (debug only)
//
// The game's own event filter writes a 256-byte virtual-key array at
// 0x00509838 in Neutron.exe / NeutronSW.exe (the data addresses are identical
// in both executables; only the code addresses differ). Sampling it from the
// hook is the difference between "we rewrote a wParam" and "the game acted on
// the rewritten wParam".
// ---------------------------------------------------------------------------

static const DWORD KEYSTATE_VA = 0x00509838;
static BYTE* s_keystate = NULL;

// The two mouse-button action flags that bracket the keystate array. Clearing
// them alongside it on focus loss keeps Fire/Jump from latching on.
// Every one of these is written by the game as a single byte 0/1
// (`mov byte ptr [0x509834], 1` at 0x0046A3A0 and friends), so a byte-wise
// clear is exactly what the engine itself does.
static const DWORD FIRE_FLAG_VA = 0x00509834;
static const DWORD JUMP_FLAG_VA = 0x0050993A;

// One contiguous span: fire flag, the 256 key bytes, then the jump flag.
static const DWORD INPUT_SPAN_BEGIN = FIRE_FLAG_VA;
static const DWORD INPUT_SPAN_END = JUMP_FLAG_VA + 1;

static BYTE* s_fireFlag = NULL;
static BYTE* s_jumpFlag = NULL;

static const BYTE kProbeKeys[] = {
    VK_UP, VK_DOWN, VK_LEFT, VK_RIGHT, VK_SHIFT, VK_RETURN,
    VK_CONTROL, VK_TAB, VK_SPACE, VK_ESCAPE, VK_INSERT,
};
static BYTE s_probeLast[_countof(kProbeKeys)];

// Confirm 0x00509838 really is inside the main module's committed, writable
// image before dereferencing it. If anything disagrees, the probe stays off;
// it is diagnostics only and must never be able to fault the game.
static void ValidateKeystate()
{
    HMODULE exe = GetModuleHandleA(NULL);
    if (!exe) {
        return;
    }

    char path[MAX_PATH] = { 0 };
    GetModuleFileNameA(exe, path, MAX_PATH);
    const char* leaf = strrchr(path, '\\');
    leaf = leaf ? leaf + 1 : path;

    BYTE* base = (BYTE*)exe;
    PIMAGE_DOS_HEADER dos = (PIMAGE_DOS_HEADER)base;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) {
        return;
    }
    PIMAGE_NT_HEADERS nt = (PIMAGE_NT_HEADERS)(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) {
        return;
    }

    JH_INFO("probe: main module %s base=0x%08X sizeOfImage=0x%08X",
            leaf, (unsigned)(UINT_PTR)base, (unsigned)nt->OptionalHeader.SizeOfImage);

    if ((UINT_PTR)base != 0x00400000) {
        JH_INFO("probe: main module is not at 0x00400000 - keystate probe disabled "
                "(remapping is unaffected)");
        return;
    }
    if (INPUT_SPAN_END > 0x00400000 + nt->OptionalHeader.SizeOfImage) {
        JH_INFO("probe: 0x%08X is outside the image - probe disabled", KEYSTATE_VA);
        return;
    }

    // Validate the whole span in one go, and require the region to cover it
    // end to end - these bytes get written, not just read.
    MEMORY_BASIC_INFORMATION mbi;
    if (VirtualQuery((LPCVOID)(UINT_PTR)INPUT_SPAN_BEGIN, &mbi, sizeof(mbi)) != sizeof(mbi)) {
        return;
    }
    const DWORD writable = PAGE_READWRITE | PAGE_WRITECOPY |
                           PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;
    if (mbi.State != MEM_COMMIT || (mbi.Protect & writable) == 0) {
        JH_INFO("probe: 0x%08X not committed-writable (state=0x%X prot=0x%X) - probe disabled",
                INPUT_SPAN_BEGIN, (unsigned)mbi.State, (unsigned)mbi.Protect);
        return;
    }
    UINT_PTR regionEnd = (UINT_PTR)mbi.BaseAddress + mbi.RegionSize;
    if (regionEnd < INPUT_SPAN_END) {
        JH_INFO("probe: region ends at 0x%08X, before the input span end 0x%08X - probe disabled",
                (unsigned)regionEnd, INPUT_SPAN_END);
        return;
    }

    s_keystate = (BYTE*)(UINT_PTR)KEYSTATE_VA;
    s_fireFlag = (BYTE*)(UINT_PTR)FIRE_FLAG_VA;
    s_jumpFlag = (BYTE*)(UINT_PTR)JUMP_FLAG_VA;
    memset(s_probeLast, 0xFF, sizeof(s_probeLast));
    JH_INFO("probe: input state 0x%08X-0x%08X validated (committed RW inside %s)",
            INPUT_SPAN_BEGIN, INPUT_SPAN_END - 1, leaf);
}

// Log the engine keystate only when it changes, so a held key produces one line
// on press and one on release instead of one per repeat.
static void ProbeKeystate(const char* when)
{
    if (!s_keystate || g_jhLogLevel < JH_LOG_DEBUG) {
        return;
    }
    bool changed = false;
    for (size_t i = 0; i < _countof(kProbeKeys); ++i) {
        BYTE v = s_keystate[kProbeKeys[i]];
        if (v != s_probeLast[i]) {
            changed = true;
        }
        s_probeLast[i] = v;
    }
    if (!changed) {
        return;
    }

    char buf[256];
    int n = 0;
    for (size_t i = 0; i < _countof(kProbeKeys) && n < (int)sizeof(buf) - 24; ++i) {
        if (s_probeLast[i]) {
            n += _snprintf_s(buf + n, sizeof(buf) - n, _TRUNCATE, "%s ", JhVkName(kProbeKeys[i]));
        }
    }
    if (n == 0) {
        strncpy_s(buf, sizeof(buf), "(none)", _TRUNCATE);
    }
    JH_DEBUG("keystate after %s: %s", when, buf);
}

// ---------------------------------------------------------------------------
// Focus loss
//
// Alt-Tab, the Windows key and anything else that takes the foreground away
// makes Windows send WM_ACTIVATEAPP. Neutron's own low-level event filter
// dispatches that message at 0x0046A04B, right next to the WM_KEYDOWN/WM_KEYUP
// branches: deactivating calls a virtual through [0x509948]+0x110 and latches a
// byte at 0x0050993B, and reactivating re-runs the display-mode setter at
// 0x00476950 from the stored mode words at 0x004F655C. That surface rebuild is
// what intermittently kills the process on the way back in - it dies on restore,
// not on the way out. DDrawCompat's AltTabFix reduces it but cannot eliminate
// it, because the game is still driving the transition itself.
//
// Turning the message into WM_NULL before the pump ever returns it means the
// game never learns it lost focus, so it never releases anything to restore.
// The cost is that it keeps running in the background instead of pausing, and
// that any key held at the moment of the switch would stay latched in the
// engine's keystate array (its WM_KEYUP goes to whoever took focus) - so we
// clear that array here, which is exactly the "all keys released" state the
// game would otherwise have written itself.
// ---------------------------------------------------------------------------

static volatile LONG s_focusMsgCount = 0;
static bool s_sawFirstActivation = false;

static void ReleaseHeldInput()
{
    if (!s_keystate) {
        return;
    }
    memset(s_keystate, 0, 256);
    if (s_fireFlag) {
        *s_fireFlag = 0;
    }
    if (s_jumpFlag) {
        *s_jumpFlag = 0;
    }
    memset(s_probeLast, 0, sizeof(s_probeLast));
}

// Returns true if this activation transition should be hidden from the game.
static bool ShouldSwallowActivation(bool activating)
{
    // The game needs the activation it gets while coming up: swallowing that one
    // leaves it believing it never became the foreground app, and it shuts
    // itself down mid-startup (measured - it exits cleanly just after creating
    // the D3D device). Only transitions after that are real alt-tabs, and those
    // are the ones worth hiding.
    if (activating && !s_sawFirstActivation) {
        s_sawFirstActivation = true;
        JH_INFO("focus: passing through the initial WM_ACTIVATEAPP - startup needs it");
        return false;
    }

    LONG n = InterlockedIncrement(&s_focusMsgCount);
    if (n <= 8 || (n % 50) == 0) {
        JH_INFO("focus: swallowed WM_ACTIVATEAPP(%s) #%ld - game keeps its surfaces",
                activating ? "activating" : "deactivating", n);
    }

    if (!activating) {
        ReleaseHeldInput();
    }
    return true;
}

// ---------------------------------------------------------------------------
// Window subclass
//
// WM_ACTIVATEAPP is *sent*, not posted: Windows delivers it straight to the
// window procedure and it never lands in the message queue. Hooking
// GetMessage/PeekMessage therefore cannot see it - measured, the pump hook
// logged no activation messages at all while the game still died on restore.
// Keys are the opposite case (the engine reads them out of the pump before
// anything is dispatched), which is why this file hooks both places for
// different reasons.
// ---------------------------------------------------------------------------

static WNDPROC s_realWndProc = NULL;
static HWND    s_gameWnd = NULL;

static LRESULT CALLBACK JhWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    if (s_suppressFocusLoss && msg == WM_ACTIVATEAPP) {
        if (ShouldSwallowActivation(wParam != 0)) {
            return 0;
        }
    }
    return CallWindowProcA(s_realWndProc, hwnd, msg, wParam, lParam);
}

// Called from the pump hooks: by the time the game is pumping messages its
// window exists, so this needs no extra thread and no CreateWindow hook.
static void EnsureSubclass()
{
    if (s_gameWnd || !s_suppressFocusLoss) {
        return;
    }

    // Match on the class, not the title, and confirm the window is ours: the
    // process also owns DDrawCompat's presentation/input windows and a "D3DX
    // Dummy", and another copy of the game may be running.
    HWND h = FindWindowA("OMT SingleWindow", NULL);
    if (!h) {
        return;
    }
    DWORD pid = 0;
    GetWindowThreadProcessId(h, &pid);
    if (pid != GetCurrentProcessId()) {
        return;
    }

    WNDPROC prev = (WNDPROC)(LONG_PTR)SetWindowLongA(h, GWLP_WNDPROC, (LONG)(LONG_PTR)&JhWndProc);
    if (!prev) {
        JH_INFO("focus: SetWindowLong(GWLP_WNDPROC) failed (%lu) - suppression inactive",
                GetLastError());
        s_suppressFocusLoss = false;
        return;
    }
    s_realWndProc = prev;
    s_gameWnd = h;
    JH_INFO("focus: subclassed 'OMT SingleWindow' hwnd=0x%08X (previous proc 0x%08X)",
            (unsigned)(UINT_PTR)h, (unsigned)(UINT_PTR)prev);
}

// ---------------------------------------------------------------------------
// Rewrite
// ---------------------------------------------------------------------------

// The one message we most recently rewrote, so TranslateMessage can undo it.
// The pump is single threaded and reuses one stack MSG, so a single slot is
// enough; the pointer/message/lParam triple guards against a mismatch anyway.
struct Pending {
    const MSG* msg;
    UINT       message;
    LPARAM     lParam;
    WPARAM     written;
    WPARAM     original;
    bool       valid;
};
static Pending s_pending = { 0 };

static void FilterMessage(LPMSG m, const char* src)
{
    if (!m) {
        return;
    }
    const UINT msg = m->message;

    // Census: log the first time each distinct message id comes out of the
    // pump. WM_ACTIVATEAPP is normally *sent* straight to the window procedure
    // rather than posted, so this is the check for whether it can ever be
    // intercepted here at all. Bounded to ids below 0x400, one line each.
    if (g_jhLogLevel >= JH_LOG_DEBUG && msg < 0x400) {
        static bool seenMsg[0x400] = { false };
        if (!seenMsg[msg]) {
            seenMsg[msg] = true;
            JH_DEBUG("census: message 0x%04X first seen via %s%s", msg, src,
                     msg == WM_ACTIVATEAPP ? "   <-- WM_ACTIVATEAPP IS posted" : "");
        }
    }
    if (msg != WM_KEYDOWN && msg != WM_KEYUP && msg != WM_SYSKEYDOWN && msg != WM_SYSKEYUP) {
        return;
    }

    const WPARAM w = m->wParam;
    if (w > 0xFF) {
        return;
    }

    LONG total = InterlockedIncrement(&s_keyMsgCount);
    if (total == 1) {
        JH_INFO("hook: first key message observed via %s (wParam=0x%02X %s) - the pump hook is live",
                src, (unsigned)w, JhVkName((BYTE)w));
    }

    const BYTE to = s_map[w];
    if (!s_seenPhysical[w]) {
        s_seenPhysical[w] = true;
        if (to == (BYTE)w) {
            JH_INFO("hook: physical key %s (0x%02X) seen - passes through unchanged",
                    JhVkName((BYTE)w), (unsigned)w);
        } else {
            JH_INFO("hook: physical key %s (0x%02X) seen - rewriting to %s (0x%02X)",
                    JhVkName((BYTE)w), (unsigned)w, JhVkName(to), (unsigned)to);
        }
    }

    if (to == (BYTE)w) {
        return;
    }

    m->wParam = to;
    s_pending.msg = m;
    s_pending.message = msg;
    s_pending.lParam = m->lParam;
    s_pending.written = to;
    s_pending.original = w;
    s_pending.valid = true;

    LONG n = InterlockedIncrement(&s_rewriteCount);
    if (n <= 400 || (n % 200) == 0) {
        static const char* kNames[] = { "KEYDOWN", "KEYUP", "?", "?", "SYSKEYDOWN", "SYSKEYUP" };
        const char* mn = (msg >= WM_KEYDOWN && msg <= WM_SYSKEYUP) ? kNames[msg - WM_KEYDOWN] : "?";
        JH_DEBUG("rewrite #%ld %s via %s: %s (0x%02X) -> %s (0x%02X)",
                 n, mn, src, JhVkName((BYTE)w), (unsigned)w, JhVkName(to), (unsigned)to);
    }
}

// ---------------------------------------------------------------------------
// Hooks
// ---------------------------------------------------------------------------

static BOOL WINAPI Hook_GetMessageA(LPMSG lpMsg, HWND hWnd, UINT wMsgFilterMin, UINT wMsgFilterMax)
{
    EnsureSubclass();
    ProbeKeystate("previous message");
    BOOL r = s_realGetMessage(lpMsg, hWnd, wMsgFilterMin, wMsgFilterMax);
    if (r != 0 && r != -1) {
        FilterMessage(lpMsg, "GetMessageA");
    }
    return r;
}

static BOOL WINAPI Hook_PeekMessageA(LPMSG lpMsg, HWND hWnd, UINT wMsgFilterMin,
                                     UINT wMsgFilterMax, UINT wRemoveMsg)
{
    EnsureSubclass();
    BOOL r = s_realPeekMessage(lpMsg, hWnd, wMsgFilterMin, wMsgFilterMax, wRemoveMsg);
    if (r) {
        // The pump's first PeekMessageA is PM_NOREMOVE and only tests "is there
        // anything?"; GetMessageA fetches the real copy right afterwards.
        // Rewriting the peeked copy is harmless either way, but only a
        // PM_REMOVE peek can be the copy that reaches filter_event.
        if ((wRemoveMsg & PM_REMOVE) != 0) {
            FilterMessage(lpMsg, "PeekMessageA");
        }
    }
    return r;
}

static BOOL WINAPI Hook_TranslateMessage(const MSG* lpMsg)
{
    // Put the physical key back before a WM_CHAR can be synthesised from it, so
    // text entry still types the key the player actually pressed.
    if (s_pending.valid && lpMsg == s_pending.msg &&
        lpMsg->message == s_pending.message &&
        lpMsg->lParam == s_pending.lParam &&
        lpMsg->wParam == s_pending.written) {
        ((MSG*)lpMsg)->wParam = s_pending.original;
        s_pending.valid = false;
        JH_DEBUG("translate: restored wParam 0x%02X for WM_CHAR synthesis",
                 (unsigned)s_pending.original);
    }
    return s_realTranslateMessage(lpMsg);
}

// ---------------------------------------------------------------------------
// Install
// ---------------------------------------------------------------------------

bool JhHooksInstalled()
{
    return s_installed;
}

// DllMain, the proxy exports and the retry thread can all race to install.
// Whoever loses simply reports the current state instead of double-patching.
static volatile LONG s_installing = 0;

bool JhInstallHooks(const JhConfig& cfg)
{
    if (s_installed) {
        return true;
    }
    if (InterlockedCompareExchange(&s_installing, 1, 0) != 0) {
        return s_installed;
    }
    struct Release {
        ~Release() { InterlockedExchange(&s_installing, 0); }
    } release;

    HMODULE omt = GetModuleHandleA("OMT2.dll");
    if (!omt) {
        JH_DEBUG("install: OMT2.dll not loaded yet, deferring");
        return false;
    }
    JH_INFO("install: OMT2.dll at 0x%08X (preferred base 0x10000000)", (unsigned)(UINT_PTR)omt);

    memcpy(s_map, cfg.map, sizeof(s_map));
    memset(s_seenPhysical, 0, sizeof(s_seenPhysical));
    s_suppressFocusLoss = cfg.suppressFocusLoss;

    // Resolve the engine's input bytes *before* the hooks go live, so the very
    // first message already has somewhere to release held keys to.
    ValidateKeystate();

    void* oldGet = JhIatHook(omt, "USER32.dll", "GetMessageA", (void*)&Hook_GetMessageA);
    void* oldPeek = JhIatHook(omt, "USER32.dll", "PeekMessageA", (void*)&Hook_PeekMessageA);
    void* oldTrans = JhIatHook(omt, "USER32.dll", "TranslateMessage", (void*)&Hook_TranslateMessage);

    if (!oldGet || !oldPeek) {
        JH_INFO("install: FAILED - GetMessageA=%p PeekMessageA=%p; rolling back",
                oldGet, oldPeek);
        if (oldGet)   JhIatHook(omt, "USER32.dll", "GetMessageA", oldGet);
        if (oldPeek)  JhIatHook(omt, "USER32.dll", "PeekMessageA", oldPeek);
        if (oldTrans) JhIatHook(omt, "USER32.dll", "TranslateMessage", oldTrans);
        return false;
    }

    s_realGetMessage = (PFN_GetMessageA)oldGet;
    s_realPeekMessage = (PFN_PeekMessageA)oldPeek;

    if (oldTrans) {
        s_realTranslateMessage = (PFN_TranslateMessage)oldTrans;
    } else {
        // Non-fatal: without it, a remapped key would type the wrong character
        // in any text field. Fall back to the direct import.
        s_realTranslateMessage = &TranslateMessage;
        JH_INFO("install: TranslateMessage slot not found; WM_CHAR restore is inactive");
    }

    s_installed = true;
    JH_INFO("install: message-pump hooks live (%d remapped key%s, focus-loss suppression %s)",
            cfg.remapCount, cfg.remapCount == 1 ? "" : "s",
            s_suppressFocusLoss ? "on" : "off");
    if (s_suppressFocusLoss && !s_keystate) {
        JH_INFO("focus: keystate probe unavailable - keys held across a focus "
                "change may latch until pressed again");
    }
    return true;
}
