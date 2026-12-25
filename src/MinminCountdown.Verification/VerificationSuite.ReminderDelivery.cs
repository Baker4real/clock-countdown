using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifyReminderDeliveryArrivalsSortAndRenderGate()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var dueUtc = new DateTimeOffset(2036, 8, 10, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(dueUtc.AddMinutes(-5));
            var files = new ToggleableFailingSettingsFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var noteARule1 = new FixedIntervalReminderRule("note-a-r1", dueUtc, new ReminderInterval(15));
            var noteARule2 = new AbsoluteOnceReminderRule("note-a-r2", dueUtc);
            var noteBRule1 = new AbsoluteOnceReminderRule("note-b-r1", dueUtc);
            var noteLateRule = new AbsoluteOnceReminderRule("note-late-r1", dueUtc.AddMinutes(5));
            var countdownRule = new AbsoluteOnceReminderRule("cd-r1", dueUtc);

            Applied(workspace, new SaveNoteChange(null, "便签甲", new DateTime(2036, 8, 10), false, [], [noteARule1, noteARule2]), "保存便签甲");
            Applied(workspace, new SaveNoteChange(null, "便签乙", new DateTime(2036, 8, 10), false, [], [noteBRule1]), "保存便签乙");
            Applied(workspace, new SaveNoteChange(null, "便签丙-稍后到点", new DateTime(2036, 8, 10), false, [], [noteLateRule]), "保存便签丙");
            Applied(workspace, new SaveCountdownChange(null, "目标倒计时", dueUtc.AddHours(2), [], [countdownRule]), "保存倒计时");

            var surfacesCreated = 0;
            InMemoryReminderCenterSurface? surface = null;
            var errors = new List<(string EventName, Exception Exception)>();
            using var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    surfacesCreated++;
                    surface = new InMemoryReminderCenterSurface { AutoRenderOnShow = false };
                    return surface;
                },
                logError: (eventName, exception) => errors.Add((eventName, exception)));

            var keyAR1 = new ActiveReminderOccurrenceKey(noteARule1.Id, dueUtc);
            var keyAR2 = new ActiveReminderOccurrenceKey(noteARule2.Id, dueUtc);
            var keyBR1 = new ActiveReminderOccurrenceKey(noteBRule1.Id, dueUtc);
            var keyCd = new ActiveReminderOccurrenceKey(countdownRule.Id, dueUtc);
            var keyLate = new ActiveReminderOccurrenceKey(noteLateRule.Id, dueUtc.AddMinutes(5));

            files.ResetCounts();
            clock.UtcNow = dueUtc;
            coordinator.Tick(dueUtc);

            Equal(1, surfacesCreated, "同 tick 并发到达只创建唯一表面");
            Equal(true, surface is not null && surface.IsVisible, "表面已显示");
            Equal(1, coordinator.ActiveSurfaceCount, "活动表面计数");
            Equal(4, coordinator.ActiveEntryCount, "并发到达条目数");
            Equal(1, surface!.NotifyArrivedCount, "首次批量到达通知次数");
            Equal(dueUtc, surface.LastUpdatedTimeUtc, "首次到达时间刷新");

            // 验证排序元信息：记录顺序与规则顺序精确传递，倒计时不可完成便签，便签可完成。
            Equal(0, surface.Entries[keyCd].RecordOrder, "倒计时记录序");
            Equal(false, surface.Entries[keyCd].CanComplete, "倒计时不可完成便签");
            Equal(0, surface.Entries[keyAR1].RecordOrder, "便签甲记录序");
            Equal(0, surface.Entries[keyAR1].RuleOrder, "便签甲规则 1 序");
            Equal(1, surface.Entries[keyAR2].RuleOrder, "便签甲规则 2 序");
            Equal(1, surface.Entries[keyBR1].RecordOrder, "便签乙记录序");
            Equal(true, surface.Entries[keyAR1].CanComplete, "便签可完成");

            // 严格送达确认门槛：表面尚未触发 EntryRendered 前绝不写盘，也不接受任何处置。
            Equal(0, files.WriteAttemptCount, "未渲染前零写盘");
            Equal(0, workspace.Snapshot.Settings.ReminderStates.Count, "未渲染前内存无送达状态");
            Equal(0, surface.DeliveryReadyKeys.Count, "未渲染前无就绪条目");

            surface.RaiseAcknowledge(keyAR1);
            surface.RaiseAcknowledgeAll();
            surface.RaiseSnooze(keyAR1, ReminderSnoozeOption.TenMinutes, null);
            surface.RaiseComplete(keyAR1);
            Equal(0, files.WriteAttemptCount, "未渲染前处置动作被忽略");
            Equal(4, coordinator.ActiveEntryCount, "未渲染前条目数量不变");

            // 逐条渲染：先渲染第一条，只持久化第一条，重复渲染幂等。
            surface.RenderEntry(keyAR1);
            Equal(1, files.WriteAttemptCount, "首条渲染写盘一次");
            Equal(1, workspace.Snapshot.Settings.ReminderStates.Count, "首条渲染后仅一条持久化送达");
            Equal(true, surface.DeliveryReadyKeys.Contains(keyAR1), "首条进入送达就绪态");
            Equal(false, surface.DeliveryReadyKeys.Contains(keyAR2), "未渲染兄弟条目不提前就绪");

            surface.RenderEntry(keyAR1);
            Equal(1, files.WriteAttemptCount, "重复渲染信号幂等不重写");

            // 渲染其余三条。
            surface.RenderEntry(keyAR2);
            surface.RenderEntry(keyBR1);
            surface.RenderEntry(keyCd);
            Equal(4, files.WriteAttemptCount, "四条逐一渲染共写盘四次");
            Equal(4, surface.DeliveryReadyKeys.Count, "四条均进入送达就绪态");

            // 后续新提醒到达时复用既有表面并触发到达提醒通知，不新建第二个表面。
            clock.UtcNow = dueUtc.AddMinutes(5);
            coordinator.Tick(clock.UtcNow);
            Equal(1, surfacesCreated, "后续到达复用现有表面");
            Equal(5, coordinator.ActiveEntryCount, "后续新提醒追加进现有中心");
            Equal(2, surface.NotifyArrivedCount, "新提醒追加再次触发到达通知");
            surface.RenderEntry(keyLate);
            Equal(5, surface.DeliveryReadyKeys.Count, "追加条目渲染后独立确认");

            // 同规则未解决期间抑制新基础周期：推进 15 分钟到 note-a-r1 下一周期，不重复入队。
            clock.UtcNow = dueUtc.AddMinutes(15);
            coordinator.Tick(clock.UtcNow);
            Equal(5, coordinator.ActiveEntryCount, "未解决重复规则抑制新基础周期");
            Equal(2, surface.NotifyArrivedCount, "无新条目时不重复通知到达");
            Equal(clock.UtcNow, surface.LastUpdatedTimeUtc, "空到达 tick 仍刷新表面相对时间");

            // 正例对照：处置 note-a-r1 后，下一基础周期即可正常触发入队。
            surface.RaiseAcknowledge(keyAR1);
            Equal(4, coordinator.ActiveEntryCount, "知道了移除原发生项");
            coordinator.Tick(clock.UtcNow);
            var nextCycleKey = new ActiveReminderOccurrenceKey(noteARule1.Id, dueUtc.AddMinutes(15));
            Equal(5, coordinator.ActiveEntryCount, "处置后同规则下一基础周期正常入队");
            Equal(true, surface.Entries.ContainsKey(nextCycleKey), "下一基础周期出现在表面");
            Equal(0, errors.Count, "正常流程无错误日志");
        });
    }

    private static void VerifyReminderDeliveryShowAndRemoveFailureRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var dueUtc = new DateTimeOffset(2036, 8, 11, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(dueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            var rule = new FixedIntervalReminderRule("recovery-r1", dueUtc, new ReminderInterval(15));
            Applied(workspace, new SaveNoteChange(null, "展示与回滚失败恢复探针", new DateTime(2036, 8, 11), false, [], [rule]), "保存探针便签");
            var key = new ActiveReminderOccurrenceKey(rule.Id, dueUtc);
            var settingsBefore = File.ReadAllText(settingsPath);

            var surfaceQueue = new Queue<InMemoryReminderCenterSurface>();
            var showFailingSurface = new InMemoryReminderCenterSurface { ThrowOnShow = true };
            var showAndRemoveFailingSurface = new InMemoryReminderCenterSurface
            {
                ThrowOnShow = true,
                ThrowOnRemoveEntry = true
            };
            var addFailingSurface = new InMemoryReminderCenterSurface { ThrowOnAddEntry = true };
            var healthySurface = new InMemoryReminderCenterSurface { AutoRenderOnShow = false };

            surfaceQueue.Enqueue(showFailingSurface);
            surfaceQueue.Enqueue(showAndRemoveFailingSurface);
            surfaceQueue.Enqueue(addFailingSurface);
            surfaceQueue.Enqueue(healthySurface);

            using var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () => surfaceQueue.Dequeue());

            clock.UtcNow = dueUtc;

            // 1. Show() 失败：回滚移除表面条目、清理活动状态与表面引用、强制关闭未展示表面、不改写设置。
            Throws<InvalidOperationException>(() => coordinator.Tick(dueUtc), "展示失败应向宿主抛出");
            Equal(0, showFailingSurface.Entries.Count, "普通展示失败应清空表面已加条目");
            Equal(1, showFailingSurface.ForceCloseCount, "普通展示失败应强制关闭未展示表面以触发 Closed 清理");
            Equal(true, coordinator.ActiveSurface is null, "普通展示失败后不得缓存表面");
            Equal(0, coordinator.ActiveEntryCount, "普通展示失败后活动条目归零");
            Equal(0, workspace.Snapshot.Settings.ReminderStates.Count, "普通展示失败不改写内存提醒状态");
            Equal(settingsBefore, File.ReadAllText(settingsPath), "普通展示失败不改写磁盘设置");

            // 2. Show() 失败且 RemoveEntry() 同步抛错（通过内存表面适配器注入，不依赖产品内故障注入属性）：
            //    协调器仍必须原子清理状态、解绑表面事件并强制关闭未展示表面，不留下半建表面，也不丢弃待送达提醒。
            Throws<InvalidOperationException>(() => coordinator.Tick(dueUtc), "条目回滚失败仍应向上抛出");
            Equal(1, showAndRemoveFailingSurface.Entries.Count, "注入的 RemoveEntry 故障确实命中");
            Equal(1, showAndRemoveFailingSurface.ForceCloseCount, "回滚抛错时仍必须强制关闭未展示表面");
            Equal(true, coordinator.ActiveSurface is null, "回滚抛错时仍必须清理缓存表面");
            Equal(0, coordinator.ActiveEntryCount, "回滚抛错时仍必须清理活动条目");
            showAndRemoveFailingSurface.RenderEntry(key);
            Equal(0, workspace.Snapshot.Settings.ReminderStates.Count, "已解绑故障表面再发渲染事件不得误写状态");
            Equal(settingsBefore, File.ReadAllText(settingsPath), "回滚抛错不改写磁盘设置");

            // 3. AddEntry() 抛错时同样不残留孤儿活动条目或未显示表面，并强制关闭该未展示表面。
            Throws<InvalidOperationException>(() => coordinator.Tick(dueUtc), "AddEntry 失败应向上抛出");
            Equal(1, addFailingSurface.ForceCloseCount, "AddEntry 失败应强制关闭未展示表面");
            Equal(true, coordinator.ActiveSurface is null, "AddEntry 失败后不得缓存未显示表面");
            Equal(0, coordinator.ActiveEntryCount, "AddEntry 失败后不得残留活动条目");

            // 4. 下一拍切换健康表面：待送达提醒完整保留、不会丢失；未渲染前仍不确认，渲染后正常闭环。
            coordinator.Tick(dueUtc);
            Equal(true, ReferenceEquals(coordinator.ActiveSurface, healthySurface), "健康表面接管展示");
            Equal(1, coordinator.ActiveEntryCount, "待送达提醒未丢失");
            Equal(false, coordinator.ActiveOccurrenceRendered, "未发渲染信号前 Rendered 为假");
            Equal(false, coordinator.ActiveOccurrenceConfirmed, "未发渲染信号前 Confirmed 为假");

            // 多次空 tick 未渲染期间绝不确认送达。
            clock.UtcNow = dueUtc.AddSeconds(30);
            coordinator.Tick(clock.UtcNow);
            Equal(false, coordinator.ActiveOccurrenceConfirmed, "持续未渲染绝不自动确认送达");
            Equal(0, workspace.Snapshot.Settings.ReminderStates.Count, "持续未渲染不写入送达键");

            // 真实渲染到达 -> 确认送达 -> 知道了 -> 自动关闭。
            healthySurface.RenderEntry(key);
            Equal(true, coordinator.ActiveOccurrenceRendered, "渲染信号后 Rendered 为真");
            Equal(true, coordinator.ActiveOccurrenceConfirmed, "渲染信号后 Confirmed 为真");
            Equal(true, healthySurface.DeliveryReadyKeys.Contains(key), "健康表面进入送达就绪");

            healthySurface.RaiseAcknowledge(key);
            Equal(0, coordinator.ActiveEntryCount, "知道了后活动条目清零");
            Equal(0, coordinator.ActiveSurfaceCount, "清空后自动关闭表面");
            Equal(1, healthySurface.CloseWhenEmptyCount, "触发一次 CloseWhenEmpty");
            Equal(true, coordinator.ActiveSurface is null, "关闭后释放表面引用");
        });
    }

    private static void VerifyReminderDeliveryExponentialBackoffAndManualRetry()
    {
        // 先核对退避表本身：5s -> 10s -> 20s -> 30s（封顶），非法计数抛出 ArgumentOutOfRangeException。
        Equal(TimeSpan.FromSeconds(5), ReminderPersistenceRetrySchedule.GetDelay(1), "第 1 次退避");
        Equal(TimeSpan.FromSeconds(10), ReminderPersistenceRetrySchedule.GetDelay(2), "第 2 次退避");
        Equal(TimeSpan.FromSeconds(20), ReminderPersistenceRetrySchedule.GetDelay(3), "第 3 次退避");
        Equal(TimeSpan.FromSeconds(30), ReminderPersistenceRetrySchedule.GetDelay(4), "第 4 次退避");
        Equal(TimeSpan.FromSeconds(30), ReminderPersistenceRetrySchedule.GetDelay(5), "第 5 次封顶退避");
        Equal(TimeSpan.FromSeconds(30), ReminderPersistenceRetrySchedule.GetDelay(12), "第 12 次封顶退避");
        Throws<ArgumentOutOfRangeException>(() => ReminderPersistenceRetrySchedule.GetDelay(0), "0 次失败");
        Throws<ArgumentOutOfRangeException>(() => ReminderPersistenceRetrySchedule.GetDelay(-1), "负数失败");

        // 核对自定义稍后结构化错误码路由。
        Equal(
            true,
            ReminderDeliveryCoordinator.RoutesToCustomSnoozeError(
                ReminderSnoozeOption.Custom,
                new DesktopWorkspaceChangeResult(
                    false,
                    "任意文案",
                    SnoozeErrorCode: ReminderSnoozeErrorCode.CustomSnoozeNotInFuture)),
            "Custom + 结构化错误码路由到自定义错误");
        Equal(
            false,
            ReminderDeliveryCoordinator.RoutesToCustomSnoozeError(
                ReminderSnoozeOption.Custom,
                new DesktopWorkspaceChangeResult(false, "自定义稍后时间必须晚于当前北京时间。")),
            "缺少结构化错误码不得按文案误判");
        Equal(
            false,
            ReminderDeliveryCoordinator.RoutesToCustomSnoozeError(
                ReminderSnoozeOption.TenMinutes,
                new DesktopWorkspaceChangeResult(
                    false,
                    "任意文案",
                    SnoozeErrorCode: ReminderSnoozeErrorCode.CustomSnoozeNotInFuture)),
            "预设稍后不路由到自定义错误");

        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var t0 = new DateTimeOffset(2036, 8, 12, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(t0.AddMinutes(-5));
            var files = new ToggleableFailingSettingsFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var deliveryRule = new AbsoluteOnceReminderRule("backoff-delivery", t0);
            var snoozeRule = new FixedIntervalReminderRule("backoff-snooze", t0.AddMinutes(10), new ReminderInterval(30));
            var completeRule = new AbsoluteOnceReminderRule("backoff-complete", t0.AddMinutes(20));

            Applied(workspace, new SaveNoteChange(null, "送达与知道了退避探针", new DateTime(2036, 8, 12), false, [], [deliveryRule]), "保存送达探针");
            Applied(workspace, new SaveNoteChange(null, "稍后退避探针", new DateTime(2036, 8, 12), false, [], [snoozeRule]), "保存稍后探针");
            Applied(workspace, new SaveNoteChange(null, "完成退避探针", new DateTime(2036, 8, 12), false, [], [completeRule]), "保存完成探针");

            InMemoryReminderCenterSurface? currentSurface = null;
            var errors = new List<(string EventName, Exception Exception)>();
            using var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    currentSurface = new InMemoryReminderCenterSurface { AutoRenderOnShow = true };
                    return currentSurface;
                },
                logError: (eventName, exception) => errors.Add((eventName, exception)));

            // 1. 送达持久化写盘失败：5 -> 10 -> 20 -> 30 -> 30，早于重试点不提前重试，手动重试立即恢复。
            var deliveryKey = new ActiveReminderOccurrenceKey(deliveryRule.Id, t0);
            files.FailWrites = true;
            files.ResetCounts();
            clock.UtcNow = t0;
            coordinator.Tick(t0);

            Equal(false, coordinator.ActiveOccurrenceConfirmed, "首次送达写盘失败未确认");
            Equal(1, coordinator.PersistenceFailureCount, "送达失败第 1 次");
            Equal(true, coordinator.HasPendingPersistenceRetry, "送达挂起退避重试");
            Equal(t0.AddSeconds(5), coordinator.NextPersistenceRetryUtc, "送达第 1 次退避 5 秒");
            Equal((ReminderPersistenceFailureKind.Delivery, TimeSpan.FromSeconds(5)), currentSurface!.LastFailure(deliveryKey), "表面收到送达 5 秒提示");
            Equal(1, errors.Count(e => e.EventName == "OneTimeReminderDeliveryPersistFailed"), "记录送达失败诊断");
            Equal(0, workspace.Snapshot.Settings.ReminderStates.Count, "送达写盘失败不污染内存状态");

            // 未到 5 秒前不提前重试。
            clock.UtcNow = t0.AddSeconds(4);
            coordinator.Tick(clock.UtcNow);
            Equal(1, coordinator.PersistenceFailureCount, "未到退避点不重试");

            // 依次走完 5s -> 10s -> 20s -> 30s -> 30s。
            var expectedSchedule = new[]
            {
                (TickAt: t0.AddSeconds(5), Count: 2, Delay: TimeSpan.FromSeconds(10), NextAt: t0.AddSeconds(15)),
                (TickAt: t0.AddSeconds(15), Count: 3, Delay: TimeSpan.FromSeconds(20), NextAt: t0.AddSeconds(35)),
                (TickAt: t0.AddSeconds(35), Count: 4, Delay: TimeSpan.FromSeconds(30), NextAt: t0.AddSeconds(65)),
                (TickAt: t0.AddSeconds(65), Count: 5, Delay: TimeSpan.FromSeconds(30), NextAt: t0.AddSeconds(95))
            };
            foreach (var step in expectedSchedule)
            {
                clock.UtcNow = step.TickAt;
                coordinator.Tick(step.TickAt);
                Equal(step.Count, coordinator.PersistenceFailureCount, $"送达第 {step.Count} 次失败计数");
                Equal(step.NextAt, coordinator.NextPersistenceRetryUtc, $"送达第 {step.Count} 次退避时刻");
                Equal((ReminderPersistenceFailureKind.Delivery, step.Delay), currentSurface.LastFailure(deliveryKey), $"送达第 {step.Count} 次表面退避提示");
            }

            // 手动重试在下次自动退避（+95s）前立即生效。
            files.FailWrites = false;
            clock.UtcNow = t0.AddSeconds(70);
            currentSurface.RaiseRetry(deliveryKey);
            Equal(true, coordinator.ActiveOccurrenceConfirmed, "手动重试确认送达");
            Equal(0, coordinator.PersistenceFailureCount, "确认后失败计数清零");
            Equal(false, coordinator.HasPendingPersistenceRetry, "确认后无挂起重试");
            Equal(true, currentSurface.DeliveryReadyKeys.Contains(deliveryKey), "确认后进入送达就绪");

            // 2. 单条“知道了”写盘失败：5 -> 10 -> 20 -> 30，重试期间互斥门阻断稍后/完成，恢复后收起。
            var ackStart = t0.AddSeconds(75);
            files.FailWrites = true;
            clock.UtcNow = ackStart;
            currentSurface.RaiseAcknowledge(deliveryKey);

            Equal(1, coordinator.PersistenceFailureCount, "知道了第 1 次失败");
            Equal(ackStart.AddSeconds(5), coordinator.NextPersistenceRetryUtc, "知道了第 1 次退避 5 秒");
            Equal((ReminderPersistenceFailureKind.Acknowledgement, TimeSpan.FromSeconds(5)), currentSurface.LastFailure(deliveryKey), "表面收到知道了失败");
            Equal(1, errors.Count(e => e.EventName == "ReminderAcknowledgementPersistFailed"), "记录知道了失败诊断");

            // 互斥门：知道了重试期间稍后与完成不得介入。
            var writesBeforeMuted = files.WriteAttemptCount;
            currentSurface.RaiseSnooze(deliveryKey, ReminderSnoozeOption.TenMinutes, null);
            currentSurface.RaiseComplete(deliveryKey);
            Equal(writesBeforeMuted, files.WriteAttemptCount, "知道了重试期间互斥阻断其他处置");

            clock.UtcNow = ackStart.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);
            Equal(ackStart.AddSeconds(15), coordinator.NextPersistenceRetryUtc, "知道了第 2 次退避 10 秒");
            clock.UtcNow = ackStart.AddSeconds(15);
            coordinator.Tick(clock.UtcNow);
            Equal(ackStart.AddSeconds(35), coordinator.NextPersistenceRetryUtc, "知道了第 3 次退避 20 秒");
            clock.UtcNow = ackStart.AddSeconds(35);
            coordinator.Tick(clock.UtcNow);
            Equal(ackStart.AddSeconds(65), coordinator.NextPersistenceRetryUtc, "知道了第 4 次退避 30 秒");

            files.FailWrites = false;
            clock.UtcNow = ackStart.AddSeconds(65);
            coordinator.Tick(clock.UtcNow);
            Equal(0, coordinator.ActiveEntryCount, "知道了重试成功后移除条目");
            Equal(0, coordinator.ActiveSurfaceCount, "知道了重试成功后自动关闭中心");
            Equal(
                ReminderOccurrenceKey.Create(deliveryRule, t0).ToString(),
                workspace.Snapshot.Settings.ReminderStates[deliveryRule.Id].LastDispositionOccurrenceKey,
                "知道了处置键已持久化");

            // 3. 稍后提醒：过期自定义稍后走错误提示不进入退避；写盘失败保留自定义时刻并按 5->10->20->30 恢复。
            var snoozeDue = t0.AddMinutes(10);
            var snoozeKey = new ActiveReminderOccurrenceKey(snoozeRule.Id, snoozeDue);
            clock.UtcNow = snoozeDue;
            coordinator.Tick(snoozeDue);
            Equal(true, coordinator.ActiveOccurrenceConfirmed, "稍后探针已确认送达");

            var errorsBeforePastCustom = errors.Count;
            currentSurface!.RaiseSnooze(
                snoozeKey,
                ReminderSnoozeOption.Custom,
                ChinaStandardTime.ToBeijingTime(snoozeDue.AddMinutes(-5)));
            Equal(1, currentSurface.CustomSnoozeErrors.Count, "过期自定义稍后路由至自定义错误提示");
            Equal(0, coordinator.PersistenceFailureCount, "过期自定义稍后不计入持久化退避");
            Equal(false, coordinator.HasPendingPersistenceRetry, "过期自定义稍后不挂起退避");
            Equal(errorsBeforePastCustom, errors.Count, "过期自定义稍后不写持久化失败日志");

            var validCustomBeijing = ChinaStandardTime.ToBeijingTime(snoozeDue.AddMinutes(45));
            files.FailWrites = true;
            currentSurface.RaiseSnooze(snoozeKey, ReminderSnoozeOption.Custom, validCustomBeijing);
            Equal(1, coordinator.PersistenceFailureCount, "稍后写盘第 1 次失败");
            Equal(snoozeDue.AddSeconds(5), coordinator.NextPersistenceRetryUtc, "稍后第 1 次退避 5 秒");
            Equal((ReminderPersistenceFailureKind.Snooze, TimeSpan.FromSeconds(5)), currentSurface.LastFailure(snoozeKey), "表面收到稍后失败");
            Equal(1, errors.Count(e => e.EventName == "ReminderSnoozePersistFailed"), "记录稍后失败诊断");

            clock.UtcNow = snoozeDue.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);
            Equal(snoozeDue.AddSeconds(15), coordinator.NextPersistenceRetryUtc, "稍后第 2 次退避 10 秒");
            clock.UtcNow = snoozeDue.AddSeconds(15);
            coordinator.Tick(clock.UtcNow);
            Equal(snoozeDue.AddSeconds(35), coordinator.NextPersistenceRetryUtc, "稍后第 3 次退避 20 秒");
            clock.UtcNow = snoozeDue.AddSeconds(35);
            coordinator.Tick(clock.UtcNow);
            Equal(snoozeDue.AddSeconds(65), coordinator.NextPersistenceRetryUtc, "稍后第 4 次退避 30 秒");

            files.FailWrites = false;
            clock.UtcNow = snoozeDue.AddSeconds(65);
            coordinator.Tick(clock.UtcNow);
            Equal(0, coordinator.ActiveEntryCount, "稍后重试成功后移除条目");
            Equal(
                validCustomBeijing.ToUniversalTime(),
                workspace.Snapshot.Settings.ReminderStates[snoozeRule.Id].ActiveSnooze?.SnoozeUntilUtc,
                "稍后重试保留了原始自定义稍后时刻");

            // 4. 完成便签写盘失败：按 5->10->20->30 退避，自动/手动重试绝不重复弹出确认，互斥门阻断稍后。
            var completeDue = t0.AddMinutes(20);
            var completeKey = new ActiveReminderOccurrenceKey(completeRule.Id, completeDue);
            clock.UtcNow = completeDue;
            coordinator.Tick(completeDue);
            Equal(true, coordinator.ActiveOccurrenceConfirmed, "完成探针已确认送达");

            files.FailWrites = true;
            currentSurface!.RaiseComplete(completeKey);
            Equal(1, currentSurface.ConfirmationPrompts.Count, "首次点击完成弹出一次确认");
            Equal(1, coordinator.PersistenceFailureCount, "完成写盘第 1 次失败");
            Equal(completeDue.AddSeconds(5), coordinator.NextPersistenceRetryUtc, "完成第 1 次退避 5 秒");
            Equal((ReminderPersistenceFailureKind.Completion, TimeSpan.FromSeconds(5)), currentSurface.LastFailure(completeKey), "表面收到完成失败");
            Equal(1, errors.Count(e => e.EventName == "ReminderNoteCompletionPersistFailed"), "记录完成失败诊断");

            var writesBeforeSnoozeBlocked = files.WriteAttemptCount;
            currentSurface.RaiseSnooze(completeKey, ReminderSnoozeOption.TenMinutes, null);
            currentSurface.RaiseAcknowledge(completeKey);
            Equal(writesBeforeSnoozeBlocked, files.WriteAttemptCount, "完成重试期间互斥门阻断稍后与知道了");

            clock.UtcNow = completeDue.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);
            Equal(completeDue.AddSeconds(15), coordinator.NextPersistenceRetryUtc, "完成第 2 次退避 10 秒");
            clock.UtcNow = completeDue.AddSeconds(15);
            coordinator.Tick(clock.UtcNow);
            Equal(completeDue.AddSeconds(35), coordinator.NextPersistenceRetryUtc, "完成第 3 次退避 20 秒");
            clock.UtcNow = completeDue.AddSeconds(35);
            coordinator.Tick(clock.UtcNow);
            Equal(completeDue.AddSeconds(65), coordinator.NextPersistenceRetryUtc, "完成第 4 次退避 30 秒");
            Equal(1, currentSurface.ConfirmationPrompts.Count, "自动退避重试绝不重弹完成确认");

            files.FailWrites = false;
            clock.UtcNow = completeDue.AddSeconds(40);
            currentSurface.RaiseRetry(completeKey);
            Equal(1, currentSurface.ConfirmationPrompts.Count, "手动重试同样不重弹完成确认");
            Equal(0, coordinator.ActiveEntryCount, "完成重试成功后条目清空");
            Equal(
                true,
                workspace.Snapshot.Settings.Notes.Single(n => n.Text == "完成退避探针").IsCompleted,
                "完成重试成功后便签持久化为已完成");
        });
    }

    private static void VerifyReminderDeliveryDismissAllSingleTransactionRetry()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var t0 = new DateTimeOffset(2036, 8, 13, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(t0.AddMinutes(-5));
            var files = new ToggleableFailingSettingsFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var ruleA = new FixedIntervalReminderRule("batch-a", t0, new ReminderInterval(30));
            var ruleB = new AbsoluteOnceReminderRule("batch-b", t0);
            var ruleD = new AbsoluteOnceReminderRule("batch-d-stale", t0);
            var ruleC = new AbsoluteOnceReminderRule("batch-c-late", t0.AddSeconds(2));

            Applied(workspace, new SaveNoteChange(null, "批次甲", new DateTime(2036, 8, 13), false, [], [ruleA]), "保存批次甲");
            Applied(workspace, new SaveNoteChange(null, "批次乙", new DateTime(2036, 8, 13), false, [], [ruleB]), "保存批次乙");
            Applied(workspace, new SaveNoteChange(null, "批次丁-待删除", new DateTime(2036, 8, 13), false, [], [ruleD]), "保存批次丁");
            Applied(workspace, new SaveNoteChange(null, "批次丙-新到达", new DateTime(2036, 8, 13), false, [], [ruleC]), "保存批次丙");

            var noteDId = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "批次丁-待删除").Id;
            var keyA = new ActiveReminderOccurrenceKey(ruleA.Id, t0);
            var keyB = new ActiveReminderOccurrenceKey(ruleB.Id, t0);
            var keyD = new ActiveReminderOccurrenceKey(ruleD.Id, t0);
            var keyC = new ActiveReminderOccurrenceKey(ruleC.Id, t0.AddSeconds(2));

            InMemoryReminderCenterSurface? surface = null;
            var errors = new List<(string EventName, Exception Exception)>();
            using var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    surface = new InMemoryReminderCenterSurface { AutoRenderOnShow = true };
                    return surface;
                },
                logError: (eventName, exception) => errors.Add((eventName, exception)));

            // 1. t0 时 A/B/D 到达并确认送达。
            clock.UtcNow = t0;
            coordinator.Tick(t0);
            Equal(3, coordinator.ActiveEntryCount, "初始批次三项已入队");
            Equal(3, surface!.DeliveryReadyKeys.Count, "初始批次三项均确认送达");

            // 2. 点击“全部知道了”遇写盘失败：单次事务落盘、三项共用 5s 退避、只记一条失败诊断。
            files.FailWrites = true;
            files.ResetCounts();
            surface.RaiseAcknowledgeAll();

            Equal(1, files.WriteAttemptCount, "全部知道了单次事务只尝试写盘一次");
            Equal(3, coordinator.ActiveEntryCount, "批次失败保留全部三项");
            Equal(1, coordinator.GetFailureCount(keyA), "甲失败计数 1");
            Equal(1, coordinator.GetFailureCount(keyB), "乙失败计数 1");
            Equal(1, coordinator.GetFailureCount(keyD), "丁失败计数 1");
            Equal(t0.AddSeconds(5), coordinator.GetNextRetryUtc(keyA), "甲退避 5 秒");
            Equal(t0.AddSeconds(5), coordinator.GetNextRetryUtc(keyB), "乙退避 5 秒");
            Equal(1, errors.Count(e => e.EventName == "ReminderAcknowledgementPersistFailed"), "批次失败只记一条诊断日志");

            // 3. 在 5s 重试到达前（t0 + 2s），新提醒 C 到达并确认送达，同时原批次成员 D 被外部删除。
            files.FailWrites = false;
            clock.UtcNow = t0.AddSeconds(2);
            coordinator.Tick(clock.UtcNow);
            Equal(4, coordinator.ActiveEntryCount, "新提醒丙加入活动列表");
            Equal(true, surface.DeliveryReadyKeys.Contains(keyC), "新提醒丙独立完成送达确认");
            Equal(0, coordinator.GetFailureCount(keyC), "新提醒丙无失败计数");

            Applied(workspace, new DeleteNoteChange(noteDId), "外部删除批次丁");
            Equal(3, coordinator.ActiveEntryCount, "外部删除立即移除失效成员丁");
            Equal(false, surface.Entries.ContainsKey(keyD), "表面同步移除失效成员丁");

            // 4. t0 + 5s 自动重试仍失败：单次事务只重试 [A, B]，进入 10s 退避，绝不连带新到达的 C。
            files.FailWrites = true;
            files.ResetCounts();
            clock.UtcNow = t0.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);

            Equal(1, files.WriteAttemptCount, "批次重试为单次事务");
            Equal(2, coordinator.GetFailureCount(keyA), "甲失败计数递增至 2");
            Equal(2, coordinator.GetFailureCount(keyB), "乙失败计数递增至 2");
            Equal(t0.AddSeconds(15), coordinator.GetNextRetryUtc(keyA), "甲二次退避 10 秒");
            Equal(t0.AddSeconds(15), coordinator.GetNextRetryUtc(keyB), "乙二次退避 10 秒");
            Equal(0, coordinator.GetFailureCount(keyC), "新提醒丙不被批次重试污染失败计数");
            Equal(null, coordinator.GetNextRetryUtc(keyC), "新提醒丙不进入退避队列");

            // 5. t0 + 15s 恢复写盘：单次事务提交 [A, B]，不复活已删的 D，且新到达的 C 保持未处置留在中心。
            files.FailWrites = false;
            files.ResetCounts();
            clock.UtcNow = t0.AddSeconds(15);
            coordinator.Tick(clock.UtcNow);

            Equal(1, files.WriteAttemptCount, "批次恢复成功仍为单次事务写盘");
            Equal(1, coordinator.ActiveEntryCount, "仅剩新到达的丙留在中心");
            Equal(true, surface.IsVisible, "中心因丙仍在而保持打开");
            Equal(true, surface.Entries.ContainsKey(keyC), "表面仅剩新到达的丙");
            Equal(false, surface.Entries.ContainsKey(keyA), "甲已移出表面");
            Equal(false, surface.Entries.ContainsKey(keyB), "乙已移出表面");

            var settingsAfter = workspace.Snapshot.Settings;
            Equal(
                ReminderOccurrenceKey.Create(ruleA, t0).ToString(),
                settingsAfter.ReminderStates[ruleA.Id].LastDispositionOccurrenceKey,
                "甲处置键已落盘");
            Equal(
                ReminderOccurrenceKey.Create(ruleB, t0).ToString(),
                settingsAfter.ReminderStates[ruleB.Id].LastDispositionOccurrenceKey,
                "乙处置键已落盘");
            Equal(false, settingsAfter.Notes.Any(n => n.Id == noteDId), "已删除成员丁未被复活");
            Equal(false, settingsAfter.ReminderStates.ContainsKey(ruleD.Id), "已删除成员丁无残留提醒状态");
            Equal(null, settingsAfter.ReminderStates[ruleC.Id].LastDispositionOccurrenceKey, "新到达的丙绝未被全部知道了重试连带处置");

            // 6. 正例对照：用户再单独点丙“知道了”，丙正常处置并关闭中心。
            surface.RaiseAcknowledge(keyC);
            Equal(0, coordinator.ActiveEntryCount, "丙单独处置后中心清空");
            Equal(0, coordinator.ActiveSurfaceCount, "中心自动关闭");
            Equal(
                ReminderOccurrenceKey.Create(ruleC, t0.AddSeconds(2)).ToString(),
                workspace.Snapshot.Settings.ReminderStates[ruleC.Id].LastDispositionOccurrenceKey,
                "丙处置键已落盘");
        });
    }

    private static void VerifyReminderDeliveryCountdownTargetChangeInvalidation()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var t0 = new DateTimeOffset(2036, 8, 14, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(t0.AddMinutes(-5));
            var files = new ToggleableFailingSettingsFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var relativeRule = new CountdownRelativeReminderRule("rel-10m", 10);
            var target1 = t0.AddMinutes(10); // 发生时刻 t0
            Applied(
                workspace,
                new SaveCountdownChange(null, "倒计时相对目标变更探针", target1, [], [relativeRule]),
                "保存初始相对提醒倒计时");
            var countdownId = workspace.Snapshot.Settings.Countdowns.Single().Id;

            InMemoryReminderCenterSurface? surface = null;
            using var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    surface = new InMemoryReminderCenterSurface { AutoRenderOnShow = false };
                    return surface;
                });

            // A. 未渲染的相对发生项：修改倒计时目标后立即失效并撤出提醒中心，按新目标重新派生。
            clock.UtcNow = t0;
            coordinator.Tick(t0);
            var occurrence1Key = new ActiveReminderOccurrenceKey(relativeRule.Id, t0);
            Equal(1, coordinator.ActiveEntryCount, "目标 1 相对发生项入队");
            Equal(false, coordinator.ActiveOccurrenceConfirmed, "目标 1 发生项尚未确认送达");

            var target2 = t0.AddMinutes(40); // 新发生时刻 t0 + 30m
            Applied(
                workspace,
                new SaveCountdownChange(countdownId, "倒计时相对目标变更探针", target2, [], [relativeRule]),
                "将目标改为 target2");
            Equal(0, coordinator.ActiveEntryCount, "修改目标立即使未渲染的旧相对发生项失效");
            Equal(0, coordinator.ActiveSurfaceCount, "失效移除后提醒中心收起");
            Equal(false, surface!.Entries.ContainsKey(occurrence1Key), "表面已移除旧相对发生项");

            clock.UtcNow = t0.AddMinutes(29);
            coordinator.Tick(clock.UtcNow);
            Equal(0, coordinator.ActiveEntryCount, "未到新派生时刻前不误触发");

            // B. 已渲染但送达写盘失败（未确认）的相对发生项：修改倒计时目标同样立即失效，不再退避旧时刻。
            var due2 = t0.AddMinutes(30);
            var occurrence2Key = new ActiveReminderOccurrenceKey(relativeRule.Id, due2);
            clock.UtcNow = due2;
            coordinator.Tick(due2);
            Equal(1, coordinator.ActiveEntryCount, "目标 2 相对发生项入队");

            files.FailWrites = true;
            surface!.RenderEntry(occurrence2Key);
            Equal(true, coordinator.ActiveOccurrenceRendered, "目标 2 发生项已渲染");
            Equal(false, coordinator.ActiveOccurrenceConfirmed, "目标 2 送达写盘失败未确认");
            Equal(1, coordinator.PersistenceFailureCount, "目标 2 处于送达退避态");

            files.FailWrites = false;
            var target3 = t0.AddMinutes(70); // 新发生时刻 t0 + 60m
            Applied(
                workspace,
                new SaveCountdownChange(countdownId, "倒计时相对目标变更探针", target3, [], [relativeRule]),
                "将目标改为 target3");
            Equal(0, coordinator.ActiveEntryCount, "未确认的送达失败相对发生项在目标变更后立即失效");
            Equal(0, coordinator.ActiveSurfaceCount, "失效后中心收起不再滞留旧退避");
            Equal(0, coordinator.PersistenceFailureCount, "无残留失败计数");

            // C. 正例对照：已确认送达的相对发生项在目标变更后继续保留在中心以供用户完成处置。
            var due3 = t0.AddMinutes(60);
            var occurrence3Key = new ActiveReminderOccurrenceKey(relativeRule.Id, due3);
            clock.UtcNow = due3;
            coordinator.Tick(due3);
            surface!.RenderEntry(occurrence3Key);
            Equal(true, coordinator.ActiveOccurrenceConfirmed, "目标 3 发生项确认送达");

            var target4 = t0.AddMinutes(120);
            Applied(
                workspace,
                new SaveCountdownChange(countdownId, "倒计时相对目标变更探针", target4, [], [relativeRule]),
                "送达确认后再将目标改为 target4");
            Equal(1, coordinator.ActiveEntryCount, "已确认送达的旧相对发生项在目标变更后继续保留");
            Equal(true, surface.Entries.ContainsKey(occurrence3Key), "表面继续展示已确认送达的旧发生项");

            surface.RaiseAcknowledge(occurrence3Key);
            Equal(0, coordinator.ActiveEntryCount, "已确认的旧相对发生项仍可正常完成知道了处置");
            Equal(0, coordinator.ActiveSurfaceCount, "处置完成后收起中心");
        });
    }

    private static void VerifyReminderDeliveryNoteCompletionClearsSnoozesAndHandlesRaces()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var t0 = new DateTimeOffset(2036, 8, 15, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(t0.AddMinutes(-5));
            var files = new ToggleableFailingSettingsFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var noteR1 = new FixedIntervalReminderRule("complete-note-r1", t0, new ReminderInterval(30));
            var noteR2 = new FixedIntervalReminderRule("complete-note-r2", t0, new ReminderInterval(45));
            var noteR3 = new FixedIntervalReminderRule("complete-note-r3", t0, new ReminderInterval(60));
            var raceRule = new AbsoluteOnceReminderRule("race-note-r1", t0);
            var controlCdRule = new AbsoluteOnceReminderRule("control-cd-r1", t0);

            Applied(workspace, new SaveNoteChange(null, "多规则完成便签", new DateTime(2036, 8, 15), false, [], [noteR1, noteR2, noteR3]), "保存多规则便签");
            Applied(workspace, new SaveNoteChange(null, "确认竞态便签", new DateTime(2036, 8, 15), false, [], [raceRule]), "保存竞态便签");
            Applied(workspace, new SaveCountdownChange(null, "对照倒计时", t0.AddHours(3), [], [controlCdRule]), "保存对照倒计时");

            var note1Id = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "多规则完成便签").Id;
            var raceNoteId = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "确认竞态便签").Id;
            var controlCdId = workspace.Snapshot.Settings.Countdowns.Single().Id;

            var keyR1 = new ActiveReminderOccurrenceKey(noteR1.Id, t0);
            var keyR2 = new ActiveReminderOccurrenceKey(noteR2.Id, t0);
            var keyR3 = new ActiveReminderOccurrenceKey(noteR3.Id, t0);
            var keyRace = new ActiveReminderOccurrenceKey(raceRule.Id, t0);
            var keyControl = new ActiveReminderOccurrenceKey(controlCdRule.Id, t0);

            InMemoryReminderCenterSurface? surface = null;
            var openedSources = new List<(ReminderSourceKind Kind, string Id)>();
            var errors = new List<(string EventName, Exception Exception)>();
            var coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    surface = new InMemoryReminderCenterSurface { AutoRenderOnShow = true };
                    return surface;
                },
                openSource: (kind, id) => openedSources.Add((kind, id)),
                logError: (eventName, exception) => errors.Add((eventName, exception)));

            try
            {
                clock.UtcNow = t0;
                coordinator.Tick(t0);
                Equal(5, coordinator.ActiveEntryCount, "五条提醒全部入队并确认");

                // 先把同便签的规则 2 设为活动稍后。
                surface!.RaiseSnooze(keyR2, ReminderSnoozeOption.TenMinutes, null);
                Equal(4, coordinator.ActiveEntryCount, "规则 2 稍后后离开中心");
                Equal(true, workspace.Snapshot.Settings.ReminderStates[noteR2.Id].ActiveSnooze is not null, "规则 2 已进入活动稍后态");

                // 1. 取消确认：零写盘、条目与活动稍后均保持不变。
                files.ResetCounts();
                surface.CompleteConfirmationHandler = (_, _) => false;
                surface.RaiseComplete(keyR1);
                Equal(1, surface.ConfirmationPrompts.Count, "触发一次完成确认");
                Equal("多规则完成便签", surface.ConfirmationPrompts[0].NoteText, "确认弹窗传递最新便签正文");
                Equal(0, files.WriteAttemptCount, "取消完成确认不写盘");
                Equal(false, workspace.Snapshot.Settings.Notes.Single(n => n.Id == note1Id).IsCompleted, "取消后便签未完成");
                Equal(true, workspace.Snapshot.Settings.ReminderStates[noteR2.Id].ActiveSnooze is not null, "取消后活动稍后保留");

                // 2. 模态确认期外部删除竞态：确认回调返回 true 前来源被删除，协调器安全中止不报错不重活。
                surface.CompleteConfirmationHandler = (_, _) =>
                {
                    Applied(workspace, new DeleteNoteChange(raceNoteId), "模态期外部删除竞态便签");
                    return true;
                };
                surface.RaiseComplete(keyRace);
                Equal(3, coordinator.ActiveEntryCount, "竞态删除便签已撤出中心");
                Equal(false, workspace.Snapshot.Settings.Notes.Any(n => n.Id == raceNoteId), "外部删除的竞态便签未被复活");
                Equal(0, errors.Count, "模态竞态安全收敛不记错误日志");

                // 3. 确认完成便签：单次事务标记完成、清除同便签活动稍后（含已离开中心的 rule 2）并移除同源全部中心条目。
                files.ResetCounts();
                surface.CompleteConfirmationHandler = (_, _) => true;
                surface.RaiseComplete(keyR1);
                Equal(1, files.WriteAttemptCount, "完成便签单次事务写盘");
                Equal(true, workspace.Snapshot.Settings.Notes.Single(n => n.Id == note1Id).IsCompleted, "便签已标记完成");
                Equal(null, workspace.Snapshot.Settings.ReminderStates[noteR2.Id].ActiveSnooze, "完成便签清除了同源规则 2 的活动稍后");
                Equal(false, surface.Entries.ContainsKey(keyR1), "完成便签移除规则 1 中心条目");
                Equal(false, surface.Entries.ContainsKey(keyR3), "完成便签同步移除同源规则 3 中心条目");
                Equal(1, coordinator.ActiveEntryCount, "无关对照倒计时继续留在中心");
                Equal(true, surface.Entries.ContainsKey(keyControl), "表面继续保留对照倒计时");

                // 4. 打开来源：有效来源触发回调且不写盘；销毁协调器关闭表面并停止后续派发。
                files.ResetCounts();
                surface.RaiseOpenSource(keyControl);
                Equal(1, openedSources.Count, "打开来源回调被触发");
                Equal((ReminderSourceKind.Countdown, controlCdId), openedSources[0], "打开来源携带精确类型与 ID");
                Equal(0, files.WriteAttemptCount, "打开来源不改写设置");

                coordinator.Dispose();
                Equal(false, coordinator.IsDispatching, "Dispose 后停止调度");
                Equal(0, coordinator.ActiveEntryCount, "Dispose 后清空活动条目");
                Equal(false, surface.IsVisible, "Dispose 强制关闭可见表面");
                Equal(1, surface.ForceCloseCount, "Dispose 调用 ForceClose");

                clock.UtcNow = t0.AddMinutes(15);
                coordinator.Tick(clock.UtcNow);
                Equal(0, coordinator.ActiveEntryCount, "Dispose 后再次 Tick 不再派发");
                Equal(0, errors.Count, "全链路无异常错误日志");
            }
            finally
            {
                coordinator.Dispose();
            }
        });
    }

    private static void VerifyReminderDeliveryUnshownSurfaceForceCloseCleanup()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var dueUtc = new DateTimeOffset(2036, 8, 13, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(dueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            var r1 = new FixedIntervalReminderRule("unshown-r1", dueUtc, new ReminderInterval(15));
            var r2 = new AbsoluteOnceReminderRule("unshown-r2", dueUtc);
            Applied(workspace, new SaveNoteChange(null, "未展示表面清理探针", new DateTime(2036, 8, 13), false, [], [r1, r2]), "保存双规则便签");

            // 1. AddEntry 失败且 ForceClose 自身抛错：仍调用 ForceClose，且原始 AddEntry 异常不被掩盖。
            var addAndCloseFail = new InMemoryReminderCenterSurface
            {
                ThrowOnAddEntry = true,
                ThrowOnForceClose = true
            };
            using (var c1 = new ReminderDeliveryCoordinator(workspace, () => addAndCloseFail))
            {
                clock.UtcNow = dueUtc;
                var ex = Throws<InvalidOperationException>(() => c1.Tick(dueUtc), "AddEntry 失败应抛出原始异常");
                Equal("Injected in-memory reminder surface add failure.", ex.Message, "AddEntry 原始异常不得被 ForceClose 异常掩盖");
                Equal(false, addAndCloseFail.IsVisible, "AddEntry 失败表面从未显示");
                Equal(1, addAndCloseFail.ForceCloseCount, "AddEntry 失败仍对未展示表面调用 ForceClose");
                Equal(true, c1.ActiveSurface is null, "AddEntry 失败后解除表面引用");
            }

            // 2. Show 失败且 ForceClose 自身抛错：仍调用 ForceClose，且原始 Show 异常不被掩盖。
            var showAndCloseFail = new InMemoryReminderCenterSurface
            {
                ThrowOnShow = true,
                ThrowOnForceClose = true
            };
            using (var c2 = new ReminderDeliveryCoordinator(workspace, () => showAndCloseFail))
            {
                var ex = Throws<InvalidOperationException>(() => c2.Tick(dueUtc), "Show 失败应抛出原始异常");
                Equal("Injected in-memory reminder surface show failure.", ex.Message, "Show 原始异常不得被 ForceClose 异常掩盖");
                Equal(false, showAndCloseFail.IsVisible, "Show 失败表面未显示");
                Equal(1, showAndCloseFail.ForceCloseCount, "Show 失败仍对未展示表面调用 ForceClose");
                Equal(true, c2.ActiveSurface is null, "Show 失败后解除表面引用");
            }

            // 3. 首条 AddEntry 成功、次条 AddEntry 抛错导致协调器持有未展示表面时，Dispose() 必须对其调用 ForceClose 且吞掉关闭异常。
            var partialUnshownSurface = new InMemoryReminderCenterSurface
            {
                ThrowOnAddEntryAfterCount = 1,
                ThrowOnForceClose = true
            };
            var c3 = new ReminderDeliveryCoordinator(workspace, () => partialUnshownSurface);
            Throws<InvalidOperationException>(() => c3.Tick(dueUtc), "第二条 AddEntry 失败应抛出");
            Equal(false, partialUnshownSurface.IsVisible, "第二条 AddEntry 失败时尚未调用 Show");
            Equal(true, ReferenceEquals(c3.ActiveSurface, partialUnshownSurface), "存在已入队首条时协调器暂持未展示表面");
            Equal(0, partialUnshownSurface.ForceCloseCount, "Dispose 前尚未关闭该表面");

            c3.Dispose();
            Equal(1, partialUnshownSurface.ForceCloseCount, "Dispose 必须对已创建但未展示的表面调用 ForceClose");
            Equal(true, c3.ActiveSurface is null, "Dispose 后释放未展示表面引用");
        });
    }

    private sealed class InMemoryReminderCenterSurface : IReminderCenterSurface
    {
        private readonly Dictionary<ActiveReminderOccurrenceKey, ReminderCenterItem> _entries = new();
        private readonly HashSet<ActiveReminderOccurrenceKey> _deliveryReady = new();
        private readonly Dictionary<ActiveReminderOccurrenceKey, (ReminderPersistenceFailureKind Kind, TimeSpan? RetryDelay)> _lastFailures = new();

        public bool IsVisible { get; private set; }

        public bool AutoRenderOnShow { get; set; } = true;

        public bool ThrowOnShow { get; set; }

        public bool ThrowOnAddEntry { get; set; }

        public int? ThrowOnAddEntryAfterCount { get; set; }

        public bool ThrowOnRemoveEntry { get; set; }

        public bool ThrowOnForceClose { get; set; }

        public bool AutoConfirmComplete { get; set; } = true;

        public Func<ActiveReminderOccurrenceKey, string, bool>? CompleteConfirmationHandler { get; set; }

        public IReadOnlyDictionary<ActiveReminderOccurrenceKey, ReminderCenterItem> Entries => _entries;

        public IReadOnlySet<ActiveReminderOccurrenceKey> DeliveryReadyKeys => _deliveryReady;

        public List<(ActiveReminderOccurrenceKey Key, string Message)> CustomSnoozeErrors { get; } = new();

        public List<(ActiveReminderOccurrenceKey Key, string NoteText)> ConfirmationPrompts { get; } = new();

        public int NotifyArrivedCount { get; private set; }

        public int CloseWhenEmptyCount { get; private set; }

        public int ForceCloseCount { get; private set; }

        public DateTimeOffset? LastUpdatedTimeUtc { get; private set; }

        public event EventHandler<ReminderCenterEntryEventArgs>? EntryRendered;

        public event EventHandler<ReminderCenterEntryEventArgs>? AcknowledgeRequested;

        public event EventHandler<EventArgs>? AcknowledgeAllRequested;

        public event EventHandler<ReminderCenterSnoozeEventArgs>? SnoozeRequested;

        public event EventHandler<ReminderCenterEntryEventArgs>? CompleteRequested;

        public event EventHandler<ReminderCenterEntryEventArgs>? OpenSourceRequested;

        public event EventHandler<ReminderCenterEntryEventArgs>? RetryRequested;

        public event EventHandler? Closed;

        public (ReminderPersistenceFailureKind Kind, TimeSpan? RetryDelay)? LastFailure(ActiveReminderOccurrenceKey key) =>
            _lastFailures.TryGetValue(key, out var failure) ? failure : null;

        public void Show()
        {
            if (ThrowOnShow)
            {
                throw new InvalidOperationException("Injected in-memory reminder surface show failure.");
            }

            IsVisible = true;
            if (AutoRenderOnShow)
            {
                foreach (var key in _entries.Keys.ToArray())
                {
                    RenderEntry(key);
                }
            }
        }

        public void AddEntry(ReminderCenterItem item)
        {
            if (ThrowOnAddEntry || (ThrowOnAddEntryAfterCount is { } threshold && _entries.Count >= threshold))
            {
                throw new InvalidOperationException("Injected in-memory reminder surface add failure.");
            }

            _entries[item.Key] = item;
            if (IsVisible && AutoRenderOnShow)
            {
                RenderEntry(item.Key);
            }
        }

        public void RemoveEntry(ActiveReminderOccurrenceKey key)
        {
            if (ThrowOnRemoveEntry)
            {
                throw new InvalidOperationException("Injected in-memory reminder surface remove failure.");
            }

            _entries.Remove(key);
            _deliveryReady.Remove(key);
            _lastFailures.Remove(key);
        }

        public void SetDeliveryReady(ActiveReminderOccurrenceKey key)
        {
            if (_entries.ContainsKey(key))
            {
                _deliveryReady.Add(key);
                _lastFailures.Remove(key);
            }
        }

        public void ShowPersistenceFailure(
            ActiveReminderOccurrenceKey key,
            ReminderPersistenceFailureKind kind,
            TimeSpan? retryDelay = null)
        {
            _lastFailures[key] = (kind, retryDelay);
        }

        public void ShowCustomSnoozeError(ActiveReminderOccurrenceKey key, string message)
        {
            CustomSnoozeErrors.Add((key, message));
        }

        public void NotifyReminderArrived() => NotifyArrivedCount++;

        public void UpdateTime(DateTimeOffset nowUtc) => LastUpdatedTimeUtc = nowUtc;

        public void ConfirmCompleteNote(
            ActiveReminderOccurrenceKey key,
            string noteText,
            Func<bool> commitCompletion)
        {
            ConfirmationPrompts.Add((key, noteText));
            var approved = CompleteConfirmationHandler is not null
                ? CompleteConfirmationHandler(key, noteText)
                : AutoConfirmComplete;
            if (approved)
            {
                commitCompletion();
            }
        }

        public void CloseWhenEmpty()
        {
            if (_entries.Count != 0)
            {
                throw new InvalidOperationException("提醒中心仍有条目时不能自动关闭。");
            }

            CloseWhenEmptyCount++;
            CloseInternal();
        }

        public void ForceClose()
        {
            ForceCloseCount++;
            CloseInternal();
            if (ThrowOnForceClose)
            {
                throw new InvalidOperationException("Injected in-memory reminder surface force-close failure.");
            }
        }

        public void RenderEntry(ActiveReminderOccurrenceKey key) =>
            EntryRendered?.Invoke(this, new ReminderCenterEntryEventArgs(key));

        public void RaiseAcknowledge(ActiveReminderOccurrenceKey key) =>
            AcknowledgeRequested?.Invoke(this, new ReminderCenterEntryEventArgs(key));

        public void RaiseAcknowledgeAll() =>
            AcknowledgeAllRequested?.Invoke(this, EventArgs.Empty);

        public void RaiseSnooze(
            ActiveReminderOccurrenceKey key,
            ReminderSnoozeOption option,
            DateTimeOffset? customBeijing) =>
            SnoozeRequested?.Invoke(this, new ReminderCenterSnoozeEventArgs(key, option, customBeijing));

        public void RaiseComplete(ActiveReminderOccurrenceKey key) =>
            CompleteRequested?.Invoke(this, new ReminderCenterEntryEventArgs(key));

        public void RaiseOpenSource(ActiveReminderOccurrenceKey key) =>
            OpenSourceRequested?.Invoke(this, new ReminderCenterEntryEventArgs(key));

        public void RaiseRetry(ActiveReminderOccurrenceKey key) =>
            RetryRequested?.Invoke(this, new ReminderCenterEntryEventArgs(key));

        private void CloseInternal()
        {
            IsVisible = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ToggleableFailingSettingsFileOperations : ISettingsFileOperations
    {
        private static readonly UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsPath;

        public ToggleableFailingSettingsFileOperations(string settingsPath)
        {
            _settingsPath = Path.GetFullPath(settingsPath);
        }

        public bool FailWrites { get; set; }

        public int WriteAttemptCount { get; private set; }

        public void ResetCounts() => WriteAttemptCount = 0;

        public SettingsPathState GetPathState(string path) =>
            File.Exists(path)
                ? SettingsPathState.RegularFile
                : Directory.Exists(path)
                    ? SettingsPathState.Occupied
                    : SettingsPathState.Absent;

        public bool FileExists(string path) => File.Exists(path);

        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);

        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public void WriteUtf8NoBomText(string path, string content)
        {
            if (IsSettingsWritePath(path))
            {
                WriteAttemptCount++;
                if (FailWrites)
                {
                    throw new IOException("Injected reminder delivery settings write failure.");
                }
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Move(sourcePath, destinationPath, overwrite);

        public void ReplaceFile(
            string sourcePath,
            string destinationPath,
            string? backupPath,
            bool ignoreMetadataErrors) =>
            SettingsFileReplace.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);

        public void DeleteFile(string path) => File.Delete(path);

        public void CreateDirectory(string path) => Directory.CreateDirectory(path);

        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        private bool IsSettingsWritePath(string path)
        {
            var full = Path.GetFullPath(path);
            return string.Equals(full, _settingsPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(full, _settingsPath + ".tmp", StringComparison.OrdinalIgnoreCase);
        }
    }
}
