namespace MinminCountdown.WindowVerification;

internal enum ValidationHostMode
{
    StandaloneFacts,
    ListFacts,
    ValidateOnly,
    SourceSmoke,
    PopupContract,
    TrayMenu,
    StandaloneBatchA,
    StandaloneBatchB,
    StandaloneBatchC
}

/// <summary>
/// 独立窗口验证程序（MinminCountdown.WindowVerification）的统一命令行选项解析模块。
/// 所有验证模式（默认 84 事实 / 分片 / 单事实 / --list-facts / --validate-only / --source-smoke /
/// --popup-contract / --tray-menu / 子批模式）共用同一入口与互斥校验。
/// </summary>
internal sealed record ValidationHostOptions(
    ValidationHostMode Mode,
    bool ValidateOnly,
    bool SourceSmoke,
    bool ListFacts,
    bool PopupContract,
    bool TrayMenu,
    bool ExerciseNoteAdd,
    bool ExercisePersistenceFailures,
    bool ExerciseTagInteractions,
    bool ExerciseFatalDiagnostic,
    bool ExerciseRestoreWriteFailure,
    bool ExerciseDispatcherFatalDiagnostic,
    string? SettingsFile,
    string? DiagnosticLogPath,
    string? EvidenceDirectory,
    Guid? ExpectedAppMvid,
    bool NightMigrationOnly,
    string? FactFilter,
    int ShardIndex,
    int ShardTotal,
    string? BatchAssetRoot,
    string? BatchRestoreUtcIso,
    string? BatchPopupsDoneFile,
    string? BatchGateFile)
{
    public static ValidationHostOptions Parse(IReadOnlyList<string> arguments)
    {
        if (arguments.Count > 0)
        {
            var first = arguments[0];
            if (string.Equals(first, "--validate-standalone-batch-a", StringComparison.Ordinal))
            {
                if (arguments.Count is < 2 or > 3 || string.IsNullOrWhiteSpace(arguments[1]))
                {
                    throw new ArgumentException("--validate-standalone-batch-a 需要 <assetRoot> [gateFile]。");
                }

                return CreateBatchOptions(
                    ValidationHostMode.StandaloneBatchA,
                    assetRoot: arguments[1],
                    restoreUtcIso: null,
                    popupsDoneFile: null,
                    gateFile: arguments.Count >= 3 ? arguments[2] : null);
            }

            if (string.Equals(first, "--validate-standalone-batch-b", StringComparison.Ordinal))
            {
                if (arguments.Count is < 3 or > 5 ||
                    string.IsNullOrWhiteSpace(arguments[1]) ||
                    string.IsNullOrWhiteSpace(arguments[2]))
                {
                    throw new ArgumentException(
                        "--validate-standalone-batch-b 需要 <assetRoot> <restoreUtcIso> [popupsDoneFile] [gateFile]。");
                }

                return CreateBatchOptions(
                    ValidationHostMode.StandaloneBatchB,
                    assetRoot: arguments[1],
                    restoreUtcIso: arguments[2],
                    popupsDoneFile: arguments.Count >= 4 ? arguments[3] : null,
                    gateFile: arguments.Count >= 5 ? arguments[4] : null);
            }

            if (string.Equals(first, "--validate-standalone-batch-c", StringComparison.Ordinal))
            {
                if (arguments.Count != 2 || string.IsNullOrWhiteSpace(arguments[1]))
                {
                    throw new ArgumentException("--validate-standalone-batch-c 需要 <assetRoot>。");
                }

                return CreateBatchOptions(
                    ValidationHostMode.StandaloneBatchC,
                    assetRoot: arguments[1],
                    restoreUtcIso: null,
                    popupsDoneFile: null,
                    gateFile: null);
            }
        }

        var validateOnly = false;
        var sourceSmoke = false;
        var listFacts = false;
        var popupContract = false;
        var trayMenu = false;
        var exerciseNoteAdd = false;
        var exercisePersistenceFailures = false;
        var exerciseTagInteractions = false;
        var exerciseFatalDiagnostic = false;
        var exerciseRestoreWriteFailure = false;
        var exerciseDispatcherFatalDiagnostic = false;
        string? settingsFile = null;
        string? diagnosticLogPath = null;
        string? evidenceDirectory = null;
        Guid? expectedAppMvid = null;
        var nightMigrationOnly = false;
        string? factFilter = null;
        var hasShard = false;
        var shardIndex = 0;
        var shardTotal = 1;

        for (var index = 0; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], "--", StringComparison.Ordinal))
            {
                continue;
            }

            var option = NormalizeOption(arguments[index]);
            switch (option)
            {
                case "listfacts":
                    listFacts = true;
                    break;
                case "sourcesmoke":
                    sourceSmoke = true;
                    break;
                case "popupcontract":
                    popupContract = true;
                    break;
                case "traymenu":
                    trayMenu = true;
                    break;
                case "evidencedirectory":
                    evidenceDirectory = ReadPathValue(arguments, ref index, arguments[index]);
                    break;
                case "expectedappmvid":
                    var rawMvid = ReadTextValue(arguments, ref index, arguments[index], "--expected-app-mvid 需要有效的产品程序集 MVID (GUID)。").Trim();
                    if (!Guid.TryParse(rawMvid, out var parsedMvid) || parsedMvid == Guid.Empty)
                    {
                        throw new ArgumentException($"无效的 --expected-app-mvid 值：{rawMvid}");
                    }

                    expectedAppMvid = parsedMvid;
                    break;
                case "fact":
                    factFilter = ReadTextValue(arguments, ref index, arguments[index], "--fact 需要指定独立验证事实名称。").Trim();
                    break;
                case "factshard":
                    (shardIndex, shardTotal) = ParseShardValue(
                        ReadTextValue(arguments, ref index, arguments[index], "--fact-shard 需要形如 <index>/<total> 的值。"));
                    hasShard = true;
                    break;
                case "validateonly":
                    validateOnly = true;
                    break;
                case "nightmigrationonly":
                    nightMigrationOnly = true;
                    break;
                case "exercisenoteadd":
                    exerciseNoteAdd = true;
                    break;
                case "exercisepersistencefailures":
                    exercisePersistenceFailures = true;
                    break;
                case "exercisetaginteractions":
                    exerciseTagInteractions = true;
                    break;
                case "exercisefataldiagnostic":
                    exerciseFatalDiagnostic = true;
                    break;
                case "exerciserestorewritefailure":
                    exerciseRestoreWriteFailure = true;
                    break;
                case "exercisedispatcherfataldiagnostic":
                    exerciseDispatcherFatalDiagnostic = true;
                    break;
                case "settingsfile":
                    settingsFile = ReadPathValue(arguments, ref index, arguments[index]);
                    break;
                case "diagnosticlogpath":
                    diagnosticLogPath = ReadPathValue(arguments, ref index, arguments[index]);
                    break;
                default:
                    throw new ArgumentException($"不支持的启动参数：{arguments[index]}");
            }
        }

        var hasExercise = exerciseNoteAdd || exercisePersistenceFailures || exerciseTagInteractions ||
                          exerciseFatalDiagnostic || exerciseRestoreWriteFailure || exerciseDispatcherFatalDiagnostic;
        var hasFactSelection = factFilter is not null || hasShard;
        var explicitModes = (validateOnly ? 1 : 0) + (sourceSmoke ? 1 : 0) + (listFacts ? 1 : 0) +
                            (popupContract ? 1 : 0) + (trayMenu ? 1 : 0);
        if (explicitModes > 1)
        {
            throw new ArgumentException("--validate-only、--source-smoke、--list-facts、--popup-contract 与 --tray-menu 互斥，不能同时指定。");
        }

        if (listFacts && (hasExercise || nightMigrationOnly || hasFactSelection || settingsFile is not null || diagnosticLogPath is not null || evidenceDirectory is not null || expectedAppMvid is not null))
        {
            throw new ArgumentException("--list-facts 不能与其他运行参数组合。");
        }

        if (popupContract && (hasExercise || nightMigrationOnly || hasFactSelection || settingsFile is not null || diagnosticLogPath is not null || evidenceDirectory is not null))
        {
            throw new ArgumentException("--popup-contract 仅支持可选 --expected-app-mvid，不能与其他运行参数组合。");
        }

        if (trayMenu && (hasExercise || nightMigrationOnly || hasFactSelection || settingsFile is not null || diagnosticLogPath is not null))
        {
            throw new ArgumentException("--tray-menu 仅支持与 --evidence-directory（及可选 --expected-app-mvid）一起使用。");
        }

        if (trayMenu && string.IsNullOrWhiteSpace(evidenceDirectory))
        {
            throw new ArgumentException("--tray-menu 必须显式指定 --evidence-directory。");
        }

        if (!trayMenu && evidenceDirectory is not null)
        {
            throw new ArgumentException("--evidence-directory 仅支持与 --tray-menu 一起使用。");
        }

        if (expectedAppMvid is not null && !popupContract && !trayMenu)
        {
            throw new ArgumentException("--expected-app-mvid 仅支持与 --popup-contract 或 --tray-menu 一起使用。");
        }

        if (factFilter is not null && hasShard)
        {
            throw new ArgumentException("--fact 与 --fact-shard 不能同时指定。");
        }

        if (hasFactSelection && (validateOnly || sourceSmoke || popupContract || trayMenu || hasExercise || nightMigrationOnly || settingsFile is not null || diagnosticLogPath is not null || evidenceDirectory is not null || expectedAppMvid is not null))
        {
            throw new ArgumentException("--fact / --fact-shard 仅用于默认独立验证事实模式。");
        }

        if (nightMigrationOnly && (!validateOnly || hasExercise))
        {
            throw new ArgumentException("--night-migration-only 只能单独与 --validate-only 一起使用。");
        }

        if (hasExercise && !validateOnly)
        {
            throw new ArgumentException("exercise 参数只能与 --validate-only 一起使用。");
        }

        if (validateOnly && string.IsNullOrWhiteSpace(settingsFile))
        {
            throw new ArgumentException("--validate-only 必须显式指定 --settings-file。");
        }

        if (sourceSmoke && string.IsNullOrWhiteSpace(settingsFile))
        {
            throw new ArgumentException("--source-smoke 必须显式指定 --settings-file。");
        }

        if (!validateOnly && !sourceSmoke && (settingsFile is not null || diagnosticLogPath is not null))
        {
            throw new ArgumentException("--settings-file 与 --diagnostic-log-path 仅支持与 --validate-only 或 --source-smoke 一起使用。");
        }

        var mode = listFacts
            ? ValidationHostMode.ListFacts
            : sourceSmoke
                ? ValidationHostMode.SourceSmoke
                : popupContract
                    ? ValidationHostMode.PopupContract
                    : trayMenu
                        ? ValidationHostMode.TrayMenu
                        : validateOnly
                            ? ValidationHostMode.ValidateOnly
                            : ValidationHostMode.StandaloneFacts;

        return new ValidationHostOptions(
            mode,
            validateOnly,
            sourceSmoke,
            listFacts,
            popupContract,
            trayMenu,
            exerciseNoteAdd,
            exercisePersistenceFailures,
            exerciseTagInteractions,
            exerciseFatalDiagnostic,
            exerciseRestoreWriteFailure,
            exerciseDispatcherFatalDiagnostic,
            settingsFile,
            diagnosticLogPath,
            evidenceDirectory,
            expectedAppMvid,
            nightMigrationOnly,
            factFilter,
            shardIndex,
            shardTotal,
            BatchAssetRoot: null,
            BatchRestoreUtcIso: null,
            BatchPopupsDoneFile: null,
            BatchGateFile: null);
    }

    private static ValidationHostOptions CreateBatchOptions(
        ValidationHostMode mode,
        string assetRoot,
        string? restoreUtcIso,
        string? popupsDoneFile,
        string? gateFile) =>
        new(
            mode,
            ValidateOnly: false,
            SourceSmoke: false,
            ListFacts: false,
            PopupContract: false,
            TrayMenu: false,
            ExerciseNoteAdd: false,
            ExercisePersistenceFailures: false,
            ExerciseTagInteractions: false,
            ExerciseFatalDiagnostic: false,
            ExerciseRestoreWriteFailure: false,
            ExerciseDispatcherFatalDiagnostic: false,
            SettingsFile: null,
            DiagnosticLogPath: null,
            EvidenceDirectory: null,
            ExpectedAppMvid: null,
            NightMigrationOnly: false,
            FactFilter: null,
            ShardIndex: 0,
            ShardTotal: 1,
            BatchAssetRoot: assetRoot,
            BatchRestoreUtcIso: restoreUtcIso,
            BatchPopupsDoneFile: popupsDoneFile,
            BatchGateFile: gateFile);

    private static (int Index, int Total) ParseShardValue(string rawValue)
    {
        var parts = rawValue.Split('/');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var index) ||
            !int.TryParse(parts[1], out var total) ||
            total < 1 || index < 0 || index >= total)
        {
            throw new ArgumentException($"无效的 --fact-shard 参数：{rawValue}");
        }

        return (index, total);
    }

    private static string NormalizeOption(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] != '-')
        {
            throw new ArgumentException($"启动参数格式无效：{value}");
        }

        return new string(value.TrimStart('-').Where(static character => character != '-').ToArray())
            .ToLowerInvariant();
    }

    private static string ReadPathValue(IReadOnlyList<string> arguments, ref int index, string option)
    {
        return Path.GetFullPath(ReadTextValue(arguments, ref index, option, $"{option} 缺少路径值。"));
    }

    private static string ReadTextValue(IReadOnlyList<string> arguments, ref int index, string option, string missingMessage)
    {
        if (++index >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index]))
        {
            throw new ArgumentException(missingMessage);
        }

        return arguments[index];
    }
}
