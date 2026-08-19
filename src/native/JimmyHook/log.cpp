#include "log.h"

#include <stdio.h>
#include <stdarg.h>
#include <string.h>

int g_jhLogLevel = JH_LOG_INFO;

static char s_logPath[MAX_PATH] = { 0 };
static CRITICAL_SECTION s_lock;
static bool s_lockReady = false;

void JhLogInit(HMODULE self)
{
    if (!s_lockReady) {
        InitializeCriticalSection(&s_lock);
        s_lockReady = true;
    }

    DWORD n = GetModuleFileNameA(self, s_logPath, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) {
        s_logPath[0] = 0;
        return;
    }
    char* slash = strrchr(s_logPath, '\\');
    if (!slash) {
        s_logPath[0] = 0;
        return;
    }
    slash[1] = 0;
    strncat_s(s_logPath, MAX_PATH, "JimmyControls.log", _TRUNCATE);

    // Truncate: one file per run, so stale lines never masquerade as evidence.
    HANDLE h = CreateFileA(s_logPath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        CloseHandle(h);
    }
}

void JhLog(int level, const char* fmt, ...)
{
    if (level > g_jhLogLevel || s_logPath[0] == 0) {
        return;
    }

    char line[1024];
    SYSTEMTIME st;
    GetLocalTime(&st);
    int head = _snprintf_s(line, sizeof(line), _TRUNCATE, "[%02u:%02u:%02u.%03u] ",
                           st.wHour, st.wMinute, st.wSecond, st.wMilliseconds);
    if (head < 0) {
        return;
    }

    va_list ap;
    va_start(ap, fmt);
    int body = _vsnprintf_s(line + head, sizeof(line) - head, _TRUNCATE, fmt, ap);
    va_end(ap);
    if (body < 0) {
        body = (int)strlen(line + head);
    }

    int len = head + body;
    if (len < (int)sizeof(line) - 2) {
        line[len++] = '\r';
        line[len++] = '\n';
    }

    if (s_lockReady) {
        EnterCriticalSection(&s_lock);
    }
    HANDLE h = CreateFileA(s_logPath, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        DWORD written = 0;
        WriteFile(h, line, (DWORD)len, &written, NULL);
        CloseHandle(h);
    }
    if (s_lockReady) {
        LeaveCriticalSection(&s_lock);
    }
}
