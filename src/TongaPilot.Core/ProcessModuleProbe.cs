using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TongaPilot.Core;

/// <summary>
/// Module-name probes for another process. The original TONGA launcher uses
/// Toolhelp module snapshots for its Tonga.dll / Extension.Twinkle.Codec.dll
/// checks. This helper keeps .NET's Process.Modules as the fast path and falls
/// back to Toolhelp when that API cannot read the target's module list.
/// </summary>
public static class ProcessModuleProbe
{
    private const uint Th32CsSnapModule = 0x00000008;
    private const uint Th32CsSnapModule32 = 0x00000010;
    private static readonly IntPtr InvalidHandle = new IntPtr(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ModuleEntry32W
    {
        public uint dwSize;
        public uint th32ModuleID;
        public uint th32ProcessID;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExePath;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32FirstW(IntPtr snapshot, ref ModuleEntry32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32NextW(IntPtr snapshot, ref ModuleEntry32W entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Returns true when a module list was actually readable and sets
    /// <paramref name="loaded"/> accordingly. Returns false when module probing
    /// failed (unknown state, not proof that the module is absent).
    /// </summary>
    public static bool TryHasModule(Process process, string moduleName, out bool loaded)
    {
        if (process is null)
            throw new ArgumentNullException(nameof(process));

        loaded = false;
        if (string.IsNullOrEmpty(moduleName))
            return false;

        try
        {
            foreach (ProcessModule module in process.Modules)
            {
                if (string.Equals(module.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                {
                    loaded = true;
                    return true;
                }
            }

            return true;
        }
        catch
        {
            // Fall back to Toolhelp; both paths failing means unknown.
        }

        var names = TryGetModuleNames(process.Id);
        if (names is null)
            return false;

        foreach (var name in names)
        {
            if (string.Equals(name, moduleName, StringComparison.OrdinalIgnoreCase))
            {
                loaded = true;
                break;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks several module names from one readable module list. This keeps
    /// the launch wait from enumerating the same target modules twice, once
    /// for Tonga.dll and once for Extension.Twinkle.Codec.dll.
    /// </summary>
    public static bool TryHasModules(Process process, IReadOnlyList<string> moduleNames, out bool[] loaded)
    {
        if (process is null)
            throw new ArgumentNullException(nameof(process));
        if (moduleNames is null)
            throw new ArgumentNullException(nameof(moduleNames));

        loaded = new bool[moduleNames.Count];
        if (moduleNames.Count == 0)
            return true;

        try
        {
            foreach (ProcessModule module in process.Modules)
            {
                for (var i = 0; i < moduleNames.Count; i++)
                {
                    if (!loaded[i] &&
                        string.Equals(module.ModuleName, moduleNames[i], StringComparison.OrdinalIgnoreCase))
                    {
                        loaded[i] = true;
                    }
                }
            }

            return true;
        }
        catch
        {
            // Fall back to Toolhelp; both paths failing means unknown.
        }

        var names = TryGetModuleNames(process.Id);
        if (names is null)
            return false;

        foreach (var name in names)
        {
            for (var i = 0; i < moduleNames.Count; i++)
            {
                if (!loaded[i] &&
                    string.Equals(name, moduleNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    loaded[i] = true;
                }
            }
        }

        return true;
    }

    public static IReadOnlyList<string>? TryGetModuleNames(int processId)
    {
        if (processId <= 0)
            return null;

        var snapshot = CreateToolhelp32Snapshot(Th32CsSnapModule | Th32CsSnapModule32, (uint)processId);
        if (snapshot == InvalidHandle)
            return null;

        try
        {
            var names = new List<string>();
            var entry = new ModuleEntry32W { dwSize = (uint)Marshal.SizeOf(typeof(ModuleEntry32W)) };
            if (!Module32FirstW(snapshot, ref entry))
                return null;

            do
            {
                names.Add(entry.szModule ?? string.Empty);
            } while (Module32NextW(snapshot, ref entry));

            return names;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }
}
