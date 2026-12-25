using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #415：在真实隔离桌面双窗场景中验收管理窗口与悬浮窗实时同步（整卡拖拽、键盘调序、
// 自定义序删除+10秒撤销、恢复时间排序+10秒撤销）、悬浮窗工作日系统卡优先与非工作日/
// 节假日/日历未就绪/筛选态主项接管、悬浮窗只读无卡片拖拽与整窗拖动定位合同，以及
// 跨应用重启持久化与同计划时刻倒计时在真实提醒中心的平局顺序不变性。
internal static class CountdownCrossWindowSyncAndRestartScenario
{
    internal const string FactName = "CountdownCrossWindowSyncAndRestart";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 7000)
    ];

    internal const string FactMeaning =
        "管理窗口与悬浮窗实时同步倒计时排序（指针拖拽、键盘 Alt+↑/↓/Home、自定义序删除与10秒撤销、恢复时间排序与10秒撤销）；" +
        "工作日无筛选下「距离下班」与「下班啦」系统卡保持首位而自定义个人倒计时紧随其后，休息日/节假日/日历未就绪/筛选态下自定义首项自动升为主项；" +
        "悬浮窗无卡片拖拽手势且整窗拖动与工作区夹取正常；跨重启保留自定义顺序、恢复按钮与「优先关注」徽章，且同计划时刻倒计时在提醒中心触发与渲染顺序不变（#415）";

    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);
    private static readonly DateTimeOffset BaseSyncUtc =
        new DateTimeOffset(2038, 7, 15, 11, 0, 0, BeijingOffset).ToUniversalTime();
    private static readonly DateTimeOffset WorkdayBeforeEndUtc =
        new DateTimeOffset(2030, 7, 15, 16, 30, 0, BeijingOffset).ToUniversalTime();
    private static readonly DateTimeOffset WorkdayAfterEndUtc =
        new DateTimeOffset(2030, 7, 15, 18, 5, 0, BeijingOffset).ToUniversalTime();
    private static readonly DateTimeOffset StatutoryHolidayUtc =
        new DateTimeOffset(2030, 7, 16, 11, 0, 0, BeijingOffset).ToUniversalTime();
    private static readonly DateTimeOffset WeekendRestDayUtc =
        new DateTimeOffset(2030, 7, 20, 11, 0, 0, BeijingOffset).ToUniversalTime();

    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmMouseLeave = 0x02A3;
    private static readonly IntPtr MkLButton = new(0x0001);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        try
        {
            theme.Apply();
            VerifyLiveDualWindowSyncOnDragKeyboardDeleteAndReset(failures);
            VerifyFloatingWorkdayPrecedenceFilterNonWorkdayAndReadOnlyDrag(failures);
            VerifyCrossRestartPersistenceAndReminderCenterTieBreaking(failures);
        }
        catch (Exception exception)
        {
            failures.Add($"双窗同步与重启回归场景抛出异常：{exception}");
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    // =========================================================================
    // 1. 双窗实时同步：指针拖拽、键盘 Alt+↑/↓/Home、自定义序删除+撤销、恢复排序+撤销
    // =========================================================================
    private static void VerifyLiveDualWindowSyncOnDragKeyboardDeleteAndReset(List<string> failures)
    {
        using var fixture = DualWindowSyncFixture.Create("live-sync", BaseSyncUtc);
        var idA = fixture.AddCountdown("同步甲", BaseSyncUtc.AddDays(1));
        var idB = fixture.AddCountdown("同步乙", BaseSyncUtc.AddDays(3));
        var idC = fixture.AddCountdown("同步丙", BaseSyncUtc.AddDays(6));
        var idD = fixture.AddCountdown("同步丁", BaseSyncUtc.AddDays(10));
        var idExpired = fixture.AddCountdown("已到期旧项", BaseSyncUtc.AddDays(-2));
        fixture.SettleBoth();

        // 初始按截止时间态
        var initialFloating = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "同步前置：按截止时间模式下管理窗与悬浮窗均为 [甲, 乙, 丙, 丁]，已到期项不进入悬浮窗",
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC, idD]) &&
            VisibleMainAllIds(fixture.Main).SequenceEqual([idA, idB, idC, idD, idExpired]) &&
            HasHeroBadge(fixture.Main, idA, "最近期待") &&
            fixture.Main.ResetCountdownOrderButton.Visibility == Visibility.Collapsed &&
            FloatingRowsMatch(
                initialFloating,
                (FloatingRowKind.Primary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步丁")),
            $"main=[{string.Join(',', VisibleMainAllIds(fixture.Main))}], floating=[{DescribeFloatingRows(initialFloating)}]");

        // 1a) 管理窗真实指针拖拽：将「同步丙」拖到首位 -> 悬浮窗立即同步为 [Primary(丙), 甲, 乙, 丁]
        var floatingRebuildBeforeDrag = fixture.Floating.FloatingRowsRebuildGenerationForValidation;
        var cardC = FindMainCard(fixture.Main, idC);
        fixture.DragMainPointer(
            ElementCenterInRoot(fixture.Main, FindMainTitleText(cardC)),
            MainTopSlotPoint(fixture.Main, idA));
        fixture.SettleBoth();

        var floatingAfterDrag = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 管理窗真实指针拖拽「同步丙」置首后，悬浮窗必须立即重建并同步新顺序",
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idA, idB, idD]) &&
            HasHeroBadge(fixture.Main, idC, "优先关注") &&
            fixture.Main.ResetCountdownOrderButton.IsVisible &&
            fixture.Floating.FloatingRowsRebuildGenerationForValidation > floatingRebuildBeforeDrag &&
            !fixture.Floating.FloatingLastRenderWasInPlaceForValidation &&
            FloatingRowsMatch(
                floatingAfterDrag,
                (FloatingRowKind.Primary, "同步丙"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙"),
                (FloatingRowKind.Secondary, "同步丁")),
            $"main=[{string.Join(',', VisibleMainActiveIds(fixture.Main, fixture.Workspace))}], rebuildGen={floatingRebuildBeforeDrag}->{fixture.Floating.FloatingRowsRebuildGenerationForValidation}, inPlace={fixture.Floating.FloatingLastRenderWasInPlaceForValidation}, floating=[{DescribeFloatingRows(floatingAfterDrag)}]");

        // 1a-tick) 顺序未变时常规 1 秒刷新继续走悬浮窗就地更新，不重建行树
        var rebuildBeforeTick = fixture.Floating.FloatingRowsRebuildGenerationForValidation;
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(1);
        fixture.Floating.UpdateTime(ChinaStandardTime.ToBeijingTime(fixture.Clock.UtcNow));
        fixture.SettleBoth();
        Check(
            failures,
            "AC1 自定义排序后常规逐秒刷新仍走悬浮窗原位更新路径（不重建行树）",
            fixture.Floating.FloatingRowsRebuildGenerationForValidation == rebuildBeforeTick &&
            fixture.Floating.FloatingLastRenderWasInPlaceForValidation,
            $"rebuildGen={rebuildBeforeTick}->{fixture.Floating.FloatingRowsRebuildGenerationForValidation}, inPlace={fixture.Floating.FloatingLastRenderWasInPlaceForValidation}");

        // 1b) 管理窗真实键盘调序：Alt+Home / Alt+Down / Alt+Up 每次均即时同步悬浮窗
        var editD = FindMainRowButton(fixture.Main, idD, "编辑");
        FocusMainElement(fixture.Main, editD);
        var homeHandled = RaiseAltKey(editD, Key.Home, useSystemKey: true);
        fixture.SettleBoth();
        var floatingAfterHome = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 管理窗 Alt+Home 将「同步丁」移至首位后，悬浮窗立即同步为 [Primary(丁), 丙, 甲, 乙]",
            homeHandled &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idC, idA, idB]) &&
            FloatingRowsMatch(
                floatingAfterHome,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"handled={homeHandled}, main=[{string.Join(',', VisibleMainActiveIds(fixture.Main, fixture.Workspace))}], floating=[{DescribeFloatingRows(floatingAfterHome)}]");

        var editCForDown = FindMainRowButton(fixture.Main, idC, "编辑");
        FocusMainElement(fixture.Main, editCForDown);
        var downHandled = RaiseAltKey(editCForDown, Key.Down, useSystemKey: true);
        fixture.SettleBoth();
        var floatingAfterDown = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 管理窗 Alt+Down 将「同步丙」下移一位后，悬浮窗立即同步为 [Primary(丁), 甲, 丙, 乙]",
            downHandled &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idA, idC, idB]) &&
            FloatingRowsMatch(
                floatingAfterDown,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"handled={downHandled}, floating=[{DescribeFloatingRows(floatingAfterDown)}]");

        var editCForUp = FindMainRowButton(fixture.Main, idC, "编辑");
        FocusMainElement(fixture.Main, editCForUp);
        var upHandled = RaiseAltKey(editCForUp, Key.Up, useSystemKey: true);
        fixture.SettleBoth();
        var floatingAfterUp = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 管理窗 Alt+Up 将「同步丙」上移一位后，悬浮窗立即同步为 [Primary(丁), 丙, 甲, 乙]",
            upHandled &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idC, idA, idB]) &&
            FloatingRowsMatch(
                floatingAfterUp,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"handled={upHandled}, floating=[{DescribeFloatingRows(floatingAfterUp)}]");

        // 1c) 自定义序下在管理窗删除「同步丙」（第 2 位）-> 悬浮窗立即消失；10 秒内点撤销 -> 悬浮窗原自定义第 2 位复原
        var deleteC = FindMainRowButton(fixture.Main, idC, "删除");
        ValidationExercises.QueueConfirmationDialogResponse(fixture.Main, confirm: true);
        WindowValidationInput.InvokeButton(deleteC);
        fixture.SettleBoth();
        var floatingAfterDelete = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 自定义序下删除「同步丙」后，管理窗与悬浮窗立即移除该项并保持其余自定义序 [丁, 甲, 乙]",
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idA, idB]) &&
            fixture.Main.MainStatusUndoButton.IsVisible &&
            FloatingRowsMatch(
                floatingAfterDelete,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"main=[{string.Join(',', VisibleMainActiveIds(fixture.Main, fixture.Workspace))}], undoVis={fixture.Main.MainStatusUndoButton.IsVisible}, floating=[{DescribeFloatingRows(floatingAfterDelete)}]");

        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(3);
        fixture.Workspace.ExpireUndoIfDue();
        WindowValidationInput.InvokeButton(fixture.Main.MainStatusUndoButton);
        fixture.SettleBoth();
        var floatingAfterDeleteUndo = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 10 秒内点击删除撤销后，「同步丙」在管理窗与悬浮窗同时恢复至删除前的自定义第 2 位 [丁, 丙, 甲, 乙]",
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idC, idA, idB]) &&
            !fixture.Main.MainStatusUndoButton.IsVisible &&
            FloatingRowsMatch(
                floatingAfterDeleteUndo,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"main=[{string.Join(',', VisibleMainActiveIds(fixture.Main, fixture.Workspace))}], floating=[{DescribeFloatingRows(floatingAfterDeleteUndo)}]");

        // 1d) 管理窗点击「恢复时间排序」-> 悬浮窗立即恢复截止序；点 10 秒撤销 -> 悬浮窗立即还原自定义序
        WindowValidationInput.InvokeButton(fixture.Main.ResetCountdownOrderButton);
        fixture.SettleBoth();
        var floatingAfterReset = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 点击「恢复时间排序」后，管理窗与悬浮窗立即恢复截止序 [甲, 乙, 丙, 丁] 且徽章变回「最近期待」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC, idD]) &&
            HasHeroBadge(fixture.Main, idA, "最近期待") &&
            fixture.Main.ResetCountdownOrderButton.Visibility == Visibility.Collapsed &&
            fixture.Main.MainStatusUndoButton.IsVisible &&
            FloatingRowsMatch(
                floatingAfterReset,
                (FloatingRowKind.Primary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步丁")),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, undoVis={fixture.Main.MainStatusUndoButton.IsVisible}, floating=[{DescribeFloatingRows(floatingAfterReset)}]");

        WindowValidationInput.InvokeButton(fixture.Main.MainStatusUndoButton);
        fixture.SettleBoth();
        var floatingAfterResetUndo = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC1 点击「恢复时间排序」的 10 秒撤销后，管理窗与悬浮窗立即恢复自定义序 [丁, 丙, 甲, 乙] 与「优先关注」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idD, idC, idA, idB]) &&
            HasHeroBadge(fixture.Main, idD, "优先关注") &&
            fixture.Main.ResetCountdownOrderButton.IsVisible &&
            FloatingRowsMatch(
                floatingAfterResetUndo,
                (FloatingRowKind.Primary, "同步丁"),
                (FloatingRowKind.Secondary, "同步丙"),
                (FloatingRowKind.Secondary, "同步甲"),
                (FloatingRowKind.Secondary, "同步乙")),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, floating=[{DescribeFloatingRows(floatingAfterResetUndo)}]");
    }

    // =========================================================================
    // 2. 悬浮窗工作日系统卡优先 vs 休息日/节假日/日历未就绪/筛选态主项接管，
    //    以及悬浮窗无卡片拖拽手势与整窗拖动/工作区夹取契约
    // =========================================================================
    private static void VerifyFloatingWorkdayPrecedenceFilterNonWorkdayAndReadOnlyDrag(List<string> failures)
    {
        var calendarJson = BuildCalendarJsonWithHoliday(2030, extraHoliday: new DateOnly(2030, 7, 16));
        using (var fixture = DualWindowSyncFixture.Create(
            "workday-precedence",
            WorkdayBeforeEndUtc,
            holidayCalendarYearAndJson: (2030, calendarJson)))
        {
            Apply(
                fixture.Workspace,
                new SavePreferencesChange("Second", 4910.04m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0)),
                fixture.Main.Dispatcher);
            var tagFocus = fixture.AddTag("聚焦", "#FBAE90");
            var idNear = fixture.AddCountdown("近目标", new DateTimeOffset(2030, 8, 1, 12, 0, 0, BeijingOffset).ToUniversalTime());
            var idMid = fixture.AddCountdown("中目标", new DateTimeOffset(2030, 8, 5, 12, 0, 0, BeijingOffset).ToUniversalTime(), [tagFocus]);
            var idFar = fixture.AddCountdown("远目标", new DateTimeOffset(2030, 8, 10, 12, 0, 0, BeijingOffset).ToUniversalTime(), [tagFocus]);
            fixture.SettleBoth();

            // 2f-pre：按截止时间模式下在悬浮窗次项卡片按下并拖动超过系统阈值，绝不起拖、不切模式、零写盘
            VerifyFloatingCardDragIsNoOp(
                fixture,
                failures,
                label: "按截止时间态悬浮窗卡片尝试拖拽",
                expectedMode: CountdownOrderMode.ByDeadline,
                expectedRows:
                [
                    (FloatingRowKind.Primary, "距离下班"),
                    (FloatingRowKind.Secondary, "近目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")
                ]);

            // 通过管理窗键盘调序进入自定义顺序：[远目标, 中目标, 近目标]
            var editFar = FindMainRowButton(fixture.Main, idFar, "编辑");
            FocusMainElement(fixture.Main, editFar);
            _ = RaiseAltKey(editFar, Key.Home, useSystemKey: true);
            fixture.SettleBoth();
            var editMid = FindMainRowButton(fixture.Main, idMid, "编辑");
            FocusMainElement(fixture.Main, editMid);
            _ = RaiseAltKey(editMid, Key.Up, useSystemKey: true);
            fixture.SettleBoth();

            // 2a) 有效工作日（下班前）、无筛选：「距离下班」固定唯一主项，自定义个人倒计时紧随其后
            var beforeEndRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 有效工作日下班前无筛选时，「距离下班」保持唯一主项首位，自定义倒计时按 [远目标, 中目标, 近目标] 紧跟其后",
                FloatingRowsMatch(
                    beforeEndRows,
                    (FloatingRowKind.Primary, "距离下班"),
                    (FloatingRowKind.Secondary, "远目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "近目标")),
                $"floating=[{DescribeFloatingRows(beforeEndRows)}]");

            // 在工作日下班前继续从管理窗调序（远目标下移一位 -> [中目标, 远目标, 近目标]），「距离下班」不动、次项立即同步
            var editFarWorkday = FindMainRowButton(fixture.Main, idFar, "编辑");
            FocusMainElement(fixture.Main, editFarWorkday);
            _ = RaiseAltKey(editFarWorkday, Key.Down, useSystemKey: true);
            fixture.SettleBoth();
            var beforeEndReorderedRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 工作日下班前在管理窗调整顺序后，「距离下班」仍占首位且次项立即更新为 [中目标, 远目标, 近目标]",
                FloatingRowsMatch(
                    beforeEndReorderedRows,
                    (FloatingRowKind.Primary, "距离下班"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标"),
                    (FloatingRowKind.Secondary, "近目标")),
                $"floating=[{DescribeFloatingRows(beforeEndReorderedRows)}]");

            // 2b) 有效工作日（下班后）、无筛选：「下班啦」收尾卡占首位，自定义倒计时紧跟其后并实时同步
            fixture.AdvanceTime(WorkdayAfterEndUtc);
            var afterEndRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 有效工作日下班后无筛选时，「下班啦」收尾卡置顶，自定义倒计时紧跟其后为 [中目标, 远目标, 近目标]",
                fixture.Floating.FloatingCountdownCount == 3 &&
                FloatingRowsMatch(
                    afterEndRows,
                    (FloatingRowKind.WorkdayCompletion, "下班啦"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标"),
                    (FloatingRowKind.Secondary, "近目标")),
                $"count={fixture.Floating.FloatingCountdownCount}, floating=[{DescribeFloatingRows(afterEndRows)}]");

            var editNearAfterWork = FindMainRowButton(fixture.Main, idNear, "编辑");
            FocusMainElement(fixture.Main, editNearAfterWork);
            _ = RaiseAltKey(editNearAfterWork, Key.Home, useSystemKey: true);
            fixture.SettleBoth();
            var afterEndReorderedRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 下班收尾期间在管理窗将「近目标」移至首位后，「下班啦」保持顶位且次项立即同步为 [近目标, 中目标, 远目标]",
                FloatingRowsMatch(
                    afterEndReorderedRows,
                    (FloatingRowKind.WorkdayCompletion, "下班啦"),
                    (FloatingRowKind.Secondary, "近目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")),
                $"floating=[{DescribeFloatingRows(afterEndReorderedRows)}]");

            // 2c) 筛选激活（标签「聚焦」仅命中中目标与远目标）：系统卡退出，可见自定义首项「中目标」升为唯一大字主项
            fixture.Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tagFocus] });
            fixture.Floating.UpdateTime(ChinaStandardTime.ToBeijingTime(fixture.Clock.UtcNow));
            fixture.SettleBoth();
            var filteredRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 筛选激活时系统卡退出，自定义顺序首条可见未到期「中目标」自动成为悬浮窗唯一大字主项",
                FloatingRowsMatch(
                    filteredRows,
                    (FloatingRowKind.Primary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")),
                $"floating=[{DescribeFloatingRows(filteredRows)}]");

            // 清除筛选还原下班收尾卡
            fixture.Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            fixture.Floating.UpdateTime(ChinaStandardTime.ToBeijingTime(fixture.Clock.UtcNow));
            fixture.SettleBoth();

            // 2d) 法定节假日（2030-07-16）与周末休息日（2030-07-20）：自定义首项「近目标」自动升为唯一大字主项
            fixture.AdvanceTime(StatutoryHolidayUtc);
            var holidayRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 法定节假日无筛选时，自定义首位「近目标」自动升为悬浮窗唯一大字主项，其余按自定义序紧随",
                FloatingRowsMatch(
                    holidayRows,
                    (FloatingRowKind.Primary, "近目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")),
                $"floating=[{DescribeFloatingRows(holidayRows)}]");

            fixture.AdvanceTime(WeekendRestDayUtc);
            var restDayRows = ReadFloatingRows(fixture.Floating);
            Check(
                failures,
                "AC1 周末休息日无筛选时，自定义首位「近目标」保持为悬浮窗唯一大字主项，其余按自定义序紧随",
                FloatingRowsMatch(
                    restDayRows,
                    (FloatingRowKind.Primary, "近目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")),
                $"floating=[{DescribeFloatingRows(restDayRows)}]");

            // 2f) 自定义模式下在悬浮窗次项卡片拖拽无任何重排，且整窗拖动探针与工作区夹取契约完好
            VerifyFloatingCardDragIsNoOp(
                fixture,
                failures,
                label: "自定义序态悬浮窗卡片尝试拖拽",
                expectedMode: CountdownOrderMode.Custom,
                expectedRows:
                [
                    (FloatingRowKind.Primary, "近目标"),
                    (FloatingRowKind.Secondary, "中目标"),
                    (FloatingRowKind.Secondary, "远目标")
                ]);
            VerifyFloatingWholeWindowDragAndClampContract(fixture.Floating, failures);
        }

        // 2e) 节假日日历未就绪（离线且无当年 2038 日历数据，周四上午工作时段）：自定义首项升为唯一大字主项
        using (var unreadyFixture = DualWindowSyncFixture.Create(
            "calendar-not-ready",
            BaseSyncUtc,
            refreshOfflineCalendarExpectUnavailable: true))
        {
            Apply(
                unreadyFixture.Workspace,
                new SavePreferencesChange("Second", 4910.04m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0)),
                unreadyFixture.Main.Dispatcher);
            _ = unreadyFixture.AddCountdown("未就绪近", BaseSyncUtc.AddDays(2));
            _ = unreadyFixture.AddCountdown("未就绪中", BaseSyncUtc.AddDays(5));
            var idFarUnready = unreadyFixture.AddCountdown("未就绪远", BaseSyncUtc.AddDays(12));
            unreadyFixture.SettleBoth();

            var editFar = FindMainRowButton(unreadyFixture.Main, idFarUnready, "编辑");
            FocusMainElement(unreadyFixture.Main, editFar);
            _ = RaiseAltKey(editFar, Key.Home, useSystemKey: true);
            unreadyFixture.SettleBoth();

            var unreadyRows = ReadFloatingRows(unreadyFixture.Floating);
            Check(
                failures,
                "AC1 节假日日历未就绪时（即使处于工作日上班时段），自定义首位「未就绪远」自动升为悬浮窗唯一大字主项",
                !string.Equals(unreadyFixture.Calendar.State, "Ready", StringComparison.Ordinal) &&
                string.Equals(unreadyFixture.Floating.FloatingIncome.Text, FloatingBottomStatus.CalendarUnavailableText, StringComparison.Ordinal) &&
                FloatingRowsMatch(
                    unreadyRows,
                    (FloatingRowKind.Primary, "未就绪远"),
                    (FloatingRowKind.Secondary, "未就绪近"),
                    (FloatingRowKind.Secondary, "未就绪中")),
                $"calendarState={unreadyFixture.Calendar.State}, bottom='{unreadyFixture.Floating.FloatingIncome.Text}', floating=[{DescribeFloatingRows(unreadyRows)}]");
        }
    }

    // =========================================================================
    // 3. 跨重启持久化（双窗重载保留自定义序/恢复按钮/优先关注徽章）与
    //    同计划时刻倒计时在真实提醒中心的平局顺序不变性
    // =========================================================================
    private static void VerifyCrossRestartPersistenceAndReminderCenterTieBreaking(List<string> failures)
    {
        var reminderDueUtc = BaseSyncUtc.AddHours(2);
        using var fixture = DualWindowSyncFixture.Create("restart-and-reminder", BaseSyncUtc);

        // 构造 3 个同计划时刻提醒的倒计时，使：
        // - 基础存储顺序：[cd1, cd2, cd3]
        // - 按截止时间序：[cd2(+2d), cd3(+7d), cd1(+15d)]
        // - 自定义顺序：  [cd3, cd1, cd2]
        // 三者互为不同排列，杜绝同序巧合。
        var cd1 = fixture.AddCountdown(
            "最早创建-远期",
            BaseSyncUtc.AddDays(15),
            rules: [new AbsoluteOnceReminderRule("tie-415-rule-1", reminderDueUtc)]);
        var cd2 = fixture.AddCountdown(
            "其次创建-近期",
            BaseSyncUtc.AddDays(2),
            rules: [new AbsoluteOnceReminderRule("tie-415-rule-2", reminderDueUtc)]);
        var cd3 = fixture.AddCountdown(
            "最后创建-中期",
            BaseSyncUtc.AddDays(7),
            rules: [new AbsoluteOnceReminderRule("tie-415-rule-3", reminderDueUtc)]);
        fixture.SettleBoth();

        string[] expectedBaseReminderOrder = [cd1, cd2, cd3];
        string[] expectedBaseRuleOrder = ["tie-415-rule-1", "tie-415-rule-2", "tie-415-rule-3"];
        string[] expectedBaseReminderTitles = ["最早创建-远期", "其次创建-近期", "最后创建-中期"];

        // 3a) 默认按截止时间态：检查 GetDueReminderOccurrences + 真实 ReminderCenterWindow 渲染顺序
        VerifyReminderOrderSnapshot(
            fixture.SettingsPath,
            fixture.Workspace,
            reminderDueUtc,
            expectedBaseReminderOrder,
            expectedBaseRuleOrder,
            expectedBaseReminderTitles,
            "AC2 默认按截止时间态（展示序 [cd2, cd3, cd1]）",
            failures);

        // 3b) 在第一轮会话管理窗调整为自定义顺序 [cd3, cd1, cd2]
        var card3 = FindMainCard(fixture.Main, cd3);
        fixture.DragMainPointer(
            ElementCenterInRoot(fixture.Main, FindMainTitleText(card3)),
            MainTopSlotPoint(fixture.Main, cd2));
        fixture.SettleBoth();
        var edit1 = FindMainRowButton(fixture.Main, cd1, "编辑");
        FocusMainElement(fixture.Main, edit1);
        _ = RaiseAltKey(edit1, Key.Up, useSystemKey: true);
        fixture.SettleBoth();

        var session1Floating = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC2 重启前第一轮会话两窗应均为自定义顺序 [cd3, cd1, cd2]",
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([cd3, cd1, cd2]) &&
            FloatingRowsMatch(
                session1Floating,
                (FloatingRowKind.Primary, "最后创建-中期"),
                (FloatingRowKind.Secondary, "最早创建-远期"),
                (FloatingRowKind.Secondary, "其次创建-近期")),
            $"main=[{string.Join(',', VisibleMainActiveIds(fixture.Main, fixture.Workspace))}], floating=[{DescribeFloatingRows(session1Floating)}]");

        // 关闭第一轮双窗，从磁盘 settingsPath 冷启动全新的 DesktopWorkspace + MainWindow + FloatingWindow
        fixture.RestartWindowsFromDisk();

        var restartedSettings = fixture.Workspace.Snapshot.Settings;
        var restartedFloating = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC2 跨重启重载后，管理窗与悬浮窗完整保留自定义序 [cd3, cd1, cd2]、显示「恢复时间排序」按钮与「优先关注」徽章，且基础存储序仍为 [cd1, cd2, cd3]",
            restartedSettings.CountdownOrderMode == CountdownOrderMode.Custom &&
            restartedSettings.CustomCountdownOrderIds.SequenceEqual([cd3, cd1, cd2]) &&
            restartedSettings.Countdowns.Select(static c => c.Id).SequenceEqual(expectedBaseReminderOrder) &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([cd3, cd1, cd2]) &&
            fixture.Main.ResetCountdownOrderButton.Visibility == Visibility.Visible &&
            fixture.Main.ResetCountdownOrderButton.IsVisible &&
            HasHeroBadge(fixture.Main, cd3, "优先关注") &&
            !HasHeroBadge(fixture.Main, cd3, "最近期待") &&
            FloatingRowsMatch(
                restartedFloating,
                (FloatingRowKind.Primary, "最后创建-中期"),
                (FloatingRowKind.Secondary, "最早创建-远期"),
                (FloatingRowKind.Secondary, "其次创建-近期")),
            $"mode={restartedSettings.CountdownOrderMode}, persisted=[{string.Join(',', restartedSettings.CustomCountdownOrderIds)}], resetVis={fixture.Main.ResetCountdownOrderButton.Visibility}, floating=[{DescribeFloatingRows(restartedFloating)}]");

        // 3c) 跨重启自定义顺序态：检查 GetDueReminderOccurrences + 真实 ReminderCenterWindow 渲染顺序不变
        VerifyReminderOrderSnapshot(
            fixture.SettingsPath,
            fixture.Workspace,
            reminderDueUtc,
            expectedBaseReminderOrder,
            expectedBaseRuleOrder,
            expectedBaseReminderTitles,
            "AC2 跨重启自定义顺序态（展示序 [cd3, cd1, cd2]）",
            failures);

        // 3d) 在重启后的管理窗点击「恢复时间排序」切回截止序：验证两窗恢复且提醒中心平局顺序仍完全不变
        WindowValidationInput.InvokeButton(fixture.Main.ResetCountdownOrderButton);
        fixture.SettleBoth();
        var afterResetFloating = ReadFloatingRows(fixture.Floating);
        Check(
            failures,
            "AC2 重启后点击「恢复时间排序」，管理窗与悬浮窗同步切回截止序 [cd2, cd3, cd1] 且徽章恢复「最近期待」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleMainActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([cd2, cd3, cd1]) &&
            HasHeroBadge(fixture.Main, cd2, "最近期待") &&
            fixture.Main.ResetCountdownOrderButton.Visibility == Visibility.Collapsed &&
            FloatingRowsMatch(
                afterResetFloating,
                (FloatingRowKind.Primary, "其次创建-近期"),
                (FloatingRowKind.Secondary, "最后创建-中期"),
                (FloatingRowKind.Secondary, "最早创建-远期")),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, floating=[{DescribeFloatingRows(afterResetFloating)}]");

        VerifyReminderOrderSnapshot(
            fixture.SettingsPath,
            fixture.Workspace,
            reminderDueUtc,
            expectedBaseReminderOrder,
            expectedBaseRuleOrder,
            expectedBaseReminderTitles,
            "AC2 恢复按截止时间排序后（展示序 [cd2, cd3, cd1]）",
            failures);
    }

    private static void VerifyReminderOrderSnapshot(
        string sourceSettingsPath,
        DesktopWorkspace liveWorkspace,
        DateTimeOffset reminderDueUtc,
        string[] expectedSourceIds,
        string[] expectedRuleIds,
        string[] expectedTitles,
        string stageLabel,
        List<string> failures)
    {
        var liveDue = liveWorkspace.GetDueReminderOccurrences(reminderDueUtc);
        var liveDueIds = liveDue.Select(static occurrence => occurrence.Source.Id).ToArray();
        var liveDueRuleIds = liveDue.Select(static occurrence => occurrence.Rule.Id).ToArray();
        Check(
            failures,
            $"{stageLabel}：工作区 GetDueReminderOccurrences 同计划时刻平局顺序保持基础存储序不变",
            liveDueIds.SequenceEqual(expectedSourceIds) && liveDueRuleIds.SequenceEqual(expectedRuleIds),
            $"actualIds=[{string.Join(',', liveDueIds)}], actualRules=[{string.Join(',', liveDueRuleIds)}], expectedIds=[{string.Join(',', expectedSourceIds)}]");

        // 在独立临时设置副本上运行真实 ReminderDeliveryCoordinator + ReminderCenterWindow，
        // 避免送达持久化污染主夹具状态，并验证真实渲染卡片顺序。
        var probePath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-reminder-tie-415-{Guid.NewGuid():N}.settings.json");
        var probeLogPath = probePath + ".jsonl";
        ReminderCenterWindow? center = null;
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            File.Copy(sourceSettingsPath, probePath, overwrite: true);
            var probeClock = new MutableClock(reminderDueUtc);
            var probeWorkspace = DesktopWorkspace.Load(probePath, new SettingsStore(clock: probeClock));
            var probeLogger = new DiagnosticLogger(probeLogPath);
            coordinator = new ReminderDeliveryCoordinator(
                probeWorkspace,
                () =>
                {
                    center = new ReminderCenterWindow(logger: probeLogger)
                    {
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = 1000,
                        Top = 60
                    };
                    return center;
                },
                logError: probeLogger.Error);

            coordinator.Tick(reminderDueUtc);
            var rendered = WindowValidationInput.WaitUntil(
                Application.Current.Dispatcher,
                () => center is not null && center.RenderedEntryCount == expectedSourceIds.Length,
                timeoutMilliseconds: 3000);
            WindowValidationInput.Pump(Application.Current.Dispatcher);

            var orderedRuleIds = center?.OrderedKeys.Select(static key => key.RuleId).ToArray() ?? [];
            var renderedTitles = center is null ? [] : ReadReminderCenterTitles(center);
            Check(
                failures,
                $"{stageLabel}：真实提醒中心渲染的同计划时刻条目顺序与标题顺序必须保持不变",
                rendered &&
                center is not null &&
                center.EntryCount == expectedRuleIds.Length &&
                orderedRuleIds.SequenceEqual(expectedRuleIds) &&
                renderedTitles.SequenceEqual(expectedTitles),
                $"rendered={rendered}, count={center?.EntryCount}, orderedRules=[{string.Join(',', orderedRuleIds)}], titles=[{string.Join(',', renderedTitles)}]");
        }
        finally
        {
            coordinator?.Dispose();
            if (center is not null)
            {
                center.ForceClose();
            }

            WindowValidationInput.Pump(Application.Current.Dispatcher);
            DeleteSettingsFiles(probePath);
            if (File.Exists(probeLogPath))
            {
                File.Delete(probeLogPath);
            }
        }
    }

    private static string[] ReadReminderCenterTitles(ReminderCenterWindow center)
    {
        var titleFontSize = (double)center.FindResource("SecondaryWindowSectionFontSize");
        var scroller = VisualDescendants<ScrollViewer>(center).FirstOrDefault();
        if (scroller?.Content is not StackPanel itemsHost)
        {
            return [];
        }

        var titles = new List<string>();
        foreach (var card in itemsHost.Children.OfType<FrameworkElement>())
        {
            var titleBlock = VisualDescendants<TextBlock>(card)
                .FirstOrDefault(block =>
                    block.FontWeight == FontWeights.SemiBold &&
                    Math.Abs(block.FontSize - titleFontSize) <= 0.1 &&
                    !string.IsNullOrWhiteSpace(block.Text));
            if (titleBlock is not null)
            {
                titles.Add(titleBlock.Text);
            }
        }

        return titles.ToArray();
    }

    private static void VerifyFloatingCardDragIsNoOp(
        DualWindowSyncFixture fixture,
        List<string> failures,
        string label,
        CountdownOrderMode expectedMode,
        (FloatingRowKind Kind, string Name)[] expectedRows)
    {
        var floating = fixture.Floating;
        var rows = floating.FloatingRows.Children.OfType<Border>().ToArray();
        if (rows.Length < 2)
        {
            failures.Add($"{label}：悬浮窗倒计时行数不足 2（actual={rows.Length}）");
            return;
        }

        var commitsBefore = fixture.Files.CommitCount;
        var dragRequestsBefore = floating.DragProbe.Capture().NativeWindowDragRequestCount;
        var sourceCard = rows[1];
        var targetCard = rows[0];
        var startPoint = ElementCenterInWindow(floating, sourceCard);
        var endPoint = ElementCenterInWindow(floating, targetCard);
        var sawAdornerOnFloating = false;
        fixture.DragWindowPointer(
            floating,
            startPoint,
            endPoint,
            onMidDrag: () =>
            {
                var layer = AdornerLayer.GetAdornerLayer(floating.FloatingRows);
                var adorners = layer?.GetAdorners(floating.FloatingRows);
                sawAdornerOnFloating = adorners is { Length: > 0 };
            });
        fixture.SettleBoth();

        var rowsAfter = ReadFloatingRows(floating);
        Check(
            failures,
            $"AC1 {label}：悬浮窗不具备卡片拖拽重排手势，不得切排序模式、不得产生写盘或改变行序",
            !sawAdornerOnFloating &&
            fixture.Files.CommitCount == commitsBefore &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == expectedMode &&
            floating.DragProbe.Capture().NativeWindowDragRequestCount == dragRequestsBefore &&
            FloatingRowsMatch(rowsAfter, expectedRows),
            $"adorner={sawAdornerOnFloating}, commitsDelta={fixture.Files.CommitCount - commitsBefore}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, dragReqDelta={floating.DragProbe.Capture().NativeWindowDragRequestCount - dragRequestsBefore}, rows=[{DescribeFloatingRows(rowsAfter)}]");
    }

    private static void VerifyFloatingWholeWindowDragAndClampContract(
        FloatingWindow floating,
        List<string> failures)
    {
        var originalLeft = floating.Left;
        var originalTop = floating.Top;
        var originalDragState = floating.DragProbe.Capture();
        var requestsBefore = originalDragState.NativeWindowDragRequestCount;
        var completionsBefore = originalDragState.NativeWindowDragCompletionCount;
        try
        {
            var workArea = MonitorWorkAreaResolver.ResolveForWindow(floating).WorkAreaDip;
            var minLeft = workArea.Left + 12;
            var maxLeft = Math.Max(minLeft, workArea.Right - floating.ActualWidth - 12);
            var minTop = workArea.Top + 12;
            var maxTop = Math.Max(minTop, workArea.Bottom - floating.ActualHeight - 12);

            floating.DragProbe.MarkManualPlacement();
            floating.Left = workArea.Right + 24;
            floating.Top = workArea.Bottom + 24;

            var bgGesture = WindowScenarioAccess.CreateMouseLeftButtonDownGesture();
            floating.TaskWrap.RaiseEvent(bgGesture);
            var bgRequested = floating.DragProbe.Capture().NativeWindowDragRequestCount == requestsBefore + 1;

            var handleGesture = WindowScenarioAccess.CreateMouseLeftButtonDownGesture();
            floating.FloatingDragHandle.RaiseEvent(handleGesture);
            var handleRequested = floating.DragProbe.Capture().NativeWindowDragRequestCount == requestsBefore + 2;
            var completionsUnchanged = floating.DragProbe.Capture().NativeWindowDragCompletionCount == completionsBefore;

            var clamped =
                floating.Left >= minLeft - 0.5 &&
                floating.Left <= maxLeft + 0.5 &&
                floating.Top >= minTop - 0.5 &&
                floating.Top <= maxTop + 0.5;

            Check(
                failures,
                "AC1 悬浮窗整窗背景与标题手柄拖动请求及越界工作区夹取契约保持完好",
                bgGesture.Handled &&
                handleGesture.Handled &&
                bgRequested &&
                handleRequested &&
                completionsUnchanged &&
                clamped &&
                floating.FloatingDragHandle.Cursor == Cursors.SizeAll,
                $"bg={bgGesture.Handled}/{bgRequested}, handle={handleGesture.Handled}/{handleRequested}, completionsOk={completionsUnchanged}, clamped={clamped} ({floating.Left:F1},{floating.Top:F1} in [{minLeft:F1}..{maxLeft:F1},{minTop:F1}..{maxTop:F1}])");
        }
        finally
        {
            floating.DragProbe.Restore(originalDragState, originalLeft, originalTop);
            WindowValidationInput.Pump(floating.Dispatcher);
        }
    }

    private enum FloatingRowKind
    {
        WorkdayCompletion,
        Primary,
        Secondary,
        Unknown
    }

    private readonly record struct ObservedFloatingRow(FloatingRowKind Kind, string Name, bool VisualContentVerified);

    private static ObservedFloatingRow[] ReadFloatingRows(FloatingWindow floating)
    {
        var results = new List<ObservedFloatingRow>();
        foreach (var card in floating.FloatingRows.Children.OfType<Border>())
        {
            if (VisualDescendants<TextBlock>(card).Any(block =>
                    string.Equals(block.Name, "FloatingWorkdayCompletionTitle", StringComparison.Ordinal) &&
                    string.Equals(block.Text, "下班啦", StringComparison.Ordinal)))
            {
                results.Add(new ObservedFloatingRow(FloatingRowKind.WorkdayCompletion, "下班啦", true));
                continue;
            }

            var accessibleName = card.Child is DependencyObject root
                ? AutomationProperties.GetName(root) ?? string.Empty
                : string.Empty;
            if (accessibleName.StartsWith("主要倒计时 ", StringComparison.Ordinal))
            {
                var name = ExtractNameBeforeComma(accessibleName["主要倒计时 ".Length..]);
                var hasTitleText = VisualDescendants<TextBlock>(card)
                    .Any(block => string.Equals(block.Text, name, StringComparison.Ordinal));
                var hasBigClock = VisualDescendants<Grid>(card)
                    .Any(grid => Equals(grid.Tag, FloatingWindow.RemainingBlocksTag));
                results.Add(new ObservedFloatingRow(FloatingRowKind.Primary, name, hasTitleText && hasBigClock));
                continue;
            }

            if (accessibleName.StartsWith("倒计时 ", StringComparison.Ordinal))
            {
                var name = ExtractNameBeforeComma(accessibleName["倒计时 ".Length..]);
                var hasTitleText = VisualDescendants<TextBlock>(card)
                    .Any(block => string.Equals(block.Text, name, StringComparison.Ordinal));
                results.Add(new ObservedFloatingRow(FloatingRowKind.Secondary, name, hasTitleText));
                continue;
            }

            results.Add(new ObservedFloatingRow(FloatingRowKind.Unknown, accessibleName, false));
        }

        return results.ToArray();
    }

    private static string ExtractNameBeforeComma(string text)
    {
        var commaIndex = text.IndexOf('，');
        return commaIndex >= 0 ? text[..commaIndex] : text;
    }

    private static bool FloatingRowsMatch(
        ObservedFloatingRow[] actual,
        params (FloatingRowKind Kind, string Name)[] expected)
    {
        if (actual.Length != expected.Length)
        {
            return false;
        }

        for (var i = 0; i < expected.Length; i++)
        {
            if (actual[i].Kind != expected[i].Kind ||
                !string.Equals(actual[i].Name, expected[i].Name, StringComparison.Ordinal) ||
                !actual[i].VisualContentVerified)
            {
                return false;
            }
        }

        return true;
    }

    private static string DescribeFloatingRows(ObservedFloatingRow[] rows) =>
        string.Join(", ", rows.Select(row => $"{row.Kind}({row.Name},ok={row.VisualContentVerified})"));

    private static string BuildCalendarJsonWithHoliday(int year, DateOnly? extraHoliday = null)
    {
        var json = new StringBuilder("{\"year\":").Append(year).Append(",\"days\":[");
        var first = true;
        for (var date = new DateTime(year, 1, 1); date.Year == year; date = date.AddDays(1))
        {
            if (!first)
            {
                json.Append(',');
            }

            first = false;
            var current = DateOnly.FromDateTime(date);
            var isWorkday = date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) &&
                            (!extraHoliday.HasValue || current != extraHoliday.Value);
            json.Append("{\"date\":\"").Append(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Append("\",\"is_workday\":")
                .Append(isWorkday ? "true" : "false")
                .Append('}');
        }

        return json.Append("]}").ToString();
    }

    private static Border FindMainCard(MainWindow main, string countdownId) =>
        (Border)WindowScenarioAccess.FindMainCountdownRow(main, countdownId);

    private static Button FindMainRowButton(MainWindow main, string countdownId, string content) =>
        VisualDescendants<Button>(FindMainCard(main, countdownId))
            .Single(button => string.Equals(button.Content as string, content, StringComparison.Ordinal));

    private static TextBlock FindMainTitleText(Border card) =>
        VisualDescendants<TextBlock>(card)
            .Single(block => block.Uid == "CountdownRowTitleText");

    private static bool HasHeroBadge(MainWindow main, string countdownId, string badgeText) =>
        VisualDescendants<TextBlock>(FindMainCard(main, countdownId))
            .Any(block => string.Equals(block.Text, badgeText, StringComparison.Ordinal));

    private static Point ElementCenterInRoot(MainWindow main, FrameworkElement element) =>
        ElementCenterInWindow(main, element);

    private static Point ElementCenterInWindow(Window window, FrameworkElement element)
    {
        var root = (Visual)window.Content;
        return element.TransformToAncestor(root).Transform(
            new Point(element.RenderSize.Width / 2.0, element.RenderSize.Height / 2.0));
    }

    private static Point MainTopSlotPoint(MainWindow main, string topCardId)
    {
        var card = FindMainCard(main, topCardId);
        var root = (Visual)main.Content;
        return card.TransformToAncestor(root).Transform(new Point(card.RenderSize.Width * 0.5, 8));
    }

    private static string[] VisibleMainAllIds(MainWindow main)
    {
        var ids = new List<string>();
        foreach (var child in main.CountdownRows.Children.OfType<Border>())
        {
            var edit = VisualDescendants<Button>(child)
                .FirstOrDefault(button => string.Equals(button.Content as string, "编辑", StringComparison.Ordinal));
            if (edit?.Tag is string id)
            {
                ids.Add(id);
            }
        }

        return ids.ToArray();
    }

    private static string[] VisibleMainActiveIds(MainWindow main, DesktopWorkspace workspace)
    {
        var nowUtc = workspace.Snapshot.UtcNow;
        var activeIds = workspace.Snapshot.Settings.Countdowns
            .Where(record => record.TargetUtc > nowUtc)
            .Select(static record => record.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return VisibleMainAllIds(main)
            .Where(activeIds.Contains)
            .ToArray();
    }

    private static void FocusMainElement(MainWindow main, UIElement target)
    {
        main.Activate();
        FocusManager.SetFocusedElement(main, target);
        target.Focus();
        Keyboard.Focus(target);
        if (target is FrameworkElement frameworkElement)
        {
            KeyboardFocusPolicy.ShowForKeyboardInput(frameworkElement);
        }

        SettleLayout(main);
    }

    private static bool RaiseAltKey(UIElement target, Key key, bool useSystemKey)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        if (useSystemKey)
        {
            var markSystem = typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.Instance | BindingFlags.NonPublic);
            if (markSystem is not null)
            {
                markSystem.Invoke(args, null);
            }
            else
            {
                var keyField = typeof(KeyEventArgs).GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs._key 为 Key.System。");
                keyField.SetValue(args, Key.System);
            }
        }

        using (MainShortcutInput.InjectModifiers(args, ModifierKeys.Alt))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
    }

    private static void Check(List<string> failures, string description, bool condition, string detail)
    {
        if (!condition)
        {
            failures.Add($"{description}（{detail}）");
        }
    }

    private sealed class DualWindowSyncFixture : IDisposable
    {
        private readonly string _rootPath;
        private readonly IDisposable _monitorOverride;
        private IDisposable? _trackingOverride;
        private HolidayCalendar _calendar;
        private DiagnosticLogger _logger;
        private MainWindow _main;
        private FloatingWindow _floating;

        internal string SettingsPath { get; }
        internal MutableClock Clock { get; }
        internal RecordingFileOperations Files { get; }
        internal DesktopWorkspace Workspace { get; private set; }
        internal HolidayCalendar Calendar => _calendar;
        internal MainWindow Main => _main;
        internal FloatingWindow Floating => _floating;

        private DualWindowSyncFixture(
            string rootPath,
            string settingsPath,
            MutableClock clock,
            RecordingFileOperations files,
            DesktopWorkspace workspace,
            HolidayCalendar calendar,
            DiagnosticLogger logger,
            IDisposable monitorOverride,
            IDisposable trackingOverride,
            MainWindow main,
            FloatingWindow floating)
        {
            _rootPath = rootPath;
            SettingsPath = settingsPath;
            Clock = clock;
            Files = files;
            Workspace = workspace;
            _calendar = calendar;
            _logger = logger;
            _monitorOverride = monitorOverride;
            _trackingOverride = trackingOverride;
            _main = main;
            _floating = floating;
        }

        internal static DualWindowSyncFixture Create(
            string tag,
            DateTimeOffset initialUtc,
            (int Year, string Json)? holidayCalendarYearAndJson = null,
            bool refreshOfflineCalendarExpectUnavailable = false)
        {
            var rootPath = Path.Combine(
                Path.GetTempPath(),
                $"MinminCountdown-sync-415-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(rootPath);
            var settingsPath = Path.Combine(rootPath, "settings.json");
            var diagnosticPath = Path.Combine(rootPath, "application.jsonl");
            var clock = new MutableClock(initialUtc);
            var files = new RecordingFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(fileOperations: files, clock: clock));
            var calendar = new HolidayCalendar(
                rootPath,
                static (_, _) => Task.FromException<string>(new HttpRequestException("fixture offline")));
            if (holidayCalendarYearAndJson is { } calData)
            {
                var cacheDir = Path.Combine(rootPath, "holiday-cache");
                Directory.CreateDirectory(cacheDir);
                File.WriteAllText(
                    Path.Combine(cacheDir, $"{calData.Year}.json"),
                    calData.Json,
                    new UTF8Encoding(false));
                WaitCalendarRefresh(calendar, initialUtc, expectReady: true);
            }
            else if (refreshOfflineCalendarExpectUnavailable)
            {
                WaitCalendarRefresh(calendar, initialUtc, expectReady: false);
            }

            var monitorOverride = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            var logger = new DiagnosticLogger(diagnosticPath);
            var (main, floating, tracking) = CreateAndShowWindows(workspace, calendar, logger, initialUtc);
            return new DualWindowSyncFixture(
                rootPath,
                settingsPath,
                clock,
                files,
                workspace,
                calendar,
                logger,
                monitorOverride,
                tracking,
                main,
                floating);
        }

        internal void RestartWindowsFromDisk()
        {
            CloseWindows();
            var freshWorkspace = DesktopWorkspace.Load(SettingsPath, new SettingsStore(fileOperations: Files, clock: Clock));
            Workspace = freshWorkspace;
            var (main, floating, tracking) = CreateAndShowWindows(Workspace, _calendar, _logger, Clock.UtcNow);
            _main = main;
            _floating = floating;
            _trackingOverride = tracking;
            SettleBoth();
        }

        internal string AddTag(string name, string color)
        {
            Apply(Workspace, new CreateTagChange(name, color), _main.Dispatcher);
            return Workspace.Snapshot.Settings.Tags.Single(tag => tag.Name == name).Id;
        }

        internal string AddCountdown(
            string name,
            DateTimeOffset targetUtc,
            IReadOnlyList<string>? tagIds = null,
            IReadOnlyList<ReminderRule>? rules = null)
        {
            Apply(
                Workspace,
                new SaveCountdownChange(
                    null,
                    name,
                    targetUtc,
                    tagIds ?? Array.Empty<string>(),
                    rules ?? Array.Empty<ReminderRule>()),
                _main.Dispatcher);
            return Workspace.Snapshot.Settings.Countdowns.Single(record => record.Name == name).Id;
        }

        internal void AdvanceTime(DateTimeOffset targetUtc)
        {
            Clock.UtcNow = targetUtc;
            var beijing = ChinaStandardTime.ToBeijingTime(targetUtc);
            _main.UpdateTime(beijing);
            _floating.UpdateTime(beijing);
            SettleBoth();
        }

        internal void SettleBoth()
        {
            SettleLayout(_main);
            WindowValidationInput.Pump(_floating.Dispatcher);
            _floating.UpdateLayout();
            WindowValidationInput.Pump(_floating.Dispatcher);
        }

        internal void DragMainPointer(Point startInRoot, Point endInRoot, Action? onMidDrag = null) =>
            DragWindowPointer(_main, startInRoot, endInRoot, onMidDrag);

        internal void DragWindowPointer(Window window, Point startInRoot, Point endInRoot, Action? onMidDrag = null)
        {
            var source = PresentationSource.FromVisual(window) as HwndSource
                ?? throw new InvalidOperationException($"{window.GetType().Name} 缺少 HwndSource。");
            var savedKeys = new byte[256];
            var hasSavedKeys = GetKeyboardState(savedKeys);
            var keys = hasSavedKeys ? (byte[])savedKeys.Clone() : new byte[256];
            window.Activate();
            SetCapture(source.Handle);
            try
            {
                SendPointerMessage(source, WmMouseMove, IntPtr.Zero, startInRoot);
                SettleBoth();
                keys[1] = 0x80;
                SetKeyboardState(keys);
                SendPointerMessage(source, WmLButtonDown, MkLButton, startInRoot);
                SettleBoth();

                var mid = new Point((startInRoot.X + endInRoot.X) / 2.0, (startInRoot.Y + endInRoot.Y) / 2.0);
                SendPointerMessage(source, WmMouseMove, MkLButton, mid);
                SettleBoth();
                SendPointerMessage(source, WmMouseMove, MkLButton, endInRoot);
                SettleBoth();

                onMidDrag?.Invoke();

                keys[1] = 0;
                SetKeyboardState(keys);
                SendPointerMessage(source, WmLButtonUp, IntPtr.Zero, endInRoot);
                SettleBoth();
            }
            finally
            {
                if (hasSavedKeys)
                {
                    SetKeyboardState(savedKeys);
                }

                if (GetCapture() == source.Handle)
                {
                    ReleaseCapture();
                }

                SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
                SettleBoth();
            }
        }

        private static (MainWindow Main, FloatingWindow Floating, IDisposable Tracking) CreateAndShowWindows(
            DesktopWorkspace workspace,
            HolidayCalendar calendar,
            DiagnosticLogger logger,
            DateTimeOffset nowUtc)
        {
            var main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 40,
                Top = 20
            };
            var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            var floating = new FloatingWindow(workspace, calendar, main, AppContext.BaseDirectory, deferAssets: false, logger)
            {
                ShowInTaskbar = false,
                ShowActivated = false
            };

            main.Show();
            floating.Show();
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            var beijing = ChinaStandardTime.ToBeijingTime(nowUtc);
            main.UpdateTime(beijing);
            floating.UpdateTime(beijing);
            SettleLayout(main);
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
            WindowValidationInput.Pump(floating.Dispatcher);
            return (main, floating, tracking);
        }

        private static void WaitCalendarRefresh(HolidayCalendar calendar, DateTimeOffset nowUtc, bool expectReady)
        {
            var refresh = calendar.RefreshAsync(nowUtc, CancellationToken.None);
            if (!WindowValidationInput.WaitUntil(
                    Application.Current.Dispatcher,
                    () => refresh.IsCompleted,
                    timeoutMilliseconds: 5000))
            {
                throw new InvalidOperationException("夹具节假日日历刷新超时。");
            }

            if (expectReady && (!refresh.IsCompletedSuccessfully || !refresh.Result))
            {
                throw new InvalidOperationException($"夹具节假日日历未能进入就绪态（state={calendar.State}）。");
            }
        }

        private static void SendPointerMessage(HwndSource source, uint message, IntPtr wParam, Point rootLogicalPoint)
        {
            var devicePoint = source.CompositionTarget.TransformToDevice.Transform(rootLogicalPoint);
            var x = unchecked((ushort)(short)(int)Math.Round(devicePoint.X));
            var y = unchecked((ushort)(short)(int)Math.Round(devicePoint.Y));
            SendMessage(source.Handle, message, wParam, new IntPtr((y << 16) | x));
        }

        private void CloseWindows()
        {
            if (Application.Current.Windows.Cast<Window>().Contains(_floating))
            {
                _floating.Close();
            }

            if (Application.Current.Windows.Cast<Window>().Contains(_main))
            {
                _main.Close();
            }

            WindowValidationInput.Pump(Application.Current.Dispatcher);
            _trackingOverride?.Dispose();
            _trackingOverride = null;
        }

        public void Dispose()
        {
            CloseWindows();
            _monitorOverride.Dispose();
            _calendar.Dispose();
            if (Directory.Exists(_rootPath))
            {
                Directory.Delete(_rootPath, recursive: true);
            }
        }
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsFullPath = Path.GetFullPath(settingsPath);

        public int CommitCount { get; private set; }

        private bool IsPrimarySettingsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _settingsFullPath, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
                    ? SettingsPathState.Occupied
                    : SettingsPathState.RegularFile;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return SettingsPathState.Absent;
            }
        }

        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);
        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
        public void WriteUtf8NoBomText(string path, string content) => File.WriteAllText(path, content, Utf8NoBom);
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            File.Move(sourcePath, destinationPath, overwrite);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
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
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] lpKeyState);
}
