using System.Text;
using System.Text.Json;
using MinminCountdown.WindowVerification;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static readonly string[] ContractBehaviorFacts =
    [
        "FloatingWorkdayCompletionBehavior",
        "FloatingIncomePrivacyBehavior",
        "CountdownListFirstBehavior",
        "CountdownPreferencesPopupBehavior",
        "CountdownEditorExpansionBehavior",
        "CountdownRowDeadlineAndSecondaryDeleteBehavior",
        "NoteRowContentGeometryBehavior",
        "SharedSurfaceRadiiFollowTokens",
        "MainWorkbenchDensityReclaimed",
        "FloatingScrollContextHintFollowsOverflow",
        "DisclosureArrowMotionBehavior",
        "MainTopmostStateSynchronization",
        "MainRedundancyCleanup",
        "MainNoteEditorSeparation",
        "MainNoteRowsSimplified",
        "MainNoteRowActionsKeyboardWorks",
        "NoteGroupingSelectorAbsent",
        "MainTextShortcutBehavior",
        "SingleLineEnterSubmission",
        "FloatingNoteKeyboardSubmission",
        "ListDeleteKeyboardBehavior",
        ValidationReportContract.ReferenceBaselinesCurrentFact
    ];

    private static Dictionary<string, string> CreateContractFactMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in ContractBehaviorFacts)
        {
            map[name] = $"契约验证事实：{name}";
        }

        return map;
    }

    private static Dictionary<string, object?> CreateValidationReportContractFixture(
        IReadOnlyDictionary<string, string> facts,
        bool requested)
    {
        var report = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in facts.Keys)
        {
            report.Add(field, true);
        }

        report.Add("MainDynamicCountdownCardSampleCount", 1);
        report.Add("MainDynamicNoteCardSampleCount", 1);

        foreach (var prefix in new[]
                 {
                     "MainReferenceBaseline",
                     "FloatingReferenceBaseline"
                 })
        {
            report.Add($"{prefix}Requested", requested);
            report.Add($"{prefix}ManifestAvailable", requested);
            report.Add($"{prefix}Validated", requested);
            report.Add(
                $"{prefix}Captures",
                requested ? new object[] { new() } : Array.Empty<object>());
            report.Add(
                $"{prefix}Gates",
                new Dictionary<string, bool>(StringComparer.Ordinal)
                {
                    ["ManifestAvailable"] = requested
                });
            report.Add($"{prefix}Diagnostics", Array.Empty<string>());
        }

        report.Add("MainStressCountdownTitleVisuals", requested);
        report.Add(
            "MainStressCountdownTitleMeasurements",
            requested ? new object[] { new() } : Array.Empty<object>());
        report.Add("MainNoteCardReminderFontSizeMeetsContract", requested);
        report.Add(
            "MainNoteCardReminderFontMeasurements",
            requested ? new object[] { new(), new() } : Array.Empty<object>());
        return report;
    }

    private static void VerifyValidationReportContractFactsAndProjectionLifecycle()
    {
        var facts = CreateContractFactMap();

        foreach (var field in ContractBehaviorFacts)
        {
            var report = CreateValidationReportContractFixture(facts, requested: false);
            report[field] = false;
            var error = Throws<InvalidDataException>(
                () => ValidationReportContract.Seal(report, facts, deferral: null),
                $"契约未拒绝行为事实失败：{field}");
            Equal(
                $"validate-only report 的行为字段未通过：{field}（{facts[field]}）",
                error.Message,
                $"事实 {field} 失败消息包含中文含义");
        }

        var duplicateProjection = new ValidationReportProjection
        {
            ["DuplicateKey"] = true
        };
        Throws<InvalidOperationException>(
            () => duplicateProjection["DuplicateKey"] = false,
            "projection 未立即拒绝重复 key");

        var probeFact = facts.Keys.First();
        var missingFact = CreateValidationReportContractFixture(facts, requested: false);
        missingFact.Remove(probeFact);
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(missingFact, facts, deferral: null),
            "契约未拒绝缺失的验证事实字段");

        var wrongTypeFact = CreateValidationReportContractFixture(facts, requested: false);
        wrongTypeFact[probeFact] = "true";
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(wrongTypeFact, facts, deferral: null),
            "契约未拒绝验证事实字段的类型错误");

        foreach (var reservedField in new[]
                 {
                     "Valid",
                     "ValidationReportContractBehavior",
                     "ValidationReportModuleDeep",
                     "DeferredReferenceBaselineFailures"
                 })
        {
            var prePopulated = CreateValidationReportContractFixture(facts, requested: false);
            prePopulated[reservedField] = true;
            Throws<InvalidDataException>(
                () => ValidationReportContract.Seal(prePopulated, facts, deferral: null),
                $"契约未拒绝报告自带保留字段：{reservedField}");
        }

        var noFacts = new Dictionary<string, string>(StringComparer.Ordinal);
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(
                CreateValidationReportContractFixture(noFacts, requested: false),
                noFacts,
                deferral: null),
            "契约未拒绝没有声明验证事实的报告");

        var wrongIntType = CreateValidationReportContractFixture(facts, requested: false);
        wrongIntType["MainDynamicCountdownCardSampleCount"] = 1L;
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(wrongIntType, facts, deferral: null),
            "契约未拒绝 required int 字段的类型错误");

        var zeroIntSample = CreateValidationReportContractFixture(facts, requested: false);
        zeroIntSample["MainDynamicNoteCardSampleCount"] = 0;
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(zeroIntSample, facts, deferral: null),
            "契约未拒绝未命中样本的 required int 字段");

        // Projection 正常封存、防二次封存、防封存后追加与快照不可变。
        var projection = new ValidationReportProjection();
        foreach (var (key, value) in CreateValidationReportContractFixture(facts, requested: false))
        {
            projection[key] = facts.TryGetValue(key, out var meaning)
                ? new ValidationFact((bool)value!, meaning)
                : value;
        }

        var sealedSnapshot = projection.Seal(deferral: null);
        Equal(true, sealedSnapshot["Valid"] is true, "Seal 追加 Valid=true");
        Equal(true, sealedSnapshot["ValidationReportContractBehavior"] is true, "Seal 追加 ValidationReportContractBehavior=true");
        Equal(true, sealedSnapshot["ValidationReportModuleDeep"] is true, "Seal 追加 ValidationReportModuleDeep=true");
        Throws<InvalidOperationException>(
            () => projection["LateField"] = true,
            "projection 封存后仍允许追加字段");
        Throws<InvalidOperationException>(
            () => projection.Seal(deferral: null),
            "projection 允许重复封存");
        RejectsWrite(
            () => ((IDictionary<string, object?>)sealedSnapshot).Add("Unexpected", true),
            "Seal 返回的报告快照");

        var sourceSnapshot = ValidationReportContract.Seal(
            CreateValidationReportContractFixture(facts, requested: true),
            facts,
            deferral: null);
        var firstJson = JsonSerializer.Serialize(sourceSnapshot);
        var secondJson = JsonSerializer.Serialize(sourceSnapshot);
        Equal(firstJson, secondJson, "同一封存报告的两次 JSON 输出一致");
    }

    private static void VerifyValidationReportContractManifestModesAndDiagnostics()
    {
        var facts = CreateContractFactMap();

        void MustReject(bool requested, Action<Dictionary<string, object?>> mutate, string subject)
        {
            var report = CreateValidationReportContractFixture(facts, requested);
            mutate(report);
            Throws<InvalidDataException>(
                () => ValidationReportContract.Seal(report, facts, deferral: null),
                subject);
        }

        void MustRejectWithMessage(
            Action<Dictionary<string, object?>> mutate,
            string expectedMessage,
            string subject)
        {
            var report = CreateValidationReportContractFixture(facts, requested: true);
            mutate(report);
            var error = Throws<InvalidDataException>(
                () => ValidationReportContract.Seal(report, facts, deferral: null),
                subject);
            Equal(expectedMessage, error.Message, subject);
        }

        MustReject(true, report => report["FloatingReferenceBaselineRequested"] = false,
            "契约未拒绝 Main/Floating manifest 模式不一致");
        MustReject(false, report => report["MainReferenceBaselineManifestAvailable"] = true,
            "契约未拒绝 Requested=false 但 ManifestAvailable=true");
        MustReject(false, report => report["FloatingReferenceBaselineValidated"] = true,
            "契约未拒绝 Requested=false 但 Validated=true");
        MustReject(true, report => report["MainReferenceBaselineCaptures"] = Array.Empty<object>(),
            "契约未拒绝源码树模式缺少主窗口 capture");
        MustReject(true, report => report["FloatingReferenceBaselineCaptures"] = Array.Empty<object>(),
            "契约未拒绝源码树模式缺少悬浮窗 capture");

        MustRejectWithMessage(
            report => report["MainReferenceBaselineManifestAvailable"] = false,
            "MainReferenceBaseline 源码树模式验证失败：" +
            "manifestAvailable=false, validated=true, captureCount=1, " +
            "falseGates=[<none>], diagnostics=[<none>]。",
            "manifest unavailable 异常报告精确状态");
        MustRejectWithMessage(
            report => report["MainReferenceBaselineValidated"] = false,
            "MainReferenceBaseline 源码树模式验证失败：" +
            "manifestAvailable=true, validated=false, captureCount=1, " +
            "falseGates=[<none>], diagnostics=[<none>]。",
            "validated false 异常报告精确状态");
        MustRejectWithMessage(
            report => report["MainReferenceBaselineCaptures"] = Array.Empty<object>(),
            "MainReferenceBaseline 源码树模式验证失败：" +
            "manifestAvailable=true, validated=true, captureCount=0, " +
            "falseGates=[<none>], diagnostics=[<none>]。",
            "capture empty 异常报告精确状态");
        MustRejectWithMessage(
            report =>
            {
                report["MainReferenceBaselineValidated"] = false;
                report["MainReferenceBaselineGates"] = new Dictionary<string, bool>(StringComparer.Ordinal)
                {
                    ["SourceHashMatches"] = true,
                    ["ExecutableHashMatches"] = false,
                    ["PngHashMatches"] = false
                };
                report["MainReferenceBaselineDiagnostics"] = new[]
                {
                    "  first\r\ndiagnostic  ",
                    @"source C:\private\visual\manifest.json mismatch"
                };
            },
            "MainReferenceBaseline 源码树模式验证失败：" +
            "manifestAvailable=true, validated=false, captureCount=1, " +
            "falseGates=[ExecutableHashMatches, PngHashMatches], " +
            "diagnostics=[first diagnostic, source <path> mismatch]。",
            "false gate/diagnostic 异常报告脱敏精确原因");

        MustReject(true, report => report["MainStressCountdownTitleMeasurements"] = Array.Empty<object>(),
            "契约未拒绝源码树模式缺少 Stress 标题测量");
        MustReject(false, report => report["MainReferenceBaselineCaptures"] = new object[] { new() },
            "契约未拒绝发布包伪造主窗口 capture");
        MustReject(false, report => report["FloatingReferenceBaselineCaptures"] = new object[] { new() },
            "契约未拒绝发布包伪造悬浮窗 capture");
        MustReject(false, report => report["MainStressCountdownTitleVisuals"] = true,
            "契约未拒绝发布包伪造 Stress 标题视觉结果");
        MustReject(true, report => report["MainNoteCardReminderFontMeasurements"] = Array.Empty<object>(),
            "契约未拒绝源码树模式缺少便签卡提醒摘要测量");
        MustReject(true, report => report["MainNoteCardReminderFontSizeMeetsContract"] = false,
            "契约未拒绝源码树模式便签卡提醒摘要未达 12 DIP");
        MustReject(false, report => report["MainNoteCardReminderFontMeasurements"] = new object[] { new() },
            "契约未拒绝发布包伪造便签卡提醒摘要测量");
    }

    private static void VerifyValidationReportContractReferenceBaselineDeferral()
    {
        var facts = CreateContractFactMap();

        // 未开启延后时必须拒绝过期参考基线。
        var strictStale = CreateValidationReportContractFixture(facts, requested: true);
        strictStale[ValidationReportContract.ReferenceBaselinesCurrentFact] = false;
        Throws<InvalidDataException>(
            () => ValidationReportContract.Seal(strictStale, facts, deferral: null),
            "未开启延后时契约未拒绝参考基线过期");

        // 开启延后时，过期基线同时写入报告与延后记录。
        var staleRecord = new List<string>();
        var staleReport = CreateValidationReportContractFixture(facts, requested: true);
        staleReport[ValidationReportContract.ReferenceBaselinesCurrentFact] = false;
        staleReport["FloatingReferenceBaselineValidated"] = false;
        var staleSnapshot = ValidationReportContract.Seal(
            staleReport,
            facts,
            ReferenceBaselineDeferral.InMemory(staleRecord));
        var staleDeferred = staleSnapshot["DeferredReferenceBaselineFailures"] as string[];
        Equal(true, staleSnapshot["Valid"] is true, "延后时 Valid=true");
        Equal(2, staleDeferred?.Length ?? -1, "延后项数量");
        SequenceEqual(staleRecord, staleDeferred!, "报告与延后记录一致");
        Equal(
            true,
            staleDeferred![0].StartsWith(ValidationReportContract.ReferenceBaselinesCurrentFact, StringComparison.Ordinal),
            "首条延后项为参考基线一致性事实");
        Equal(
            true,
            staleDeferred[1].StartsWith("FloatingReferenceBaseline 源码树模式验证失败", StringComparison.Ordinal),
            "次条延后项为悬浮窗基线比对失败");

        // 开启延后但基线未过期时记录为空。
        var currentRecord = new List<string>();
        var currentSnapshot = ValidationReportContract.Seal(
            CreateValidationReportContractFixture(facts, requested: true),
            facts,
            ReferenceBaselineDeferral.InMemory(currentRecord));
        var currentDeferred = currentSnapshot["DeferredReferenceBaselineFailures"] as string[];
        Equal(0, currentDeferred?.Length ?? -1, "基线未过期时延后字段为空数组");
        Equal(0, currentRecord.Count, "基线未过期时延后记录为空");

        void MustRejectDeferred(Action<Dictionary<string, object?>> mutate, string subject)
        {
            var record = new List<string>();
            var report = CreateValidationReportContractFixture(facts, requested: true);
            report[ValidationReportContract.ReferenceBaselinesCurrentFact] = false;
            mutate(report);
            Throws<InvalidDataException>(
                () => ValidationReportContract.Seal(report, facts, ReferenceBaselineDeferral.InMemory(record)),
                subject);
            Equal(0, record.Count, $"{subject}：被拒绝的报告不应留下延后记录");
        }

        var otherFact = facts.Keys.First(field =>
            !string.Equals(field, ValidationReportContract.ReferenceBaselinesCurrentFact, StringComparison.Ordinal));
        MustRejectDeferred(report => report[otherFact] = false, "开启延后时契约仍须拒绝其他验证事实失败");
        MustRejectDeferred(
            report =>
            {
                report["MainReferenceBaselineValidated"] = false;
                report["MainReferenceBaselineManifestAvailable"] = false;
            },
            "开启延后时契约仍须拒绝缺少 manifest");
        MustRejectDeferred(
            report =>
            {
                report["MainReferenceBaselineValidated"] = false;
                report["MainReferenceBaselineCaptures"] = Array.Empty<object>();
            },
            "开启延后时契约仍须拒绝没有实拍");

        // 文件模式 ReferenceBaselineDeferral.FromEnvironment：拒绝不存在或相对路径，接受预建文件并追加 UTF-8 无 BOM 记录。
        WithTemporaryDirectory(tempDir =>
        {
            var previousEnv = Environment.GetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable);
            try
            {
                Environment.SetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable, null);
                Equal(true, ReferenceBaselineDeferral.FromEnvironment() is null, "未设环境变量时返回 null");

                Environment.SetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable, "relative.log");
                Throws<InvalidDataException>(
                    () => ReferenceBaselineDeferral.FromEnvironment(),
                    "相对路径延后记录应被拒绝");

                var missingPath = Path.Combine(tempDir, "missing.log");
                Environment.SetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable, missingPath);
                Throws<InvalidDataException>(
                    () => ReferenceBaselineDeferral.FromEnvironment(),
                    "不存在的延后记录文件应被拒绝");

                var validPath = Path.Combine(tempDir, "deferral.log");
                File.WriteAllText(validPath, string.Empty, new UTF8Encoding(false));
                Environment.SetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable, validPath);
                var fileDeferral = ReferenceBaselineDeferral.FromEnvironment();
                Equal(true, fileDeferral is not null, "预建文件返回有效延后器");

                var fileStaleReport = CreateValidationReportContractFixture(facts, requested: true);
                fileStaleReport[ValidationReportContract.ReferenceBaselinesCurrentFact] = false;
                _ = ValidationReportContract.Seal(fileStaleReport, facts, fileDeferral);
                var lines = File.ReadAllLines(validPath, Encoding.UTF8);
                Equal(1, lines.Length, "文件延后器写入延后记录");
                Equal(
                    true,
                    lines[0].StartsWith(ValidationReportContract.ReferenceBaselinesCurrentFact, StringComparison.Ordinal),
                    "文件延后器内容匹配");
                Equal(false, HasUtf8Bom(File.ReadAllBytes(validPath)), "延后记录保持 UTF-8 无 BOM");
            }
            finally
            {
                Environment.SetEnvironmentVariable(ReferenceBaselineDeferral.LogPathVariable, previousEnv);
            }
        });
    }
}
