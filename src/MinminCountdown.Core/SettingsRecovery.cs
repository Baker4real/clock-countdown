namespace MinminCountdown.Core;

public enum SettingsRecoveryDecision
{
    RecoverBackup,
    Exit
}

public sealed record SettingsRecoveryPrompt(
    int BackupGeneration,
    DateTimeOffset BackupLastWriteTimeUtc);

public class SettingsRecoveryException : IOException
{
    public SettingsRecoveryException(string message)
        : base(message)
    {
    }

    public SettingsRecoveryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class SettingsRecoveryDeclinedException : SettingsRecoveryException
{
    public SettingsRecoveryDeclinedException()
        : base("设置恢复已取消，应用将退出且不会写入设置。")
    {
    }
}

public sealed class SettingsRecoveryUnavailableException : SettingsRecoveryException
{
    public SettingsRecoveryUnavailableException(Exception innerException)
        : base("设置无法读取或校验失败，且没有可用备份。\n应用将退出，不会更改设置。", innerException)
    {
    }
}
