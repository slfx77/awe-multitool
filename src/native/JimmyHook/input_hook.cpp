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
static bool s_altTabFriendly = false;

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

// Hide this activation transition from the game. Returns true if it was.
static bool SwallowActivation(bool activating)
{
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

// Defined below, with the reasoning for it.
static void SetAlwaysOnTop(bool onTop);

static LRESULT CALLBACK JhWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    if (msg == WM_ACTIVATEAPP) {
        const bool activating = (wParam != 0);

        // The activation the game gets while coming up is not an alt-tab and
        // must reach it: swallowing that one leaves the engine believing it
        // never became the foreground app and it shuts itself down mid-startup
        // (measured - it exits cleanly just after creating the D3D device).
        // The window is also still being positioned at that point, so the
        // Z-order is left alone too.
        const bool first = activating && !s_sawFirstActivation;
        if (first) {
            s_sawFirstActivation = true;
            JH_INFO("focus: passing through the initial WM_ACTIVATEAPP - startup needs it");
            return CallWindowProcA(s_realWndProc, hwnd, msg, wParam, lParam);
        }

        if (s_altTabFriendly) {
            SetAlwaysOnTop(activating);
        }
        if (s_suppressFocusLoss && SwallowActivation(activating)) {
            return 0;
        }
    }
    return CallWindowProcA(s_realWndProc, hwnd, msg, wParam, lParam);
}

// ---------------------------------------------------------------------------
// Alt-tab behaviour
//
// The game's own window is WS_EX_TOPMOST, and so is the borderless window
// DDrawCompat presents through. Normally the wrapper takes them out of the
// always-on-top band when the app is deactivated - but that handling hangs off
// WM_ACTIVATEAPP, which is the very message being swallowed above to stop the
// engine rebuilding its display surfaces. The result is a game that never
// yields: alt-tab moves the keyboard focus, and the window you switched to
// stays buried behind a full-screen sprite of Retroville.
//
// So do the half of it that is safe. Dropping to HWND_NOTOPMOST costs the
// engine nothing - no surface is touched, no mode changes, the game does not
// even find out - while letting every other window come forward normally. On
// the way back in the topmost flag goes on again and the game is in front where
// it belongs.
//
// It is deliberately NOT a minimize. The engine keeps rendering, which is what
// makes coming back instant and keeps a capture running while you are away.
//
// (Measured first, in case the wrapper was minimizing after all: ShowWindow and
// SetWindowPos were both hooked in ddraw.dll's IAT and logged across eight real
// focus transitions. ddraw called neither. Nothing minimizes this window - it
// only ever sat on top of everything.)
// ---------------------------------------------------------------------------

static HWND s_presentWnd = NULL;
static volatile LONG s_appActive = 1;

static bool s_freeCursor = false;

// ---------------------------------------------------------------------------
// Why this is enforced on a timer rather than hooked
//
// The two behaviours that need overriding - the cursor clip and the
// presentation window's place in the always-on-top band - both belong to
// DDrawCompat, and both were first attempted the tidy way, by hooking
// ClipCursor and SetWindowPos in ddraw.dll's import table. Both hooks installed
// (the import slots are there and were patched) and neither made any
// difference: the pointer stayed inside the game's rectangle and the
// presentation window stayed on top.
//
// That is not surprising in hindsight. DDrawCompat is itself a USER32 hooking
// library and hooks these very functions; its own calls go to the addresses it
// resolved when it installed its hooks, not through its import table. Its IAT
// is simply not on the path.
//
// Hooking USER32's exports directly would reach it, but that means patching
// entry points DDrawCompat has already patched, and getting the ordering wrong
// there breaks the whole display. Re-asserting what we want a few times a
// second from the message pump is unglamorous and cannot break anything: worst
// case the wrapper wins a frame and we win the next one.
// ---------------------------------------------------------------------------

static DWORD s_lastEnforce = 0;

// ---------------------------------------------------------------------------
// Finding the window the picture is presented on
//
// Not by enumeration. DDrawCompat hooks FindWindow, FindWindowEx, EnumWindows,
// EnumChildWindows, EnumThreadWindows, GetTopWindow and GetWindow - all of them
// appear in its import table - so that an application cannot see the helper
// windows it creates. Measured both ways: EnumWindows and FindWindowExA each
// report zero windows of class DDrawCompatPresentationWindow from inside the
// process, while the identical filter run from another process finds two dozen
// of them belonging to this very pid. The filtering is the whole point of those
// hooks and it is not something to work around by trying a third enumerator.
//
// So take the handle at the source instead. The wrapper creates its windows by
// calling CreateWindowExA, and *that* call does go through its import table,
// because it is the wrapper making an ordinary call to USER32 rather than the
// wrapper's own hook being invoked. Watching the return value costs one
// comparison per window created in the process.
// ---------------------------------------------------------------------------

