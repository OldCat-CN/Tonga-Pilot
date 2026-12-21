/*
 * Harmless DLL used only for the optional --inject-selftest diagnostic.
 * It does nothing but acknowledge DLL_PROCESS_ATTACH.
 *
 * Example (w64devkit):
 *   gcc -shared -O2 -o TongaPilotInjectTest.dll tests\TongaPilotInjectTest.c
 *   TongaPilot.Tests.exe --inject-selftest C:\path\to\TongaPilotInjectTest.dll
 */
#include <windows.h>

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

__declspec(dllexport) int TongaPilotInjectSelfTest(void) {
    return 0x544f4e47; /* "TONG" */
}
