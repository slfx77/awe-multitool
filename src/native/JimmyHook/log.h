// Tiny append-only logger. Writes JimmyControls.log next to this DLL.
//
// The log is the only way to see what the hook is doing: the game owns the
// screen, there is no console, and attaching a debugger to a 2001 DirectDraw
// title tends to change its behaviour. Everything is opened/closed per line so
// the file is complete even if the game hard-crashes.
#pragma once

#include <windows.h>

enum JhLogLevel {
    JH_LOG_OFF = 0,
    JH_LOG_INFO = 1,
    JH_LOG_DEBUG = 2,
};

// Set from controls.ini ([general] log = off|info|debug). Default INFO.
extern int g_jhLogLevel;

// Resolve the log path from the module handle and truncate any previous run's
// log. Called once at DLL_PROCESS_ATTACH.
void JhLogInit(HMODULE self);

void JhLog(int level, const char* fmt, ...);

#define JH_INFO(...)  JhLog(JH_LOG_INFO, __VA_ARGS__)
#define JH_DEBUG(...) JhLog(JH_LOG_DEBUG, __VA_ARGS__)
