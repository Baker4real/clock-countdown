using System.Text.Encodings.Web;
using System.Text.Json;

namespace MinminCountdown.WindowVerification;

internal enum FactCostProfile
{
    Regular,
    SleepHeavy,
    TimingSensitive
}

internal sealed record FactExecutionUnit(
    string UnitName,
    string Meaning,
    int WeightMs,
    Func<ApplicationTheme, (bool Passed, string Explanation)> Run,
    FactCostProfile Profile = FactCostProfile.Regular);

internal sealed record FactDescriptor(
    string Name,
    string Meaning,
    int WeightMs,
    Func<ApplicationTheme, (bool Passed, string Explanation)> Run,
    FactCostProfile Profile = FactCostProfile.Regular,
    IReadOnlyList<FactExecutionUnit>? SplitUnits = null)
{
    internal bool IsSplit => SplitUnits is { Count: > 1 };

    internal static FactDescriptor Single(
        string name,
        string meaning,
        Func<ApplicationTheme, (bool Passed, string Explanation)> run,
        int weightMs = 1500,
        FactCostProfile profile = FactCostProfile.Regular) =>
        new(name, meaning, weightMs, run, profile, SplitUnits: null);

    internal static FactDescriptor Single(
        string name,
        string meaning,
        Func<(bool Passed, string Explanation)> run,
        int weightMs = 1500,
        FactCostProfile profile = FactCostProfile.Regular) =>
        new(name, meaning, weightMs, _ => run(), profile, SplitUnits: null);

    internal static FactDescriptor Single(
        string name,
        string meaning,
        Action<ApplicationTheme> run,
        int weightMs = 1500,
        FactCostProfile profile = FactCostProfile.Regular) =>
        new(name, meaning, weightMs, theme =>
        {
            run(theme);
            return (true, meaning);
        }, profile, SplitUnits: null);

    internal static FactDescriptor Single(
        string name,
        string meaning,
        Action run,
        int weightMs = 1500,
        FactCostProfile profile = FactCostProfile.Regular) =>
        new(name, meaning, weightMs, _ =>
        {
            run();
            return (true, meaning);
        }, profile, SplitUnits: null);

    internal static FactDescriptor Split(
        string name,
        string meaning,
        Func<ApplicationTheme, (bool Passed, string Explanation)> runWhole,
        int wholeWeightMs,
        IReadOnlyList<FactExecutionUnit> splitUnits,
        FactCostProfile profile = FactCostProfile.Regular) =>
        new(name, meaning, wholeWeightMs, runWhole, profile, splitUnits);

    internal IReadOnlyList<FactExecutionUnit> GetExecutionUnits(bool sharded) =>
        sharded && IsSplit
            ? SplitUnits!
            : [new FactExecutionUnit(Name, Meaning, WeightMs, Run, Profile)];
}

internal sealed record FactShardPlan(
    int ShardCount,
    long[] InitialLoadsMs,
    IReadOnlyList<(int BucketIndex, string UnitName)> PinnedUnits,
    int[] SleepHeavyBuckets,
    int[] TimingSensitiveBuckets,
    int[] RegularBuckets,
    bool TimingAscending);

/// <summary>
/// 单一参数化分片调度器：仅保留现役 4 分片错峰护航策略与通用均匀 LPT 回退，彻底移除已无调用方的 5/6 分片死分支。
/// </summary>
internal static class FactShardScheduler
{
    internal const int DefaultShardCount = 4;

