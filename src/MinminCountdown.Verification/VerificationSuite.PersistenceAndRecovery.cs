using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifySaveWritesUtf8NoBom()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var settings = SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings;
            new SettingsStore().Save(settingsPath, settings);

            var content = File.ReadAllBytes(settingsPath);
            Equal(false, HasUtf8Bom(content), "UTF-8 BOM");
            Equal(false, File.Exists(settingsPath + ".tmp"), "临时文件残留");
            using var document = JsonDocument.Parse(content);
            Equal(11, document.RootElement.GetProperty("schemaVersion").GetInt32(), "保存后的 schemaVersion");
            Equal("版本七便签", document.RootElement.GetProperty("notes")[0].GetProperty("text").GetString(), "便签正文");
        });
    }

    private static void VerifyStartupRestoresV10AndV11BackupsPreservingOrder()
    {
        // 1. 损坏主设置从 v10 backup1 恢复：迁移到 v11 且保留全部倒计时、便签、规则和提醒状态。
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{corrupt-main", new UTF8Encoding(false));
            File.WriteAllText(settingsPath + ".backup1", SettingsFixtures.VersionTen, new UTF8Encoding(false));

            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    Equal(1, prompt.BackupGeneration, "从 v10 backup1 恢复");
                    return SettingsRecoveryDecision.RecoverBackup;
                });
            Equal(11, loaded.SourceSchemaVersion, "恢复后回读主设置为 v11");
            Equal(CountdownOrderMode.ByDeadline, loaded.Settings.CountdownOrderMode, "v10 备份恢复默认按截止时间排序");
            Equal("countdown-v10", loaded.Settings.Countdowns.Single().Id, "v10 备份恢复保留倒计时");
            Equal("note-v10", loaded.Settings.Notes.Single().Id, "v10 备份恢复保留便签");
            Equal(2, loaded.Settings.ReminderStates.Count, "v10 备份恢复保留提醒状态");
            Equal(SettingsRecoveryOutcome.RestoredWithOriginalPreserved, loaded.Recovery, "v10 备份恢复另存原文件");
        });

        // 2. 损坏主设置跳过非法 v11 backup1 并从合法 v11 backup2 恢复自定义排序与全部数据。
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{corrupt-main", new UTF8Encoding(false));
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "missing-id"
                      ]
                    """,
                    StringComparison.Ordinal),
                new UTF8Encoding(false));
            File.WriteAllText(settingsPath + ".backup2", SettingsFixtures.VersionElevenCustomOrder, new UTF8Encoding(false));

            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    Equal(2, prompt.BackupGeneration, "跳过非法 v11 backup1 改用合法 v11 backup2");
                    return SettingsRecoveryDecision.RecoverBackup;
                });
            Equal(11, loaded.SourceSchemaVersion, "v11 备份恢复后版本");
            Equal(CountdownOrderMode.Custom, loaded.Settings.CountdownOrderMode, "v11 备份恢复保留自定义排序模式");
            SequenceEqual(
                ["Countdown-Later", "Countdown-Sooner"],
                loaded.Settings.CustomCountdownOrderIds,
                "v11 备份恢复保留自定义顺序");
            SequenceEqual(
                ["Countdown-Sooner", "Countdown-Later", "Countdown-Expired"],
                loaded.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "v11 备份恢复保留基础倒计时存储顺序");
        });
    }

    private static void VerifyFirstSaveRetriesTransientTemporaryFileLock()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var temporaryPath = settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, "stale");
            WhileHeldLikeRealtimeScan(
                temporaryPath,
                TimeSpan.FromMilliseconds(100),
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty));

            Equal(
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                File.ReadAllText(settingsPath, new UTF8Encoding(false)),
                "首次保存后的主设置");
            Equal(false, File.Exists(temporaryPath), "临时文件残留");
        });
    }

    private static void VerifySaveWaitsOutScanLocksBeyondShortRetry()
    {
        // 2026-10-14 构建后连跑 BaselineGenerate 两次失败：扫描占用超过旧的约 200 ms 重试，
        // 首次保存的改名与后续保存的主替换都会撞上。600 ms 是旧预算的三倍，仍在新预算之内。
        var scanHold = TimeSpan.FromMilliseconds(600);
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var temporaryPath = settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, "stale");
            WhileHeldLikeRealtimeScan(
                temporaryPath,
                scanHold,
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty));

            Equal(
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                File.ReadAllText(settingsPath, new UTF8Encoding(false)),
                "长占用后首次保存的主设置");
            Equal(false, File.Exists(temporaryPath), "长占用后临时文件残留");
        });

        // 被扫描的主设置挡住替换（共享冲突）；被扫描的旧 backup 1 无法被转存覆盖（ERROR_UNABLE_TO_REMOVE_REPLACED）。
        foreach (var (heldSuffix, subject) in new[] { ("", "主设置"), (".backup1", "backup 1") })
        {
            WithTemporaryDirectory(directory =>
            {
                var settingsPath = Path.Combine(directory, "settings.json");
                File.WriteAllBytes(settingsPath, CanonicalSettingsBytesWithSalary(200m));
                File.WriteAllBytes(settingsPath + ".backup1", CanonicalSettingsBytesWithSalary(100m));
                WhileHeldLikeRealtimeScan(
                    settingsPath + heldSuffix,
                    scanHold,
                    () => new SettingsStore().Save(
                        settingsPath,
                        CountdownSettings.Empty with
                        {
                            Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 300m }
                        }));

                var store = new SettingsStore();
                Equal(300m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, $"{subject}长占用后的主设置");
                Equal(
                    200m,
                    store.Load(settingsPath + ".backup1").Settings.Preferences.MonthlySalary,
                    $"{subject}长占用后的 backup 1");
                Equal(
                    100m,
                    store.Load(settingsPath + ".backup2").Settings.Preferences.MonthlySalary,
                    $"{subject}长占用后的 backup 2");
                foreach (var artifactSuffix in new[] { ".tmp", ".backup2.tmp", ".backup2.rollback" })
                {
                    Equal(false, File.Exists(settingsPath + artifactSuffix), $"{subject}长占用后 {artifactSuffix} 残留");
                }
            });
        }
    }

    private static void VerifySaveLockFailureNamesOperationAndPaths()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            var candidate = SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings;

            // 占用持续到保存放弃。系统给 File.Replace / File.Move 的共享冲突消息不带路径，诊断必须自己写明操作和文件。
            IOException failure;
            var elapsed = Stopwatch.StartNew();
            using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                failure = Throws<IOException>(
                    () => new SettingsStore().Save(settingsPath, candidate),
                    "扫描占用持续到放弃的主替换");
            }

            elapsed.Stop();
            Equal(
                true,
                failure.Message.StartsWith(
                    $"设置文件替换失败：{settingsPath}.tmp → {settingsPath}，原文件转存为 {backupOnePath}（",
                    StringComparison.Ordinal),
                $"保存失败消息写明操作和路径（实际：{failure.Message}）");
            Equal(false, failure.Message.Contains("版本七便签", StringComparison.Ordinal), "保存失败消息不含设置正文");
            Equal(unchecked((int)0x80070020), failure.HResult, "保存失败保留共享冲突 HRESULT");
            Equal(true, elapsed.Elapsed < TimeSpan.FromSeconds(5), "持续占用时保存在其他写入方的 5 秒互斥等待内放弃");
            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "放弃后主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "放弃后 backup 1");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "放弃后还原的 backup 2");
            foreach (var artifactSuffix in new[] { ".tmp", ".backup2.tmp", ".backup2.rollback" })
            {
                Equal(false, File.Exists(settingsPath + artifactSuffix), $"放弃后 {artifactSuffix} 残留");
            }
        });
    }

    private static void WhileHeldLikeRealtimeScan(string path, TimeSpan hold, Action action)
    {
        // 模拟实时扫描：外部句柄共享读写但不共享删除，覆盖写入仍成功，改名、替换和删除在释放前遇到共享冲突。
        var scanner = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var release = Task.Delay(hold).ContinueWith(_ => scanner.Dispose(), TaskScheduler.Default);
        try
        {
            ThrowsAny<IOException, UnauthorizedAccessException>(
                () => File.Move(path, path + ".probe"),
                "外部句柄阻止改名");
            action();
        }
        finally
        {
            release.Wait();
        }
    }

    private static void VerifySaveKeepsTwoPriorLegalGenerations()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore();
            var first = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 1000m }
            };
            var second = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 2000m }
            };
            var third = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 3000m }
            };

            store.Save(settingsPath, first);
            store.Save(settingsPath, second);
            store.Save(settingsPath, third);

            Equal(3000m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, "当前主设置");
            Equal(
                2000m,
                store.Load(settingsPath + ".backup1").Settings.Preferences.MonthlySalary,
                "backup 1");
            Equal(
                1000m,
                store.Load(settingsPath + ".backup2").Settings.Preferences.MonthlySalary,
                "backup 2");
        });
    }

    private static void VerifyStartupPrefersMissingOrStrictValidMain()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore();
            var promptCount = 0;
            var firstRun = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    throw new VerificationException("首次运行不应提供恢复候选。");
                });
            Equal(0, firstRun.Settings.Countdowns.Count, "首次运行空倒计时");
            Equal(0, firstRun.Settings.Notes.Count, "首次运行空便签");
            Equal(SettingsRecoveryOutcome.None, firstRun.Recovery, "首次运行没有恢复结果");

            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings),
                new UTF8Encoding(false));
            store.Save(settingsPath, CountdownSettings.Empty);
            var loaded = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    throw new VerificationException("合法主设置不应提供恢复候选。");
                });

            Equal(0, promptCount, "恢复提示次数");
            Equal(0, loaded.Settings.Countdowns.Count, "合法空主设置优先于非空备份");
            Equal(0, loaded.Settings.Notes.Count, "合法空主设置便签");
            Equal(SettingsRecoveryOutcome.None, loaded.Recovery, "合法主设置没有恢复结果");
        });
    }

    private static void VerifyStartupRestoresLatestLegalBackupAfterConfirmation()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{invalid-json");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsFixtures.VersionTen.Replace(
                    "\"schemaVersion\": 10",
                    "\"schemaVersion\": 10, \"foreign\": true",
                    StringComparison.Ordinal),
                new UTF8Encoding(false));
            var backupSettings = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 2468m }
            };
            File.WriteAllText(
                settingsPath + ".backup2",
                SettingsContract.SerializeCanonical(backupSettings),
                new UTF8Encoding(false));

            var promptCount = 0;
            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    promptCount++;
                    Equal(2, prompt.BackupGeneration, "提供的最新合法备份代次");
                    return SettingsRecoveryDecision.RecoverBackup;
                });

            Equal(1, promptCount, "恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "恢复返回设置");
            Equal(SettingsRecoveryOutcome.RestoredWithOriginalPreserved, loaded.Recovery, "恢复结果确认原字节已另存");
            Equal(
                2468m,
                new SettingsStore().Load(settingsPath).Settings.Preferences.MonthlySalary,
                "从主路径回读的恢复设置");
            var evidenceFiles = Directory.GetFiles(
                Path.Combine(directory, "settings-recovery-evidence"),
                "settings.corrupt.*.json");
            Equal(1, evidenceFiles.Length, "损坏主设置证据数量");
            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(evidenceFiles[0])),
                "损坏主设置逐字节证据");
        });
    }

    private static void VerifyStartupReadbackFailureRollsBackRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{still-damaged");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var operations = new ReadbackFailingSettingsFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: operations);

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ => SettingsRecoveryDecision.RecoverBackup),
                "恢复回读失败");

            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)),
                "恢复回读失败后的原主设置字节");
            Equal(true, operations.ReadbackFailureInjected, "恢复回读故障注入");
        });
    }

    private static void VerifyStartupRecoveryWritesRequireExplicitAuthorization()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{active-acceptance-damaged-main");
            var backupBytes = CanonicalSettingsBytesWithSalary(2468m);
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllBytes(settingsPath + ".backup1", backupBytes);
            var promptCount = 0;
            var store = new SettingsStore();

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    },
                    recoveryAllowed: false),
                "active acceptance 恢复写授权");

            Equal(0, promptCount, "active acceptance 恢复提示次数");
            Equal(true, damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "active acceptance 主设置字节");
            Equal(true, backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath + ".backup1")), "active acceptance backup 1 字节");
            Equal(false, Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")), "active acceptance 恢复证据目录");
            Equal(false, File.Exists(settingsPath + ".tmp"), "active acceptance 临时设置");

            var loaded = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    return SettingsRecoveryDecision.RecoverBackup;
                },
                recoveryAllowed: true);

            Equal(1, promptCount, "released acceptance 恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "released acceptance 恢复设置");
            Equal(2468m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, "released acceptance 主路径回读");
        });
    }

    private static void VerifyStartupOccupiedSettingsPathNeverStartsEmpty()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            Directory.CreateDirectory(settingsPath);
            var promptCount = 0;

            Throws<SettingsRecoveryException>(
                () => new SettingsStore().LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "目录占用 settingsPath");

            Equal(0, promptCount, "目录占用 settingsPath 的恢复提示次数");
            Equal(true, Directory.Exists(settingsPath), "目录占用 settingsPath 保持原样");

            Throws<SettingsRecoveryUnavailableException>(
                () => new SettingsStore(fileOperations: new AccessDeniedPathStateSettingsFileOperations())
                    .LoadForStartup(
                        Path.Combine(directory, "inaccessible-settings.json"),
                        _ =>
                        {
                            promptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                "settingsPath 状态探测 access denied 进入无合法备份退出");
            Equal(0, promptCount, "settingsPath access denied 的恢复提示次数");
        });
    }

    private static void VerifyStartupAclDeniedMainEntersBackupRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var deniedMainBytes = Encoding.UTF8.GetBytes("{acl-denied-main");
            var backupBytes = CanonicalSettingsBytesWithSalary(2468m);

            var approvePath = Path.Combine(directory, "settings-approve.json");
            File.WriteAllBytes(approvePath, deniedMainBytes);
            File.WriteAllBytes(approvePath + ".backup1", backupBytes);
            var approveOperations = new AclDeniedSettingsFileOperations(
                approvePath,
                denyWholeDirectory: false);
            var approveStore = new SettingsStore(fileOperations: approveOperations);
            var approvePromptCount = 0;
            var loaded = approveStore.LoadForStartup(
                approvePath,
                prompt =>
                {
                    approvePromptCount++;
                    Equal(1, prompt.BackupGeneration, "ACL 拒绝主设置后提供的备份代次");
                    return SettingsRecoveryDecision.RecoverBackup;
                });

            Equal(1, approvePromptCount, "ACL 拒绝主设置的恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "ACL 拒绝后恢复返回设置");
            Equal(SettingsRecoveryOutcome.RestoredWithoutOriginal, loaded.Recovery, "ACL 恢复结果不虚构原文件副本");
            Equal(
                2468m,
                approveStore.Load(approvePath).Settings.Preferences.MonthlySalary,
                "ACL 拒绝恢复后的主路径回读");
            Equal(
                true,
                backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(approvePath + ".backup1")),
                "ACL 恢复不改写 backup 1");
            Equal(
                false,
                Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")),
                "ACL 拒绝主字节不可读时不产生恢复证据");
            Equal(true, approveOperations.DenialClearedByReplace, "ACL 恢复替换完成后解除拒绝");

            var declinePath = Path.Combine(directory, "settings-decline.json");
            File.WriteAllBytes(declinePath, deniedMainBytes);
            File.WriteAllBytes(declinePath + ".backup1", backupBytes);
            var declineStore = new SettingsStore(fileOperations: new AclDeniedSettingsFileOperations(
                declinePath,
                denyWholeDirectory: false));
            var declinePromptCount = 0;
            Throws<SettingsRecoveryDeclinedException>(
                () => declineStore.LoadForStartup(
                    declinePath,
                    _ =>
                    {
                        declinePromptCount++;
                        return SettingsRecoveryDecision.Exit;
                    }),
                "ACL 拒绝主设置后拒绝恢复");
            Equal(1, declinePromptCount, "ACL 拒绝后拒绝恢复的提示次数");
            Equal(
                true,
                deniedMainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(declinePath)),
                "拒绝恢复后原主设置字节保持");
            Equal(
                true,
                backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(declinePath + ".backup1")),
                "拒绝恢复后 backup 1 字节保持");

            var deniedDirectory = Path.Combine(directory, "denied-parent");
            Directory.CreateDirectory(deniedDirectory);
            var deniedPath = Path.Combine(deniedDirectory, "settings.json");
            File.WriteAllBytes(deniedPath, deniedMainBytes);
            File.WriteAllBytes(deniedPath + ".backup1", backupBytes);
            var noBackupStore = new SettingsStore(fileOperations: new AclDeniedSettingsFileOperations(
                deniedPath,
                denyWholeDirectory: true));
            var noBackupPromptCount = 0;
            Throws<SettingsRecoveryUnavailableException>(
                () => noBackupStore.LoadForStartup(
                    deniedPath,
                    _ =>
                    {
                        noBackupPromptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "ACL 父目录拒绝且无合法备份");
            Equal(0, noBackupPromptCount, "ACL 父目录拒绝时不提供恢复提示");
            Equal(
                true,
                deniedMainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(deniedPath)),
                "无合法备份时原主设置字节保持");
        });
    }

    private static void VerifyStartupRealFilesystemAclDenialEntersRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var backupBytes = CanonicalSettingsBytesWithSalary(1357m);

            var fileDeniedPath = Path.Combine(directory, "file-denied-settings.json");
            File.WriteAllBytes(fileDeniedPath, Encoding.UTF8.GetBytes("{real-acl-denied-main"));
            File.WriteAllBytes(fileDeniedPath + ".backup1", backupBytes);
            var fileDenyRule = DenyCurrentUserRead(fileDeniedPath);
            try
            {
                var filePromptCount = 0;
                Throws<SettingsRecoveryDeclinedException>(
                    () => new SettingsStore().LoadForStartup(
                        fileDeniedPath,
                        prompt =>
                        {
                            filePromptCount++;
                            Equal(1, prompt.BackupGeneration, "真实 ACL 文件拒绝后提供的备份代次");
                            return SettingsRecoveryDecision.Exit;
                        }),
                    "真实 ACL 文件拒绝进入恢复提示而非穿透退出");
                Equal(1, filePromptCount, "真实 ACL 文件拒绝的恢复提示次数");
            }
            finally
            {
                RestoreCurrentUserAccess(fileDeniedPath, fileDenyRule);
            }

            var deniedDirectory = Path.Combine(directory, "real-denied-parent");
            Directory.CreateDirectory(deniedDirectory);
            var directoryDenyRule = DenyCurrentUserRead(deniedDirectory);
            var dirDeniedPath = Path.Combine(deniedDirectory, "settings.json");
            File.WriteAllBytes(dirDeniedPath, Encoding.UTF8.GetBytes("{real-acl-denied-main"));
            File.WriteAllBytes(dirDeniedPath + ".backup1", backupBytes);
            try
            {
                var directoryPromptCount = 0;
                Throws<SettingsRecoveryUnavailableException>(
                    () => new SettingsStore().LoadForStartup(
                        dirDeniedPath,
                        _ =>
                        {
                            directoryPromptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                    "真实 ACL 父目录拒绝进入无合法备份退出而非穿透");
                Equal(0, directoryPromptCount, "真实 ACL 父目录拒绝的恢复提示次数");
            }
            finally
            {
                RestoreCurrentUserAccess(deniedDirectory, directoryDenyRule);
            }
        });
    }

    private static System.Security.AccessControl.FileSystemAccessRule DenyCurrentUserRead(string path)
    {
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        if (File.Exists(path))
        {
            var rule = new System.Security.AccessControl.FileSystemAccessRule(
                identity,
                System.Security.AccessControl.FileSystemRights.Read,
                System.Security.AccessControl.AccessControlType.Deny);
            var fileInfo = new FileInfo(path);
            var security = fileInfo.GetAccessControl();
            security.AddAccessRule(rule);
            fileInfo.SetAccessControl(security);
            return rule;
        }

        var directoryRule = new System.Security.AccessControl.FileSystemAccessRule(
            identity,
            System.Security.AccessControl.FileSystemRights.Read,
            System.Security.AccessControl.InheritanceFlags.ContainerInherit |
                System.Security.AccessControl.InheritanceFlags.ObjectInherit,
            System.Security.AccessControl.PropagationFlags.None,
            System.Security.AccessControl.AccessControlType.Deny);
        var directoryInfo = new DirectoryInfo(path);
        var directorySecurity = directoryInfo.GetAccessControl();
        directorySecurity.AddAccessRule(directoryRule);
        directoryInfo.SetAccessControl(directorySecurity);
        return directoryRule;
    }

    private static void RestoreCurrentUserAccess(
        string path,
        System.Security.AccessControl.FileSystemAccessRule rule)
    {
        if (File.Exists(path))
        {
            var fileInfo = new FileInfo(path);
            var security = fileInfo.GetAccessControl();
            security.RemoveAccessRuleSpecific(rule);
            fileInfo.SetAccessControl(security);
            return;
        }

        var directoryInfo = new DirectoryInfo(path);
        var directorySecurity = directoryInfo.GetAccessControl();
        directorySecurity.RemoveAccessRuleSpecific(rule);
        directoryInfo.SetAccessControl(directorySecurity);
    }

    private static void VerifyStartupFailedReadbackAndRollbackPreservesOriginalMainArtifact()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{original-main-without-readable-evidence");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var operations = new RecoveryRollbackFailingSettingsFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: operations);

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ => SettingsRecoveryDecision.RecoverBackup),
                "恢复回读和原主回滚同时失败");

            Equal(true, operations.EvidenceReadFailureInjected, "恢复证据读取故障注入");
            Equal(true, operations.ReadbackFailureInjected, "恢复主路径回读故障注入");
            Equal(true, operations.RollbackFailureInjected, "原主回滚故障注入");
            var rollbackFiles = Directory.GetFiles(directory, "settings.json.recovery-rollback-*");
            Equal(1, rollbackFiles.Length, "未决 recovery rollback artifact 数量");
            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackFiles[0])),
                "未决 recovery rollback artifact 原主字节");
        });
    }

    private static void VerifyStartupMainDisappearanceAfterPromptNeverStartsEmpty()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{damaged-before-prompt", new UTF8Encoding(false));
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));

            Throws<SettingsRecoveryException>(
                () => new SettingsStore().LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        File.Delete(settingsPath);
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "恢复确认后主文件消失");

            Equal(false, File.Exists(settingsPath), "恢复确认后不重建已消失的主设置");
        });
    }

    private static void VerifyStartupRefusalOrNoBackupNeverWrites()
    {
        WithTemporaryDirectory(directory =>
        {
            var refusedPath = Path.Combine(directory, "refused.json");
            var refusedBytes = Encoding.UTF8.GetBytes("{refused-damaged");
            File.WriteAllBytes(refusedPath, refusedBytes);
            File.WriteAllText(
                refusedPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            Throws<SettingsRecoveryDeclinedException>(
                () => new SettingsStore().LoadForStartup(
                    refusedPath,
                    _ => SettingsRecoveryDecision.Exit),
                "用户拒绝恢复");
            Equal(
                true,
                refusedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(refusedPath)),
                "用户拒绝后的主设置字节");
            Equal(
                false,
                Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")),
                "用户拒绝前不写恢复证据");

            var unavailablePath = Path.Combine(directory, "unavailable.json");
            var unavailableBytes = Encoding.UTF8.GetBytes("{no-backup");
            File.WriteAllBytes(unavailablePath, unavailableBytes);
            File.WriteAllText(unavailablePath + ".backup1", "{}", new UTF8Encoding(false));
            var promptCount = 0;
            Throws<SettingsRecoveryUnavailableException>(
                () => new SettingsStore().LoadForStartup(
                    unavailablePath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "无合法备份");
            Equal(0, promptCount, "无合法备份提示次数");
            Equal(
                true,
                unavailableBytes.AsSpan().SequenceEqual(File.ReadAllBytes(unavailablePath)),
                "无合法备份时的主设置字节");
        });
    }

    private static void VerifyStartupReadOnlyOrUnreadableMainNeverOverwrites()
    {
        WithTemporaryDirectory(directory =>
        {
            var readOnlyPath = Path.Combine(directory, "readonly.json");
            var readOnlyBytes = Encoding.UTF8.GetBytes("{readonly-damaged");
            File.WriteAllBytes(readOnlyPath, readOnlyBytes);
            File.WriteAllText(
                readOnlyPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().LoadForStartup(
                        readOnlyPath,
                        _ => SettingsRecoveryDecision.RecoverBackup),
                    "只读主设置恢复替换");
            }
            finally
            {
                File.SetAttributes(readOnlyPath, FileAttributes.Normal);
            }

            Equal(
                true,
                readOnlyBytes.AsSpan().SequenceEqual(File.ReadAllBytes(readOnlyPath)),
                "只读主设置字节");

            var unreadablePath = Path.Combine(directory, "unreadable.json");
            var unreadableBytes = Encoding.UTF8.GetBytes("{unreadable-damaged");
            File.WriteAllBytes(unreadablePath, unreadableBytes);
            File.WriteAllText(
                unreadablePath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var promptCount = 0;
            using (File.Open(unreadablePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().LoadForStartup(
                        unreadablePath,
                        _ =>
                        {
                            promptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                    "独占不可读主设置恢复替换");
            }

            Equal(1, promptCount, "不可读主设置恢复提示次数");
            Equal(
                true,
                unreadableBytes.AsSpan().SequenceEqual(File.ReadAllBytes(unreadablePath)),
                "不可读主设置字节");
        });
    }

    private static void VerifyInvalidMainNeverEntersBackupHistory()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var invalidBytes = Encoding.UTF8.GetBytes("{invalid-main");
            File.WriteAllBytes(settingsPath, invalidBytes);
            Throws<SettingsValidationException>(
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                "无效主设置保存");
            Equal(false, File.Exists(settingsPath + ".backup1"), "无效主设置 backup 1");
            Equal(false, File.Exists(settingsPath + ".backup2"), "无效主设置 backup 2");
            Equal(
                true,
                invalidBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)),
                "无效主设置原字节");
        });
    }

    private static void VerifySaveHistoryPreflightDoesNotConsumeDomainClock()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllBytes(settingsPath, CanonicalSettingsBytesWithSalary(200m));
            File.WriteAllBytes(settingsPath + ".backup1", CanonicalSettingsBytesWithSalary(100m));
            var clock = new CountingClock(new DateTimeOffset(2032, 4, 15, 4, 0, 0, TimeSpan.Zero));

            new SettingsStore(clock: clock).Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 300m }
                });

            Equal(0, clock.ReadCount, "保存历史预检业务时钟读取次数");
        });
    }

    private static void VerifyReplacementFailurePreservesMainAndBackupGenerations()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().Save(
                        settingsPath,
                        CountdownSettings.Empty with
                        {
                            Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 400m }
                        }),
                    "主设置替换失败");
            }
            finally
            {
                File.SetAttributes(settingsPath, FileAttributes.Normal);
            }

            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "替换失败主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "替换失败 backup 1");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "替换失败 backup 2");
        });
    }

    private static void VerifyFailedBackupRollbackPreservesArtifactAndBlocksNextSave()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var rollbackPath = backupTwoPath + ".rollback";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            var operations = new SaveRollbackFailingSettingsFileOperations(settingsPath, backupTwoPath);

            var rollbackFailure = Throws<IOException>(
                () => new SettingsStore(fileOperations: operations).Save(
                    settingsPath,
                    CountdownSettings.Empty with
                    {
                        Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 400m }
                    }),
                "backup 2 回滚失败");

            // 调用方只保留 Message，两步的原因（含操作和路径）必须都在外层消息里。
            Equal(
                true,
                rollbackFailure.Message.Contains("Injected main settings commit failure.", StringComparison.Ordinal) &&
                rollbackFailure.Message.Contains("Injected backup 2 rollback failure.", StringComparison.Ordinal),
                $"backup 2 回滚失败消息带出提交与还原的原因（实际：{rollbackFailure.Message}）");
            Equal(true, operations.CommitFailureInjected, "主设置提交故障注入");
            Equal(true, operations.RollbackFailureInjected, "backup 2 回滚故障注入");
            Equal(true, File.Exists(rollbackPath), "未决 backup 2 rollback artifact");
            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "回滚失败主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "回滚失败 backup 1");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "回滚失败当前 backup 2");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackPath)), "回滚失败原 backup 2 artifact");

            Throws<IOException>(
                () => new SettingsStore().Save(
                    settingsPath,
                    CountdownSettings.Empty with
                    {
                        Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 500m }
                    }),
                "存在未决 backup 2 rollback artifact 时继续保存");

            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "闭锁后主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "闭锁后 backup 1");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "闭锁后当前 backup 2");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackPath)), "闭锁后原 backup 2 artifact");
        });
    }

    private static byte[] CanonicalSettingsBytesWithSalary(decimal salary) =>
        Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
            CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = salary }
            }));

    private static void VerifyFailedWritePreservesExistingSettings()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var original = Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
                SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings));
            File.WriteAllBytes(settingsPath, original);
            Directory.CreateDirectory(settingsPath + ".tmp");

            var elapsed = Stopwatch.StartNew();
            var failure = ThrowsAny<IOException, UnauthorizedAccessException>(
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                "注入的设置写入失败");
            elapsed.Stop();

            Equal(
                true,
                failure.Message.StartsWith($"设置文件写入失败：{settingsPath}.tmp（", StringComparison.Ordinal),
                $"确定性写入失败消息写明操作和路径（实际：{failure.Message}）");
            // 目录占位这类确定性失败不是扫描占用，不得等满重试预算（保存在界面线程上同步执行）。
            Equal(true, elapsed.Elapsed < TimeSpan.FromSeconds(1), "确定性写入失败不等待扫描占用预算");
            var afterFailure = File.ReadAllBytes(settingsPath);
            Equal(true, original.AsSpan().SequenceEqual(afterFailure), "写入失败后的旧设置字节");
        });
    }

    private static void VerifyReplacementFailurePreservesExistingSettings()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var original = Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
                SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings));
            File.WriteAllBytes(settingsPath, original);
            File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                    "注入的设置替换失败");

                var afterFailure = File.ReadAllBytes(settingsPath);
                Equal(true, original.AsSpan().SequenceEqual(afterFailure), "替换失败后的旧设置字节");
            }
            finally
            {
                File.SetAttributes(settingsPath, FileAttributes.Normal);
                var temporaryPath = settingsPath + ".tmp";
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        });
    }

    private static void VerifySettingsMutexName()
    {
        const string settingsPath = @"C:\Users\Test User\AppData\Local\MinminCountdown\settings.json";
        const string expected =
            @"Global\MinminCountdownSettings-3F01BA10B97E42E0489BF1AEE48064906541B7A4371C2A3BD324ADEE7D70A538";
        Equal(expected, SettingsMutex.GetWriteMutexName(settingsPath), "设置写入互斥锁名称");
    }
}
