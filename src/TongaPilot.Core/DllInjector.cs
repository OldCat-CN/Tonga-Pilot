using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TongaPilot.Core;

public enum InjectionOutcome
{
    Injected,
    AlreadyLoaded,
    InvalidArguments,
    GameNotFound,
    ArchitectureMismatch,
    AccessDenied,
    OpenProcessFailed,
    AllocationFailed,
    WriteFailed,
    RemoteThreadFailed,
    Timeout,
    ModuleNotLoaded
}

public sealed record InjectionResult(
    InjectionOutcome Outcome,
    string Message,
    int Pid,
    string? DllPath)
{
    public bool Succeeded => Outcome is InjectionOutcome.Injected or InjectionOutcome.AlreadyLoaded;
}

/// <summary>
/// Loads a DLL into an existing x64 game process using the same public
/// Win32 primitive (remote LoadLibraryW call) as a conventional injector.
/// EAAC file preparation/restoration is handled separately by the launcher.
/// </summary>
public static class DllInjector
{
    private const uint ProcessCreateThread = 0x0002;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessQueryInformation = 0x0400;

    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint PageReadWrite = 0x04;
    private const uint MemRelease = 0x8000;

    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private const uint WaitFailed = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(
        IntPtr process,
        IntPtr address,
        UIntPtr size,
        uint allocationType,
        uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(
        IntPtr process,
        IntPtr baseAddress,
        byte[] buffer,
        UIntPtr size,
        out UIntPtr bytesWritten);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procedureName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(
        IntPtr process,
        IntPtr threadAttributes,
        UIntPtr stackSize,
        IntPtr startAddress,
        IntPtr parameter,
        uint creationFlags,
        out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process(IntPtr process, out bool isWow64);

    public static InjectionResult EnsureInjected(Process game, string dllPath)
    {
        if (game is null) throw new ArgumentNullException(nameof(game));
        return EnsureInjected(game.Id, dllPath);
    }

    public static InjectionResult EnsureInjected(int pid, string dllPath)
    {
        if (pid <= 0 || string.IsNullOrWhiteSpace(dllPath))
            return new InjectionResult(InjectionOutcome.InvalidArguments, "A valid game process and DLL path are required.", pid, dllPath);

        if (pid == Environment.ProcessId)
            return new InjectionResult(InjectionOutcome.InvalidArguments, "The launcher cannot inject the runtime into itself.", pid, dllPath);

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(dllPath);
        }
        catch (Exception ex)
        {
            return new InjectionResult(InjectionOutcome.InvalidArguments, $"Invalid DLL path: {ex.Message}", pid, dllPath);
        }

        if (!File.Exists(fullPath))
            return new InjectionResult(InjectionOutcome.InvalidArguments, $"{Path.GetFileName(fullPath)} was not found: {fullPath}", pid, fullPath);

        if (!string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase))
            return new InjectionResult(InjectionOutcome.InvalidArguments, "The runtime file must be a .dll.", pid, fullPath);

        var moduleName = Path.GetFileName(fullPath);

        if (!Environment.Is64BitProcess)
            return new InjectionResult(InjectionOutcome.ArchitectureMismatch, "The launcher must run as a 64-bit process.", pid, fullPath);

        using var process = TryGetProcess(pid);
        if (process is null)
            return new InjectionResult(InjectionOutcome.GameNotFound, "The game process no longer exists.", pid, fullPath);

        if (process is not null && HasModule(process, moduleName))
            return new InjectionResult(InjectionOutcome.AlreadyLoaded, $"{moduleName} is already loaded in the target process.", pid, fullPath);

        var handle = OpenProcess(
            ProcessCreateThread | ProcessVmOperation | ProcessVmRead | ProcessVmWrite | ProcessQueryInformation,
            false,
            pid);
        if (handle == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            var outcome = error == 5 ? InjectionOutcome.AccessDenied : InjectionOutcome.OpenProcessFailed;
            return new InjectionResult(outcome,
                $"OpenProcess failed (Win32 {error}). " +
                (error == 5
                    ? "The game may be protected or running at a different integrity level; use an authorized environment."
                    : "The game may have exited."),
                pid, fullPath);
        }

        try
        {
            if (IsWow64Process(handle, out var wow64) && wow64)
                return new InjectionResult(InjectionOutcome.ArchitectureMismatch, "The game process is 32-bit; Tonga.dll is x64.", pid, fullPath);

            var loadLibrary = GetProcAddress(GetModuleHandle("kernel32.dll"), "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
                return new InjectionResult(InjectionOutcome.RemoteThreadFailed,
                    $"Could not resolve LoadLibraryW (Win32 {Marshal.GetLastWin32Error()}).", pid, fullPath);

            var pathBytes = Encoding.Unicode.GetBytes(fullPath + '\0');
            var remoteMemory = VirtualAllocEx(handle, IntPtr.Zero, (UIntPtr)pathBytes.Length, MemCommit | MemReserve, PageReadWrite);
            if (remoteMemory == IntPtr.Zero)
                return new InjectionResult(InjectionOutcome.AllocationFailed,
                    $"VirtualAllocEx failed (Win32 {Marshal.GetLastWin32Error()}).", pid, fullPath);

            var thread = IntPtr.Zero;
            var threadCreated = false;
            var threadFinished = false;
            try
            {
                if (!WriteProcessMemory(handle, remoteMemory, pathBytes, (UIntPtr)pathBytes.Length, out var written) ||
                    written.ToUInt64() != (ulong)pathBytes.Length)
                {
                    return new InjectionResult(InjectionOutcome.WriteFailed,
                        $"WriteProcessMemory failed (Win32 {Marshal.GetLastWin32Error()}).", pid, fullPath);
                }

                thread = CreateRemoteThread(handle, IntPtr.Zero, UIntPtr.Zero, loadLibrary, remoteMemory, 0, out _);
                if (thread == IntPtr.Zero)
                    return new InjectionResult(InjectionOutcome.RemoteThreadFailed,
                        $"CreateRemoteThread failed (Win32 {Marshal.GetLastWin32Error()}).", pid, fullPath);

                threadCreated = true;
                var wait = WaitForSingleObject(thread, 15000);
                if (wait == WaitTimeout)
                {
                    // The remote thread may still be running. Do not free its
                    // argument while it is alive.
                    return new InjectionResult(InjectionOutcome.Timeout,
                        "LoadLibraryW did not return within 15 seconds.", pid, fullPath);
                }

                if (wait == WaitFailed)
                    return new InjectionResult(InjectionOutcome.RemoteThreadFailed,
                        $"Waiting for the remote thread failed (Win32 {Marshal.GetLastWin32Error()}).", pid, fullPath);

                threadFinished = wait == WaitObject0;
                GetExitCodeThread(thread, out var exitCode);
                try { process!.Refresh(); } catch { }
                if (HasModule(process!, moduleName))
                {
                    return new InjectionResult(InjectionOutcome.Injected,
                        $"{moduleName} was injected into the target process.", pid, fullPath);
                }

                return new InjectionResult(InjectionOutcome.ModuleNotLoaded,
                    exitCode == 0
                        ? "LoadLibraryW returned failure. The DLL may require a game/runtime version that is not loaded, or anti-cheat is active."
                        : $"The remote thread returned but {moduleName} does not appear in the target module list.",
                    pid, fullPath);
            }
            finally
            {
                if (threadCreated)
                    CloseHandle(thread);

                // Release the remote string once the loader call has finished.
                // If the loader timed out, leaving it allocated is safer than
                // freeing memory that the remote thread may still be reading.
                if (!threadCreated || threadFinished)
                    VirtualFreeEx(handle, remoteMemory, UIntPtr.Zero, MemRelease);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static Process? TryGetProcess(int pid)
    {
        try { return Process.GetProcessById(pid); }
        catch { return null; }
    }

    private static bool HasModule(Process process, string moduleName)
    {
        return ProcessModuleProbe.TryHasModule(process, moduleName, out var loaded) && loaded;
    }
}