    private static FactShardPlan CreatePlan(int shardTotal)
    {
        if (shardTotal == DefaultShardCount)
        {
            // 4 分片三波错峰隔离排程：
            // 1) 桶 0 在 ApplicationValidation 跨过弹层门禁后（t≈44s）独自先发，承接全部 SleepHeavy 场景；
            // 2) 桶 2 首位先以 MonthlySalary 完成冷 JIT/模板预热，紧随其后完成 FloatingNoteOverflow 与 FloatingDusk 到站动画；
            // 3) 桶 3 首位固定 MotionInterruption409，其余短时序敏感项按时长升序均衡落入 [3, 2] 低并发护航窗；
            // 4) 常规场景按先发偏置（0 / 52s / 54s / 52s）LPT 均衡填入 [1, 2, 3, 0]。
            return new FactShardPlan(
                ShardCount: DefaultShardCount,
                InitialLoadsMs: [0, 52000, 54000, 52000],
                PinnedUnits:
                [
                    (2, ExtendedNumericInputsScenario.MonthlySalaryFactName),
                    (2, FloatingNoteOverflowMenuScenario.InteractionsAndMotionFactName),
                    (2, FloatingDuskScenario.FactName),
                    (3, MotionInterruptionReducedMotionAndIdleGateScenario.FactName)
                ],
                SleepHeavyBuckets: [0],
                TimingSensitiveBuckets: [3, 2],
                RegularBuckets: [1, 2, 3, 0],
                TimingAscending: true);
        }

        var allBuckets = Enumerable.Range(0, shardTotal).ToArray();
        return new FactShardPlan(
            ShardCount: shardTotal,
            InitialLoadsMs: new long[shardTotal],
            PinnedUnits: Array.Empty<(int, string)>(),
            SleepHeavyBuckets: allBuckets,
            TimingSensitiveBuckets: allBuckets,
            RegularBuckets: allBuckets,
            TimingAscending: false);
    }

    internal static IReadOnlyList<IReadOnlyList<FactExecutionUnit>> AssignBuckets(
        IReadOnlyList<FactExecutionUnit> allUnits,
        int shardTotal)
    {
        if (shardTotal <= 1)
        {
            return [allUnits.ToArray()];
        }

        var plan = CreatePlan(shardTotal);
        var loads = (long[])plan.InitialLoadsMs.Clone();
        var buckets = Enumerable.Range(0, plan.ShardCount)
            .Select(_ => new List<FactExecutionUnit>())
            .ToArray();
        var assigned = new HashSet<int>();

        static int PickLightest(long[] bucketLoads, int[] candidates)
        {
            var best = candidates[0];
            for (var i = 1; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                if (bucketLoads[candidate] < bucketLoads[best])
                {
                    best = candidate;
                }
            }

            return best;
        }

        void AssignToBucket(int unitIndex, int bucketIndex)
        {
            buckets[bucketIndex].Add(allUnits[unitIndex]);
            loads[bucketIndex] += allUnits[unitIndex].WeightMs;
            assigned.Add(unitIndex);
        }

        // 1) SleepHeavy 单元按耗时降序分配到睡眠桶。
        foreach (var idx in Enumerable.Range(0, allUnits.Count)
                     .Where(i => allUnits[i].Profile == FactCostProfile.SleepHeavy)
                     .OrderByDescending(i => allUnits[i].WeightMs)
                     .ThenBy(i => i))
        {
            AssignToBucket(idx, PickLightest(loads, plan.SleepHeavyBuckets));
        }

        // 2) 固定护航/预热顺序单元按声明顺序落入指定桶头部。
        foreach (var (bucketIndex, unitName) in plan.PinnedUnits)
        {
            for (var i = 0; i < allUnits.Count; i++)
            {
                if (!assigned.Contains(i) &&
                    string.Equals(allUnits[i].UnitName, unitName, StringComparison.Ordinal))
                {
                    AssignToBucket(i, bucketIndex);
                    break;
                }
            }
        }

        // 3) 其余 TimingSensitive 单元分配到时序护航桶。
        var timingQuery = Enumerable.Range(0, allUnits.Count)
            .Where(i => !assigned.Contains(i) && allUnits[i].Profile == FactCostProfile.TimingSensitive);
        var orderedTiming = plan.TimingAscending
            ? timingQuery.OrderBy(i => allUnits[i].WeightMs).ThenBy(i => i)
            : timingQuery.OrderByDescending(i => allUnits[i].WeightMs).ThenBy(i => i);
        foreach (var idx in orderedTiming)
        {
            AssignToBucket(idx, PickLightest(loads, plan.TimingSensitiveBuckets));
        }

        // 4) 其余常规单元按 LPT 降序填平全部桶。
        foreach (var idx in Enumerable.Range(0, allUnits.Count)
                     .Where(i => !assigned.Contains(i))
                     .OrderByDescending(i => allUnits[i].WeightMs)
                     .ThenBy(i => i))
        {
            AssignToBucket(idx, PickLightest(loads, plan.RegularBuckets));
        }

        if (assigned.Count != allUnits.Count)
        {
            throw new InvalidOperationException(
                $"分片调度漏分配验证单元：assigned={assigned.Count}, total={allUnits.Count}。");
        }

        return buckets;
    }

