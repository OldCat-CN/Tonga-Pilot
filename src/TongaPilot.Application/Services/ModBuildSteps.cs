namespace TongaPilot.Application.Services;

/// <summary>
/// Ordered user-facing installation steps. The Frosty helper reports the same
/// identifiers through its progress file; labels stay localizable in the UI.
/// </summary>
public static class ModBuildSteps
{
    public const string Verify = "verify";
    public const string Permission = "permission";
    public const string Prepare = "prepare";
    public const string LoadResources = "load-resources";
    public const string IndexResources = "index-resources";
    public const string WriteResourceCache = "write-resource-cache";
    public const string LoadMods = "load-mods";
    public const string ApplyHandlers = "apply-handlers";
    public const string CreateModData = "create-moddata";
    public const string ApplyMods = "apply-mods";
    public const string WriteArchive = "write-archive";
    public const string Activate = "activate";

    public static IReadOnlyList<OperationStepDefinition> All { get; } = new[]
    {
        new OperationStepDefinition(Verify, "校验 MOD 与游戏资源"),
        new OperationStepDefinition(Permission, "等待管理员权限"),
        new OperationStepDefinition(Prepare, "准备安装环境"),
        new OperationStepDefinition(LoadResources, "初始化并加载游戏资源"),
        new OperationStepDefinition(IndexResources, "建立资源索引"),
        new OperationStepDefinition(WriteResourceCache, "写入资源索引缓存"),
        new OperationStepDefinition(LoadMods, "读取 MOD 内容"),
        new OperationStepDefinition(ApplyHandlers, "应用资源处理器"),
        new OperationStepDefinition(CreateModData, "创建 ModData"),
        new OperationStepDefinition(ApplyMods, "应用 MOD 资源"),
        new OperationStepDefinition(WriteArchive, "写入归档与清单"),
        new OperationStepDefinition(Activate, "校验并安装"),
    };

    public static int IndexOf(string? stepId)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            return -1;
        for (var index = 0; index < All.Count; index++)
        {
            if (string.Equals(All[index].Id, stepId, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }
}