typedef HWND(WINAPI* PFN_CreateWindowExA)(DWORD, LPCSTR, LPCSTR, DWORD, int, int,
                                          int, int, HWND, HMENU, HINSTANCE, LPVOID);
typedef HWND(WINAPI* PFN_CreateWindowExW)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int,
                                          int, int, HWND, HMENU, HINSTANCE, LPVOID);
static PFN_CreateWindowExA s_realCreateWindowExA = NULL;
static PFN_CreateWindowExW s_realCreateWindowExW = NULL;
static bool s_createHooked = false;
static int  s_presentWidth = 0;

// Only the full-size one matters: the wrapper keeps a couple of dozen 1x1
// windows of the same class around, and those are not what covers the screen.
// Take the widest one it ever makes.
static void NotePresentationWindow(HWND hwnd, int w, int h, char variant)
{
    if (!hwnd || w <= s_presentWidth) {
        return;
    }
    s_presentWidth = w;
    s_presentWnd = hwnd;
    JH_INFO("alttab: presentation window is 0x%08X (%dx%d) - caught at creation (%c)",
            (unsigned)(UINT_PTR)hwnd, w, h, variant);
}

static HWND WINAPI Hook_CreateWindowExA(DWORD exStyle, LPCSTR cls, LPCSTR name,
                                        DWORD style, int x, int y, int w, int h,
                                        HWND parent, HMENU menu, HINSTANCE inst,
                                        LPVOID param)
{
    HWND hwnd = s_realCreateWindowExA(exStyle, cls, name, style, x, y, w, h,
                                      parent, menu, inst, param);
    if (cls && !IS_INTRESOURCE(cls) && strcmp(cls, "DDrawCompatPresentationWindow") == 0) {
        NotePresentationWindow(hwnd, w, h, 'A');
    }
    return hwnd;
}

static HWND WINAPI Hook_CreateWindowExW(DWORD exStyle, LPCWSTR cls, LPCWSTR name,
                                        DWORD style, int x, int y, int w, int h,
                                        HWND parent, HMENU menu, HINSTANCE inst,
                                        LPVOID param)
{
    HWND hwnd = s_realCreateWindowExW(exStyle, cls, name, style, x, y, w, h,
                                      parent, menu, inst, param);
    if (cls && !IS_INTRESOURCE(cls) &&
        wcscmp(cls, L"DDrawCompatPresentationWindow") == 0) {
        NotePresentationWindow(hwnd, w, h, 'W');
    }
    return hwnd;
}

static void EnsureCreateWindowHook()
{
    if (s_createHooked || !s_altTabFriendly) {
        return;
    }
    HMODULE ddraw = GetModuleHandleA("ddraw.dll");
    if (!ddraw) {
        return;   // loaded on the first DirectDraw call; the watcher retries
    }
    s_createHooked = true;

    void* oldA = JhIatHook(ddraw, "USER32.dll", "CreateWindowExA", (void*)&Hook_CreateWindowExA);
    void* oldW = JhIatHook(ddraw, "USER32.dll", "CreateWindowExW", (void*)&Hook_CreateWindowExW);
    if (oldA) {
        s_realCreateWindowExA = (PFN_CreateWindowExA)oldA;
    }
    if (oldW) {
        s_realCreateWindowExW = (PFN_CreateWindowExW)oldW;
    }
    if (oldA || oldW) {
        JH_INFO("alttab: watching ddraw.dll's window creation (%s%s%s)",
                oldA ? "A" : "", (oldA && oldW) ? "+" : "", oldW ? "W" : "");
    } else {
        JH_INFO("alttab: ddraw.dll imports neither CreateWindowEx variant - only the "
                "game's own window can be moved out of the always-on-top band");
    }
}

// The presentation window is created during display initialisation, which
// happens before the game pumps its first message - so waiting for the pump to
// install the watch above is too late by a comfortable margin (measured: the
// hook went in twelve seconds after the window it was meant to catch). ddraw.dll
// itself loads on the first DirectDraw call, later than DllMain, so there is
// nothing to hook at startup either. A short-lived watcher covers the gap.
static DWORD WINAPI DdrawWatchThread(LPVOID)
{
    for (int i = 0; i < 2000 && !s_createHooked; ++i) {
        EnsureCreateWindowHook();
        Sleep(5);
    }
    if (!s_createHooked) {
        JH_INFO("alttab: ddraw.dll never loaded - nothing to watch");
    }
    return 0;
}

