using System;

namespace TongaPilot.Core;

/// <summary>
/// One console response pushed by the TONGA runtime. The runtime answers
/// console/settings commands with <c>consoleval</c> and reports rejected
/// commands with <c>error</c>; both carry <c>m_Value</c>. Values stay in
/// memory and are never written to the launcher log because a user-entered
/// console command may contain sensitive data.
/// </summary>
public sealed class RuntimeConsoleFeedback
{
    private RuntimeConsoleFeedback(DateTimeOffset capturedAt, string command, string? value)
    {
        CapturedAt = capturedAt;
        Command = command;
        Value = value;
    }

    public DateTimeOffset CapturedAt { get; }
    public string Command { get; }
    public string? Value { get; }
    public bool IsError => string.Equals(Command, "error", StringComparison.Ordinal);

    public static bool TryCreate(RconMessage? message, out RuntimeConsoleFeedback feedback)
    {
        feedback = null!;
        if (message is null)
            return false;

        var command = message.Command;
        if (!string.Equals(command, "consoleval", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(command, "error", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        feedback = new RuntimeConsoleFeedback(
            DateTimeOffset.Now,
            command!.ToLowerInvariant(),
            message.Payload.GetString("m_Value"));
        return true;
    }
}
