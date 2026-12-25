using System.Diagnostics;
using System.Text;
using MinminCountdown.WindowVerification;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private sealed record BatchEchoPayload(bool Ok, string Message);

    private static (string ExecutablePath, string[] PrefixArgs) ResolveSelfExecutableForBatchTests()
    {
        var (exePath, prefix) = IsolatedBatchProcess.ResolveCurrentExecutable();
        if (exePath is null)
        {
            throw new VerificationException("无法解析当前 Verification 进程可执行路径。");
        }

        return (exePath, prefix.ToArray());
    }

    private static bool IsProcessAliveByPid(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void VerifyIsolatedBatchProcessPositiveControl()
    {
        var (exePath, prefix) = ResolveSelfExecutableForBatchTests();
        var args = prefix.Concat(["batch-watchdog-probe", "--mode", "echo"]).ToArray();
        using var batch = IsolatedBatchProcess.Start(
            "echo",
            exePath,
            args,
            Environment.CurrentDirectory,
            useIsolatedDesktop: true,
            timeoutSeconds: 30,
            watchdogPollIntervalMs: 200);
        var payload = batch.WaitAndReadResult<BatchEchoPayload>();
        Equal(true, payload.Ok, "正常子批返回 Ok=true");
        Equal("isolated-batch-ok", payload.Message, "正常子批返回预期 JSON 负载");
        Equal(0, batch.CrashDialogDismissals.Count, "正常子批不触发崩溃对话框看门狗");
    }

    private static void VerifyIsolatedBatchProcessJobObjectKillsChildOnParentAbort()
    {
        WithTemporaryDirectory(tempDir =>
        {
            var (exePath, prefix) = ResolveSelfExecutableForBatchTests();
            var childPidFile = Path.Combine(tempDir, "grandchild.pid");
            var parentArgs = prefix
                .Concat(["batch-watchdog-probe", "--mode", "job-parent", "--child-pid-file", childPidFile])
                .ToArray();

            var psi = new ProcessStartInfo(exePath)
            {
                WorkingDirectory = Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            foreach (var arg in parentArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            using var parent = Process.Start(psi)
                ?? throw new VerificationException("无法启动 Job Object 父进程探针。");
            int grandchildPid = -1;
            try
            {
                var deadline = Stopwatch.StartNew();
                while (deadline.Elapsed.TotalSeconds < 15 && !parent.HasExited)
                {
                    if (File.Exists(childPidFile))
                    {
                        var text = File.ReadAllText(childPidFile, Encoding.UTF8).Trim();
                        if (int.TryParse(text, out var parsed) && parsed > 0)
                        {
                            grandchildPid = parsed;
                            break;
                        }
                    }

                    Thread.Sleep(50);
                }

                if (grandchildPid <= 0)
                {
                    var stderr = parent.HasExited ? parent.StandardError.ReadToEnd() : "<running>";
                    throw new VerificationException($"Job Object 父进程未在 15s 内启动孙进程：stderr={stderr}");
                }

                Equal(true, IsProcessAliveByPid(grandchildPid), "父进程中止前孙进程在 Job 内存活");

                // 仅强杀父进程本身（不杀进程树），验证 OS 内核通过 JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE 自动回收孙进程。
                parent.Kill(entireProcessTree: false);
                Equal(true, parent.WaitForExit(5000), "父进程已被强杀");

                var orphanDeadline = Stopwatch.StartNew();
                while (IsProcessAliveByPid(grandchildPid) && orphanDeadline.Elapsed.TotalSeconds < 5)
                {
                    Thread.Sleep(50);
                }

                Equal(false, IsProcessAliveByPid(grandchildPid), "父进程异常中止后 Job Object 立即销毁子进程不留孤儿");
            }
            finally
            {
                try
                {
                    if (!parent.HasExited)
                    {
                        parent.Kill(entireProcessTree: true);
                        parent.WaitForExit(5000);
                    }
                }
                catch
                {
                }

                if (grandchildPid > 0 && IsProcessAliveByPid(grandchildPid))
                {
                    try
                    {
                        using var leaked = Process.GetProcessById(grandchildPid);
                        leaked.Kill(entireProcessTree: true);
                    }
                    catch
                    {
                    }
                }
            }
        });
    }

    private static void VerifyIsolatedBatchProcessCrashDialogWatchdogDismissesWithoutHanging()
    {
        var (exePath, prefix) = ResolveSelfExecutableForBatchTests();
        var args = prefix.Concat(["batch-watchdog-probe", "--mode", "crash-dialog"]).ToArray();
        var watch = Stopwatch.StartNew();
        using var batch = IsolatedBatchProcess.Start(
            "crash-probe",
            exePath,
            args,
            Environment.CurrentDirectory,
            useIsolatedDesktop: true,
            timeoutSeconds: 30,
            watchdogPollIntervalMs: 150);
        var exitCode = batch.WaitForExit();
        watch.Stop();
        var stderr = batch.ReadStderr();

        Equal(IsolatedBatchProcess.CrashDialogExitCode, exitCode, $"崩溃对话框看门狗退出码（stderr={stderr}）");
        Equal(true, watch.Elapsed.TotalSeconds < 15, $"崩溃对话框应在 15s 内被看门狗清理而非挂死（实际 {watch.Elapsed.TotalSeconds:F2}s）");
        Equal(true, batch.CrashDialogDismissals.Count >= 1, "看门狗记录结构化对话框清除遥测");
        Equal(
            true,
            batch.CrashDialogDismissals[0].Title.Contains("IsolatedBatchWatchdogProbe has stopped working", StringComparison.Ordinal),
            "遥测记录崩溃对话框标题");
        Equal(
            true,
            batch.CrashDialogDismissals[0].Body.Contains("Error launching CrashSender.exe", StringComparison.Ordinal),
            "遥测记录崩溃对话框正文");
        Equal(
            true,
            stderr.Contains("IsolatedBatchWatchdogProbe has stopped working", StringComparison.Ordinal) &&
            stderr.Contains("Error launching CrashSender.exe", StringComparison.Ordinal),
            "stderr 写入崩溃对话框诊断遥测");
    }

    private static void VerifyIsolatedBatchProcessTimeoutTerminatesHungJob()
    {
        var (exePath, prefix) = ResolveSelfExecutableForBatchTests();
        var args = prefix.Concat(["batch-watchdog-probe", "--mode", "sleep"]).ToArray();
        var watch = Stopwatch.StartNew();
        using var batch = IsolatedBatchProcess.Start(
            "timeout-probe",
            exePath,
            args,
            Environment.CurrentDirectory,
            useIsolatedDesktop: true,
            timeoutSeconds: 1,
            watchdogPollIntervalMs: 200);
        var pid = batch.ProcessId;
        var exitCode = batch.WaitForExit();
        watch.Stop();
        var stderr = batch.ReadStderr();

        Equal(IsolatedBatchProcess.TimeoutExitCode, exitCode, "超时子批退出码为 124");
        Equal(true, watch.Elapsed.TotalSeconds < 10, $"超时子批应在短时间内终止（实际 {watch.Elapsed.TotalSeconds:F2}s）");
        Equal(false, IsProcessAliveByPid(pid), "超时终止后子进程不留孤儿");
        Equal(true, stderr.Contains("超过 1s 上限", StringComparison.Ordinal), "超时写入 stderr 诊断");
    }
}