void JhStartDdrawWatch(const JhConfig& cfg)
{
    if (!cfg.altTabFriendly) {
        return;
    }
    s_altTabFriendly = true;   // EnsureCreateWindowHook checks this
    HANDLE t = CreateThread(NULL, 0, DdrawWatchThread, NULL, 0, NULL);
    if (t) {
        CloseHandle(t);
    }
}

// Order matters and is the same in both directions: the game's own window
// first, the presentation window second, so the presentation window always ends
// up the higher of the two. Reversed, the game's window - which nothing draws
// to under this wrapper - would sit on top as a rectangle of nothing.
static void SetAlwaysOnTop(bool onTop)
{
    InterlockedExchange(&s_appActive, onTop ? 1 : 0);


    HWND band = onTop ? HWND_TOPMOST : HWND_NOTOPMOST;
    const UINT flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
    HWND targets[2] = { s_gameWnd, s_presentWnd };
    int moved = 0;

    for (int i = 0; i < 2; ++i) {
        HWND w = targets[i];
        if (!w || !IsWindow(w)) {
            continue;
        }
        // Skip anything already in the right band. This runs several times a
        // second while another app has focus, and without the test it would be
        // a stream of redundant calls and log lines.
        if (((GetWindowLongA(w, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0) == onTop) {
            continue;
        }
        if (SetWindowPos(w, band, 0, 0, 0, 0, flags)) {
            ++moved;
        }
    }

    if (moved == 0) {
        return;
    }

    static volatile LONG n = 0;
    LONG i = InterlockedIncrement(&n);
    if (i <= 8 || (i % 50) == 0) {
        JH_INFO("alttab: %s - %d of 2 windows moved (game=0x%08X presentation=0x%08X)",
                onTop ? "back on top" : "yielded the always-on-top band", moved,
                (unsigned)(UINT_PTR)s_gameWnd, (unsigned)(UINT_PTR)s_presentWnd);
    }
}

// Called from the message pump, throttled. The wrapper re-asserts both of these
// on its own schedule, so setting them once when focus changes does not hold.
static void Enforce()
{
    EnsureCreateWindowHook();

    if (!s_freeCursor && !s_altTabFriendly) {
        return;
    }
    DWORD now = GetTickCount();
    if (now - s_lastEnforce < 250) {
        return;
    }
    s_lastEnforce = now;

    if (s_freeCursor) {
        RECT clip = { 0, 0, 0, 0 };
        // Only act when something has actually confined the pointer, so the
        // common case costs one cheap query and nothing else.
        if (GetClipCursor(&clip)) {
            RECT screen = { 0, 0, GetSystemMetrics(SM_CXVIRTUALSCREEN),
                            GetSystemMetrics(SM_CYVIRTUALSCREEN) };
            if (clip.right - clip.left < screen.right - screen.left ||
                clip.bottom - clip.top < screen.bottom - screen.top) {
                ClipCursor(NULL);
                static volatile LONG n = 0;
                LONG i = InterlockedIncrement(&n);
                if (i <= 3 || (i % 400) == 0) {
                    JH_INFO("mouse: released a cursor clip of %ld,%ld-%ld,%ld (#%ld) - "
                            "the pointer can reach the rest of the desktop",
                            clip.left, clip.top, clip.right, clip.bottom, i);
                }
            }
        }
    }

    if (s_altTabFriendly && !s_appActive) {
        SetAlwaysOnTop(false);
    }
}

// Called from the pump hooks: by the time the game is pumping messages its
// window exists, so this needs no extra thread and no CreateWindow hook.
static void EnsureWindowHooks()
{
    Enforce();

    if (s_gameWnd || (!s_suppressFocusLoss && !s_altTabFriendly)) {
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
        s_altTabFriendly = false;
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
    EnsureWindowHooks();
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
    EnsureWindowHooks();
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
    s_altTabFriendly = cfg.altTabFriendly;
    // With the mouse switched off there is nothing the confinement serves, and
    // it is what keeps the pointer inside the game's rectangle.
    s_freeCursor = (cfg.mouseMode == JH_MOUSE_OFF);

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
    JH_INFO("install: message-pump hooks live (%d remapped key%s including %d unbind%s, "
            "focus-loss suppression %s, alt-tab-friendly %s)",
            cfg.remapCount, cfg.remapCount == 1 ? "" : "s",
            cfg.unbindCount, cfg.unbindCount == 1 ? "" : "s",
            s_suppressFocusLoss ? "on" : "off",
            s_altTabFriendly ? "on" : "off");
    if (s_suppressFocusLoss && !s_keystate) {
        JH_INFO("focus: keystate probe unavailable - keys held across a focus "
                "change may latch until pressed again");
    }
    return true;
}
