using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;
using Frosty.Core;
using Frosty.ModSupport;
using FrostySdk;
using FrostySdk.Interfaces;
using TongaPilot.Core;

namespace TongaPilot.FrostyBuilder;

internal static class Program
{
    private static string _runtimeDirectory = string.Empty;
    private static string _logPath = string.Empty;
    private static string _progressPath = string.Empty;
    private static string _progressStage = string.Empty;
    private static string _progressStepId = string.Empty;
    private static string _progressSubphase = string.Empty;
    private static bool _progressCanCancel = true;
    private static double? _progressPercent;
    private static string _lastProgressKey = string.Empty;
    private static int? _lastProgressPercent;
    private static Mutex? _buildMutex;
    private static string _symbolicLinkPrivilegeStatus = "尚未检查";
    private static string? _isolatedRuntimeDirectory;
    private static readonly object LogGate = new();
    private static readonly object ProgressGate = new();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--patch-support")
        {
            try
            {
                PatchSupportFile(args[1]);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
        }

        if (args.Length == 5 && args[0] == "--worker")
            return RunWorker(args[1], args[2], args[3], args[4]);
        if (args.Length == 2 && args[0] == "--ensure-game-loader")
            return RunEnsureGameLoader(Path.GetFullPath(args[1]));
        if (args.Length != 1)
            return 2;
        return RunParent(Path.GetFullPath(args[0]));
    }

    private static int RunParent(string requestPath)
    {
        var requestDirectory = Path.GetDirectoryName(requestPath)!;
        var jobName = Path.GetFileNameWithoutExtension(requestPath);
        var resultPath = Path.Combine(requestDirectory, jobName + ".result.json");
        var workerResultPath = Path.Combine(requestDirectory, jobName + ".worker.json");
        var cancelPath = Path.Combine(requestDirectory, jobName + ".cancel");
        var stagingDirectory = Path.Combine(requestDirectory, jobName + ".mods");
        BuildRequest? request = null;
        ResourceCacheTransaction? cache = null;
        var validated = false;
        try
        {
            _runtimeDirectory = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            _logPath = Path.Combine(requestDirectory, jobName + ".log");
            _progressPath = Path.Combine(requestDirectory, jobName + ".progress");
            Directory.SetCurrentDirectory(_runtimeDirectory);
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

            request = ReadRequest(requestPath);
            ValidateRequest(request);
            validated = true;
            AcquireBuildLock(request);
            EnsureSafeSupportAssembly();
            EnsureElevatedWorker();
            PrepareCommandSafeRuntimeDirectory();
            Directory.SetCurrentDirectory(_runtimeDirectory);
            cache = new ResourceCacheTransaction(request, requestDirectory, jobName, _runtimeDirectory);
            cache.Prepare();
            ReportProgressStage("prepare", "正在准备安装环境…", "启动安装环境", true);
            Log("正在准备安装环境。");

            var cancelled = File.Exists(cancelPath);
            if (!cancelled)
            {
                using var worker = StartWorker(requestPath, workerResultPath);
                while (!worker.WaitForExit(200))
                {
                    if (!File.Exists(cancelPath))
                        continue;
                    cancelled = true;
                    KillWorker(worker);
                    break;
                }

                if (!cancelled && File.Exists(cancelPath))
                    cancelled = true;
                if (!cancelled && worker.ExitCode != 0)
                    throw new InvalidOperationException(ReadWorkerError(workerResultPath));
            }

            if (cancelled || File.Exists(cancelPath))
            {
                CleanupOutput(request, stagingDirectory);
                cache.Rollback();
                Log("安装已取消，已清理未完成的输出。");
                WriteResult(resultPath, new BuildResult
                {
                    Success = false,
                    Cancelled = true,
                    Error = "安装已取消。"
                });
                return 3;
            }

            ValidateOutput(request);
            if (File.Exists(cancelPath))
                throw new OperationCanceledException();
            ReportProgressStage("activate", "正在完成安装…", "校验安装结果", false);
            EnsureGameLoaderLayoutForJob(requestPath, request.GamePath);
            cache.Commit();
            WriteResult(resultPath, new BuildResult
            {
                Success = true,
                ModDataPath = Path.Combine(request.GamePath, "ModData", request.ModDataName)
            });
            ReportProgressStage("activate", "MOD 安装完成。", "完成安装", false);
            ReportProgressPercent(100);
            Log("MOD 安装完成。");
            return 0;
        }
        catch (Exception ex)
        {
            var wasCancelled = ex is OperationCanceledException || File.Exists(cancelPath);
            var error = wasCancelled
                ? "安装已取消。"
                : ex is AggregateException
                    ? "Frosty MOD 资源处理失败，请检查 MOD 与当前 BFV 游戏数据是否匹配。"
                    : ex.GetBaseException().Message;
            error = SanitizeDiagnostic(error, request);
            if (validated && request is not null)
                CleanupOutput(request, stagingDirectory);
            try { cache?.Rollback(); } catch { }
            Log(wasCancelled ? "安装已取消，已清理未完成的输出。" : "安装失败：" + error);
            if (!wasCancelled)
                LogExceptionDetails(ex, request);
            try
            {
                WriteResult(resultPath, new BuildResult
                {
                    Success = false,
                    Cancelled = wasCancelled,
                    Error = error
                });
            }
            catch
            {
                // The parent process also checks the exit code and log.
            }
            return wasCancelled ? 3 : 1;
        }
        finally
        {
            TryDeleteFile(workerResultPath);
            TryDeleteFile(cancelPath);
            cache?.Dispose();
            TryDeleteDirectory(stagingDirectory);
            if (_isolatedRuntimeDirectory is not null)
            {
                TryDeleteDirectory(_isolatedRuntimeDirectory);
                _isolatedRuntimeDirectory = null;
            }
            ReleaseBuildLock();
        }
    }