    internal static IReadOnlyList<FactExecutionUnit> SelectShard(
        IReadOnlyList<FactExecutionUnit> allUnits,
        int shardIndex,
        int shardTotal)
    {
        var buckets = AssignBuckets(allUnits, shardTotal);
        return buckets[shardIndex];
    }
}

/// <summary>
/// 全部 84 条独立窗口验证事实的唯一权威声明式注册表。
/// 每条事实的名称、中文含义、耗时画像与拆分单元就地声明在各自场景类中，此处仅汇总、校验不变量并输出确定性 JSON 清单。
/// </summary>
internal static class FactRegistry
{
    internal const int ExpectedFactCount = 84;
    internal const int DefaultShardCount = FactShardScheduler.DefaultShardCount;

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    internal static IReadOnlyList<FactDescriptor> All { get; } = BuildAndValidate();

    private static IReadOnlyList<FactDescriptor> BuildAndValidate()
    {
        FactDescriptor[] facts =
        [
            ..MainCoastScenario.Facts,
            ..EmptyStateScenario.Facts,
            ..EmptyStateOverflowScenario.Facts,
            ..WindowSmokeScenario.Facts,
            ..FloatingNoteSearchScenario.Facts,
            ..ReminderCenterLongTitleScenario.Facts,
            ..ReminderCenterSnoozeMenuScenario.Facts,
            ..ReminderCenterCreamPolishAndRightAxisScenario.Facts,
            ..ReminderRulesEditorScenario.Facts,
            ..ReminderRulesEditorCopyAndPreviewScenario.Facts,
            ..FloatingQuickAddErrorLayoutScenario.Facts,
            ..SecondaryWindowDwmChromeScenario.Facts,
            ..ConfirmationStartupChromeScenario.Facts,
            ..TagRenameSyncScenario.Facts,
            ..InputFocusAndErrorScenario.Facts,
            ..SharedScrollBarScenario.Facts,
            ..FloatingBottomStatusAutomationScenario.Facts,
            ..DisabledStateScenario.Facts,
            ..MainWindowAlignmentAndPolishScenario.Facts,
            ..FloatingWorkdayCompletionScenario.Facts,
            ..ReminderRulesFixedIntervalScenario.Facts,
            ..OverlayBorderAndFilterMatchModeScenario.Facts,
            ..DatePickerSingleBoxScenario.Facts,
            ..MainWindowRefreshScenario.Facts,
            ..SpacingTokenWiringScenario.Facts,
            ..TagManagerAutoSaveScenario.Facts,
            ..FloatingNoteOverflowMenuScenario.Facts,
            ..CountdownDeadlineTimeInputScenario.Facts,
            ..ExtendedNumericInputsScenario.Facts,
            ..TimeInputSpreadScenario.Facts,
            ..IconGeometryAndVectorIconsScenario.Facts,
            ..FormErrorBordersSpreadScenario.Facts,
            ..ViewModelSourceGeneratorScenario.Facts,
            ..FloatingNoteBodyWidthOptionBScenario.Facts,
            ..FloatingVectorCardSurfaceScenario.Facts,
            ..ThemeLayeredControlSurfaceScenario.Facts,
            ..ControlBoxModelScenario.Facts,
            ..MotionFoundationScenario.Facts,
            ..MainWindowIssue362PolishScenario.Facts,
            ..MainWindowIssue363PolishScenario.Facts,
            ..MainWindowIssue364PolishScenario.Facts,
            ..Issue365ScrollContextScenario.Facts,
            ..FloatingDuskScenario.Facts,
            ..FloatingIssue366CountdownScenario.Facts,
            ..CrossWindowVisualParityScenario.Facts,
            ..CrossDpiScreenReaderAndHighContrastScenario.Facts,
            ..MotionInterruptionReducedMotionAndIdleGateScenario.Facts,
            ..ColorEmojiRenderingScenario.Facts,
            ..CountdownPointerDragReorderScenario.Facts,
            ..CountdownKeyboardBadgeAndResetScenario.Facts,
            ..CountdownCrossWindowSyncAndRestartScenario.Facts
        ];

        ValidateInvariants(facts);
        return facts;
    }

