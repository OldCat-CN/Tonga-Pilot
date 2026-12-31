using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;
using Frosty.Core;
using Frosty.ModSupport;
using FrostySdk;
using FrostySdk.Interfaces;

namespace TongaPilot.FrostyBuilder;

internal static class Program
{
    private static string _runtimeDirectory = string.Empty;
    private static string _logPath = string.Empty;
    private static string _progressPath = string.Empty;
    private static string _progressStage = string.Empty;
    private static double? _progressPercent;
    private static string _lastProgressStage = string.Empty;
    private static int? _lastProgressPercent;
    private static Mutex? _buildMutex;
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

        if (args.Length != 1)
            return 2;

        var requestPath = Path.GetFullPath(args[0]);
        var requestDirectory = Path.GetDirectoryName(requestPath)!;
        var resultPath = Path.Combine(requestDirectory, Path.GetFileNameWithoutExtension(requestPath) + ".result.json");
        var error = string.Empty;
        BuildRequest? request = null;

        try
        {
            _runtimeDirectory = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var jobName = Path.GetFileNameWithoutExtension(requestPath);
            _logPath = Path.Combine(requestDirectory, jobName + ".log");
            _progressPath = Path.Combine(requestDirectory, jobName + ".progress");
            Directory.SetCurrentDirectory(_runtimeDirectory);
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

            request = ReadRequest(requestPath);
            ValidateRequest(request);
            AcquireBuildLock(request);
            EnsureSafeSupportAssembly();
            ReportProgressStage("正在读取 BFV 游戏资源…");
            Log("正在读取 BFV 游戏资源。");
            RunBuilder(request);

            var outputDataPath = Path.Combine(request.GamePath, "ModData", request.ModDataName, "Data");
            if (!File.Exists(Path.Combine(outputDataPath, "layout.toc")))
                throw new InvalidDataException("Frosty 未生成有效的游戏数据清单。");
            if (!File.Exists(Path.Combine(outputDataPath, "initfs_Win32")))
                throw new InvalidDataException("Frosty 未生成 BFV 初始化数据。");

            WriteResult(resultPath, new BuildResult
            {
                Success = true,
                ModDataPath = Path.Combine(request.GamePath, "ModData", request.ModDataName)
            });
            ReportProgressStage("MOD 构建完成。");
            ReportProgressPercent(100);
            Log("MOD 构建完成。");
            return 0;
        }
        catch (Exception ex)
        {
            error = ex is AggregateException
                ? "Frosty MOD 资源处理失败，请检查 MOD 与当前 BFV 游戏数据是否匹配。"
                : ex.GetBaseException().Message;
            error = SanitizeDiagnostic(error, request);
            Log("构建失败：" + error);
            LogExceptionDetails(ex, request);
            try
            {
                WriteResult(resultPath, new BuildResult { Success = false, Error = error });
            }
            catch
            {
                // The parent process also checks the exit code and log.
            }
            return 1;
        }
        finally
        {
            ReleaseBuildLock();
        }
    }

    private static string? MapProgressStage(string message)
    {
        var text = message.Trim();
        if (text.StartsWith("Loading Mods", StringComparison.OrdinalIgnoreCase))
            return "正在读取 MOD 文件…";
        if (text.StartsWith("Initializing Resources", StringComparison.OrdinalIgnoreCase))
            return "正在初始化游戏资源…";
        if (text.StartsWith("Loading Catalogs", StringComparison.OrdinalIgnoreCase))
            return "正在加载资源目录…";
        if (text.StartsWith("Loading bfv.cache", StringComparison.OrdinalIgnoreCase))
            return "正在读取游戏缓存…";
        if (text.StartsWith("Loading Data From Manifest", StringComparison.OrdinalIgnoreCase))
            return "正在读取游戏数据清单…";
        if (text.StartsWith("Writing to cache", StringComparison.OrdinalIgnoreCase))
        {
            if (text.IndexOf("Superbundles", StringComparison.OrdinalIgnoreCase) >= 0)
                return "正在写入缓存：超级包…";
            if (text.IndexOf("(Bundles)", StringComparison.OrdinalIgnoreCase) >= 0)
                return "正在写入缓存：资源包…";
            if (text.IndexOf("(EBX)", StringComparison.OrdinalIgnoreCase) >= 0)
                return "正在写入缓存：EBX 数据…";
            if (text.IndexOf("(RES)", StringComparison.OrdinalIgnoreCase) >= 0)
                return "正在写入缓存：资源…";
            if (text.IndexOf("(CHUNK)", StringComparison.OrdinalIgnoreCase) >= 0)
                return "正在写入缓存：块数据…";
            return "正在准备构建缓存…";
        }
        if (text.StartsWith("Applying Handlers", StringComparison.OrdinalIgnoreCase))
            return "正在应用资源处理器…";
        if (text.StartsWith("Cleaning Up ModData", StringComparison.OrdinalIgnoreCase))
            return "正在清理旧 MOD 数据…";
        if (text.StartsWith("Creating ModData", StringComparison.OrdinalIgnoreCase))
            return "正在创建 MOD 数据…";
        if (text.StartsWith("Applying Mods", StringComparison.OrdinalIgnoreCase))
            return "正在写入 MOD 资源…";
        if (text.StartsWith("Writing Manifest", StringComparison.OrdinalIgnoreCase))
            return "正在写入 MOD 清单…";
        if (text.StartsWith("Writing Archive Data", StringComparison.OrdinalIgnoreCase))
            return "正在写入归档数据…";
        if (text.StartsWith("Applied Mods", StringComparison.OrdinalIgnoreCase))
            return "MOD 资源已写入，正在完成构建…";
        if (text.StartsWith("Launching Game", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Done", StringComparison.OrdinalIgnoreCase))
            return "正在完成构建…";
        return null;
    }

    private static void ReportProgressStage(string stage)
    {
        lock (ProgressGate)
        {
            if (string.Equals(_progressStage, stage, StringComparison.Ordinal))
                return;
            _progressStage = stage;
            _progressPercent = null;
            _lastProgressStage = stage;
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
            if (_progressStage.Length == 0 ||
                (string.Equals(_lastProgressStage, _progressStage, StringComparison.Ordinal) &&
                 _lastProgressPercent == rounded))
                return;
            _progressPercent = percent;
            _lastProgressStage = _progressStage;
            _lastProgressPercent = rounded;
            WriteProgressLocked();
        }
    }

    private static void WriteProgressLocked()
    {
        if (_progressPath.Length == 0)
            return;
        try
        {
            var temp = _progressPath + ".tmp";
            var text = _progressStage + "\n" +
                       (_progressPercent is double percent
                           ? percent.ToString("0.##", CultureInfo.InvariantCulture)
                           : string.Empty);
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
                throw new InvalidOperationException("另一个 MOD 构建任务正在写入相同数据，请等待其完成后重试。");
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
            throw new InvalidDataException("Frosty 自动启动尚未禁用，已停止构建以避免绕过启动器的 EAAC 处理。");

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
            throw new InvalidDataException("Frosty 游戏目录写入逻辑尚未禁用，已停止构建以避免修改 BFV 的 CryptBase.dll 或 bcrypt.dll。");
        Log("已确认 Frosty 不会启动 BFV 或修改游戏目录中的 CryptBase.dll / bcrypt.dll。");
    }

    private static void RunBuilder(BuildRequest request)
    {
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
                    "Frosty 无法完成 MOD 数据生成。请关闭 BFV，并允许 MOD 构建组件以管理员权限运行。若仍失败，请检查游戏磁盘是否支持创建符号链接。");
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

        var typeLibrary = typeof(ProfilesLibrary).Assembly.GetType("FrostySdk.TypeLibrary")
                          ?? throw new InvalidOperationException("Frosty 类型库不可用。");
        typeLibrary.GetMethod("Initialize", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { false });

        var pluginManager = new PluginManager(logger, PluginManagerType.ModManager);
        typeof(App).GetField("PluginManager", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, pluginManager);
        typeof(App).GetField("Logger", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, logger);
        pluginManager.Initialize();

        ProfilesLibrary.Initialize(pluginManager.Profiles);
        if (!ProfilesLibrary.Initialize("bfv"))
            throw new InvalidOperationException("没有找到 Frosty 的 BFV 支持配置。");
    }

    private static BuildRequest ReadRequest(string path)
    {
        if (new FileInfo(path).Length > 128 * 1024)
            throw new InvalidDataException("MOD 构建请求文件过大。");

        var serializer = new JavaScriptSerializer { MaxJsonLength = 256 * 1024 };
        return serializer.Deserialize<BuildRequest>(File.ReadAllText(path, Encoding.UTF8))
               ?? throw new InvalidDataException("MOD 构建请求无效。");
    }

    private static void ValidateRequest(BuildRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.GamePath) ||
            string.IsNullOrWhiteSpace(request.ModDataName) ||
            request.ModPaths is null || request.ModPaths.Length is 0 or > 256)
            throw new InvalidDataException("MOD 构建请求缺少必要信息。");

        request.GamePath = Path.GetFullPath(request.GamePath);
        if (File.Exists(request.GamePath) &&
            string.Equals(Path.GetFileName(request.GamePath), "bfv.exe", StringComparison.OrdinalIgnoreCase))
            request.GamePath = Path.GetDirectoryName(request.GamePath)!;
        if (!Directory.Exists(request.GamePath) || !File.Exists(Path.Combine(request.GamePath, "bfv.exe")))
            throw new FileNotFoundException("找不到 BFV 游戏程序。");
        if (request.ModDataName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            request.ModDataName is "." or "..")
            throw new InvalidDataException("MOD 数据目录名称无效。");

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

    private static Assembly? ResolveAssembly(object? sender, ResolveEventArgs args)
    {
        var assemblyName = new AssemblyName(args.Name).Name;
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
                Program.ReportProgressStage(stage);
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
    }

    public sealed class BuildResult
    {
        public bool Success { get; set; }
        public string ModDataPath { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }
}