    private static void PrepareCommandSafeRuntimeDirectory()
    {
        var source = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (!NeedsCommandSafePath(source))
            return;
        var temporaryBase = Path.Combine(Path.GetTempPath(), "TongaPilot");
        if (NeedsCommandSafePath(temporaryBase))
        {
            temporaryBase = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TongaPilot");
        }
        if (NeedsCommandSafePath(temporaryBase))
            throw new InvalidOperationException(
                "启动器安装路径包含 cmd 特殊字符，且系统临时目录无法使用；请将 Tonga-Pilot 解压到普通路径后重试。");

        var isolated = Path.Combine(temporaryBase, "runtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyRuntimeDirectory(source, isolated);
        }
        catch
        {
            TryDeleteDirectory(isolated);
            throw;
        }
        _isolatedRuntimeDirectory = isolated;
        _runtimeDirectory = isolated;
        Log("启动器路径包含 cmd 特殊字符，已使用隔离的临时运行目录。");
    }

    private static bool NeedsCommandSafePath(string path) =>
        path.IndexOfAny(new[] { '&', '%', '!', '^', '|', '<', '>', '"', ';', ',', '=' }) >= 0;

    private static void CopyRuntimeDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, "run.bat", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("run-probe-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            File.Copy(file, Path.Combine(destination, name), overwrite: false);
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (string.Equals(name, "Caches", StringComparison.OrdinalIgnoreCase))
                continue;
            CopyRuntimeDirectory(directory, Path.Combine(destination, name));
        }
    }

    private static int RunWorker(
        string requestPath,
        string progressPath,
        string logPath,
        string workerResultPath)
    {
        BuildRequest? request = null;
        try
        {
            _runtimeDirectory = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            _logPath = Path.GetFullPath(logPath);
            _progressPath = Path.GetFullPath(progressPath);
            Directory.SetCurrentDirectory(_runtimeDirectory);
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

            request = ReadRequest(requestPath);
            ValidateRequest(request);
            EnsureSafeSupportAssembly();
            EnsureElevatedWorker();
            ReportProgressStage("prepare", "正在准备安装环境…", "启动安装环境", true);
            Log("开始处理 MOD 安装。");
            RunBuilder(request);
            ValidateOutput(request);
            WriteResult(workerResultPath, new BuildResult
            {
                Success = true,
                ModDataPath = Path.Combine(request.GamePath, "ModData", request.ModDataName)
            });
            return 0;
        }
        catch (Exception ex)
        {
            var error = ex is AggregateException
                ? "Frosty MOD 资源处理失败，请检查 MOD 与当前 BFV 游戏数据是否匹配。"
                : ex.GetBaseException().Message;
            error = SanitizeDiagnostic(error, request);
            Log("安装失败：" + error);
            LogExceptionDetails(ex, request);
            try
            {
                WriteResult(workerResultPath, new BuildResult { Success = false, Error = error });
            }
            catch
            {
                // The parent process also checks the exit code and log.
            }
            return 1;
        }
    }

    private static ProgressStage? MapProgressStage(string message)
    {
        var text = message.Trim();
        if (text.StartsWith("Loading Mods (", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("load-mods", "正在读取 MOD 内容…", null, true);
        if (text.StartsWith("Loading Mods", StringComparison.OrdinalIgnoreCase))
        {
            return _progressStepId.Length == 0 || _progressStepId == "prepare"
                ? new ProgressStage("prepare", "正在准备安装环境…", "读取 MOD 列表", true)
                : new ProgressStage("load-mods", "正在读取 MOD 内容…", null, true);
        }
        if (text.Equals("Launching", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("prepare", "正在准备安装环境…", "启动安装环境", true);
        if (text.StartsWith("Initializing Resources", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("load-resources", "正在加载游戏资源…", "初始化资源", true);
        if (text.StartsWith("Loading Catalogs", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("load-resources", "正在加载游戏资源…", "加载资源目录", true);
        if (text.StartsWith("Loading bfv.cache", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("load-resources", "正在加载游戏资源…", "读取资源索引缓存", true);
        if (text.StartsWith("Loading Data From Manifest", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("index-resources", "正在建立资源索引…", "读取数据清单", true);
        if (text.StartsWith("Initial load - Indexing data", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("index-resources", "正在建立资源索引…", "建立索引", true);
        if (text.StartsWith("Writing to cache", StringComparison.OrdinalIgnoreCase))
        {
            string subphase;
            if (text.IndexOf("Superbundles", StringComparison.OrdinalIgnoreCase) >= 0)
                subphase = "超级包";
            else if (text.IndexOf("(Bundles)", StringComparison.OrdinalIgnoreCase) >= 0)
                subphase = "资源包";
            else if (text.IndexOf("(EBX)", StringComparison.OrdinalIgnoreCase) >= 0)
                subphase = "EBX 数据";
            else if (text.IndexOf("(RES)", StringComparison.OrdinalIgnoreCase) >= 0)
                subphase = "资源";
            else if (text.IndexOf("(CHUNK)", StringComparison.OrdinalIgnoreCase) >= 0)
                subphase = "块数据";
            else
                subphase = "准备";
            return new ProgressStage("write-resource-cache", "正在写入资源索引缓存…", subphase, true);
        }
        if (text.StartsWith("Applying Handlers", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("apply-handlers", "正在应用资源处理器…", null, true);
        if (text.StartsWith("Cleaning Up ModData", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("create-moddata", "正在清理旧 ModData…", "清理旧 ModData", true);
        if (text.StartsWith("Creating ModData", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("create-moddata", "正在创建 ModData…", "创建 ModData", true);
        if (text.StartsWith("Applying Mods", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("apply-mods", "正在应用 MOD 资源…", null, true);
        if (text.StartsWith("Writing Archive Data", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("write-archive", "正在写入归档与清单…", "归档数据", true);
        if (text.StartsWith("Writing Manifest", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("write-archive", "正在写入归档与清单…", "MOD 清单", true);
        if (text.StartsWith("Applied Mods", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Launching Game", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Done", StringComparison.OrdinalIgnoreCase))
            return new ProgressStage("activate", "正在完成安装…", "完成安装", false);
        return null;
    }

    private static void ReportProgressStage(
        string stepId,
        string stage,
        string? subphase,
        bool allowCancel)
    {
        lock (ProgressGate)
        {
            subphase ??= string.Empty;
            if (string.Equals(_progressStepId, stepId, StringComparison.Ordinal) &&
                string.Equals(_progressStage, stage, StringComparison.Ordinal) &&
                string.Equals(_progressSubphase, subphase, StringComparison.Ordinal) &&
                _progressCanCancel == allowCancel)
            {
                return;
            }
            _progressStepId = stepId;
            _progressStage = stage;
            _progressSubphase = subphase;
            _progressCanCancel = allowCancel;
            _progressPercent = null;
            _lastProgressKey = CurrentProgressKey();
            _lastProgressPercent = null;
            WriteProgressLocked();
        }
    }

    private static void ReportProgressPercent(double percent)
    {
        percent = Math.Max(0, Math.Min(100, percent));
        var rounded = (int)Math.Round(percent, MidpointRounding.AwayFromZero);
        lock (ProgressGate)
        {
            if (_progressStepId.Length == 0 ||
                (string.Equals(_lastProgressKey, CurrentProgressKey(), StringComparison.Ordinal) &&
                 _lastProgressPercent == rounded))
                return;
            _progressPercent = percent;
            _lastProgressKey = CurrentProgressKey();
            _lastProgressPercent = rounded;
            WriteProgressLocked();
        }
    }

    private static string CurrentProgressKey() =>
        _progressStepId + "\n" + _progressStage + "\n" + _progressSubphase + "\n" +
        (_progressCanCancel ? "1" : "0");

    private static void WriteProgressLocked()
    {
        if (_progressPath.Length == 0)
            return;
        try
        {
            var temp = _progressPath + "." + Process.GetCurrentProcess().Id + ".tmp";
            var text = new JavaScriptSerializer().Serialize(new ProgressPayload
            {
                StepId = _progressStepId,
                Label = _progressStage,
                Subphase = _progressSubphase,
                Percent = _progressPercent,
                CanCancel = _progressCanCancel
            });
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(_progressPath))
                File.Delete(_progressPath);
            File.Move(temp, _progressPath);
        }
        catch
        {
            // Progress reporting must never fail a build.
        }
    }

    private static void AcquireBuildLock(BuildRequest request)
    {
        var outputPath = Path.Combine(request.GamePath, "ModData", request.ModDataName).ToUpperInvariant();
        byte[] hash;
        using (var sha = SHA256.Create())
            hash = sha.ComputeHash(Encoding.UTF8.GetBytes(outputPath));
        var key = BitConverter.ToString(hash, 0, 8).Replace("-", string.Empty);
        _buildMutex = new Mutex(false, "Local\\TongaPilotFrostyBuild-" + key);
        try
        {
            if (!_buildMutex.WaitOne(TimeSpan.FromMinutes(30)))
                throw new InvalidOperationException("另一个 MOD 安装任务正在写入相同数据，请等待其完成后重试。");
        }
        catch (AbandonedMutexException)
        {
            // The previous builder exited without releasing the lock. We own
            // it now and can safely rebuild this launcher-owned data pack.
        }
    }

    private static void ReleaseBuildLock()
    {
        if (_buildMutex is null)
            return;
        try { _buildMutex.ReleaseMutex(); } catch { }
        _buildMutex.Dispose();
        _buildMutex = null;
    }

    private static void PatchSupportFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var original = File.ReadAllBytes(fullPath);
        var patched = FrostyLaunchMethodPatcher.DisableAutomaticLaunch(original);
        var temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, patched);
            File.Copy(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static void EnsureSafeSupportAssembly()
    {
        var method = typeof(FrostyModExecutor).GetMethod(
            "LaunchGame",
            BindingFlags.Public | BindingFlags.Static);
        var il = method?.GetMethodBody()?.GetILAsByteArray();
        if (il is null || il.Length == 0 || il[0] != 0x2A)
            throw new InvalidDataException("Frosty 自动启动尚未禁用，已停止安装以避免绕过启动器的 EAAC 处理。");

        var run = typeof(FrostyModExecutor)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(candidate =>
                string.Equals(candidate.Name, "Run", StringComparison.Ordinal) &&
                candidate.GetParameters().Length == 7);
        var runIl = run?.GetMethodBody()?.GetILAsByteArray();
        if (runIl is null ||
            runIl.Length <= 0x22D0 ||
            runIl[0x22A1] != 0x38 ||
            runIl[0x22A2] != 0x81 ||
            runIl[0x22A3] != 0x00 ||
            runIl[0x22A4] != 0x00 ||
            runIl[0x22A5] != 0x00 ||
            runIl[0x22CF] != 0x2E ||
            runIl[0x22D0] != 0x56)
            throw new InvalidDataException("Frosty 游戏目录写入逻辑尚未禁用，已停止安装以避免修改 BFV 的 CryptBase.dll 或 bcrypt.dll。");

        var symlink = typeof(FrostyModExecutor)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .SingleOrDefault(candidate =>
                string.Equals(candidate.Name, "RunSymbolicLinkProcess", StringComparison.Ordinal) &&
                candidate.GetParameters().Length == 1);
        var symlinkIl = symlink?.GetMethodBody()?.GetILAsByteArray();
        if (symlinkIl is null ||
            symlinkIl.Length <= 0xCF ||
            symlinkIl[0xCC] != 0x17 ||
            symlinkIl[0xCD] != 0x16 ||
            symlinkIl[0xCE] != 0x14 ||
            symlinkIl[0xCF] != 0x28)
        {
            throw new InvalidDataException("Frosty 符号链接权限补丁尚未应用，已停止安装。");
        }
        Log("已确认 Frosty 不会启动 BFV、不会修改游戏目录中的 CryptBase.dll / bcrypt.dll，且符号链接步骤不再重复请求管理员权限。");
    }

    private static void EnsureElevatedWorker()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity is null || !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("MOD 安装组件未以管理员权限运行，无法创建游戏数据符号链接。请允许管理员权限确认后重试。");
        _symbolicLinkPrivilegeStatus = EnableSymbolicLinkPrivilege();
        Log("符号链接权限：" + _symbolicLinkPrivilegeStatus);
    }

    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const int ErrorNotAllAssigned = 1300;
    private const uint SymbolicLinkFlagDirectory = 0x00000001;
    private const uint SymbolicLinkFlagAllowUnprivilegedCreate = 0x00000002;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        bool disableAllPrivileges,
        ref TokenPrivileges newState,
        int bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CreateSymbolicLinkW(
        string linkFileName,
        string targetFileName,
        uint flags);

    [DllImport("kernel32.dll", EntryPoint = "SetLastError")]
    private static extern void SetLastErrorValue(uint errorCode);

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid LuidValue;
        public uint Attributes;
    }

    private static string EnableSymbolicLinkPrivilege()
    {
        var token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out token))
                return "无法打开当前进程令牌（Win32 错误 " + Marshal.GetLastWin32Error() + "）。";
            if (!LookupPrivilegeValue(null, "SeCreateSymbolicLinkPrivilege", out var luid))
                return "无法查询 SeCreateSymbolicLinkPrivilege（Win32 错误 " + Marshal.GetLastWin32Error() + "）。";
            var state = new TokenPrivileges
            {
                PrivilegeCount = 1,
                LuidValue = luid,
                Attributes = SePrivilegeEnabled
            };
            SetLastErrorValue(0);
            if (!AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero))
                return "启用 SeCreateSymbolicLinkPrivilege 失败（Win32 错误 " + Marshal.GetLastWin32Error() + "）。";
            var error = Marshal.GetLastWin32Error();
            if (error == 0)
                return "已启用 SeCreateSymbolicLinkPrivilege。";
            if (error == ErrorNotAllAssigned)
                return "当前令牌不包含 SeCreateSymbolicLinkPrivilege；如符号链接预检失败，请开启 Windows 开发者模式或在本地安全策略中授予“创建符号链接”权限。";
            return "启用 SeCreateSymbolicLinkPrivilege 后返回 Win32 错误 " + error + "。";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return "无法调用符号链接权限 API：" + ex.GetType().Name + "。";
        }
        finally
        {
            if (token != IntPtr.Zero)
                CloseHandle(token);
        }
    }

    private static void RunBuilder(BuildRequest request)
    {
        ProbeSymbolicLinkCreation(request);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dialogCloser = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        dialogCloser.Tick += (_, _) =>
        {
            foreach (Window window in application.Windows)
            {
                if (window.GetType().Name == "FrostyMessageBox")
                    window.Close();
            }
        };
        dialogCloser.Start();

        var logger = new BuilderLogger();
        InitializeFrosty(request.GamePath, logger);
        var fileSystem = new FileSystem(request.GamePath);
        foreach (var source in ProfilesLibrary.Sources)
            fileSystem.AddSource(source.Path, source.SubDirs);
        fileSystem.Initialize();
        EnsureModDataSymbolicLinkLayout(request);

        var stagingDirectory = Path.Combine(
            Path.GetDirectoryName(_logPath)!,
            Path.GetFileNameWithoutExtension(_logPath) + ".mods");
        if (Directory.Exists(stagingDirectory))
            Directory.Delete(stagingDirectory, recursive: true);
        Directory.CreateDirectory(stagingDirectory);
        try
        {
            var relativeModPaths = new string[request.ModPaths.Length];
            for (var index = 0; index < request.ModPaths.Length; index++)
            {
                var source = request.ModPaths[index];
                var name = Path.GetFileName(source);
                File.Copy(source, Path.Combine(stagingDirectory, name), overwrite: false);
                relativeModPaths[index] = name;
            }

            var executor = new FrostyModExecutor();
            var result = executor.Run(
                fileSystem,
                CancellationToken.None,
                logger,
                stagingDirectory,
                request.ModDataName,
                string.Empty,
                relativeModPaths);
            Log("Frosty executor returned " + result + ".");
            if (result < 0)
                throw new InvalidOperationException(
                    "Frosty 无法完成 MOD 数据生成（返回码 " + result +
                    "）。请完全退出 BFV 和 bfvTrial 后重试；若仍失败，请确认游戏盘为 NTFS 且可写，并确认安全软件没有阻止创建符号链接。");
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDirectory))
                    Directory.Delete(stagingDirectory, recursive: true);
            }
            catch { }
        }
    }

    private static void EnsureModDataSymbolicLinkLayout(BuildRequest request)
    {
        if (ProfilesLibrary.DataVersion != 20180628)
            throw new InvalidOperationException(
                "当前 Frosty BFV 配置的数据版本（" + ProfilesLibrary.DataVersion +
                "）不受支持，无法建立 MOD 数据符号链接布局。");

        var gameData = Path.GetFullPath(Path.Combine(request.GamePath, "Data"));
        if (!Directory.Exists(gameData))
            throw new DirectoryNotFoundException("BFV 游戏目录缺少 Data 目录，无法建立 MOD 数据符号链接布局。");

        var modDataRoot = Path.GetFullPath(Path.Combine(request.GamePath, "ModData", request.ModDataName));
        var dataRoot = Path.Combine(modDataRoot, "Data");
        EnsurePlainDirectory(modDataRoot);
        EnsurePlainDirectoryChain(modDataRoot, dataRoot);

        var casFiles = Directory.EnumerateFiles(gameData, "*.cas", SearchOption.AllDirectories).ToArray();
        if (casFiles.Length == 0)
            throw new InvalidOperationException("BFV 游戏 Data 目录中没有 CAS 文件，无法建立 MOD 数据符号链接布局。");
        Array.Sort(casFiles, StringComparer.OrdinalIgnoreCase);

        var gameDataPrefix = gameData.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                             Path.DirectorySeparatorChar;
        foreach (var source in casFiles)
        {
            if (!source.StartsWith(gameDataPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("CAS 文件不在 BFV 游戏 Data 目录内，无法建立 MOD 数据符号链接。");
            var relative = source.Substring(gameDataPrefix.Length);
            var relativeDirectory = Path.GetDirectoryName(relative) ?? string.Empty;
            var destinationDirectory = Path.Combine(dataRoot, relativeDirectory.ToLowerInvariant());
            EnsurePlainDirectoryChain(dataRoot, destinationDirectory);
            var destination = Path.Combine(destinationDirectory, Path.GetFileName(relative));
            CreateOrReplaceSymbolicLink(destination, source, directory: false);
        }

        var updateLink = Path.Combine(modDataRoot, "Update");
        CreateOrReplaceSymbolicLink(
            updateLink,
            Path.Combine(request.GamePath, "Update"),
            directory: true);
        Log("已建立 MOD 数据符号链接布局：" + casFiles.Length + " 个 CAS 文件链接，1 个 Update 目录链接。");
    }

    private static void EnsurePlainDirectoryChain(string root, string directory)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(fullRoot, fullDirectory, StringComparison.OrdinalIgnoreCase) &&
            !fullDirectory.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("MOD 数据目录超出预期的 ModData 路径，拒绝继续。");

        EnsurePlainDirectory(fullRoot);
        if (string.Equals(fullRoot, fullDirectory, StringComparison.OrdinalIgnoreCase))
            return;
        var relative = fullDirectory.Substring(fullRoot.Length)
            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = fullRoot;
        foreach (var segment in relative.Split(
                     new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            EnsurePlainDirectory(current);
        }
    }

    private static void EnsurePlainDirectory(string path)
    {
        if (TryGetAttributes(path, out var attributes))
        {
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("MOD 数据目录路径是符号链接，拒绝继续写入：" + path);
            if ((attributes & FileAttributes.Directory) == 0)
                throw new InvalidOperationException("MOD 数据目录路径被同名文件占用：" + path);
            return;
        }
        Directory.CreateDirectory(path);
    }

    private static void CreateOrReplaceSymbolicLink(string linkPath, string targetPath, bool directory)
    {
        if (TryGetAttributes(linkPath, out var attributes))
        {
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                throw new InvalidOperationException("MOD 数据符号链接位置已被非链接文件或目录占用：" + linkPath);
            if ((attributes & FileAttributes.Directory) != 0)
                Directory.Delete(linkPath, recursive: false);
            else
                File.Delete(linkPath);
        }

        var flags = SymbolicLinkFlagAllowUnprivilegedCreate |
                    (directory ? SymbolicLinkFlagDirectory : 0);
        if (CreateSymbolicLinkW(linkPath, targetPath, flags))
            return;
        var error = Marshal.GetLastWin32Error();
        throw new InvalidOperationException(
            "无法创建 MOD 数据符号链接（Win32 错误 " + error + "：" +
            new Win32Exception(error).Message + "）。请确认安装器已以管理员身份运行并启用符号链接权限，" +
            "或开启 Windows 开发者模式 / 在本地安全策略中授予“创建符号链接”权限。位置：" +
            linkPath + " -> " + targetPath);
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            attributes = default;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
    }

    private static void ProbeSymbolicLinkCreation(BuildRequest request)
    {
        var probeRoot = Path.Combine(
            request.GamePath, "ModData", ".TongaPilot-link-probe-" + Guid.NewGuid().ToString("N"));
        var dataLink = Path.Combine(probeRoot, "Data");
        var updateLink = Path.Combine(probeRoot, "Update");
        var batchPath = Path.Combine(
            _runtimeDirectory, "run-probe-" + Guid.NewGuid().ToString("N") + ".bat");
        Directory.CreateDirectory(probeRoot);
        try
        {
            File.WriteAllLines(batchPath, new[]
            {
                "@echo off",
                "mklink/D \"" + dataLink + "\" \"" + Path.Combine(request.GamePath, "Data") + "\"",
                "mklink/D \"" + updateLink + "\" \"" + Path.Combine(request.GamePath, "Update") + "\""
            }, new UTF8Encoding(false));

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/d /c \"" + Path.GetFileName(batchPath) + "\"",
                WorkingDirectory = _runtimeDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }) ?? throw new InvalidOperationException("无法启动符号链接检查进程。");
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                try { process.Kill(); } catch { }
                throw new InvalidOperationException("检查 BFV 游戏目录能否创建符号链接时超时。");
            }
            process.WaitForExit();
            var output = (outputTask.Result + Environment.NewLine + errorTask.Result).Trim();
            output = SanitizeDiagnostic(output, request);
            if (!Directory.Exists(dataLink) || !Directory.Exists(updateLink))
            {
                if (output.Length > 800)
                    output = output.Substring(0, 800) + "…";
                throw new InvalidOperationException(
                    "无法在 BFV 游戏目录创建 MOD 数据符号链接（mklink 退出码 " + process.ExitCode + "）。" +
                    " 符号链接权限：" + _symbolicLinkPrivilegeStatus +
                    (output.Length > 0
                        ? " " + output
                        : " cmd.exe 没有返回错误信息，可能被安全软件拦截。"));
            }
            Log("符号链接预检通过。");
        }
        finally
        {
            try { if (Directory.Exists(dataLink)) Directory.Delete(dataLink, recursive: false); } catch { }
            try { if (Directory.Exists(updateLink)) Directory.Delete(updateLink, recursive: false); } catch { }
            try
            {
                if (Directory.Exists(probeRoot))
                    Directory.Delete(probeRoot, recursive: true);
            }
            catch { }
            TryDeleteFile(batchPath);
        }
    }

    private static void InitializeFrosty(string gamePath, ILogger logger)
    {
        var config = new Config();
        typeof(Config).GetField("<Current>k__BackingField", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, config);

        var gamesField = typeof(Config).GetField("<Games>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var gameOptionsType = gamesField.FieldType.GetGenericArguments()[1];
        var gameOptions = Activator.CreateInstance(gameOptionsType, new object[] { gamePath })
                          ?? throw new InvalidOperationException("无法初始化 Frosty 的 BFV 配置。");
        ((IDictionary)gamesField.GetValue(config)!).Add("bfv", gameOptions);

        var pluginManager = new PluginManager(logger, PluginManagerType.ModManager);
        typeof(App).GetField("PluginManager", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, pluginManager);
        typeof(App).GetField("Logger", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, logger);

        ProfilesLibrary.Initialize(pluginManager.Profiles);
        if (!ProfilesLibrary.Initialize("bfv"))
            throw new InvalidOperationException("没有找到 Frosty 的 BFV 支持配置。");

        // EBX custom action handlers (for example the localization database
        // handler used by fs_cn_loc) are registered against the compiled SDK
        // types while plugins initialize. Load the BFV type library and SDK
        // assembly first; otherwise handler-backed MOD resources fail while
        // the mod executor reads EBX assets.
        var typeLibrary = typeof(ProfilesLibrary).Assembly.GetType("FrostySdk.TypeLibrary")
                          ?? throw new InvalidOperationException("Frosty 类型库不可用。");
        typeLibrary.GetMethod("Initialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { true });

        pluginManager.Initialize();
    }

    private static BuildRequest ReadRequest(string path)
    {
        if (new FileInfo(path).Length > 128 * 1024)
            throw new InvalidDataException("MOD 安装请求文件过大。");

        var serializer = new JavaScriptSerializer { MaxJsonLength = 256 * 1024 };
        return serializer.Deserialize<BuildRequest>(File.ReadAllText(path, Encoding.UTF8))
               ?? throw new InvalidDataException("MOD 安装请求无效。");
    }

    private static void ValidateRequest(BuildRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.GamePath) ||
            string.IsNullOrWhiteSpace(request.ModDataName) ||
            request.ModPaths is null || request.ModPaths.Length is 0 or > 256)
            throw new InvalidDataException("MOD 安装请求缺少必要信息。");

        request.GamePath = Path.GetFullPath(request.GamePath);
        if (File.Exists(request.GamePath) &&
            string.Equals(Path.GetFileName(request.GamePath), "bfv.exe", StringComparison.OrdinalIgnoreCase))
            request.GamePath = Path.GetDirectoryName(request.GamePath)!;
        if (!Directory.Exists(request.GamePath) || !File.Exists(Path.Combine(request.GamePath, "bfv.exe")))
            throw new FileNotFoundException("找不到 BFV 游戏程序。");
        if (request.ModDataName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            request.ModDataName is "." or "..")
            throw new InvalidDataException("MOD 数据目录名称无效。");

        request.CacheDirectory ??= string.Empty;
        request.CacheKey ??= string.Empty;
        if (request.CacheDirectory.Length > 0 || request.CacheKey.Length > 0)
        {
            if (string.IsNullOrWhiteSpace(request.CacheDirectory) ||
                string.IsNullOrWhiteSpace(request.CacheKey) ||
                request.CacheKey.Length is < 8 or > 64 ||
                request.CacheKey.Any(character => !Uri.IsHexDigit(character) && character != '-'))
            {
                throw new InvalidDataException("MOD 资源索引缓存请求无效。");
            }
            request.CacheDirectory = Path.GetFullPath(request.CacheDirectory);
            request.CacheKey = request.CacheKey.ToLowerInvariant();
        }

        var modFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var modPath in request.ModPaths)
        {
            if (string.IsNullOrWhiteSpace(modPath) || !File.Exists(modPath))
                throw new FileNotFoundException("有已启用的 MOD 文件缺失。");
            if (!string.Equals(Path.GetExtension(modPath), ".fbmod", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("当前只支持 .fbmod 文件。");
            if (!modFileNames.Add(Path.GetFileName(modPath)))
                throw new InvalidDataException("已启用的 MOD 文件名不能重复。");
        }
    }

    private static void ValidateOutput(BuildRequest request)
    {
        var outputDataPath = Path.Combine(request.GamePath, "ModData", request.ModDataName, "Data");
        if (!File.Exists(Path.Combine(outputDataPath, "layout.toc")))
            throw new InvalidDataException("Frosty 未生成有效的游戏数据清单。");
        if (!File.Exists(Path.Combine(outputDataPath, "initfs_Win32")))
            throw new InvalidDataException("Frosty 未生成 BFV 初始化数据。");
    }

    private static int RunEnsureGameLoader(string requestPath)
    {
        var resultPath = requestPath + ".result.json";
        var gameDirectory = string.Empty;
        var launcherDataDirectory = string.Empty;
        try
        {
            _runtimeDirectory = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            _logPath = requestPath + ".log";
            Directory.SetCurrentDirectory(_runtimeDirectory);
            gameDirectory = ReadGameLoaderGameDirectory(requestPath);
            launcherDataDirectory = GetLauncherDataDirectory(requestPath);
            EnsureGameLoaderLayoutForJob(requestPath, gameDirectory);
            WriteResult(resultPath, new BuildResult { Success = true });
            return 0;
        }
        catch (Exception ex)
        {
            var error = ex is UnauthorizedAccessException
                ? "无法写入 BFV 游戏目录或启动器数据目录，请检查权限后重试。"
                : ex.GetBaseException().Message;
            error = ReplacePath(error, _runtimeDirectory, "<Frosty>");
            if (!string.IsNullOrWhiteSpace(gameDirectory))
                error = ReplacePath(error, gameDirectory, "<BFV>");
            if (!string.IsNullOrWhiteSpace(launcherDataDirectory))
                error = ReplacePath(error, launcherDataDirectory, "<TongaPilot>");
            try { Log("MOD 启动组件部署失败：" + error); } catch { }
            try { WriteResult(resultPath, new BuildResult { Success = false, Error = error }); } catch { }
            return 1;
        }
    }

    private static string ReadGameLoaderGameDirectory(string requestPath)
    {
        if (new FileInfo(requestPath).Length > 16 * 1024)
            throw new InvalidDataException("MOD 启动组件请求无效。");
        var serializer = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 };
        var request = serializer.Deserialize<GameLoaderRequest>(
                          File.ReadAllText(requestPath, Encoding.UTF8))
                      ?? throw new InvalidDataException("MOD 启动组件请求无效。");
        if (string.IsNullOrWhiteSpace(request.GamePath))
            throw new InvalidDataException("MOD 启动组件请求无效。");

        var gamePath = Path.GetFullPath(request.GamePath);
        if (File.Exists(gamePath) &&
            string.Equals(Path.GetFileName(gamePath), "bfv.exe", StringComparison.OrdinalIgnoreCase))
        {
            gamePath = Path.GetDirectoryName(gamePath)!;
        }
        if (!Directory.Exists(gamePath) || !File.Exists(Path.Combine(gamePath, "bfv.exe")))
            throw new FileNotFoundException("找不到 BFV 游戏程序。");
        return gamePath;
    }

    private static string GetLauncherDataDirectory(string requestPath)
    {
        var jobDirectory = Path.GetDirectoryName(Path.GetFullPath(requestPath))!;
        var trimmed = jobDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(Path.GetFileName(trimmed), "mod-builds", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("MOD 启动组件请求目录无效。");
        return Path.GetDirectoryName(trimmed)
               ?? throw new InvalidDataException("MOD 启动组件请求目录无效。");
    }

    private static void EnsureGameLoaderLayoutForJob(string requestPath, string gameDirectory)
    {
        var launcherDataDirectory = GetLauncherDataDirectory(requestPath);
        var statePath = ModGameLoader.GetStatePath(launcherDataDirectory);
        var existingState = ReadGameLoaderState(statePath);
        var updatedState = ModGameLoader.EnsureInstalledLayout(
            gameDirectory, _runtimeDirectory, launcherDataDirectory, existingState);
        try
        {
            WriteGameLoaderState(statePath, updatedState);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            try
            {
                ModGameLoader.RestoreOriginalLayout(gameDirectory, launcherDataDirectory, updatedState);
            }
            catch
            {
                // Keep the original failure as the reported error.
            }
            throw new IOException("无法保存 MOD 启动组件状态记录，请检查启动器数据目录权限后重试。", ex);
        }
        Log("MOD 启动组件布局已就绪。");
    }

    private static GameLoaderLayoutState? ReadGameLoaderState(string path)
    {
        if (!File.Exists(path))
            return null;
        if (new FileInfo(path).Length > 64 * 1024)
            throw new InvalidDataException("MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。");
        var serializer = new JavaScriptSerializer { MaxJsonLength = 256 * 1024 };
        return serializer.Deserialize<GameLoaderLayoutState>(File.ReadAllText(path, Encoding.UTF8))
               ?? throw new InvalidDataException("MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。");
    }

    private static void WriteGameLoaderState(string path, GameLoaderLayoutState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var serializer = new JavaScriptSerializer();
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, serializer.Serialize(state), new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temporary, path, destinationBackupFileName: null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            TryDeleteFile(temporary);
        }
    }

    private static Process StartWorker(string requestPath, string workerResultPath)
    {
        var executable = Path.Combine(_runtimeDirectory, "TongaPilot.FrostyBuilder.exe");
        var arguments = "--worker " + Quote(requestPath) + " " + Quote(_progressPath) + " " +
                        Quote(_logPath) + " " + Quote(workerResultPath);
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            WorkingDirectory = _runtimeDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        return Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 Frosty 安装进程。");
    }

    private static void KillWorker(Process worker)
    {
        try
        {
            if (!worker.HasExited)
                worker.Kill();
        }
        catch
        {
        }
        try { worker.WaitForExit(5000); } catch { }
    }

    private static string ReadWorkerError(string workerResultPath)
    {
        try
        {
            if (File.Exists(workerResultPath) && new FileInfo(workerResultPath).Length <= 64 * 1024)
            {
                var result = new JavaScriptSerializer().Deserialize<BuildResult>(
                    File.ReadAllText(workerResultPath, Encoding.UTF8));
                if (result is not null && !string.IsNullOrWhiteSpace(result.Error))
                    return result.Error;
            }
        }
        catch
        {
            // Fall back to the stable message below.
        }
        return "MOD 安装组件返回失败。";
    }

    private static void CleanupOutput(BuildRequest request, string stagingDirectory)
    {
        try
        {
            var target = Path.Combine(request.GamePath, "ModData", request.ModDataName);
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
        catch (Exception ex)
        {
            Log("清理未完成的 MOD 数据失败（" + ex.GetType().Name + "）。");
        }
        TryDeleteDirectory(stagingDirectory);
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private static Assembly? ResolveAssembly(object? sender, ResolveEventArgs args)
    {
        var assemblyName = new AssemblyName(args.Name).Name;
        if (string.Equals(assemblyName, "EbxClasses", StringComparison.OrdinalIgnoreCase))
        {
            // Frosty loads the compiled EBX SDK classes by assembly name. The
            // profile ships that assembly as Profiles\<SDK>.dll.
            try
            {
                var sdk = ProfilesLibrary.SDKFilename;
                if (!string.IsNullOrWhiteSpace(sdk))
                {
                    var sdkPath = Path.Combine(_runtimeDirectory, "Profiles", sdk + ".dll");
                    if (File.Exists(sdkPath))
                        return Assembly.LoadFrom(sdkPath);
                }
            }
            catch (InvalidOperationException)
            {
                // ProfilesLibrary is not initialized yet; try the usual locations.
            }
        }

        var name = assemblyName + ".dll";
        foreach (var path in new[]
                 {
                     Path.Combine(_runtimeDirectory, name),
                     Path.Combine(_runtimeDirectory, "ThirdParty", name),
                     Path.Combine(_runtimeDirectory, "Profiles", name),
                     Path.Combine(_runtimeDirectory, "Plugins", name)
                 })
        {
            if (File.Exists(path))
                return Assembly.LoadFrom(path);
        }

        return null;
    }

    private static void WriteResult(string path, BuildResult result)
    {
        var serializer = new JavaScriptSerializer();
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, serializer.Serialize(result), new UTF8Encoding(false));
        if (File.Exists(path))
            File.Delete(path);
        File.Move(temporary, path);
    }

    private static void Log(string message)
    {
        if (string.IsNullOrEmpty(_logPath))
            return;
        lock (LogGate)
            File.AppendAllText(_logPath, DateTime.Now.ToString("O") + " " + message + Environment.NewLine, new UTF8Encoding(false));
    }

    private static void LogExceptionDetails(Exception exception, BuildRequest? request)
    {
        IEnumerable<Exception> exceptions = exception is AggregateException aggregate
            ? aggregate.Flatten().InnerExceptions
            : new[] { exception };

        foreach (var item in exceptions)
        {
            Log("异常类型：" + item.GetType().FullName);
            Log("异常内容：" + SanitizeDiagnostic(item.Message, request));
            if (!string.IsNullOrWhiteSpace(item.StackTrace))
                Log("调用位置：" + SanitizeDiagnostic(item.StackTrace, request));
        }
    }

    private static string SanitizeDiagnostic(string value, BuildRequest? request)
    {
        var sanitized = ReplacePath(value, _runtimeDirectory, "<Frosty>");
        if (request is null)
            return sanitized;

        sanitized = ReplacePath(sanitized, request.GamePath, "<BFV>");
        foreach (var modPath in request.ModPaths)
        {
            if (!string.IsNullOrWhiteSpace(modPath))
                sanitized = ReplacePath(sanitized, modPath, Path.GetFileName(modPath));
        }

        return sanitized;
    }

    private static string ReplacePath(string text, string path, string replacement)
    {
        return string.IsNullOrWhiteSpace(path)
            ? text
            : Regex.Replace(text, Regex.Escape(path), _ => replacement,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Keeps the durable Frosty index outside the installation directory and
    /// only promotes a completed build's working cache. On failure or cancel
    /// the previous working cache is restored or discarded.
    /// </summary>
    private sealed class ResourceCacheTransaction
    {
        private enum CacheMode
        {
            None,
            SeededFromDurable,
            BackupRuntime
        }

        private readonly bool _enabled;
        private readonly string _runtimeCachePath;
        private readonly string _durableCachePath = string.Empty;
        private readonly string _backupPath;
        private CacheMode _mode;
        private bool _prepared;
        private bool _resolved;

        public ResourceCacheTransaction(
            BuildRequest request,
            string jobDirectory,
            string jobName,
            string runtimeDirectory)
        {
            _runtimeCachePath = Path.Combine(runtimeDirectory, "Caches", "bfv.cache");
            _backupPath = Path.Combine(jobDirectory, jobName + ".seed.cache");
            _enabled = !string.IsNullOrWhiteSpace(request.CacheDirectory) &&
                       !string.IsNullOrWhiteSpace(request.CacheKey);
            if (_enabled)
                _durableCachePath = Path.Combine(request.CacheDirectory, request.CacheKey, "bfv.cache");
        }

        public void Prepare()
        {
            if (!_enabled)
                return;
            _prepared = true;
            try
            {
                var cacheDirectory = Path.GetDirectoryName(_runtimeCachePath)!;
                Directory.CreateDirectory(cacheDirectory);
                if (File.Exists(_durableCachePath))
                {
                    File.Copy(_durableCachePath, _runtimeCachePath, overwrite: true);
                    _mode = CacheMode.SeededFromDurable;
                    Log("资源索引缓存：使用用户缓存。");
                }
                else if (File.Exists(_runtimeCachePath))
                {
                    File.Copy(_runtimeCachePath, _backupPath, overwrite: true);
                    _mode = CacheMode.BackupRuntime;
                    Log("资源索引缓存：保留运行目录缓存。");
                }
                else
                {
                    _mode = CacheMode.None;
                    Log("资源索引缓存：首次建立。");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _mode = CacheMode.None;
                Log("资源索引缓存准备失败（" + ex.GetType().Name + "），本次不使用缓存。");
                TryDeleteFile(_runtimeCachePath);
            }
        }

        public void Commit()
        {
            if (!_enabled || !_prepared || _resolved)
                return;
            string? temporary = null;
            try
            {
                if (!File.Exists(_runtimeCachePath))
                {
                    Log("资源索引缓存：本次没有生成缓存文件。");
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(_durableCachePath)!);
                temporary = _durableCachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.Copy(_runtimeCachePath, temporary, overwrite: true);
                if (File.Exists(_durableCachePath))
                    File.Replace(temporary, _durableCachePath, destinationBackupFileName: null);
                else
                    File.Move(temporary, _durableCachePath);
                Log("资源索引缓存：已保存。");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("资源索引缓存保存失败（" + ex.GetType().Name + "），本次安装结果不受影响。");
            }
            finally
            {
                if (temporary is not null)
                    TryDeleteFile(temporary);
                TryDeleteFile(_backupPath);
                _resolved = true;
            }
        }

        public void Rollback()
        {
            if (!_enabled || !_prepared || _resolved)
                return;
            try
            {
                if (_mode == CacheMode.SeededFromDurable)
                {
                    TryDeleteFile(_runtimeCachePath);
                }
                else if (_mode == CacheMode.BackupRuntime && File.Exists(_backupPath))
                {
                    File.Copy(_backupPath, _runtimeCachePath, overwrite: true);
                }
                else if (_mode == CacheMode.BackupRuntime)
                {
                    TryDeleteFile(_runtimeCachePath);
                }
                else
                {
                    TryDeleteFile(_runtimeCachePath);
                }
                Log("资源索引缓存：已丢弃本次工作缓存。");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("资源索引缓存回退失败（" + ex.GetType().Name + "）。");
            }
            finally
            {
                TryDeleteFile(_backupPath);
                _resolved = true;
            }
        }

        public void Dispose()
        {
            if (!_resolved)
                Rollback();
            else
                TryDeleteFile(_backupPath);
        }
    }

    private sealed class BuilderLogger : ILogger
    {
        public void Log(string message, params object[] args) => Write("信息", message, args);
        public void LogWarning(string message, params object[] args) => Write("警告", message, args);
        public void LogError(string message, params object[] args) => Write("错误", message, args);

        private static void Write(string level, string message, object[] args)
        {
            var progressText = message;
            if (args.Length != 0 && message.StartsWith("progress:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    progressText = string.Format(CultureInfo.InvariantCulture, message, args);
                }
                catch
                {
                    // Fall through to the raw message without affecting the build.
                }
            }
            if (progressText.StartsWith("progress:", StringComparison.OrdinalIgnoreCase))
            {
                if (double.TryParse(
                        progressText.Substring("progress:".Length),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var percent))
                    Program.ReportProgressPercent(percent);
                return;
            }
            var stage = Program.MapProgressStage(message);
            if (stage is not null)
                Program.ReportProgressStage(stage.StepId, stage.Label, stage.Subphase, stage.CanCancel);
            try
            {
                Program.Log(level + "：" + string.Format(message, args));
            }
            catch
            {
                Program.Log(level + "：" + message);
            }
        }
    }

    public sealed class BuildRequest
    {
        public string GamePath { get; set; } = string.Empty;
        public string ModDataName { get; set; } = string.Empty;
        public string[] ModPaths { get; set; } = Array.Empty<string>();
        public string CacheDirectory { get; set; } = string.Empty;
        public string CacheKey { get; set; } = string.Empty;
    }

    public sealed class GameLoaderRequest
    {
        public string GamePath { get; set; } = string.Empty;
    }

    public sealed class BuildResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string ModDataPath { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    private sealed class ProgressStage
    {
        public ProgressStage(string stepId, string label, string? subphase, bool canCancel)
        {
            StepId = stepId;
            Label = label;
            Subphase = subphase;
            CanCancel = canCancel;
        }

        public string StepId { get; }
        public string Label { get; }
        public string? Subphase { get; }
        public bool CanCancel { get; }
    }

    private sealed class ProgressPayload
    {
        public string StepId { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Subphase { get; set; } = string.Empty;
        public double? Percent { get; set; }
        public bool CanCancel { get; set; }
    }
}
