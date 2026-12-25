using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal sealed record VerificationResult(string Name, bool Success, string? Error);

internal sealed record ExpectedCountdown(
    string Id,
    string Name,
    string TargetUtc,
    IReadOnlyList<string> TagIds);

internal sealed record ExpectedPreferences(
    string DisplayPrecision,
    decimal MonthlySalary,
    string WorkStart,
    string WorkEnd);

internal sealed class FixedGuidSource : IGuidSource
{
    private readonly Guid _value;

    public FixedGuidSource(Guid value)
    {
        _value = value;
    }

    public Guid NewGuid() => _value;
}

internal sealed class FixedClock : IClock
{
    public FixedClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; }
}

internal sealed class CountingClock : IClock
{
    private readonly DateTimeOffset _utcNow;

    public CountingClock(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public int ReadCount { get; private set; }

    public DateTimeOffset UtcNow
    {
        get
        {
            ReadCount++;
            return _utcNow;
        }
    }
}

internal sealed class SettableClock : IClock
{
    public SettableClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; set; }
}

internal sealed class SettableCountingClock : IClock
{
    private DateTimeOffset _utcNow;

    public SettableCountingClock(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public int ReadCount { get; private set; }

    public DateTimeOffset UtcNow
    {
        get
        {
            ReadCount++;
            return _utcNow;
        }
        set => _utcNow = value;
    }
}

internal sealed class ReadbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private bool _mainWasReplaced;

    public ReadbackFailingSettingsFileOperations(string settingsPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
    }

    public bool ReadbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path)
    {
        if (_mainWasReplaced &&
            !ReadbackFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            ReadbackFailureInjected = true;
            throw new IOException("Injected recovery readback failure.");
        }

        return File.ReadAllText(path, Utf8NoBom);
    }

    public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(Path.GetFullPath(destinationPath), _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            _mainWasReplaced = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class SaveRollbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private readonly string _backupTwoPath;

    public SaveRollbackFailingSettingsFileOperations(string settingsPath, string backupTwoPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
        _backupTwoPath = Path.GetFullPath(backupTwoPath);
    }

    public bool CommitFailureInjected { get; private set; }

    public bool RollbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);

    public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (!CommitFailureInjected &&
            string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            CommitFailureInjected = true;
            throw new IOException("Injected main settings commit failure.");
        }

        if (CommitFailureInjected &&
            !RollbackFailureInjected &&
            string.Equals(fullDestinationPath, _backupTwoPath, StringComparison.OrdinalIgnoreCase) &&
            fullSourcePath.EndsWith(".backup2.rollback", StringComparison.OrdinalIgnoreCase))
        {
            RollbackFailureInjected = true;
            throw new IOException("Injected backup 2 rollback failure.");
        }

        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class RecoveryRollbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private bool _mainWasReplaced;

    public RecoveryRollbackFailingSettingsFileOperations(string settingsPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
    }

    public bool EvidenceReadFailureInjected { get; private set; }

    public bool ReadbackFailureInjected { get; private set; }

    public bool RollbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path)
    {
        if (_mainWasReplaced &&
            !ReadbackFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            ReadbackFailureInjected = true;
            throw new IOException("Injected recovery readback failure.");
        }

        return File.ReadAllText(path, Utf8NoBom);
    }

    public byte[] ReadFileBytes(string path)
    {
        if (!_mainWasReplaced &&
            !EvidenceReadFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            EvidenceReadFailureInjected = true;
            throw new IOException("Injected damaged-main evidence read failure.");
        }

        return File.ReadAllBytes(path);
    }

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (_mainWasReplaced &&
            !RollbackFailureInjected &&
            string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            fullSourcePath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            RollbackFailureInjected = true;
            throw new IOException("Injected original-main rollback failure.");
        }

        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            _mainWasReplaced = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class AclDeniedSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private readonly string _deniedDirectoryPrefix;
    private readonly bool _denyWholeDirectory;
    private bool _denialActive = true;

    public AclDeniedSettingsFileOperations(string settingsPath, bool denyWholeDirectory)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
        _denyWholeDirectory = denyWholeDirectory;
        _deniedDirectoryPrefix =
            (Path.GetDirectoryName(_settingsPath)
                ?? throw new VerificationException("ACL 拒绝替身缺少设置父目录。")) +
            Path.DirectorySeparatorChar;
    }

    public bool DenialClearedByReplace { get; private set; }

    public SettingsPathState GetPathState(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings path state probe.")
            : GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings read.")
            : File.ReadAllText(path, Utf8NoBom);

    public byte[] ReadFileBytes(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings bytes read.")
            : File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(Path.GetFullPath(destinationPath), _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            // 替换生成的新主文件继承父目录 ACL，恢复后原文件级拒绝不再存在。
            _denialActive = false;
            DenialClearedByReplace = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private bool IsDenied(string path)
    {
        if (!_denialActive)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(path);
        if (_denyWholeDirectory)
        {
            return fullPath.StartsWith(_deniedDirectoryPrefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(fullPath, _settingsPath, StringComparison.OrdinalIgnoreCase);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class AccessDeniedPathStateSettingsFileOperations : ISettingsFileOperations
{
    public SettingsPathState GetPathState(string path) =>
        throw new UnauthorizedAccessException("Injected settings path access denial.");

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) =>
        throw new UnauthorizedAccessException("Injected settings read access denial.");

    public byte[] ReadFileBytes(string path) =>
        throw new UnauthorizedAccessException("Injected settings bytes access denial.");

    public DateTime GetLastWriteTimeUtc(string path) => throw Unexpected();

    public void WriteUtf8NoBomText(string path, string content) => throw Unexpected();

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => throw Unexpected();

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) => throw Unexpected();

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors) => throw Unexpected();

    public void DeleteFile(string path) => throw Unexpected();

    public void CreateDirectory(string path) => throw Unexpected();

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content) => throw Unexpected();

    private static VerificationException Unexpected() =>
        new("Access denied path-state probe unexpectedly continued into file operations.");
}

internal sealed class VerificationException : Exception
{
    public VerificationException(string message)
        : base(message)
    {
    }
}
