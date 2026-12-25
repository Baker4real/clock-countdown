using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #400（PRD #377 · 稿 17 · 故事 24、26、33、34）：
// 提醒中心裁切暮色海岸页头、双来源同时到达与后续追加、460×520 双卡首屏、
// 400 DIP 时区整体换行与共左轴、长标题原位展开收回、跨分/时/天向下取整刷新保活、
// 非交互/高对比收起/资源缺损安全降级/零泄漏与像素对比度/接缝验收。
internal static class ReminderCenterCoastAndLongTitleScenario
{
    private const string LongNoteTitle =
        "请在周五下班前把季度复盘的结论、未闭环风险与下周行动项整理到共享文档，逐项确认责任人与北京时间节点，" +
        "并核对客户反馈中尚未回复的事项，把跨团队协同需求单独标注后同步给全体成员。";

    private const string ShortNoteTitle = "回家路上取冲洗好的照片。";
    private const string ShortCountdownTitle = "插画展闭幕";
    private const string AppendedCountdownTitle = "提交季度复盘材料";

    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    internal static void Run(ApplicationTheme theme, ICollection<string> failures)
    {
        var captureDir = CreateCaptureDirectory();
        VerifyDualSourceCoordinatorArrivalAppendMinimizeAndCloseGuard(theme, captureDir, failures);
        VerifyLeftAxisAtomicWrapLongTitleAndCrossDayStability(theme, captureDir, failures);
        VerifyCoastHeaderSeamContrastHighContrastFaultsAndLeak(theme, captureDir, failures);
    }

