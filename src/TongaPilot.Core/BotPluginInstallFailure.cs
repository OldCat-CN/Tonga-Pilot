namespace TongaPilot.Core;

public enum BotPluginInstallFailureKind
{
    Unknown,
    FileInUse,
    AccessDenied,
    RollbackFailed,
    FileSystemError
}

public static class BotPluginInstallFailureClassifier
{
    public static BotPluginInstallFailureKind Classify(Exception exception)
    {
        var failures = Flatten(exception).ToArray();
        if (failures.Any(IsRollbackFailure))
            return BotPluginInstallFailureKind.RollbackFailed;
        if (failures.Any(IsFileInUse))
            return BotPluginInstallFailureKind.FileInUse;
        if (failures.Any(x => x is UnauthorizedAccessException))
            return BotPluginInstallFailureKind.AccessDenied;
        if (failures.Any(x => x is IOException))
            return BotPluginInstallFailureKind.FileSystemError;
        return BotPluginInstallFailureKind.Unknown;
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                    pending.Push(inner);
            }
            else if (current.InnerException is not null)
            {
                pending.Push(current.InnerException);
            }
        }
    }

    private static bool IsRollbackFailure(Exception exception) =>
        exception.Message.Contains("installation failed and rollback also failed", StringComparison.OrdinalIgnoreCase) ||
        exception.Message.Contains("安装失败且回滚也失败", StringComparison.OrdinalIgnoreCase);

    private static bool IsFileInUse(Exception exception)
    {
        if (exception is not IOException && exception is not UnauthorizedAccessException)
            return false;
        var message = exception.Message;
        return message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("另一个进程正在使用", StringComparison.OrdinalIgnoreCase) ||
               (message.Contains("另一个进程", StringComparison.OrdinalIgnoreCase) &&
                message.Contains("使用", StringComparison.OrdinalIgnoreCase));
    }
}