    private static void ValidateInvariants(IReadOnlyList<FactDescriptor> facts)
    {
        if (facts.Count != ExpectedFactCount)
        {
            throw new InvalidOperationException(
                $"独立验证事实总数与锚点不一致：actual={facts.Count}, expected={ExpectedFactCount}。");
        }

        var seenFactNames = new HashSet<string>(StringComparer.Ordinal);
        var seenShardedUnits = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in facts)
        {
            if (string.IsNullOrWhiteSpace(fact.Name))
            {
                throw new InvalidOperationException("注册表中存在空事实名称。");
            }

            if (string.IsNullOrWhiteSpace(fact.Meaning))
            {
                throw new InvalidOperationException($"事实 {fact.Name} 缺少中文含义说明。");
            }

            if (!seenFactNames.Add(fact.Name))
            {
                throw new InvalidOperationException($"注册表中存在重复事实名称：{fact.Name}。");
            }

            if (fact.SplitUnits is { Count: > 0 })
            {
                if (fact.SplitUnits.Count < 2)
                {
                    throw new InvalidOperationException($"拆分事实 {fact.Name} 至少需要 2 个执行单元。");
                }

                foreach (var unit in fact.SplitUnits)
                {
                    if (!unit.UnitName.StartsWith(fact.Name + "#", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            $"拆分单元名称 {unit.UnitName} 必须以 {fact.Name}# 为前缀。");
                    }

                    if (!seenShardedUnits.Add(unit.UnitName))
                    {
                        throw new InvalidOperationException($"存在重复拆分单元名称：{unit.UnitName}。");
                    }
                }
            }
            else if (!seenShardedUnits.Add(fact.Name))
            {
                throw new InvalidOperationException($"存在重复执行单元名称：{fact.Name}。");
            }
        }
    }

    internal static IReadOnlyList<FactExecutionUnit> BuildExecutionUnits(bool sharded)
    {
        var units = new List<FactExecutionUnit>(All.Count + 8);
        foreach (var fact in All)
        {
            units.AddRange(fact.GetExecutionUnits(sharded));
        }

        return units;
    }

    internal static IReadOnlyList<FactExecutionUnit> SelectUnits(string? factFilter, int shardIndex, int shardTotal)
    {
        if (factFilter is not null)
        {
            // 按 --fact 精确过滤：支持匹配整条事实名或拆分单元名。
            var unsharded = BuildExecutionUnits(sharded: false);
            var exact = unsharded
                .Where(unit => string.Equals(unit.UnitName, factFilter, StringComparison.Ordinal))
                .ToList();
            if (exact.Count > 0)
            {
                return exact;
            }

            return BuildExecutionUnits(sharded: true)
                .Where(unit => string.Equals(unit.UnitName, factFilter, StringComparison.Ordinal))
                .ToList();
        }

        var units = BuildExecutionUnits(sharded: shardTotal > 1);
        return FactShardScheduler.SelectShard(units, shardIndex, shardTotal);
    }

    internal static string BuildManifestJson()
    {
        var shardedUnits = BuildExecutionUnits(sharded: true);
        var buckets = FactShardScheduler.AssignBuckets(shardedUnits, DefaultShardCount);
        var shardLookup = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var shardIndex = 0; shardIndex < buckets.Count; shardIndex++)
        {
            foreach (var unit in buckets[shardIndex])
            {
                shardLookup.Add(unit.UnitName, shardIndex);
            }
        }

        var manifest = new
        {
            SchemaVersion = 1,
            FactCount = All.Count,
            DefaultShardCount,
            Facts = All.Select(fact => new
            {
                fact.Name,
                fact.Meaning,
                fact.WeightMs,
                Profile = fact.Profile.ToString(),
                fact.IsSplit,
                ExecutionUnits = fact.GetExecutionUnits(sharded: true).Select(unit => new
                {
                    unit.UnitName,
                    unit.Meaning,
                    unit.WeightMs,
                    Profile = unit.Profile.ToString(),
                    ShardIndex = shardLookup[unit.UnitName]
                }).ToArray()
            }).ToArray(),
            Shards = buckets.Select((bucket, index) => new
            {
                ShardIndex = index,
                UnitNames = bucket.Select(unit => unit.UnitName).ToArray(),
                EstimatedWeightMs = bucket.Sum(unit => (long)unit.WeightMs)
            }).ToArray()
        };

        return JsonSerializer.Serialize(manifest, ManifestJsonOptions);
    }
}