    private static void VerifyDualSourceCoordinatorArrivalAppendMinimizeAndCloseGuard(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-400-dual-{Guid.NewGuid():N}.settings.json");
        var logPath = settingsPath + ".jsonl";
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var hostWindow = new Window
        {
            Title = "FocusHost400",
            Width = 300,
            Height = 200,
            Left = -20_000,
            Top = -20_000,
            ShowInTaskbar = false,
            ShowActivated = true,
            Opacity = 0.01
        };
        var hostInput = new TextBox { Text = "正在输入草稿" };
        hostWindow.Content = hostInput;
        ReminderDeliveryCoordinator? coordinator = null;
        ReminderCenterWindow? firstWindow = null;

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            hostWindow.Show();
            ActivateForKeyboard(hostWindow);
            Keyboard.Focus(hostInput);
            Settle(hostWindow);

            var clock = new MutableClock(BaseUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var noteRule = new AbsoluteOnceReminderRule("prd400-note-due", BaseUtc);
            var countdownRule = new AbsoluteOnceReminderRule("prd400-countdown-due", BaseUtc);
            var appendRule = new AbsoluteOnceReminderRule("prd400-append-due", BaseUtc.AddMinutes(3));

            RequireApply(workspace, new SaveNoteChange(
                null,
                ShortNoteTitle,
                new DateTime(2026, 7, 17),
                false,
                Array.Empty<string>(),
                [noteRule]), "保存双来源测试便签", failures);
            RequireApply(workspace, new SaveCountdownChange(
                null,
                ShortCountdownTitle,
                BaseUtc.AddDays(5),
                Array.Empty<string>(),
                [countdownRule]), "保存双来源测试倒计时", failures);
            RequireApply(workspace, new SaveCountdownChange(
                null,
                AppendedCountdownTitle,
                BaseUtc.AddDays(10),
                Array.Empty<string>(),
                [appendRule]), "保存后续追加倒计时", failures);

            var logger = new DiagnosticLogger(logPath);
            var createdCount = 0;
            coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    createdCount++;
                    var w = new ReminderCenterWindow(hostWindow, logger, assetRoot: AppContext.BaseDirectory)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -20_000,
                        Top = -20_000,
                        Opacity = 0.01
                    };
                    return w;
                },
                openSource: null,
                logError: logger.Error);

            // 1. 同一 tick 同时触发便签与倒计时，合入唯一提醒中心，不抢焦点、不持续置顶、任务栏可见。
            clock.UtcNow = BaseUtc;
            coordinator.Tick(BaseUtc);
            firstWindow = coordinator.ActiveSurface as ReminderCenterWindow;
            if (firstWindow is null)
            {
                failures.Add("#400 AC1：双来源同时到达未打开提醒中心。");
                return;
            }

            Settle(firstWindow);
            var noteKey = new ActiveReminderOccurrenceKey(noteRule.Id, BaseUtc);
            var countdownKey = new ActiveReminderOccurrenceKey(countdownRule.Id, BaseUtc);
            var appendKey = new ActiveReminderOccurrenceKey(appendRule.Id, BaseUtc.AddMinutes(3));

            var delivered = WindowValidationInput.WaitUntil(
                firstWindow.Dispatcher,
                () => firstWindow.EntryCount == 2 &&
                      firstWindow.IsAcknowledgeEnabled(noteKey) &&
                      firstWindow.IsAcknowledgeEnabled(countdownKey),
                2000);
            Settle(firstWindow);

            Check(
                createdCount == 1 &&
                delivered &&
                firstWindow.EntryCount == 2 &&
                !firstWindow.ShowActivated &&
                !firstWindow.IsActive &&
                !firstWindow.Topmost &&
                firstWindow.ShowInTaskbar &&
                ReferenceEquals(Keyboard.FocusedElement, hostInput),
                $"#400 AC1：同时到达未合入唯一中心或抢焦/置顶异常：created={createdCount}, delivered={delivered}, " +
                $"count={firstWindow.EntryCount}, active={firstWindow.IsActive}, topmost={firstWindow.Topmost}, " +
                $"taskbar={firstWindow.ShowInTaskbar}, focused={Keyboard.FocusedElement}",
                failures);

            // 2. 默认 460 × 520 DIP 完整放下两条短内容及各自两行动作（不滚动即全部可见）。
            CaptureWindowEvidence(firstWindow, captureDir, "dual-source-460");
            var scroller = FindScroller(firstWindow);
            var cards = firstWindow.OrderedKeys.Select(k => FindRow(firstWindow, k)).ToArray();
            var c0 = BoundsIn(cards[0], scroller);
            var c1 = BoundsIn(cards[1], scroller);
            Check(
                Math.Abs(firstWindow.ActualWidth - 460) <= 1.0 &&
                Math.Abs(firstWindow.ActualHeight - 520) <= 1.0 &&
                cards.Length == 2 &&
                c0.Top >= -0.5 &&
                c1.Bottom <= scroller.ViewportHeight + 0.5 &&
                scroller.VerticalOffset <= 0.5,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#400 AC1：默认 460x520 首屏未能完整容纳两条短内容：size=({firstWindow.ActualWidth:0.##}x{firstWindow.ActualHeight:0.##}), " +
                    $"viewportH={scroller.ViewportHeight:0.##}, c0={c0}, c1={c1}"),
                failures);

            foreach (var (card, isNote) in new[] { (FindRow(firstWindow, noteKey), true), (FindRow(firstWindow, countdownKey), false) })
            {
                var primary = FindByAutomationId<WrapPanel>(card, "ReminderEntryActionsPrimaryRow");
                var secondary = FindByAutomationId<WrapPanel>(card, "ReminderEntryActionsSecondaryRow");
                var pBounds = BoundsIn(primary, scroller);
                var sBounds = BoundsIn(secondary, scroller);
                var buttons = VisualDescendants<Button>(card).ToArray();
                var hasDelete = buttons.Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).Contains("删除", StringComparison.Ordinal) ||
                    ReadButtonText(b).Contains("删除", StringComparison.Ordinal));
                var hasComplete = buttons.Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("完成便签：", StringComparison.Ordinal));
                var hasOpenSource = buttons.Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("打开", StringComparison.Ordinal));
                var hasAck = buttons.Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("知道了：", StringComparison.Ordinal));
                var hasSnooze = buttons.Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("稍后提醒：", StringComparison.Ordinal));
                Check(
                    pBounds.Bottom <= scroller.ViewportHeight + 0.5 &&
                    sBounds.Bottom <= scroller.ViewportHeight + 0.5 &&
                    hasAck && hasSnooze && hasOpenSource &&
                    hasComplete == isNote &&
                    !hasDelete,
                    $"#400 AC1/AC2：{(isNote ? "便签" : "倒计时")}条目首屏两行动作或按钮构成不符：" +
                    $"pBottom={pBounds.Bottom:0.##}, sBottom={sBounds.Bottom:0.##}, viewport={scroller.ViewportHeight:0.##}, " +
                    $"complete={hasComplete}, delete={hasDelete}",
                    failures);
            }

            // 3. 后续稳定追加到同一中心，不新建窗口、不抢焦点、不置顶。
            clock.UtcNow = BaseUtc.AddMinutes(3);
            coordinator.Tick(clock.UtcNow);
            Settle(firstWindow);
            var appended = WindowValidationInput.WaitUntil(
                firstWindow.Dispatcher,
                () => firstWindow.EntryCount == 3 && firstWindow.IsAcknowledgeEnabled(appendKey),
                2000);
            Settle(firstWindow);
            var countBadge = FindByAutomationId<Border>(firstWindow, "ReminderCenterCountBadge");
            var countLabel = (TextBlock)countBadge.Child;
            Check(
                createdCount == 1 &&
                ReferenceEquals(coordinator.ActiveSurface, firstWindow) &&
                appended &&
                firstWindow.EntryCount == 3 &&
                firstWindow.OrderedKeys.Count == 3 &&
                firstWindow.OrderedKeys[2] == appendKey &&
                countLabel.Text == "3 条" &&
                firstWindow.Title == "提醒中心（3 条）" &&
                !firstWindow.IsActive &&
                !firstWindow.Topmost &&
                ReferenceEquals(Keyboard.FocusedElement, hostInput),
                $"#400 AC1：后续追加未复用同一中心或破坏顺序/焦点：created={createdCount}, appended={appended}, " +
                $"count={firstWindow.EntryCount}, badge={countLabel.Text}, title={firstWindow.Title}, active={firstWindow.IsActive}",
                failures);

            // 4. 点击「收起」最小化进入任务栏并保留所有条目；有条目时直接 Close 被拦截。
            var minimize = FindByAutomationId<Button>(firstWindow, "ReminderCenterMinimizeToTaskbar");
            minimize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(firstWindow);
            Check(
                firstWindow.WindowState == WindowState.Minimized &&
                firstWindow.ShowInTaskbar &&
                firstWindow.EntryCount == 3,
                $"#400 AC1：收起未进入任务栏或丢失条目：state={firstWindow.WindowState}, taskbar={firstWindow.ShowInTaskbar}, count={firstWindow.EntryCount}",
                failures);
            firstWindow.WindowState = WindowState.Normal;
            Settle(firstWindow);

            firstWindow.Close();
            Settle(firstWindow);
            Check(
                firstWindow.IsVisible && firstWindow.EntryCount == 3,
                "#400 AC1：尚有未处理条目时直接关闭未被拦截。",
                failures);

            // 5. 移除前两条保持窗口打开；最后一条持久化失败仍保持打开；重试成功后自动关闭。
            Check(firstWindow.RequestAcknowledgement(noteKey), "#400 AC1：确认第 1 条失败。", failures);
            Settle(firstWindow);
            Check(firstWindow.RequestAcknowledgement(countdownKey), "#400 AC1：确认第 2 条失败。", failures);
            Settle(firstWindow);
            Check(
                firstWindow.IsVisible &&
                firstWindow.EntryCount == 1 &&
                ReferenceEquals(coordinator.ActiveSurface, firstWindow),
                $"#400 AC1：移除前两条后中心不应提前关闭：visible={firstWindow.IsVisible}, count={firstWindow.EntryCount}",
                failures);

            var blockingTmpDir = settingsPath + ".tmp";
            Directory.CreateDirectory(blockingTmpDir);
            try
            {
                Check(firstWindow.RequestAcknowledgement(appendKey), "#400 AC1：触发最后一条写入失败检查失败。", failures);
                Settle(firstWindow);
                Check(
                    firstWindow.IsVisible &&
                    firstWindow.EntryCount == 1 &&
                    firstWindow.IsFailureVisible(appendKey),
                    $"#400 AC1：最后一条处置写盘失败时窗口被错误关闭或未保留条目：visible={firstWindow.IsVisible}, count={firstWindow.EntryCount}",
                    failures);
            }
            finally
            {
                if (Directory.Exists(blockingTmpDir))
                {
                    Directory.Delete(blockingTmpDir, recursive: true);
                }
            }

            // 推进退避至 5 秒触发重试并成功移除最后一条 -> 窗口自动关闭。
            clock.UtcNow = clock.UtcNow.AddSeconds(6);
            coordinator.Tick(clock.UtcNow);
            var closedAfterLast = WindowValidationInput.WaitUntil(
                firstWindow.Dispatcher,
                () => !firstWindow.IsVisible && coordinator.ActiveSurface is null,
                2000);
            Settle(hostWindow);
            Check(
                closedAfterLast &&
                !firstWindow.IsLoaded &&
                coordinator.ActiveSurface is null,
                $"#400 AC1：最后一条成功移除后提醒中心未自动关闭：closed={closedAfterLast}, loaded={firstWindow.IsLoaded}",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            if (firstWindow is { IsLoaded: true })
            {
                firstWindow.ForceClose();
                WindowValidationInput.Pump(firstWindow.Dispatcher);
            }
            if (hostWindow.IsLoaded)
            {
                hostWindow.Close();
                WindowValidationInput.Pump(hostWindow.Dispatcher);
            }
            DeleteFileIfExists(settingsPath);
            DeleteFileIfExists(settingsPath + ".backup1");
            DeleteFileIfExists(settingsPath + ".backup2");
            DeleteFileIfExists(logPath);
            var blockingTmp = settingsPath + ".tmp";
            if (Directory.Exists(blockingTmp))
            {
                Directory.Delete(blockingTmp, recursive: true);
            }

            var afterSubscribers = CountPaletteChangedSubscribers();
            Check(
                afterSubscribers == baselineSubscribers,
                $"#400 AC1：双来源协同场景关闭后泄漏 PaletteChanged 订阅（before={baselineSubscribers}, after={afterSubscribers}）",
                failures);
        }
    }

    private static void VerifyLeftAxisAtomicWrapLongTitleAndCrossDayStability(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var center = new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory);
        PrepareOffscreen(center, opacity: 0.01);
        var renderedEvents = 0;
        center.EntryRendered += (_, _) => renderedEvents++;

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var longNoteKey = new ActiveReminderOccurrenceKey("prd400-long-note", BaseUtc);
            var shortCountdownKey = new ActiveReminderOccurrenceKey("prd400-short-cd", BaseUtc.AddSeconds(10));
            center.AddEntry(new ReminderCenterItem(
                longNoteKey,
                new NoteRecord(
                    "prd400-long-note-record",
                    LongNoteTitle,
                    "2026-07-17",
                    false,
                    Array.Empty<string>(),
                    NoReminder.Instance),
                0,
                0));
            center.AddEntry(new ReminderCenterItem(
                shortCountdownKey,
                new CountdownReminderSource(new CountdownRecord(
                    "prd400-short-cd-record",
                    ShortCountdownTitle,
                    BaseUtc.AddDays(7),
                    Array.Empty<string>())),
                1,
                0));

            center.Show();
            center.SetDeliveryReady(longNoteKey);
            center.SetDeliveryReady(shortCountdownKey);
            center.UpdateTime(BaseUtc);
            Settle(center);

            var initialRendered = WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => renderedEvents == 2,
                2000);
            Check(initialRendered && renderedEvents == 2,
                $"#400 AC3：初始渲染送达确认次数异常：rendered={renderedEvents}",
                failures);

            var longRow = FindRow(center, longNoteKey);
            var shortRow = FindRow(center, shortCountdownKey);
            var longBody = VisualDescendants<TextBlock>(longRow).Single(t => t.Text == LongNoteTitle);
            var shortBody = VisualDescendants<TextBlock>(shortRow).Single(t => t.Text == ShortCountdownTitle);
            var disclosure = FindByAutomationId<Button>(longRow, "ReminderEntryTitleDisclosure");
            var scroller = FindScroller(center);

            // 1. 短标题不截断且无展开按钮；长标题两行省略并可原位展开。
            Check(
                double.IsPositiveInfinity(shortBody.MaxHeight) &&
                shortBody.TextTrimming == TextTrimming.None &&
                !VisualDescendants<Button>(shortRow).Any(b => AutomationProperties.GetAutomationId(b) == "ReminderEntryTitleDisclosure") &&
                Math.Abs(longBody.MaxHeight - 56) <= 0.1 &&
                longBody.TextTrimming == TextTrimming.CharacterEllipsis &&
                ReadButtonText(disclosure) == "展开全文",
                "#400 AC3：短/长标题初始截断与展开入口状态不符。",
                failures);

            // 2. 460 DIP 与 400 DIP 下双来源共左轴 & 400 DIP 「（北京时间）」整体换行。
            foreach (var width in new[] { 460d, 400d })
            {
                center.Width = width;
                Settle(center);
                if (Math.Abs(width - 400) < 0.1)
                {
                    CaptureWindowEvidence(center, captureDir, "min-width-400");
                }

                foreach (var (row, isLong, sourceName) in new[]
                         {
                             (longRow, true, "便签"),
                             (shortRow, false, "倒计时")
                         })
                {
                    var sourceLabel = VisualDescendants<TextBlock>(row).Single(t => t.Text == sourceName);
                    var titleText = isLong ? longBody : shortBody;
                    var scheduleFlow = FindByAutomationId<WrapPanel>(row, "ReminderEntryScheduleFlow");
                    var moment = FindByAutomationId<TextBlock>(scheduleFlow, "ReminderEntryScheduledMoment");
                    var zone = FindByAutomationId<TextBlock>(scheduleFlow, "ReminderEntryScheduledTimeZone");
                    var primaryRow = FindByAutomationId<WrapPanel>(row, "ReminderEntryActionsPrimaryRow");
                    var secondaryRow = FindByAutomationId<WrapPanel>(row, "ReminderEntryActionsSecondaryRow");

                    var xs = new List<(string Name, double X)>
                    {
                        ("source", BoundsIn(sourceLabel, center).Left),
                        ("title", BoundsIn(titleText, center).Left),
                        ("scheduleFlow", BoundsIn(scheduleFlow, center).Left),
                        ("moment", BoundsIn(moment, center).Left),
                        ("primaryRow", BoundsIn(primaryRow, center).Left),
                        ("primaryFirst", BoundsIn((FrameworkElement)primaryRow.Children[0], center).Left),
                        ("secondaryRow", BoundsIn(secondaryRow, center).Left),
                        ("secondaryFirst", BoundsIn((FrameworkElement)secondaryRow.Children[0], center).Left)
                    };
                    if (isLong)
                    {
                        xs.Add(("disclosure", BoundsIn(disclosure, center).Left));
                    }

                    var spread = xs.Max(p => p.X) - xs.Min(p => p.X);
                    var axesSummary = string.Join(", ", xs.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Name}={p.X:0.##}")));
                    Check(
                        spread <= 0.5,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"#400 AC2：宽 {width:0} DIP 下{sourceName}卡左轴偏差 {spread:0.###} > 0.5 DIP：{axesSummary}"),
                        failures);

                    var momentOrigin = moment.TranslatePoint(new Point(0, 0), scheduleFlow);
                    var zoneOrigin = zone.TranslatePoint(new Point(0, 0), scheduleFlow);
                    if (Math.Abs(width - 460) < 0.1)
                    {
                        Check(
                            Math.Abs(momentOrigin.Y - zoneOrigin.Y) <= 0.5 &&
                            zoneOrigin.X >= momentOrigin.X + moment.ActualWidth - 0.5,
                            $"#400 AC2：460 DIP 下{sourceName}卡原计划与（北京时间）未同行。",
                            failures);
                    }
                    else
                    {
                        Check(
                            zoneOrigin.Y > momentOrigin.Y + 0.5 &&
                            zone.Text == "（北京时间）" &&
                            zone.TextWrapping == TextWrapping.NoWrap &&
                            Math.Abs(BoundsIn(zone, center).Left - BoundsIn(sourceLabel, center).Left) <= 0.5,
                            $"#400 AC2：400 DIP 下{sourceName}卡（北京时间）未整体换行左对齐。",
                            failures);
                    }
                }
            }

            center.Width = 460;
            Settle(center);

            // 3. 展开长标题 -> 打开自定义稍后草稿 -> 聚焦时间输入框 -> 滚到中段 -> 逐档跨越分/时/天边界验证向下取整与状态全保活。
            ActivateForKeyboard(center);
            var collapsedHeight = longBody.ActualHeight;
            WindowValidationInput.InvokeButton(disclosure);
            Settle(center);
            var expandedHeight = longBody.ActualHeight;
            Check(
                double.IsPositiveInfinity(longBody.MaxHeight) &&
                longBody.TextTrimming == TextTrimming.None &&
                expandedHeight > collapsedHeight + 28 &&
                ReadButtonText(disclosure) == "收起",
                $"#400 AC3：长标题展开失败：collapsed={collapsedHeight:0.##}, expanded={expandedHeight:0.##}, label={ReadButtonText(disclosure)}",
                failures);
            CaptureWindowEvidence(center, captureDir, "long-title-expanded-460");

            var snoozeBtn = FindByAutomationId<Button>(longRow, "ReminderEntrySnoozeButton");
            ValidationExercises.SelectReminderSnoozeMenuItem(
                center,
                snoozeBtn,
                snoozeBtn.ContextMenu!,
                ReminderSnoozeOption.Custom);
            Settle(center);

            var customDate = VisualDescendants<DatePicker>(longRow).Single();
            var customTime = FindByAutomationId<TextBox>(longRow, "ReminderEntryCustomSnoozeTime");
            var draftDate = new DateTime(2026, 7, 20);
            customDate.SelectedDate = draftDate;
            customTime.Text = "19:45";
            Settle(center);

            Check(scroller.ScrollableHeight > 10, "#400 AC3：长标题展开+自定义稍后草稿后未形成可滚视口。", failures);
            var targetScroll = Math.Min(scroller.ScrollableHeight, 48);
            scroller.ScrollToVerticalOffset(targetScroll);
            Settle(center);
            var scrollBefore = scroller.VerticalOffset;

            Keyboard.Focus(customTime);
            Settle(center);
            Check(ReferenceEquals(Keyboard.FocusedElement, customTime), "#400 AC3：无法将焦点落入自定义稍后时间框。", failures);

            var pendingBadge = FindByAutomationId<Border>(longRow, "ReminderEntryPendingBadge");
            var pendingText = VisualDescendants<TextBlock>(pendingBadge).Single();
            var renderedBeforeTicks = renderedEvents;

            var boundaries = new (TimeSpan Elapsed, string Expected)[]
            {
                (TimeSpan.FromSeconds(-15), "刚刚"),
                (TimeSpan.Zero, "刚刚"),
                (TimeSpan.FromSeconds(59), "刚刚"),
                (TimeSpan.FromSeconds(60), "已过 1 分钟"),
                (TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59), "已过 59 分钟"),
                (TimeSpan.FromHours(1), "已过 1 小时"),
                (TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59), "已过 23 小时"),
                (TimeSpan.FromHours(24), "已过 1 天"),
                (TimeSpan.FromHours(47) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59), "已过 1 天"),
                (TimeSpan.FromHours(48), "已过 2 天")
            };

            foreach (var (elapsed, expected) in boundaries)
            {
                center.UpdateTime(BaseUtc + elapsed);
                Settle(center);

                var actualText = pendingText.Text;
                var actualAccessible = AutomationProperties.GetName(pendingBadge);
                Check(
                    actualText == expected &&
                    actualAccessible == expected &&
                    ReferenceEquals(FindRow(center, longNoteKey), longRow) &&
                    ReferenceEquals(FindByAutomationId<Button>(longRow, "ReminderEntryTitleDisclosure"), disclosure) &&
                    double.IsPositiveInfinity(longBody.MaxHeight) &&
                    Math.Abs(longBody.ActualHeight - expandedHeight) <= 0.5 &&
                    ReferenceEquals(Keyboard.FocusedElement, customTime) &&
                    customDate.SelectedDate == draftDate &&
                    customTime.Text == "19:45" &&
                    Math.Abs(scroller.VerticalOffset - scrollBefore) <= 0.5 &&
                    renderedEvents == renderedBeforeTicks,
                    $"#400 AC3：跨档刷新({elapsed})违背口径或破坏上下文：text={actualText}, acc={actualAccessible}, " +
                    $"expected={expected}, focused={Keyboard.FocusedElement}, draft={customDate.SelectedDate:yyyy-MM-dd}/{customTime.Text}, " +
                    $"scroll={scroller.VerticalOffset:0.##} vs {scrollBefore:0.##}, rendered={renderedEvents} vs {renderedBeforeTicks}",
                    failures);
            }

            // 4. 跨档刷新后仍可原位收回长标题并还原两行省略。
            WindowValidationInput.InvokeButton(disclosure);
            Settle(center);
            Check(
                ReferenceEquals(FindByAutomationId<Button>(longRow, "ReminderEntryTitleDisclosure"), disclosure) &&
                Math.Abs(longBody.MaxHeight - 56) <= 0.1 &&
                longBody.TextTrimming == TextTrimming.CharacterEllipsis &&
                Math.Abs(longBody.ActualHeight - collapsedHeight) <= 0.5 &&
                ReadButtonText(disclosure) == "展开全文",
                $"#400 AC3：长标题原位收回失败：height={longBody.ActualHeight:0.##} vs {collapsedHeight:0.##}, label={ReadButtonText(disclosure)}",
                failures);
        }
        finally
        {
            center.ForceClose();
            WindowValidationInput.Pump(center.Dispatcher);
            var afterSubscribers = CountPaletteChangedSubscribers();
            Check(
                afterSubscribers == baselineSubscribers,
                $"#400 AC3：长标题与跨天场景关闭后泄漏 PaletteChanged 订阅（before={baselineSubscribers}, after={afterSubscribers}）",
                failures);
        }
    }

    private static void VerifyCoastHeaderSeamContrastHighContrastFaultsAndLeak(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var center = new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory);
        PrepareOffscreen(center, opacity: 0.01);

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var noteKey = new ActiveReminderOccurrenceKey("prd400-coast-note", BaseUtc.AddMinutes(-1));
            var countdownKey = new ActiveReminderOccurrenceKey("prd400-coast-cd", BaseUtc);
            center.AddEntry(new ReminderCenterItem(
                noteKey,
                new NoteRecord(
                    "prd400-coast-note-record",
                    ShortNoteTitle,
                    "2026-07-17",
                    false,
                    Array.Empty<string>(),
                    NoReminder.Instance),
                0,
                0));
            center.AddEntry(new ReminderCenterItem(
                countdownKey,
                new CountdownReminderSource(new CountdownRecord(
                    "prd400-coast-cd-record",
                    ShortCountdownTitle,
                    BaseUtc.AddDays(4),
                    Array.Empty<string>())),
                1,
                0));

            center.Show();
            center.SetDeliveryReady(noteKey);
            center.SetDeliveryReady(countdownKey);
            center.UpdateTime(BaseUtc);
            Settle(center);

            var surface = (Border)center.Content;
            var coast = center.CoastHeaderImage;
            var heading = VisualDescendants<TextBlock>(center).Single(t => t.Text == "提醒中心");
            var ackAll = FindByAutomationId<Button>(center, "ReminderCenterAcknowledgeAll");
            var minimize = FindByAutomationId<Button>(center, "ReminderCenterMinimizeToTaskbar");

            // 1. 裁切海岸层非交互、不可聚焦、退出 UIA、冻结缓存且来源为 dusk-bay.png。
            var drawing = coast.Source as DrawingImage;
            var bitmaps = drawing is null ? [] : ReadBitmaps(drawing.Drawing).ToArray();
            var dpiScale = Math.Clamp(VisualTreeHelper.GetDpi(center).DpiScaleX, 1, 2);
            var expectedDecodeWidth = Math.Min(1040, (int)Math.Ceiling(ReminderCoast.SceneWidth * dpiScale * (1040.0 / 580.0)));
            var peer = UIElementAutomationPeer.CreatePeerForElement(coast);
            Check(
                coast.IsVisible &&
                !coast.IsHitTestVisible &&
                !coast.Focusable &&
                peer is null &&
                drawing is { IsFrozen: true } &&
                bitmaps.Length == 1 &&
                bitmaps[0].IsFrozen &&
                bitmaps[0].PixelWidth == expectedDecodeWidth &&
                bitmaps[0].UriSource is { IsFile: true } uri &&
                string.Equals(Path.GetFileName(uri.LocalPath), "dusk-bay.png", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(Path.GetDirectoryName(uri.LocalPath)), "floating-plush", StringComparison.OrdinalIgnoreCase),
                $"#400 裁切海岸层身份、非交互、UIA 排除或 DPI 解码预算不符：vis={coast.IsVisible}, hit={coast.IsHitTestVisible}, " +
                $"focus={coast.Focusable}, peer={peer is not null}, count={bitmaps.Length}, px={(bitmaps.Length > 0 ? bitmaps[0].PixelWidth : 0)} vs {expectedDecodeWidth}",
                failures);

            // 按钮命中绝不被海岸层截获。
            foreach (var button in new[] { ackAll, minimize })
            {
                var rect = BoundsIn(button, surface);
                var hit = surface.InputHitTest(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2)) as DependencyObject;
                Check(
                    hit is not null && (ReferenceEquals(hit, button) || button.IsAncestorOf(hit)) && !ReferenceEquals(hit, coast),
                    $"#400 顶栏按钮 {AutomationProperties.GetAutomationId(button)} 命中测试异常：hit={hit}",
                    failures);
            }

            // 2. 接缝检查（y = coast.Bottom 过渡到 #EEEAF9 干净右安全区列无硬线）+ 负例（注入 1px 深线必检出）。
            var shot = CaptureWindow(center, captureDir, "coast-header-460");
            var pixels = CopyPixels(shot);
            var widthPx = shot.PixelWidth;
            var coastBounds = BoundsIn(coast, surface);
            var seamY = (int)Math.Round(coastBounds.Bottom);
            var cleanColumns = new (int Left, int Right)[]
            {
                (3, 12),
                (Math.Max(13, widthPx - 12), Math.Max(14, widthPx - 3))
            };
            var seam = MeasureSeam(pixels, widthPx, seamY, cleanColumns);
            Check(
                !seam.Hard,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#400 裁切海岸页头下缘存在硬接缝：y={seamY}, delta={seam.Delta:0.##}, median={seam.Median:0.##}"),
                failures);

            // 负例：在接缝上一行注入 1px 深紫硬线，检测器必须判硬接缝。
            var injected = (byte[])pixels.Clone();
            var rightCol = cleanColumns[^1];
            for (var x = rightCol.Left; x < rightCol.Right; x++)
            {
                var offset = ((seamY - 1) * widthPx + x) * 4;
                injected[offset] = 0x56;
                injected[offset + 1] = 0x34;
                injected[offset + 2] = 0x31;
                injected[offset + 3] = 0xFF;
            }
            var injectedSeam = MeasureSeam(injected, widthPx, seamY, cleanColumns);
            Check(
                injectedSeam.Hard,
                $"#400 负例失败：向海岸页头接缝注入 1px 深线后未检出硬接缝（delta={injectedSeam.Delta:0.##}, median={injectedSeam.Median:0.##}）",
                failures);

            // 3. 真实像素级对比度验收（隐藏文字层读取实际合成底色）+ 负例。
            var headingColor = ((SolidColorBrush)heading.Foreground).Color;
            var headingContrast = MeasureWorstRenderedContrast(center, surface, heading, headingColor);
            var ackAllLabel = VisualDescendants<TextBlock>(ackAll).Single();
            var ackAllContrast = MeasureWorstRenderedContrast(center, surface, ackAllLabel, ((SolidColorBrush)ackAll.Foreground).Color);
            var minLabel = VisualDescendants<TextBlock>(minimize).Single();
            var minContrast = MeasureWorstRenderedContrast(center, surface, minLabel, ((SolidColorBrush)minimize.Foreground).Color);
            var noteRow = FindRow(center, noteKey);
            var noteTitle = VisualDescendants<TextBlock>(noteRow).Single(t => t.Text == ShortNoteTitle);
            var noteTitleContrast = MeasureWorstRenderedContrast(center, surface, noteTitle, ((SolidColorBrush)noteTitle.Foreground).Color);
            var noteAck = VisualDescendants<Button>(noteRow).Single(b => AutomationProperties.GetName(b).StartsWith("知道了：", StringComparison.Ordinal));
            var noteAckLabel = VisualDescendants<TextBlock>(noteAck).Single();
            var noteAckContrast = MeasureWorstRenderedContrast(center, surface, noteAckLabel, ((SolidColorBrush)noteAck.Foreground).Color);

            var negativeLowContrast = ContrastRatio(Color.FromRgb(0xEE, 0xEA, 0xF9), Color.FromRgb(0xFF, 0xFE, 0xFD));
            Check(
                headingContrast >= 4.5 &&
                ackAllContrast >= 4.5 &&
                minContrast >= 4.5 &&
                noteTitleContrast >= 4.5 &&
                noteAckContrast >= 5.1 &&
                negativeLowContrast < 4.5,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#400 像素对比度不达标：heading={headingContrast:0.##}, ackAll={ackAllContrast:0.##}, min={minContrast:0.##}, " +
                    $"title={noteTitleContrast:0.##}, ackPrimary={noteAckContrast:0.##}, neg={negativeLowContrast:0.##}"),
                failures);

            // 4. 系统高对比度切换：海岸层自动隐藏并恢复缓存冻结图像与暮色色板。
            var hcPalette = new ApplicationTheme.SystemContrastPalette(
                Window: Color.FromRgb(0x0B, 0x10, 0x18),
                WindowText: Colors.White,
                Control: Color.FromRgb(0x1C, 0x25, 0x33),
                ControlText: Colors.White,
                Highlight: Color.FromRgb(0xFF, 0xD6, 0x0A),
                HighlightText: Colors.Black,
                GrayText: Color.FromRgb(0x8A, 0x96, 0xA6));
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(hcPalette);
                Settle(center);
                CaptureWindowEvidence(center, captureDir, "coast-header-high-contrast");
                Check(
                    coast.Visibility == Visibility.Collapsed &&
                    surface.Background is SolidColorBrush { Color: var hcBg } && hcBg == hcPalette.Window,
                    $"#400 高对比度下裁切海岸未自动隐藏或窗底未映射 Window：vis={coast.Visibility}, bg={surface.Background}",
                    failures);
            }

            theme.Apply();
            Settle(center);
            Check(
                coast.Visibility == Visibility.Visible &&
                ReferenceEquals(coast.Source, drawing) &&
                surface.Background is SolidColorBrush { Color: var restoredBg } &&
                restoredBg == Color.FromRgb(0xEE, 0xEA, 0xF9),
                $"#400 退出高对比度后未恢复缓存海岸层或暮雾紫窗底：vis={coast.Visibility}, sameSource={ReferenceEquals(coast.Source, drawing)}, bg={surface.Background}",
                failures);

            // 5. 资产缺失、损坏与独占锁定降级：不抛异常、安全退回纯雾底、控件可用、写 ReminderCoastUnavailable 警告日志且零订阅泄漏。
            foreach (var fault in new[] { "missing", "corrupt", "locked" })
            {
                var isolatedDir = Directory.CreateDirectory(Path.Combine(captureDir, $"fault-{fault}"));
                var plushDir = isolatedDir.CreateSubdirectory("assets").CreateSubdirectory("floating-plush");
                var bayPath = Path.Combine(plushDir.FullName, "dusk-bay.png");
                if (fault != "missing")
                {
                    File.WriteAllBytes(bayPath, [0x01, 0x02, 0x03, 0x04]);
                }

                var faultLog = Path.Combine(isolatedDir.FullName, "diagnostic.jsonl");
                var faultSubsBefore = CountPaletteChangedSubscribers();
                using var fileLock = fault == "locked"
                    ? File.Open(bayPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                    : null;
                var faultWindow = new ReminderCenterWindow(
                    logger: new DiagnosticLogger(faultLog),
                    assetRoot: isolatedDir.FullName);
                PrepareOffscreen(faultWindow, opacity: 0.01);
                try
                {
                    var key = new ActiveReminderOccurrenceKey($"fault-{fault}-rule", BaseUtc);
                    faultWindow.AddEntry(new ReminderCenterItem(
                        key,
                        new NoteRecord($"fault-{fault}-note", ShortNoteTitle, "2026-07-17", false, Array.Empty<string>(), NoReminder.Instance),
                        0,
                        0));
                    faultWindow.Show();
                    faultWindow.SetDeliveryReady(key);
                    Settle(faultWindow);

                    var faultSurface = (Border)faultWindow.Content;
                    var faultAckAll = FindByAutomationId<Button>(faultWindow, "ReminderCenterAcknowledgeAll");
                    var logText = File.Exists(faultLog) ? File.ReadAllText(faultLog) : string.Empty;
                    Check(
                        faultWindow.CoastHeaderImage.Visibility == Visibility.Collapsed &&
                        faultWindow.CoastHeaderImage.Source is null &&
                        faultSurface.Background is SolidColorBrush { Color: var bgColor } &&
                        bgColor == Color.FromRgb(0xEE, 0xEA, 0xF9) &&
                        faultAckAll.IsVisible && faultAckAll.IsEnabled &&
                        logText.Contains("ReminderCoastUnavailable", StringComparison.Ordinal),
                        $"#400 资产故障({fault})未安全降级或缺少诊断日志：vis={faultWindow.CoastHeaderImage.Visibility}, " +
                        $"src={faultWindow.CoastHeaderImage.Source is not null}, bg={faultSurface.Background}, logHasEvent={logText.Contains("ReminderCoastUnavailable", StringComparison.Ordinal)}",
                        failures);
                }
                finally
                {
                    faultWindow.ForceClose();
                    WindowValidationInput.Pump(faultWindow.Dispatcher);
                    var faultSubsAfter = CountPaletteChangedSubscribers();
                    Check(
                        faultSubsAfter == faultSubsBefore,
                        $"#400 资产故障({fault})关闭后泄漏 PaletteChanged 订阅（before={faultSubsBefore}, after={faultSubsAfter}）",
                        failures);
                }
            }
        }
        finally
        {
            center.ForceClose();
            WindowValidationInput.Pump(center.Dispatcher);
            theme.Apply();
            var afterSubscribers = CountPaletteChangedSubscribers();
            Check(
                afterSubscribers == baselineSubscribers,
                $"#400 裁切海岸场景关闭后泄漏 PaletteChanged 订阅（before={baselineSubscribers}, after={afterSubscribers}）",
                failures);
        }
    }

    private static double MeasureWorstRenderedContrast(
        Window window,
        FrameworkElement root,
        FrameworkElement textElement,
        Color foreground)
    {
        var bounds = BoundsIn(textElement, root);
        var originalOpacity = textElement.Opacity;
        try
        {
            textElement.Opacity = 0;
            Settle(window);
            var frame = RenderAt96Dpi(root);
            var left = Math.Clamp((int)Math.Ceiling(bounds.Left) + 1, 0, Math.Max(0, frame.PixelWidth - 1));
            var top = Math.Clamp((int)Math.Ceiling(bounds.Top) + 1, 0, Math.Max(0, frame.PixelHeight - 1));
            var right = Math.Clamp((int)Math.Floor(bounds.Right) - 1, left + 1, frame.PixelWidth);
            var bottom = Math.Clamp((int)Math.Floor(bounds.Bottom) - 1, top + 1, frame.PixelHeight);
            var area = new Int32Rect(left, top, right - left, bottom - top);
            var buffer = new byte[area.Width * area.Height * 4];
            frame.CopyPixels(area, buffer, area.Width * 4, 0);
            var worst = double.PositiveInfinity;
            for (var i = 0; i < buffer.Length; i += 4)
            {
                var bg = Color.FromRgb(buffer[i + 2], buffer[i + 1], buffer[i]);
                var ratio = ContrastRatio(foreground, bg);
                if (ratio < worst)
                {
                    worst = ratio;
                }
            }
            return double.IsPositiveInfinity(worst) ? 0 : worst;
        }
        finally
        {
            textElement.Opacity = originalOpacity;
            Settle(window);
        }
    }

    private static (double Delta, double Median, bool Hard) MeasureSeam(
        byte[] pixels,
        int width,
        int y,
        (int Left, int Right)[] ranges)
    {
        var columns = ranges.SelectMany(r => Enumerable.Range(r.Left, Math.Max(0, r.Right - r.Left))).ToArray();
        double RowMean(int row) => columns.Average(x =>
        {
            var i = (row * width + x) * 4;
            return 0.299 * pixels[i + 2] + 0.587 * pixels[i + 1] + 0.114 * pixels[i];
        });
        var delta = Math.Abs(RowMean(y) - RowMean(y - 1));
        var neighborDiffs = Enumerable.Range(y - 8, 7)
            .Concat(Enumerable.Range(y, 7))
            .Select(r => Math.Abs(RowMean(r + 1) - RowMean(r)))
            .OrderBy(v => v)
            .ToArray();
        var median = (neighborDiffs[6] + neighborDiffs[7]) / 2.0;
        return (delta, median, delta > 8 && delta > median * 3);
    }

    private static IEnumerable<BitmapImage> ReadBitmaps(Drawing drawing)
    {
        if (drawing is DrawingGroup group)
        {
            return group.Children.SelectMany(ReadBitmaps);
        }
        if (drawing is GeometryDrawing { Brush: ImageBrush { ImageSource: BitmapImage brushBitmap } })
        {
            return [brushBitmap];
        }
        if (drawing is ImageDrawing { ImageSource: BitmapImage imageBitmap })
        {
            return [imageBitmap];
        }
        return [];
    }

    private static double ContrastRatio(Color a, Color b)
    {
        static double Channel(byte v)
        {
            var c = v / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        static double Luma(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        var la = Luma(a);
        var lb = Luma(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static RenderTargetBitmap RenderAt96Dpi(FrameworkElement root)
    {
        var width = Math.Max(1, (int)Math.Round(root.ActualWidth));
        var height = Math.Max(1, (int)Math.Round(root.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        return bitmap;
    }

    private static void CaptureWindowEvidence(Window window, string directory, string name)
    {
        if (MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            _ = CaptureWindow(window, directory, name);
        }
    }

    private static RenderTargetBitmap CaptureWindow(Window window, string directory, string name)
    {
        var root = (FrameworkElement)window.Content;
        var bitmap = RenderAt96Dpi(root);
        if (MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new FileStream(
                Path.Combine(directory, $"{name}.png"),
                FileMode.Create,
                FileAccess.Write,
                FileShare.None);
            encoder.Save(stream);
        }
        return bitmap;
    }

    private static byte[] CopyPixels(RenderTargetBitmap bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static string CreateCaptureDirectory()
    {
        var root = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            root = Directory.GetCurrentDirectory();
        }
        var directory = Path.Combine(
            Path.GetFullPath(root),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-reminder-coast");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static ScrollViewer FindScroller(DependencyObject root) =>
        VisualDescendants<ScrollViewer>(root)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");

    private static Border FindRow(DependencyObject root, ActiveReminderOccurrenceKey key) =>
        VisualDescendants<Border>(root)
            .Single(candidate => candidate.Tag is ActiveReminderOccurrenceKey k && k == key);

    private static T FindByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject =>
        VisualDescendants<T>(root)
            .Single(candidate => string.Equals(AutomationProperties.GetAutomationId(candidate), id, StringComparison.Ordinal));

    private static string ReadButtonText(Button button) =>
        button.Content as string ??
        VisualDescendants<TextBlock>(button).Select(static t => t.Text).FirstOrDefault() ??
        string.Empty;

    private static Rect BoundsIn(FrameworkElement element, UIElement ancestor) =>
        new(element.TranslatePoint(new Point(0, 0), ancestor), new Size(element.ActualWidth, element.ActualHeight));

    private static int CountPaletteChangedSubscribers()
    {
        var field = typeof(ApplicationTheme).GetField(
            nameof(ApplicationTheme.PaletteChanged),
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("找不到 ApplicationTheme.PaletteChanged 事件字段。");
        return field.GetValue(null) is Delegate multicast
            ? multicast.GetInvocationList().Length
            : 0;
    }

    private static void RequireApply(
        DesktopWorkspace workspace,
        DesktopWorkspaceChange change,
        string label,
        ICollection<string> failures)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            failures.Add($"#400 夹具 {label} 失败：{result.Error}");
        }
    }

    private static void PrepareOffscreen(Window window, double opacity = 0)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = opacity;
        window.Topmost = false;
    }

    private static void ActivateForKeyboard(Window window)
    {
        window.Activate();
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero)
        {
            SetActiveWindow(handle);
        }
        Settle(window);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetActiveWindow(IntPtr windowHandle);

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void Check(bool condition, string failure, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(failure);
        }
    }
}
