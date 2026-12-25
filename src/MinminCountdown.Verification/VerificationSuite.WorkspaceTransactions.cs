using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifyDesktopWorkspaceSnapshotAndFilter()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var clock = new CountingClock(nowUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var stateChangedCount = 0;
            object? stateChangedSender = null;
            workspace.StateChanged += (sender, _) =>
            {
                stateChangedCount++;
                stateChangedSender = sender;
            };
            Applied(workspace, new SaveCountdownChange(null, "工作区未到期倒计时", nowUtc.AddDays(2), []), "保存未到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "工作区已到期倒计时", nowUtc.AddDays(-2), []), "保存已到期倒计时");

            var readsBeforeSnapshot = clock.ReadCount;
            var unfiltered = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeSnapshot, "一次快照读取业务时钟次数");
            RejectsWrite(
                () => ((IList<CountdownRecord>)unfiltered.Settings.Countdowns).Clear(),
                "快照外层倒计时集合");
            RejectsWrite(
                () => ((IList<string>)unfiltered.Settings.Countdowns[0].TagIds).Add("绕过写入"),
                "快照嵌套标签 ID 集合");

            var eventsBeforeFilter = stateChangedCount;
            workspace.ApplyFilter(unfiltered.Filter with { CountdownStatus = CountdownStatusFilter.Active });
            Equal(eventsBeforeFilter + 1, stateChangedCount, "换筛选值的状态变更次数");
            Equal(true, ReferenceEquals(workspace, stateChangedSender), "状态变更事件发送者是工作区");
            var filtered = workspace.Snapshot;
            Equal(2, unfiltered.AllCountdowns.Count, "筛选前全部倒计时数");
            SequenceEqual(
                new[] { "工作区未到期倒计时" },
                filtered.VisibleCountdowns.Select(record => record.Name).ToArray(),
                "只看进行中时的可见倒计时");
            Equal(2, filtered.AllCountdowns.Count, "筛选后全部倒计时数");
            Equal(1, filtered.AppliedFilterCount, "已应用筛选数");

            var reloaded = DesktopWorkspace.Load(settingsPath, store).Snapshot;
            Equal(2, reloaded.Settings.Countdowns.Count, "重新加载后的倒计时数");
            Equal(nowUtc, reloaded.UtcNow, "快照 UTC 时刻");
            Equal(TimeSpan.FromHours(8), reloaded.BeijingNow.Offset, "快照北京时间偏移");
        });
    }

    private static void VerifyDesktopWorkspaceFilterIsOneNormalizedValue()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore(clock: new FixedClock(new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero)));
            store.Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Tags =
                    [
                        new TagRecord("tag-first", "第一标签", null),
                        new TagRecord("tag-second", "第二标签", null)
                    ]
                });
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;

            // 标签 ID 按序号忽略大小写比较：重复项只留首次出现的写法，顺序不变。
            var callerTagIds = new[] { "tag-second", "TAG-FIRST", "TAG-SECOND", "tag-first" };
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = callerTagIds,
                NoteDate = "2034-05-06",
                UndatedNotesOnly = true
            });
            var stored = workspace.Snapshot.Filter;
            SequenceEqual(new[] { "tag-second", "TAG-FIRST" }, stored.SelectedTagIds, "去重后的筛选标签 ID");
            Equal(null, stored.NoteDate, "只看无日期时的具体日期");
            RejectsWrite(() => ((IList<string>)stored.SelectedTagIds)[0] = "绕过写入", "已存筛选标签 ID 集合");
            callerTagIds[0] = "调用方改写";
            SequenceEqual(
                new[] { "tag-second", "TAG-FIRST" },
                workspace.Snapshot.Filter.SelectedTagIds,
                "调用方改写数组后的筛选标签 ID");

            Applied(workspace, new DeleteTagChange("TAG-SECOND"), "删除筛选中的标签");
            Equal(2, stateChangedCount, "换筛选值与删除标签的状态变更次数");
            SequenceEqual(new[] { "TAG-FIRST" }, workspace.Snapshot.Filter.SelectedTagIds, "删除标签后的筛选标签 ID");
        });
    }

    private static void VerifyDesktopWorkspaceFailedCommitChangesNothing()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(nowUtc)));
            Applied(workspace, new SaveCountdownChange(null, "已落盘倒计时", nowUtc.AddDays(2), []), "保存首个倒计时");
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;
            var memoryBefore = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBefore = File.ReadAllBytes(settingsPath);
            Directory.CreateDirectory(settingsPath + ".tmp");

            var failed = workspace.Apply(
                new SaveCountdownChange(null, "不应污染工作区状态的倒计时", nowUtc.AddDays(3), []));

            Equal(false, failed.Succeeded, "落盘失败的提交结果");
            Equal(0, stateChangedCount, "落盘失败的状态变更次数");
            Equal(memoryBefore, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "落盘失败后的内存设置");
            Equal(true, diskBefore.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "落盘失败后的设置文件字节");
        });
    }

    private static void VerifyDesktopWorkspaceObserverFailureSurfacesAfterCommit()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            workspace.StateChanged += (_, _) => throw new IOException("observer failure");

            var propagated = false;
            try
            {
                workspace.Apply(new SaveCountdownChange(null, "observer 异常前已落盘", nowUtc.AddDays(3), []));
            }
            catch (IOException exception) when (exception.Message == "observer failure")
            {
                propagated = true;
            }

            Equal(true, propagated, "观察者异常传给调用方");
            Equal(
                1,
                workspace.Snapshot.Settings.Countdowns.Count(record => record.Name == "observer 异常前已落盘"),
                "观察者异常后内存中的倒计时数");
            Equal(
                1,
                DesktopWorkspace.Load(settingsPath, store).Snapshot.Settings.Countdowns
                    .Count(record => record.Name == "observer 异常前已落盘"),
                "观察者异常后磁盘上的倒计时数");
        });
    }

    private static void VerifyDesktopWorkspaceCompatibleOnceEditKeepsRuleId()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var onceDueUtc = nowUtc.AddMinutes(1);
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "工作区一次性提醒事务",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    ReminderSchedule.CreateOnce(onceDueUtc)),
                "保存一次性提醒便签");
            var saved = workspace.Snapshot.Settings.Notes.Single();
            var ruleId = saved.ReminderRules.Single().Id;

            Applied(
                workspace,
                new SaveNoteChange(
                    saved.Id,
                    "工作区一次性提醒事务（已编辑正文）",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    ReminderRuleCompatibility.ToLegacy(workspace.Snapshot.Settings, saved)),
                "按兼容提醒编辑正文");
            Equal(ruleId, workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single().Id, "兼容编辑后的规则 ID");

            var due = workspace.GetDueReminders(nowUtc.AddMinutes(2)).Single(note => note.Id == saved.Id);
            Equal(true, workspace.ConfirmReminderDisplayed(due, nowUtc.AddMinutes(2)).Succeeded, "确认一次性提醒已显示");

            var reloaded = DesktopWorkspace.Load(settingsPath, store);
            var settings = reloaded.Snapshot.Settings;
            var delivered = ReminderRuleCompatibility.ToLegacy(settings, settings.Notes.Single()) as OnceReminder;
            Equal<OnceDeliveryState?>(OnceDeliveryState.Delivered, delivered?.Delivery, "重新加载后的一次性提醒送达状态");
            var state = settings.ReminderStates[ruleId];
            Equal<DateTimeOffset?>(onceDueUtc, state.HandledThroughUtc, "一次性提醒处理到的时刻");
            Equal(
                $"{ruleId}|2034-05-06T01:03:03.0000000+00:00",
                state.LastDeliveredOccurrenceKey,
                "一次性提醒送达的 occurrence key");
            Equal(0, reloaded.GetDueReminders(nowUtc).Count, "送达后仍到期的提醒数");
        });
    }

    private static void VerifyDesktopWorkspaceMultiRuleNoteKeepsRulesAndStates()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var once = new AbsoluteOnceReminderRule("multi-once", nowUtc.AddHours(1));
            var repeat = new FixedIntervalReminderRule("multi-repeat", nowUtc.AddHours(2), new ReminderInterval(30));
            var rules = new ReminderRule[] { once, repeat };
            var onceState = new ReminderRuleState(
                once.Id,
                once.ScheduledUtc,
                ReminderOccurrenceKey.Create(once, once.ScheduledUtc).ToString());
            var repeatState = new ReminderRuleState(repeat.Id, repeat.FirstDueUtc, null);
            store.Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Notes = [new NoteRecord("multi-note", "多规则便签", "2034-05-06", false, ["multi-original-tag"], rules)],
                    Tags =
                    [
                        new TagRecord("multi-original-tag", "多规则原标签", null),
                        new TagRecord("multi-edited-tag", "多规则新标签", null)
                    ],
                    ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
                    {
                        [once.Id] = onceState,
                        [repeat.Id] = repeatState
                    }
                });
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            NoteRecord Note() => workspace.Snapshot.Settings.Notes.Single();
            ReminderRuleState? State(string ruleId) =>
                workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(ruleId);

            Applied(
                workspace,
                new SaveNoteChange("multi-note", "多规则便签（仅正文编辑）", new DateTime(2034, 5, 7), false, ["multi-edited-tag"], rules),
                "只改正文、日期与标签");
            Equal("多规则便签（仅正文编辑）", Note().Text, "编辑后的正文");
            Equal("2034-05-07", Note().Date, "编辑后的日期");
            SequenceEqual(new[] { "multi-edited-tag" }, Note().TagIds, "编辑后的标签");
            SequenceEqual(rules, Note().ReminderRules, "编辑后的提醒规则");
            Equal(onceState, State(once.Id), "编辑后的一次规则状态");
            Equal(repeatState, State(repeat.Id), "编辑后的重复规则状态");

            Applied(workspace, new SetNoteCompletionChange("multi-note", true), "完成多规则便签");
            Applied(workspace, new SetNoteCompletionChange("multi-note", false), "重新打开多规则便签");
            Equal(false, Note().IsCompleted, "重新打开后的完成状态");
            SequenceEqual(rules, Note().ReminderRules, "完成再打开后的提醒规则");
            Equal(onceState, State(once.Id), "完成再打开后的一次规则状态");
            Equal(repeatState, State(repeat.Id), "完成再打开后的重复规则状态");

            // 单提醒兼容编辑会压掉界面看不到的其余规则，必须整条拒绝。
            var beforeLegacyEdit = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var legacyEdit = workspace.Apply(new SaveNoteChange(
                "multi-note",
                "不得压掉隐藏规则",
                new DateTime(2034, 5, 7),
                false,
                [],
                ReminderSchedule.CreateRepeating(nowUtc.AddHours(3), 45)));
            Equal(false, legacyEdit.Succeeded, "单提醒兼容编辑覆盖多条规则的结果");
            Equal(beforeLegacyEdit, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "拒绝兼容编辑后的内存设置");

            Applied(
                workspace,
                new SaveNoteChange(
                    "multi-note",
                    "多规则便签（删除一次规则）",
                    new DateTime(2034, 5, 7),
                    false,
                    ["multi-edited-tag"],
                    new ReminderRule[] { repeat }),
                "删除一次规则");
            SequenceEqual(new ReminderRule[] { repeat }, Note().ReminderRules, "删除一次规则后的提醒规则");
            Equal(null, State(once.Id), "删除一次规则后的该规则状态");
            Equal(repeatState, State(repeat.Id), "删除一次规则后的重复规则状态");

            var failedRules = new ReminderRule[]
            {
                repeat,
                new AbsoluteOnceReminderRule("multi-failed-rule", nowUtc.AddHours(4))
            };
            var memoryBeforeFailure = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeFailure = File.ReadAllBytes(settingsPath);
            Directory.CreateDirectory(settingsPath + ".tmp");
            var failedSave = workspace.Apply(new SaveNoteChange(
                "multi-note",
                "不应提交的规则集合",
                new DateTime(2034, 5, 8),
                false,
                [],
                failedRules));
            Directory.Delete(settingsPath + ".tmp");
            Equal(false, failedSave.Succeeded, "落盘失败的规则保存结果");
            Equal(memoryBeforeFailure, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "规则保存落盘失败后的内存设置");
            Equal(true, diskBeforeFailure.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "规则保存落盘失败后的设置文件字节");
            SequenceEqual(
                new[] { "multi-repeat", "multi-failed-rule" },
                failedRules.Select(rule => rule.Id).ToArray(),
                "调用方的候选规则数组");
        });
    }

    private static void VerifyDesktopWorkspaceNoteDueRulesStayIndependent()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(nowUtc)));
            var ruleA = new AbsoluteOnceReminderRule("multi-due-a", nowUtc.AddMinutes(5));
            var ruleB = new AbsoluteOnceReminderRule("multi-due-b", nowUtc.AddMinutes(6));
            var dueUtc = nowUtc.AddMinutes(7);
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "同一便签的两条到期规则",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    new ReminderRule[] { ruleA, ruleB }),
                "保存两条到期规则");
            var note = workspace.Snapshot.Settings.Notes.Single();
            SequenceEqual(
                new[] { "multi-due-a", "multi-due-b" },
                workspace.GetDueReminderOccurrences(dueUtc).Select(occurrence => occurrence.Rule.Id).ToArray(),
                "确认前的到期规则");

            Equal(true, workspace.ConfirmReminderDisplayed(note, ruleA.Id, ruleA.ScheduledUtc).Succeeded, "确认第一条规则已显示");
            var afterConfirmation = workspace.GetDueReminderOccurrences(dueUtc);
            SequenceEqual(
                new[] { "multi-due-a", "multi-due-b" },
                afterConfirmation.Select(occurrence => occurrence.Rule.Id).ToArray(),
                "确认第一条后的到期规则");
            Equal(ruleA.ScheduledUtc, afterConfirmation[0].ScheduledUtc, "第一条规则的 occurrence 时刻");
        });
    }

    private static void VerifyDesktopWorkspaceCountdownRelativeReminders()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2037, 6, 1, 2, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var relative = new CountdownRelativeReminderRule("countdown-relative-rule", 60);
            var initialTargetUtc = nowUtc.AddHours(2);
            Applied(
                workspace,
                new SaveCountdownChange(null, "相对提醒事务探针", initialTargetUtc, [], [relative]),
                "保存带相对提醒的倒计时");
            var countdown = workspace.Snapshot.Settings.Countdowns.Single();
            clock.UtcNow = nowUtc.AddHours(1);
            var initialDue = workspace.GetDueReminderOccurrences(clock.UtcNow).Single();
            Equal(ReminderSourceKind.Countdown, initialDue.SourceKind, "相对 occurrence 来源类型");
            Equal(countdown.Id, initialDue.SourceId, "相对 occurrence 来源 ID");
            Equal(nowUtc.AddHours(1), initialDue.ScheduledUtc, "目标减提前量的 occurrence 时刻");

            var laterTargetUtc = initialTargetUtc.AddHours(1);
            Applied(
                workspace,
                new SaveCountdownChange(countdown.Id, countdown.Name, laterTargetUtc, countdown.TagIds, countdown.ReminderRules),
                "目标后移");
            Equal(0, workspace.GetDueReminderOccurrences(clock.UtcNow).Count, "目标后移后仍到期的旧 occurrence 数");
            clock.UtcNow = laterTargetUtc.AddMinutes(-60);
            var laterDue = workspace.GetDueReminderOccurrences(clock.UtcNow).Single();
            Equal(relative.Id, laterDue.Rule.Id, "目标后移后的规则 ID");
            Equal(laterTargetUtc.AddMinutes(-60), laterDue.ScheduledUtc, "目标后移后的 occurrence 时刻");

            var earlierTargetUtc = clock.UtcNow.AddMinutes(90);
            Applied(
                workspace,
                new SaveCountdownChange(countdown.Id, countdown.Name, earlierTargetUtc, countdown.TagIds, countdown.ReminderRules),
                "目标前移");
            var earlierScheduledUtc = clock.UtcNow.AddMinutes(30);
            clock.UtcNow = earlierScheduledUtc;
            Equal(
                earlierScheduledUtc,
                workspace.GetDueReminderOccurrences(clock.UtcNow).Single().ScheduledUtc,
                "目标前移后重算的 occurrence 时刻");

            var memoryBeforeRejection = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeRejection = File.ReadAllBytes(settingsPath);
            var rejected = workspace.Apply(new SaveCountdownChange(
                countdown.Id,
                countdown.Name,
                clock.UtcNow.AddMinutes(60),
                countdown.TagIds,
                countdown.ReminderRules));
            Equal(false, rejected.Succeeded, "派生时刻已过去的目标保存结果");
            Equal(ReminderRuleEditingErrorTarget.RelativeOffset, rejected.ReminderRuleErrorTarget, "派生时刻已过去的错误位置");
            Equal(memoryBeforeRejection, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "拒绝后的内存设置");
            Equal(true, diskBeforeRejection.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "拒绝后的设置文件字节");

            var current = workspace.Snapshot.Settings.Countdowns.Single();
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, current.Id, relative.Id, earlierScheduledUtc).Succeeded,
                "确认倒计时相对 occurrence 已显示");
            Applied(
                workspace,
                new SaveCountdownChange(current.Id, current.Name, current.TargetUtc, current.TagIds, []),
                "删除倒计时的提醒规则");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(relative.Id), "删除规则后残留该规则状态");

            var replacement = new CountdownRelativeReminderRule("countdown-relative-delete", 0);
            var replacementTargetUtc = clock.UtcNow.AddMinutes(10);
            Applied(
                workspace,
                new SaveCountdownChange(current.Id, current.Name, replacementTargetUtc, current.TagIds, [replacement]),
                "换上到点提醒规则");
            clock.UtcNow = replacementTargetUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, current.Id, replacement.Id, replacementTargetUtc).Succeeded,
                "确认到点提醒已显示");
            Applied(workspace, new DeleteCountdownChange(current.Id), "删除倒计时");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "删除后的倒计时数");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(replacement.Id), "删除倒计时后残留其规则状态");
        });
    }

    private static void VerifyDesktopWorkspaceUndoSnapshotIsTakenAtCommit()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var rule = new AbsoluteOnceReminderRule("undo-snapshot-rule", nowUtc.AddMinutes(30));
            Applied(
                workspace,
                new SaveNoteChange(null, "撤销快照便签", null, false, [], new ReminderRule[] { rule }),
                "保存带提醒的便签");
            var note = workspace.Snapshot.Settings.Notes.Single();
            var stateBeforeDelivery = workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(rule.Id);
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            // 确认框打开期间提醒照常送达：撤销载荷要带上这次送达，而不是弹框前的状态。
            clock.UtcNow = rule.ScheduledUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, note.Id, rule.Id, rule.ScheduledUtc).Succeeded,
                "确认框期间送达提醒");
            var deliveredState = workspace.Snapshot.Settings.ReminderStates[rule.Id];
            Equal(false, Equals(stateBeforeDelivery, deliveredState), "送达前后的提醒状态不同");
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(note.Id), WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的删除");
            var offer = workspace.UndoOffer;
            Equal<WorkspaceUndoSurface?>(WorkspaceUndoSurface.Floating, offer?.Surface, "撤销载荷所在表面");
            Equal("撤销删除便签「撤销快照便签」", offer?.Payload.AccessibleName, "撤销入口名称");
            Equal(deliveredState, (offer?.Payload as DeletedRecordUndo)?.ReminderStates[rule.Id], "撤销载荷里的提醒状态");
            Equal(1, changes.Count, "提供撤销的槽变更次数");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销删除");
            Equal("撤销快照便签", workspace.Snapshot.Settings.Notes.Single().Text, "撤销恢复的便签");
            Equal(deliveredState, workspace.Snapshot.Settings.ReminderStates[rule.Id], "撤销恢复的提醒状态");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销成功后的槽");
            Equal(2, changes.Count, "撤销成功后的槽变更次数");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Restored, changes[1].EndReason, "撤销成功的槽结束原因");
        });
    }

    private static void VerifyDesktopWorkspaceUndoSlotKeepsOnlyLatestOffer()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new SettableClock(nowUtc)));
            Applied(workspace, new SaveCountdownChange(null, "槽替换倒计时", nowUtc.AddDays(2), []), "保存倒计时");
            Applied(
                workspace,
                new SaveNoteChange(null, "槽替换便签", null, false, [], Array.Empty<ReminderRule>()),
                "保存便签");
            var countdown = workspace.Snapshot.Settings.Countdowns.Single();
            var note = workspace.Snapshot.Settings.Notes.Single();
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteCountdownChange(countdown.Id), WorkspaceUndoSurface.Main).Succeeded,
                "主窗口带撤销的删除");
            var deleteOffer = workspace.UndoOffer;
            Equal(
                true,
                workspace.ApplyWithUndo(new SetNoteCompletionChange(note.Id, true), WorkspaceUndoSurface.Floating).Succeeded,
                "悬浮窗带撤销的完成");
            Equal(2, changes.Count, "两次提供撤销的槽变更次数");
            Equal<WorkspaceUndoSurface?>(WorkspaceUndoSurface.Floating, changes[1].Current?.Surface, "替换后的槽表面");
            Equal("撤销完成便签「槽替换便签」", changes[1].Current?.Payload.AccessibleName, "替换后的撤销入口名称");
            Equal(deleteOffer, changes[1].Ended, "被替换的载荷");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Superseded, changes[1].EndReason, "被替换载荷的结束原因");

            var wrongSurface = workspace.Undo(WorkspaceUndoSurface.Main);
            Equal(false, wrongSurface.Succeeded, "从未发起的表面撤销");
            Equal("没有可撤销的操作。", wrongSurface.Error, "从未发起的表面撤销的错误");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "被替换的删除不能再恢复");

            Throws<ArgumentException>(
                () => workspace.ApplyWithUndo(new SetNoteCompletionChange(note.Id, false), WorkspaceUndoSurface.Main),
                "重新打开便签申请撤销");
            Equal(true, workspace.Snapshot.Settings.Notes.Single().IsCompleted, "被拒绝的重新打开没有提交");
            Equal(2, changes.Count, "失败的撤销与被拒绝的变更不改槽");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销最近一次完成");
            Equal(false, workspace.Snapshot.Settings.Notes.Single().IsCompleted, "撤销完成后的便签");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "撤销完成不恢复更早的删除");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销后的槽");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "空槽再次撤销");
        });
    }

    private static void VerifyDesktopWorkspaceUndoExpiresAtTenSeconds()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "到期甲", "到期乙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);
            Equal(TimeSpan.FromSeconds(10), DesktopWorkspace.UndoWindow, "撤销窗口");

            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("到期甲")), WorkspaceUndoSurface.Main).Succeeded,
                "第一次带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(6);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("到期乙")), WorkspaceUndoSurface.Main).Succeeded,
                "6 秒后第二次带撤销的删除");

            // 新载荷重新计满 10 秒：第一次删除后第 15.9999999 秒仍在，第 16 秒（新载荷满 10 秒）收起。
            clock.UtcNow = nowUtc.AddSeconds(16).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「到期乙」", workspace.UndoOffer?.Payload.AccessibleName, "新载荷满 10 秒前的槽");
            clock.UtcNow = nowUtc.AddSeconds(16);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "新载荷满 10 秒的槽");
            Equal(3, changes.Count, "提供、替换与到期的槽变更次数");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Expired, changes[2].EndReason, "到期的结束原因");
            Equal(0, workspace.Snapshot.Settings.Notes.Count, "到期不恢复便签");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "到期后撤销");
            workspace.ExpireUndoIfDue();
            Equal(3, changes.Count, "空槽到期检查不发变更");
        });
    }

    private static void VerifyDesktopWorkspaceUndoHoldPausesOnlyOfferingSurface()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "暂停甲", "暂停乙", "暂停丙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            void At(int seconds)
            {
                clock.UtcNow = nowUtc.AddSeconds(seconds);
                workspace.ExpireUndoIfDue();
            }

            // 另一表面上的悬停不暂停这份载荷。
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停甲")), WorkspaceUndoSurface.Floating).Succeeded,
                "悬浮窗带撤销的删除");
            At(4);
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true);
            At(30);
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "悬停暂停后的槽");
            workspace.SetUndoFocused(WorkspaceUndoSurface.Floating, true);
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
            At(40);
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "焦点仍在时的槽");

            // 焦点离开后按剩余 6 秒继续，而不是重新计满 10 秒。
            workspace.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
            clock.UtcNow = nowUtc.AddSeconds(46).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "剩余时间走完前的槽");
            At(46);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "剩余时间走完的槽");

            // 新载荷落在已被悬停的表面上：从暂停开始，移开后才计满 10 秒。
            At(50);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停乙")), WorkspaceUndoSurface.Main).Succeeded,
                "主窗口带撤销的删除");
            At(120);
            Equal("撤销删除便签「暂停乙」", workspace.UndoOffer?.Payload.AccessibleName, "悬停中提供的槽");
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
            clock.UtcNow = nowUtc.AddSeconds(130).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「暂停乙」", workspace.UndoOffer?.Payload.AccessibleName, "移开后满 10 秒前的槽");
            At(130);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "移开后满 10 秒的槽");

            // 已到点但节拍还没来时悬停，不能把过期载荷留住。
            At(140);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停丙")), WorkspaceUndoSurface.Floating).Succeeded,
                "到点前带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(150);
            WorkspaceUndoEnd? endReason = null;
            workspace.UndoChanged += (_, args) => endReason = args.EndReason;
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "到点后悬停的槽");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Expired, endReason, "到点后悬停的结束原因");
        });
    }

    private static void VerifyDesktopWorkspaceUndoFailuresKeepOfferAndTiming()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "失败甲", "失败乙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            var firstId = Id("失败甲");
            var secondId = Id("失败乙");
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(firstId), WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的删除");
            var offer = workspace.UndoOffer;
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            clock.UtcNow = nowUtc.AddSeconds(5);
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(
                false,
                workspace.ApplyWithUndo(new DeleteNoteChange(secondId), WorkspaceUndoSurface.Main).Succeeded,
                "落盘失败的带撤销删除");
            Equal(offer, workspace.UndoOffer, "提交失败后的槽");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "落盘失败的撤销");
            Equal(offer, workspace.UndoOffer, "撤销失败后的槽");
            Equal(0, changes.Count, "失败时的槽变更次数");
            Directory.Delete(settingsPath + ".tmp");

            clock.UtcNow = nowUtc.AddSeconds(9);
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "失败后重试撤销");
            SequenceEqual(
                new[] { "失败甲", "失败乙" },
                workspace.Snapshot.Settings.Notes.Select(note => note.Text).ToArray(),
                "重试撤销后的便签");

            // 失败的提交不重置计时：第 20 秒提供，第 25 秒失败，仍在第 30 秒到期。
            clock.UtcNow = nowUtc.AddSeconds(20);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(firstId), WorkspaceUndoSurface.Floating).Succeeded,
                "再次带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(25);
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(
                false,
                workspace.ApplyWithUndo(new DeleteNoteChange(secondId), WorkspaceUndoSurface.Main).Succeeded,
                "再次落盘失败的带撤销删除");
            Directory.Delete(settingsPath + ".tmp");
            clock.UtcNow = nowUtc.AddSeconds(30);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "失败没有重置的计时");
        });
    }

    private static void VerifyDesktopWorkspaceBatchUndoRestoresOrderAndStates()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var rule = new AbsoluteOnceReminderRule("batch-undo-rule", nowUtc.AddMinutes(5));
            Applied(
                workspace,
                new SaveNoteChange(null, "批量一", null, false, [], Array.Empty<ReminderRule>()),
                "保存批量一");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量二", null, false, [], new ReminderRule[] { rule }),
                "保存批量二");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量三", null, false, [], Array.Empty<ReminderRule>()),
                "保存批量三");
            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            string[] Texts() => workspace.Snapshot.Settings.Notes.Select(note => note.Text).ToArray();
            clock.UtcNow = rule.ScheduledUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, Id("批量二"), rule.Id, rule.ScheduledUtc).Succeeded,
                "送达批量二的提醒");
            var deliveredState = workspace.Snapshot.Settings.ReminderStates[rule.Id];

            Equal(
                true,
                workspace.ApplyWithUndo(
                    new DeleteNotesChange(new[] { Id("批量二").ToUpperInvariant(), Id("批量一") }),
                    WorkspaceUndoSurface.Main).Succeeded,
                "带撤销的批量删除");
            Equal("已删除 2 条便签。", workspace.UndoOffer?.Payload.OfferedMessage, "批量删除的撤销提示");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(rule.Id), "批量删除清理提醒状态");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量四", null, false, [], Array.Empty<ReminderRule>()),
                "删除后新增便签");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量删除");
            SequenceEqual(new[] { "批量一", "批量二", "批量三", "批量四" }, Texts(), "撤销批量删除后的原位置");
            Equal(deliveredState, workspace.Snapshot.Settings.ReminderStates[rule.Id], "撤销批量删除恢复的提醒状态");

            Equal(
                true,
                workspace.ApplyWithUndo(
                    new SetNotesCompletionChange(new[] { Id("批量三"), Id("批量一") }, true),
                    WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的批量完成");
            Equal("已完成 2 条便签 ·", workspace.UndoOffer?.Payload.OfferedMessage, "批量完成的撤销提示");
            SequenceEqual(
                new[] { true, false, true, false },
                workspace.Snapshot.Settings.Notes.Select(note => note.IsCompleted).ToArray(),
                "批量完成后的完成状态");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销批量完成");
            SequenceEqual(
                new[] { false, false, false, false },
                workspace.Snapshot.Settings.Notes.Select(note => note.IsCompleted).ToArray(),
                "撤销批量完成后的完成状态");
        });
    }

    private static void VerifyDesktopWorkspaceSnapshotTimeIndependentCaching()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, SettingsFixtures.VersionNine, new UTF8Encoding(false));
            var baseUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableCountingClock(baseUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store, migrationUtc: baseUtc);

            var migratedBeforePersist = workspace.Snapshot;
            Equal(true, migratedBeforePersist.SettingsWereMigrated, "迁移启动后的迁移标志");
            workspace.PersistMigrationIfNeeded();
            var afterPersist = workspace.Snapshot;
            Equal(false, afterPersist.SettingsWereMigrated, "持久化迁移后的迁移标志");
            Equal(false, ReferenceEquals(migratedBeforePersist.Settings, afterPersist.Settings), "持久化迁移推进状态版本");

            var tagWork = Applied(workspace, new CreateTagChange("工作", "#FF8A70"), "创建工作标签").CreatedTag!;
            var tagLife = Applied(workspace, new CreateTagChange("生活", "#FFD36B"), "创建生活标签").CreatedTag!;
            var weeklyRule = new CalendarReminderRule(
                "cache-weekly-rule",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2034, 5, 6),
                new TimeOnly(10, 30),
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Wednesday]));
            var onceRule = new AbsoluteOnceReminderRule("cache-once-rule", baseUtc.AddMinutes(5));
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "周提醒便签",
                    new DateTime(2034, 5, 6),
                    false,
                    [tagWork.Id],
                    [weeklyRule, onceRule]),
                "保存带周日历规则和一次性规则的便签");
            Applied(
                workspace,
                new SaveCountdownChange(null, "未来倒计时", baseUtc.AddHours(2), [tagWork.Id]),
                "保存未来倒计时");

            var readsBeforeFirst = clock.ReadCount;
            var first = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeFirst, "首次缓存读取时钟次数");

            clock.UtcNow = baseUtc.AddSeconds(1);
            var readsBeforeSecond = clock.ReadCount;
            var second = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeSecond, "命中缓存时仍只读取一次业务时钟");
            Equal(baseUtc.AddSeconds(1), second.UtcNow, "命中缓存时返回最新 UTC 时刻");
            Equal(ChinaStandardTime.ToBeijingTime(baseUtc.AddSeconds(1)), second.BeijingNow, "命中缓存时返回最新北京时间");
            Equal(true, ReferenceEquals(first.Settings, second.Settings), "未变更时复用冻结 Settings");
            Equal(true, ReferenceEquals(first.AllNotes, second.AllNotes), "未变更时复用 AllNotes");
            Equal(true, ReferenceEquals(first.VisibleNotes, second.VisibleNotes), "未变更时复用 VisibleNotes");
            Equal(true, ReferenceEquals(first.VisibleActiveNotes, second.VisibleActiveNotes), "未变更时复用 VisibleActiveNotes");
            Equal(true, ReferenceEquals(first.Filter, second.Filter), "未变更时复用 Filter");

            // 缓存对象在跨调用复用期间必须深度只读，不能被调用方通过接口强转污染。
            RejectsWrite(
                () => ((IDictionary<string, ReminderRuleState>)second.Settings.ReminderStates).Clear(),
                "缓存快照 ReminderStates 字典");
            RejectsWrite(
                () => ((IList<string>)second.Settings.CustomCountdownOrderIds).Clear(),
                "缓存快照 CustomCountdownOrderIds 列表");
            var frozenWeekly = second.Settings.Notes
                .SelectMany(static note => note.ReminderRules)
                .OfType<CalendarReminderRule>()
                .Single(rule => rule.Id == weeklyRule.Id);
            RejectsWrite(
                () => ((IList<DayOfWeek>)((WeeklyCalendarSelector)frozenWeekly.Selector).Weekdays)[0] = DayOfWeek.Sunday,
                "缓存快照 WeeklyCalendarSelector.Weekdays");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.AllNotes).Clear(),
                "缓存快照 AllNotes");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.VisibleNotes).Clear(),
                "缓存快照 VisibleNotes");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.VisibleActiveNotes).Clear(),
                "缓存快照 VisibleActiveNotes");

            // 只改筛选不改状态：Settings 和 AllNotes 复用，VisibleNotes/VisibleActiveNotes 立即更新。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [tagWork.Id, tagLife.Id]
            });
            var afterFilter = workspace.Snapshot;
            Equal(true, ReferenceEquals(second.Settings, afterFilter.Settings), "仅变更筛选时复用 Settings");
            Equal(true, ReferenceEquals(second.AllNotes, afterFilter.AllNotes), "仅变更筛选时复用 AllNotes");
            Equal(false, ReferenceEquals(second.VisibleNotes, afterFilter.VisibleNotes), "变更筛选后重建 VisibleNotes");
            SequenceEqual(new[] { tagWork.Id, tagLife.Id }, afterFilter.Filter.SelectedTagIds, "筛选标签已更新");

            // StateChanged 回调内读取快照不应让 DeleteTagChange 后续清理 _filter 的结果陈旧。
            DesktopWorkspaceSnapshot? snapshotInsideStateChanged = null;
            workspace.StateChanged += (_, _) => snapshotInsideStateChanged = workspace.Snapshot;
            Applied(workspace, new DeleteTagChange(tagWork.Id), "删除筛选中的工作标签");
            Equal(true, snapshotInsideStateChanged is not null, "StateChanged 内读取到快照");
            Equal(
                false,
                snapshotInsideStateChanged!.Settings.Tags.Any(tag => tag.Id == tagWork.Id),
                "StateChanged 内看到已提交的新标签集");
            var afterDeleteTag = workspace.Snapshot;
            SequenceEqual(new[] { tagLife.Id }, afterDeleteTag.Filter.SelectedTagIds, "删除标签后筛选中已剔除被删标签");
            Equal(0, afterDeleteTag.VisibleNotes.Count, "剔除工作标签后只剩生活标签筛选的可见便签");

            // 失败提交不推进版本、不污染缓存。
            var beforeFailedCommit = workspace.Snapshot;
            var failed = workspace.Apply(new SaveNoteChange(null, "   ", null, false, [], Array.Empty<ReminderRule>()));
            Equal(false, failed.Succeeded, "空正文便签提交失败");
            var afterFailedCommit = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeFailedCommit.Settings, afterFailedCommit.Settings), "失败提交保持 Settings 缓存不变");
            Equal(true, ReferenceEquals(beforeFailedCommit.VisibleNotes, afterFailedCommit.VisibleNotes), "失败提交保持 VisibleNotes 缓存不变");

            // 提醒送达、稍后、知道了与撤销都使状态缓存立即失效。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            var noteId = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "周提醒便签").Id;
            clock.UtcNow = onceRule.ScheduledUtc;
            var beforeDelivery = workspace.Snapshot;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc).Succeeded,
                "送达一次性提醒");
            var afterDelivery = workspace.Snapshot;
            Equal(false, ReferenceEquals(beforeDelivery.Settings, afterDelivery.Settings), "提醒送达使 Settings 缓存失效");
            Equal(true, afterDelivery.Settings.ReminderStates.ContainsKey(onceRule.Id), "送达后立即读取到提醒状态");

            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded,
                "稍后提醒");
            var afterSnooze = workspace.Snapshot;
            Equal(false, ReferenceEquals(afterDelivery.Settings, afterSnooze.Settings), "稍后提醒使 Settings 缓存失效");
            Equal(true, afterSnooze.Settings.ReminderStates[onceRule.Id].ActiveSnooze is not null, "稍后后立即读取到活动稍后");

            Equal(
                true,
                workspace.AcknowledgeReminder(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc).Succeeded,
                "知道了提醒");
            var afterAck = workspace.Snapshot;
            Equal(false, ReferenceEquals(afterSnooze.Settings, afterAck.Settings), "知道了使 Settings 缓存失效");
            Equal(true, afterAck.Settings.ReminderStates[onceRule.Id].LastDispositionOccurrenceKey is not null, "知道了后立即读取到处置键");

            Equal(true, workspace.ApplyWithUndo(new DeleteNoteChange(noteId), WorkspaceUndoSurface.Main).Succeeded, "带撤销删除便签");
            var afterDelete = workspace.Snapshot;
            Equal(false, afterDelete.Settings.Notes.Any(note => note.Id == noteId), "删除后立即不可见");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除便签");
            var afterUndo = workspace.Snapshot;
            Equal(true, afterUndo.Settings.Notes.Any(note => note.Id == noteId), "撤销后立即恢复可见");
        });
    }

    private static void VerifyDesktopWorkspaceSnapshotEquivalenceAndExpiryInvalidation()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, SettingsFixtures.VersionNine, new UTF8Encoding(false));
            var baseUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store, migrationUtc: baseUtc);

            void AssertMatchesOracle(string step)
            {
                var actual = workspace.Snapshot;
                var expected = BuildUncachedReferenceSnapshot(
                    settingsPath,
                    actual.Filter,
                    clock.UtcNow,
                    migrationUtc: baseUtc);
                AssertSnapshotsFieldEqual(expected, actual, step);
            }

            AssertMatchesOracle("初始迁移加载");
            Equal(true, workspace.Snapshot.SettingsWereMigrated, "迁移持久化前标志为真");
            workspace.PersistMigrationIfNeeded();
            AssertMatchesOracle("持久化迁移后");
            Equal(false, workspace.Snapshot.SettingsWereMigrated, "迁移持久化后标志为假");

            // 清理 v9 夹具里原有记录，构造边界清晰的倒计时、便签、标签与规则组合。
            foreach (var existingCountdown in workspace.Snapshot.Settings.Countdowns.ToArray())
            {
                Applied(workspace, new DeleteCountdownChange(existingCountdown.Id), "清理迁移倒计时");
            }

            foreach (var existingNote in workspace.Snapshot.Settings.Notes.ToArray())
            {
                Applied(workspace, new DeleteNoteChange(existingNote.Id), "清理迁移便签");
            }

            AssertMatchesOracle("清空迁移夹具后");

            var tagAlpha = Applied(workspace, new CreateTagChange("阿尔法", "#FF8A70"), "创建标签阿尔法").CreatedTag!;
            var tagBeta = Applied(workspace, new CreateTagChange("贝塔", "#FFD36B"), "创建标签贝塔").CreatedTag!;
            Applied(
                workspace,
                new SavePreferencesChange("Minute", 18000.50m, TimeSpan.FromHours(8.5), TimeSpan.FromHours(17.5)),
                "更新偏好设置");
            AssertMatchesOracle("创建标签并更新偏好后");

            var relativeRule = new CountdownRelativeReminderRule("eq-countdown-relative", 0);
            Applied(workspace, new SaveCountdownChange(null, "already-expired", baseUtc.AddMinutes(-5), [tagAlpha.Id]), "保存已到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "soon-active", baseUtc.AddSeconds(30), [tagAlpha.Id]), "保存即将到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "tie-first", baseUtc.AddSeconds(60), [tagAlpha.Id, tagBeta.Id]), "保存同刻倒计时一");
            Applied(
                workspace,
                new SaveCountdownChange(null, "tie-second", baseUtc.AddSeconds(60), [], [relativeRule]),
                "保存同刻倒计时二");
            Applied(workspace, new SaveCountdownChange(null, "later-active", baseUtc.AddSeconds(120), [tagBeta.Id]), "保存较晚倒计时");
            AssertMatchesOracle("保存五条倒计时后");

            var noteOnceRule = new AbsoluteOnceReminderRule("eq-note-once", baseUtc.AddSeconds(10));
            var noteCalendarRule = new CalendarReminderRule(
                "eq-note-calendar",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2034, 5, 6),
                new TimeOnly(9, 15),
                new WeeklyCalendarSelector([DayOfWeek.Tuesday, DayOfWeek.Thursday]));
            Applied(
                workspace,
                new SaveNoteChange(null, "同日先添便签", new DateTime(2034, 5, 6), false, [tagAlpha.Id], [noteOnceRule]),
                "保存同日先添便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "同日后添便签", new DateTime(2034, 5, 6), false, [tagAlpha.Id, tagBeta.Id], [noteCalendarRule]),
                "保存同日后添便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "已完成便签", new DateTime(2034, 5, 5), true, [tagBeta.Id], Array.Empty<ReminderRule>()),
                "保存已完成便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "无日期无标签便签", null, false, [], Array.Empty<ReminderRule>()),
                "保存无日期便签");
            AssertMatchesOracle("保存四条便签后");

            // 筛选组合逐项核对逐字段等价。
            var filterSequence = new[]
            {
                ("只看未到期与阿尔法", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id],
                    CountdownStatus = CountdownStatusFilter.Active,
                    NoteStatus = NoteStatusFilter.Active
                }),
                ("只看已到期", DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired }),
                ("只看无标签", DesktopWorkspaceFilter.Empty with { UntaggedOnly = true }),
                ("双标签全部匹配", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id, tagBeta.Id],
                    MatchMode = TagMatchMode.All
                }),
                ("双标签任一匹配加搜索与日期", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id, tagBeta.Id],
                    MatchMode = TagMatchMode.Any,
                    NoteSearch = "后添",
                    NoteDate = "2034-05-06"
                }),
                ("只看无日期便签", DesktopWorkspaceFilter.Empty with
                {
                    NoteDate = "2034-05-06",
                    UndatedNotesOnly = true
                }),
                ("只看进行中倒计时", DesktopWorkspaceFilter.Empty with
                {
                    CountdownStatus = CountdownStatusFilter.Active
                })
            };
            foreach (var (label, filter) in filterSequence)
            {
                workspace.ApplyFilter(filter);
                AssertMatchesOracle($"筛选变化：{label}");
            }

            // 在最近到期前推进时间：倒计时投影命中缓存，且逐字段等价。
            var beforeTick = workspace.Snapshot;
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active", "already-expired" },
                beforeTick.AllCountdowns.Select(static record => record.Name).ToArray(),
                "到期前全部倒计时顺序");
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active" },
                beforeTick.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "到期前进行中筛选倒计时");

            clock.UtcNow = baseUtc.AddMilliseconds(250);
            var quarterSecondLater = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeTick.AllCountdowns, quarterSecondLater.AllCountdowns), "250ms 推进未跨到期复用 AllCountdowns");
            Equal(true, ReferenceEquals(beforeTick.VisibleCountdowns, quarterSecondLater.VisibleCountdowns), "250ms 推进未跨到期复用 VisibleCountdowns");
            AssertMatchesOracle("推进 250ms 未跨到期");

            clock.UtcNow = baseUtc.AddSeconds(30).AddTicks(-1);
            var oneTickBeforeExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeTick.AllCountdowns, oneTickBeforeExpiry.AllCountdowns), "到期前 1 tick 仍复用 AllCountdowns");
            Equal(true, ReferenceEquals(beforeTick.VisibleCountdowns, oneTickBeforeExpiry.VisibleCountdowns), "到期前 1 tick 仍复用 VisibleCountdowns");
            AssertMatchesOracle("推进到最早到期前 1 tick");

            // 恰好到达 soon-active 到期时刻：倒计时投影立即失效并重排，无关时间的投影继续复用。
            clock.UtcNow = baseUtc.AddSeconds(30);
            var atFirstExpiry = workspace.Snapshot;
            Equal(false, ReferenceEquals(oneTickBeforeExpiry.AllCountdowns, atFirstExpiry.AllCountdowns), "跨过最早到期瞬间使 AllCountdowns 失效");
            Equal(false, ReferenceEquals(oneTickBeforeExpiry.VisibleCountdowns, atFirstExpiry.VisibleCountdowns), "跨过最早到期瞬间使 VisibleCountdowns 失效");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.Settings, atFirstExpiry.Settings), "仅跨到期时复用 Settings");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.AllNotes, atFirstExpiry.AllNotes), "仅跨到期时复用 AllNotes");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.VisibleNotes, atFirstExpiry.VisibleNotes), "仅跨到期时复用 VisibleNotes");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.VisibleActiveNotes, atFirstExpiry.VisibleActiveNotes), "仅跨到期时复用 VisibleActiveNotes");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active", "already-expired", "soon-active" },
                atFirstExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "首个到期瞬间全部倒计时顺序");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active" },
                atFirstExpiry.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "首个到期瞬间进行中倒计时");
            AssertMatchesOracle("恰好到达首个倒计时到期时刻");

            // 同刻双到期边界：tie-first 与 tie-second 同时到期并保持稳定原序。
            clock.UtcNow = baseUtc.AddSeconds(60).AddTicks(-1);
            var beforeTieExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(atFirstExpiry.AllCountdowns, beforeTieExpiry.AllCountdowns), "同刻到期前 1 tick 复用 AllCountdowns");
            AssertMatchesOracle("同刻到期前 1 tick");

            clock.UtcNow = baseUtc.AddSeconds(60);
            var atTieExpiry = workspace.Snapshot;
            Equal(false, ReferenceEquals(beforeTieExpiry.AllCountdowns, atTieExpiry.AllCountdowns), "同刻到期瞬间使 AllCountdowns 失效");
            SequenceEqual(
                new[] { "later-active", "already-expired", "soon-active", "tie-first", "tie-second" },
                atTieExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "同刻到期后保持稳定顺序");
            SequenceEqual(
                new[] { "later-active" },
                atTieExpiry.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "同刻到期后剩余进行中倒计时");
            AssertMatchesOracle("同时到达两条倒计时到期时刻");

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired });
            SequenceEqual(
                new[] { "already-expired", "soon-active", "tie-first", "tie-second" },
                workspace.Snapshot.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "切到已到期筛选后的列表");
            AssertMatchesOracle("同刻到期后切到已到期筛选");

            // 全部到期后无剩余未到期倒计时，继续推进时间稳定命中缓存。
            clock.UtcNow = baseUtc.AddSeconds(120);
            var atLastExpiry = workspace.Snapshot;
            SequenceEqual(
                new[] { "already-expired", "soon-active", "tie-first", "tie-second", "later-active" },
                atLastExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "全部到期后的顺序");
            AssertMatchesOracle("最后一条倒计时到期时刻");

            clock.UtcNow = baseUtc.AddHours(1);
            var longAfterLastExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(atLastExpiry.AllCountdowns, longAfterLastExpiry.AllCountdowns), "全部到期后继续推进复用 AllCountdowns");
            Equal(true, ReferenceEquals(atLastExpiry.VisibleCountdowns, longAfterLastExpiry.VisibleCountdowns), "全部到期后继续推进复用 VisibleCountdowns");
            AssertMatchesOracle("全部到期一小时后");

            // 系统时钟回拨：跨过已到期截止点时必须失效并恢复为未到期。
            clock.UtcNow = baseUtc.AddSeconds(45);
            var jumpedBackTo45 = workspace.Snapshot;
            Equal(false, ReferenceEquals(longAfterLastExpiry.AllCountdowns, jumpedBackTo45.AllCountdowns), "时钟回拨跨到期边界使缓存失效");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active", "already-expired", "soon-active" },
                jumpedBackTo45.AllCountdowns.Select(static record => record.Name).ToArray(),
                "回拨到 +45s 后的倒计时顺序");
            SequenceEqual(
                new[] { "already-expired", "soon-active" },
                jumpedBackTo45.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "回拨到 +45s 后的已到期筛选");
            AssertMatchesOracle("时钟回拨至 +45s");

            // 回拨到 +30s（恰好等于 soon-active，仍处于已到期）：命中同一有效区间缓存。
            clock.UtcNow = baseUtc.AddSeconds(30);
            var jumpedBackToExactBoundary = workspace.Snapshot;
            Equal(true, ReferenceEquals(jumpedBackTo45.AllCountdowns, jumpedBackToExactBoundary.AllCountdowns), "回拨至已到期精确边界仍复用缓存");
            AssertMatchesOracle("时钟回拨至 +30s 边界");

            // 再回拨 1 tick 至 +30s - 1 tick：soon-active 恢复未到期，缓存失效。
            clock.UtcNow = baseUtc.AddSeconds(30).AddTicks(-1);
            var jumpedBackBeforeSoon = workspace.Snapshot;
            Equal(false, ReferenceEquals(jumpedBackToExactBoundary.AllCountdowns, jumpedBackBeforeSoon.AllCountdowns), "回拨跨过已到期边界 1 tick 使缓存失效");
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active", "already-expired" },
                jumpedBackBeforeSoon.AllCountdowns.Select(static record => record.Name).ToArray(),
                "回拨至 +30s-1tick 后的顺序");
            AssertMatchesOracle("时钟回拨至 +30s-1tick");

            // 提醒送达、稍后、单条与批量知道了、撤销（单条/批量删除与完成）、改名与删除标签全程核对等价。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tagAlpha.Id] });
            AssertMatchesOracle("切回阿尔法标签筛选");

            var note1Id = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "同日先添便签").Id;
            var note2Id = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "同日后添便签").Id;
            var countdownTie2Id = workspace.Snapshot.Settings.Countdowns.Single(record => record.Name == "tie-second").Id;
            var countdownTie2Target = workspace.Snapshot.Settings.Countdowns.Single(record => record.Id == countdownTie2Id).TargetUtc;

            clock.UtcNow = baseUtc.AddSeconds(65);
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc).Succeeded,
                "送达便签提醒");
            AssertMatchesOracle("送达便签提醒后");
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownTie2Id, relativeRule.Id, countdownTie2Target).Succeeded,
                "送达倒计时相对提醒");
            AssertMatchesOracle("送达倒计时相对提醒后");
            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc, ReminderSnoozeOption.ThirtyMinutes, null).Succeeded,
                "稍后便签提醒");
            AssertMatchesOracle("稍后便签提醒后");
            Equal(
                true,
                workspace.AcknowledgeReminders(
                    [
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownTie2Id, relativeRule.Id, countdownTie2Target)
                    ]).Succeeded,
                "批量知道了两条提醒");
            AssertMatchesOracle("批量知道了两条提醒后");

            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(countdownTie2Id), WorkspaceUndoSurface.Main).Succeeded, "带撤销删除倒计时");
            AssertMatchesOracle("带撤销删除倒计时后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除倒计时");
            AssertMatchesOracle("撤销删除倒计时后");

            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(note1Id, true), WorkspaceUndoSurface.Floating).Succeeded, "带撤销完成便签");
            AssertMatchesOracle("带撤销完成便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销完成便签");
            AssertMatchesOracle("撤销完成便签后");

            Equal(true, workspace.ApplyWithUndo(new DeleteNotesChange([note1Id, note2Id]), WorkspaceUndoSurface.Main).Succeeded, "带撤销批量删除便签");
            AssertMatchesOracle("带撤销批量删除便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量删除便签");
            AssertMatchesOracle("撤销批量删除便签后");

            Equal(true, workspace.ApplyWithUndo(new SetNotesCompletionChange([note1Id, note2Id], true), WorkspaceUndoSurface.Main).Succeeded, "带撤销批量完成便签");
            AssertMatchesOracle("带撤销批量完成便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量完成便签");
            AssertMatchesOracle("撤销批量完成便签后");

            Applied(workspace, new RenameTagChange(tagAlpha.Id, "阿尔法重命名", "#FFA48C"), "重命名标签");
            AssertMatchesOracle("重命名标签后");
            Applied(workspace, new DeleteTagChange(tagAlpha.Id), "删除当前筛选标签");
            AssertMatchesOracle("删除当前筛选标签后");

            // 自定义排序 + 跨秒自然到期缓存失效：验证缓存投影与无缓存对照始终一致。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            clock.UtcNow = baseUtc;
            var customFarTarget = baseUtc.AddHours(6);
            var customSoonTarget = baseUtc.AddMinutes(3);
            Applied(workspace, new SaveCountdownChange(null, "远期自定义首位", customFarTarget, []), "保存远期自定义倒计时");
            Applied(workspace, new SaveCountdownChange(null, "近期自定义次位", customSoonTarget, []), "保存近期自定义倒计时");
            var activeIdsBefore = workspace.Snapshot.AllCountdowns
                .Where(c => c.TargetUtc > clock.UtcNow)
                .Select(c => c.Id)
                .ToArray();
            Applied(
                workspace,
                new ReorderCountdownsChange(activeIdsBefore.Reverse().ToArray()),
                "切入自定义倒计时顺序");
            AssertMatchesOracle("自定义排序后");
            clock.UtcNow = customSoonTarget.AddSeconds(-1);
            AssertMatchesOracle("自定义排序近期项到期前一秒");
            clock.UtcNow = customSoonTarget;
            AssertMatchesOracle("自定义排序近期项恰好到期");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "带撤销恢复时间排序");
            AssertMatchesOracle("恢复时间排序后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销恢复时间排序");
            AssertMatchesOracle("撤销恢复时间排序后");

            // 直接读 workspace.Clock.UtcNow 与快照时刻一致，不依赖快照生成。
            clock.UtcNow = baseUtc.AddMinutes(5);
            Equal(baseUtc.AddMinutes(5), workspace.Clock.UtcNow, "直接读取工作区时钟");
        });
    }

    private static void VerifyDesktopWorkspaceCountdownReorderAndDynamicPlacement()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 6, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            // 故意按倒序截止时间写入，使基础存储顺序与按截止时间展示顺序不同。
            Applied(workspace, new SaveCountdownChange(null, "远期目标", baseUtc.AddDays(30), []), "保存远期目标");
            Applied(workspace, new SaveCountdownChange(null, "已到期旧项", baseUtc.AddHours(-1), []), "保存已到期旧项");
            Applied(workspace, new SaveCountdownChange(null, "中期目标", baseUtc.AddDays(7), []), "保存中期目标");
            Applied(workspace, new SaveCountdownChange(null, "近期目标", baseUtc.AddHours(2), []), "保存近期目标");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var farId = IdOf("远期目标");
            var expiredId = IdOf("已到期旧项");
            var midId = IdOf("中期目标");
            var soonId = IdOf("近期目标");

            SequenceEqual(
                [farId, expiredId, midId, soonId],
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "初始基础存储顺序");
            SequenceEqual(
                [soonId, midId, farId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "按截止时间初始展示顺序");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "初始默认按截止时间模式");

            // 1. 零位移（拖回原位）在按截止时间模式下不切入自定义顺序、不写盘、不发 StateChanged。
            var diskBytesBeforeNoop = File.ReadAllBytes(settingsPath);
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;
            Applied(workspace, new ReorderCountdownsChange([soonId, midId, farId]), "按截止时间零位移重排");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "零位移保持按截止时间模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "零位移保持空自定义列表");
            Equal(0, stateChangedCount, "零位移不触发 StateChanged");
            Equal(true, diskBytesBeforeNoop.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "零位移不写盘");

            // 2. 非法集合（含已到期项、缺失项、重复项、不存在项）严格拒绝且不写盘。
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, midId, soonId, expiredId])).Succeeded, "拒绝混入已到期项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, soonId])).Succeeded, "拒绝缺失未到期项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, farId, soonId])).Succeeded, "拒绝重复项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, midId, "non-existent"])).Succeeded, "拒绝不存在项");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "非法重排不切模式");
            Equal(true, diskBytesBeforeNoop.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "非法重排不写盘");

            // 3. 首次从按截止时间重排：把「远期目标」拖至首位，其余未到期按原截止时间基线 [近期, 中期] 保持相对顺序（绝不暴露基础存储序 [中期, 近期]）。
            Applied(workspace, new ReorderCountdownsChange([farId, soonId, midId]), "首次重排把远期目标放首位");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "首次位移切入自定义顺序");
            SequenceEqual(
                [farId, soonId, midId],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "首次重排后的自定义顺序列表");
            SequenceEqual(
                [farId, soonId, midId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "首次重排后的展示顺序");
            SequenceEqual(
                [farId, expiredId, midId, soonId],
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "重排保持基础倒计时存储顺序不变");

            // 自定义模式下再次零位移也不写盘。
            var diskBytesCustom = File.ReadAllBytes(settingsPath);
            var changesBeforeCustomNoop = stateChangedCount;
            Applied(workspace, new ReorderCountdownsChange([farId, soonId, midId]), "自定义模式零位移重排");
            Equal(changesBeforeCustomNoop, stateChangedCount, "自定义模式零位移不触发 StateChanged");
            Equal(true, diskBytesCustom.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "自定义模式零位移不写盘");

            // 4. 跨重启保留自定义顺序与基础数组顺序。
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            Equal(CountdownOrderMode.Custom, reloaded.Snapshot.Settings.CountdownOrderMode, "重启后保留自定义模式");
            SequenceEqual(
                [farId, soonId, midId],
                reloaded.Snapshot.Settings.CustomCountdownOrderIds,
                "重启后保留自定义顺序");
            SequenceEqual(
                [farId, soonId, midId, expiredId],
                reloaded.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "重启后展示顺序一致");

            // 5. 自定义模式下新增倒计时（即使截止时刻比首位更近）追加到未到期末尾，不顶掉首位。
            Applied(workspace, new SaveCountdownChange(null, "新建很近目标", baseUtc.AddMinutes(30), []), "自定义模式下新建很近目标");
            var newSoonId = IdOf("新建很近目标");
            SequenceEqual(
                [farId, soonId, midId, newSoonId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "新建倒计时追加到未到期末尾");

            // 6. 自定义模式下编辑仍未到期倒计时的截止时刻（推后或提前），保留其原自定义位次。
            Applied(workspace, new SaveCountdownChange(soonId, "近期目标改很远", baseUtc.AddDays(90), []), "编辑未到期倒计时推远截止时刻");
            SequenceEqual(
                [farId, soonId, midId, newSoonId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "编辑未到期倒计时保留原自定义位次");

            // 7. 自定义顺序靠前项跨过当前北京时间自然到期：缓存立即失效，落入已到期区并退出悬浮窗投影。
            var expiringHeroId = newSoonId;
            Applied(workspace, new ReorderCountdownsChange([expiringHeroId, farId, soonId, midId]), "把即将到期项排到首位");
            Equal(expiringHeroId, workspace.Snapshot.AllCountdowns[0].Id, "到期前位于首位");
            clock.UtcNow = baseUtc.AddMinutes(30);
            SequenceEqual(
                [farId, soonId, midId, expiredId, expiringHeroId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "自然到期后立即落入已到期分区按截止时刻升序");
            var floatingAfterExpiry = FloatingCountdownProjection.Project(workspace.Snapshot, clock.UtcNow, null, false);
            Equal(
                false,
                floatingAfterExpiry.Rows.Any(row => row.Key == "countdown:" + expiringHeroId),
                "自然到期项立即退出悬浮窗投影");
            Equal("countdown:" + farId, floatingAfterExpiry.Rows[0].Key, "次位立即升为悬浮窗首位");

            // 8. 自定义模式下重新激活已到期项（含曾排首位后自然到期、自定义列表仍残留其旧 ID 的项）：清理旧 ID 并追加到未到期末尾。
            Applied(workspace, new SaveCountdownChange(expiringHeroId, "重新激活原首位", baseUtc.AddDays(1), []), "重新激活曾排首位的已到期项");
            SequenceEqual(
                [farId, soonId, midId, expiringHeroId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "重新激活已到期项追加到未到期末尾而非跳回前排");
            SequenceEqual(
                [farId, soonId, midId, expiringHeroId],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "重新激活后自定义列表去重并置尾");

            // 9. 自定义模式下删除倒计时（带提醒状态）并在 10 秒内撤销：同时恢复基础索引、自定义位次与提醒状态。
            var relRule = new CountdownRelativeReminderRule("undo-order-rel-rule", 60);
            Applied(
                workspace,
                new SaveCountdownChange(midId, "带提醒中期目标", baseUtc.AddDays(7), [], [relRule]),
                "为中期目标添加提醒规则");
            var reminderDueUtc = baseUtc.AddDays(7).AddMinutes(-60);
            var savedClock = clock.UtcNow;
            clock.UtcNow = reminderDueUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, midId, relRule.Id, reminderDueUtc).Succeeded,
                "确认送达中期目标提醒");
            var expectedRuleState = workspace.Snapshot.Settings.ReminderStates[relRule.Id];
            clock.UtcNow = savedClock;

            var baseOrderBeforeDelete = workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray();
            var customOrderBeforeDelete = workspace.Snapshot.Settings.CustomCountdownOrderIds.ToArray();
            var expectedBaseIndex = Array.IndexOf(baseOrderBeforeDelete, midId);
            var expectedCustomIndex = Array.IndexOf(customOrderBeforeDelete, midId);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteCountdownChange(midId), WorkspaceUndoSurface.Main).Succeeded,
                "自定义模式下带撤销删除倒计时");
            var deleteOffer = workspace.UndoOffer?.Payload as DeletedRecordUndo;
            Equal(true, deleteOffer is not null, "删除捕获 DeletedRecordUndo");
            Equal(expectedBaseIndex, deleteOffer!.OriginalIndex, "删除撤销记录基础数组原索引");
            Equal(expectedCustomIndex, deleteOffer.OriginalCustomOrderIndex, "删除撤销记录自定义顺序原索引");
            Equal(false, workspace.Snapshot.Settings.CustomCountdownOrderIds.Contains(midId), "删除后从自定义列表移除");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除倒计时");
            SequenceEqual(
                baseOrderBeforeDelete,
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "撤销删除精确恢复基础存储顺序");
            SequenceEqual(
                customOrderBeforeDelete,
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销删除精确恢复自定义顺序位次");
            Equal(expectedRuleState, workspace.Snapshot.Settings.ReminderStates[relRule.Id], "撤销删除同时恢复提醒状态");

            // 10. 自定义模式下删光全部倒计时：保持自定义模式与空列表，合法落盘且可正常往返。
            foreach (var item in workspace.Snapshot.Settings.Countdowns.ToArray())
            {
                Applied(workspace, new DeleteCountdownChange(item.Id), $"删除倒计时 {item.Name}");
            }

            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "删空后保持自定义模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "删空后自定义列表为空");
            var emptyReloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            Equal(CountdownOrderMode.Custom, emptyReloaded.Snapshot.Settings.CountdownOrderMode, "删空重启后自定义模式有效");
        });
    }

    private static void VerifyDesktopWorkspaceResetCountdownOrderUndoAndRollback()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 7, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            Applied(workspace, new SaveCountdownChange(null, "甲", baseUtc.AddHours(1), []), "保存甲");
            Applied(workspace, new SaveCountdownChange(null, "乙", baseUtc.AddHours(2), []), "保存乙");
            Applied(workspace, new SaveCountdownChange(null, "丙", baseUtc.AddHours(3), []), "保存丙");
            Applied(workspace, new SaveNoteChange(null, "测试便签", null, false, [], Array.Empty<ReminderRule>()), "保存测试便签");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var idA = IdOf("甲");
            var idB = IdOf("乙");
            var idC = IdOf("丙");
            var noteId = workspace.Snapshot.Settings.Notes.Single().Id;

            // 1. 已处于按截止时间模式时重置：无写盘、不提供撤销载荷。
            var bytesBeforeAlreadyDefault = File.ReadAllBytes(settingsPath);
            Equal(
                true,
                workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded,
                "默认模式重置无变化成功");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "默认模式重置不弹撤销槽");
            Equal(true, bytesBeforeAlreadyDefault.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "默认模式重置不写盘");

            // 切入自定义顺序 [丙, 甲, 乙]。
            Applied(workspace, new ReorderCountdownsChange([idC, idA, idB]), "自定义排序 [丙, 甲, 乙]");

            // 2. 落盘失败时的原子回滚：先放一个便签完成撤销在槽里，再让重置排序落盘失败 -> 排序、模式、磁盘和既有撤销槽与计时均不变。
            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(noteId, true), WorkspaceUndoSurface.Main).Succeeded, "完成便签占用撤销槽");
            var existingOffer = workspace.UndoOffer;
            var diskBeforeFail = File.ReadAllBytes(settingsPath);
            clock.UtcNow = baseUtc.AddSeconds(4);

            Directory.CreateDirectory(settingsPath + ".tmp");
            var failedReorder = workspace.Apply(new ReorderCountdownsChange([idB, idC, idA]));
            Equal(false, failedReorder.Succeeded, "重排落盘失败返回 false");
            SequenceEqual([idC, idA, idB], workspace.Snapshot.Settings.CustomCountdownOrderIds, "重排失败内存自定义顺序回滚");

            var failedReset = workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main);
            Equal(false, failedReset.Succeeded, "重置排序落盘失败返回 false");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "重置失败保持自定义模式");
            SequenceEqual([idC, idA, idB], workspace.Snapshot.Settings.CustomCountdownOrderIds, "重置失败保持原自定义顺序");
            Equal(existingOffer, workspace.UndoOffer, "重置失败保留原有撤销槽");
            Equal(true, diskBeforeFail.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "失败时磁盘原样保留");
            Directory.Delete(settingsPath + ".tmp");

            // 3. 重置排序成功：切回按截止时间并清空自定义列表，同时互斥替换旧撤销槽并开启 10 秒计时。
            var undoEvents = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => undoEvents.Add(args);
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置为按截止时间排序");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "重置后切换为按截止时间模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "重置后清空自定义列表");
            SequenceEqual([idA, idB, idC], workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(), "重置后按截止时间展示");
            Equal(WorkspaceUndoEnd.Superseded, undoEvents.Last().EndReason, "重置撤销替换旧撤销槽");
            Equal(true, workspace.UndoOffer?.Payload is ResetCountdownOrderUndo, "槽内为 ResetCountdownOrderUndo");
            Equal("已恢复按截止时间排序。", workspace.UndoOffer?.Payload.OfferedMessage, "重置撤销提示文案");
            Equal("撤销恢复按截止时间排序", workspace.UndoOffer?.Payload.AccessibleName, "重置撤销无障碍名");
            Equal("已恢复自定义倒计时顺序。", workspace.UndoOffer?.Payload.RestoredMessage, "重置撤销恢复文案");

            // 悬停主窗撤销暂停计时，移开按剩余时间继续；若撤销时落盘失败，保留槽与原状态。
            clock.UtcNow = baseUtc.AddSeconds(10); // 已走 6 秒，剩 4 秒
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
            clock.UtcNow = baseUtc.AddSeconds(25); // 悬停 15 秒不应到期
            workspace.ExpireUndoIfDue();
            Equal(true, workspace.UndoOffer is not null, "悬停期间撤销槽不超时");
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);

            // 撤销期间模拟落盘失败：保持 ByDeadline 与撤销槽。
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销重置落盘失败");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "撤销失败保持按截止时间模式");
            Equal(true, workspace.UndoOffer?.Payload is ResetCountdownOrderUndo, "撤销失败保留撤销槽");
            Directory.Delete(settingsPath + ".tmp");

            // 4. 在撤销重置之前：删除乙（失效 ID）、让甲自然到期（过期 ID）、并新增丁与戊（期间新增未到期项）。
            // 使用直接 Apply 避免替换当前重置撤销槽。
            Applied(workspace, new DeleteCountdownChange(idB), "期间删除乙");
            Applied(workspace, new SaveCountdownChange(null, "丁", baseUtc.AddHours(5), []), "期间新增丁");
            Applied(workspace, new SaveCountdownChange(null, "戊", baseUtc.AddHours(2), []), "期间新增戊");
            var idD = IdOf("丁");
            var idE = IdOf("戊");
            // 推进 3 秒（仍在剩余 4 秒内）撤销重置：先让基础场景正常撤销，再验证容忍失效/到期/新增。
            clock.UtcNow = baseUtc.AddSeconds(28);
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "十秒内撤销重置排序");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销后清空撤销槽");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "撤销后恢复自定义模式");
            SequenceEqual(
                [idC, idA, idE, idD],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销重置恢复存活项原序 [丙, 甲] 并将期间新增未到期项 [戊, 丁] 按截止时刻附在末尾、忽略已删乙");
            SequenceEqual(
                [idC, idA, idE, idD],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "撤销重置后展示顺序一致");

            // 5. 再次验证：原列表中自然到期项在撤销重置时也被忽略（仍落入已到期区），且十秒过期自动收起槽。
            Applied(workspace, new ReorderCountdownsChange([idA, idC, idE, idD]), "重排把甲排首位");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "再次重置");
            // 让撤销槽满 10 秒自然过期。
            clock.UtcNow = clock.UtcNow.AddSeconds(10);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "十秒到期自动收起重置撤销槽");

            // 再次进入自定义顺序，验证自然到期项在撤销重置时被跳过。
            Applied(workspace, new ReorderCountdownsChange([idA, idC, idE, idD]), "再次自定义排序");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置准备测试到期忽略");
            clock.UtcNow = baseUtc.AddHours(1); // 甲恰好到期
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "甲到期后撤销重置");
            SequenceEqual(
                [idC, idE, idD],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销重置跳过已到期项甲");
            SequenceEqual(
                [idC, idE, idD, idA],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "甲落回已到期分区");

            // 6. 重置撤销槽可被新的删除操作互斥替换。
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置进入槽");
            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(idD), WorkspaceUndoSurface.Main).Succeeded, "删除替换重置撤销槽");
            Equal(true, workspace.UndoOffer?.Payload is DeletedRecordUndo, "删除载荷互斥替换重置载荷");
        });
    }

    private static DesktopWorkspaceSnapshot BuildUncachedReferenceSnapshot(
        string settingsPath,
        DesktopWorkspaceFilter filter,
        DateTimeOffset nowUtc,
        DateTimeOffset migrationUtc)
    {
        var loaded = new SettingsStore(clock: new FixedClock(nowUtc)).Load(settingsPath, migrationUtc);
        var normalizedFilter = filter with
        {
            SelectedTagIds = Array.AsReadOnly(filter.SelectedTagIds
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()),
            NoteDate = filter.UndatedNotesOnly ? null : filter.NoteDate
        };
        var customRanks = loaded.Settings.CountdownOrderMode == CountdownOrderMode.Custom
            ? loaded.Settings.CustomCountdownOrderIds
                .Select((id, rank) => (id, rank))
                .ToDictionary(static pair => pair.id, static pair => pair.rank, StringComparer.OrdinalIgnoreCase)
            : null;
        CountdownRecord[] OrderCountdowns(IEnumerable<CountdownRecord> source)
        {
            var active = source.Where(record => record.TargetUtc > nowUtc);
            var orderedActive = customRanks is null
                ? active.OrderBy(record => record.TargetUtc)
                : active
                    .OrderBy(record => customRanks.TryGetValue(record.Id, out var rank) ? rank : int.MaxValue)
                    .ThenBy(record => record.TargetUtc);
            var orderedExpired = source
                .Where(record => record.TargetUtc <= nowUtc)
                .OrderBy(record => record.TargetUtc);
            return orderedActive.Concat(orderedExpired).ToArray();
        }

        var allCountdowns = OrderCountdowns(loaded.Settings.Countdowns);
        var visibleCountdowns = OrderCountdowns(
            loaded.Settings.Countdowns.Where(record => normalizedFilter.Matches(record, nowUtc)));
        var allNotes = NoteOrdering.Sort(loaded.Settings.Notes).ToArray();
        var visibleNotes = allNotes.Where(note => normalizedFilter.Matches(note)).ToArray();
        var visibleActiveNotes = visibleNotes.Where(static note => !note.IsCompleted).ToArray();
        return new DesktopWorkspaceSnapshot(
            loaded.Settings,
            Path.GetFullPath(settingsPath),
            loaded.Migrated,
            nowUtc,
            ChinaStandardTime.ToBeijingTime(nowUtc),
            normalizedFilter,
            visibleCountdowns,
            allCountdowns,
            visibleNotes,
            allNotes,
            visibleActiveNotes);
    }

    private static void AssertSnapshotsFieldEqual(
        DesktopWorkspaceSnapshot expected,
        DesktopWorkspaceSnapshot actual,
        string step)
    {
        Equal(expected.SettingsPath, actual.SettingsPath, $"{step} - SettingsPath");
        Equal(expected.SettingsWereMigrated, actual.SettingsWereMigrated, $"{step} - SettingsWereMigrated");
        Equal(expected.UtcNow, actual.UtcNow, $"{step} - UtcNow");
        Equal(expected.BeijingNow, actual.BeijingNow, $"{step} - BeijingNow");
        Equal(expected.BeijingNow.Offset, actual.BeijingNow.Offset, $"{step} - BeijingNow.Offset");
        Equal(expected.HasFilterConstraints, actual.HasFilterConstraints, $"{step} - HasFilterConstraints");
        Equal(expected.AppliedFilterCount, actual.AppliedFilterCount, $"{step} - AppliedFilterCount");

        SequenceEqual(expected.Filter.SelectedTagIds, actual.Filter.SelectedTagIds, $"{step} - Filter.SelectedTagIds");
        Equal(expected.Filter.MatchMode, actual.Filter.MatchMode, $"{step} - Filter.MatchMode");
        Equal(expected.Filter.UntaggedOnly, actual.Filter.UntaggedOnly, $"{step} - Filter.UntaggedOnly");
        Equal(expected.Filter.CountdownStatus, actual.Filter.CountdownStatus, $"{step} - Filter.CountdownStatus");
        Equal(expected.Filter.NoteStatus, actual.Filter.NoteStatus, $"{step} - Filter.NoteStatus");
        Equal(expected.Filter.NoteSearch, actual.Filter.NoteSearch, $"{step} - Filter.NoteSearch");
        Equal(expected.Filter.NoteDate, actual.Filter.NoteDate, $"{step} - Filter.NoteDate");
        Equal(expected.Filter.UndatedNotesOnly, actual.Filter.UndatedNotesOnly, $"{step} - Filter.UndatedNotesOnly");
        Equal(expected.Filter, actual.Filter, $"{step} - Filter");

        Equal(
            SettingsContract.SerializeCanonical(expected.Settings),
            SettingsContract.SerializeCanonical(actual.Settings),
            $"{step} - Settings 规范 JSON");
        Equal(expected.Settings.Preferences, actual.Settings.Preferences, $"{step} - Settings.Preferences");
        Equal(expected.Settings.CountdownOrderMode, actual.Settings.CountdownOrderMode, $"{step} - Settings.CountdownOrderMode");
        SequenceEqual(expected.Settings.CustomCountdownOrderIds, actual.Settings.CustomCountdownOrderIds, $"{step} - Settings.CustomCountdownOrderIds");
        SequenceEqual(expected.Settings.Tags, actual.Settings.Tags, $"{step} - Settings.Tags");
        AssertReminderStatesEqual(expected.Settings.ReminderStates, actual.Settings.ReminderStates, $"{step} - Settings.ReminderStates");
        AssertCountdownsEqual(expected.Settings.Countdowns, actual.Settings.Countdowns, $"{step} - Settings.Countdowns");
        AssertNotesEqual(expected.Settings.Notes, actual.Settings.Notes, $"{step} - Settings.Notes");

        AssertCountdownsEqual(expected.VisibleCountdowns, actual.VisibleCountdowns, $"{step} - VisibleCountdowns");
        AssertCountdownsEqual(expected.AllCountdowns, actual.AllCountdowns, $"{step} - AllCountdowns");
        AssertNotesEqual(expected.VisibleNotes, actual.VisibleNotes, $"{step} - VisibleNotes");
        AssertNotesEqual(expected.AllNotes, actual.AllNotes, $"{step} - AllNotes");
        AssertNotesEqual(expected.VisibleActiveNotes, actual.VisibleActiveNotes, $"{step} - VisibleActiveNotes");
    }

    private static void AssertReminderStatesEqual(
        IReadOnlyDictionary<string, ReminderRuleState> expected,
        IReadOnlyDictionary<string, ReminderRuleState> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        foreach (var pair in expected)
        {
            Equal(true, actual.TryGetValue(pair.Key, out var actualState), $"{subject}[{pair.Key}] 存在");
            Equal(pair.Value, actualState, $"{subject}[{pair.Key}]");
        }
    }

    private static void AssertCountdownsEqual(
        IReadOnlyList<CountdownRecord> expected,
        IReadOnlyList<CountdownRecord> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            Equal(e.Name, a.Name, $"{subject}[{index}].Name");
            Equal(e.TargetUtc, a.TargetUtc, $"{subject}[{index}].TargetUtc");
            SequenceEqual(e.TagIds, a.TagIds, $"{subject}[{index}].TagIds");
            AssertReminderRulesEqual(e.ReminderRules, a.ReminderRules, $"{subject}[{index}].ReminderRules");
        }
    }

    private static void AssertNotesEqual(
        IReadOnlyList<NoteRecord> expected,
        IReadOnlyList<NoteRecord> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            Equal(e.Text, a.Text, $"{subject}[{index}].Text");
            Equal(e.Date, a.Date, $"{subject}[{index}].Date");
            Equal(e.IsCompleted, a.IsCompleted, $"{subject}[{index}].IsCompleted");
            SequenceEqual(e.TagIds, a.TagIds, $"{subject}[{index}].TagIds");
            AssertReminderRulesEqual(e.ReminderRules, a.ReminderRules, $"{subject}[{index}].ReminderRules");
        }
    }

    private static void AssertReminderRulesEqual(
        IReadOnlyList<ReminderRule> expected,
        IReadOnlyList<ReminderRule> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.GetType(), a.GetType(), $"{subject}[{index}].Type");
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            if (e is CalendarReminderRule ec && a is CalendarReminderRule ac)
            {
                Equal(ec.Frequency, ac.Frequency, $"{subject}[{index}].Frequency");
                Equal(ec.Interval, ac.Interval, $"{subject}[{index}].Interval");
                Equal(ec.StartDate, ac.StartDate, $"{subject}[{index}].StartDate");
                Equal(ec.LocalTime, ac.LocalTime, $"{subject}[{index}].LocalTime");
                Equal(ec.Selector.GetType(), ac.Selector.GetType(), $"{subject}[{index}].Selector.Type");
                if (ec.Selector is WeeklyCalendarSelector ew && ac.Selector is WeeklyCalendarSelector aw)
                {
                    SequenceEqual(ew.Weekdays, aw.Weekdays, $"{subject}[{index}].Selector.Weekdays");
                }
                else
                {
                    Equal(ec.Selector, ac.Selector, $"{subject}[{index}].Selector");
                }
            }
            else
            {
                Equal(e, a, $"{subject}[{index}]");
            }
        }
    }
}
