using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #370/#375：提醒中心奶油暖瓷层级、顶栏计数胶囊与幽灵收起、同心圆角、次级延伸幽灵动作、
// 首屏双卡容量，以及外置窄轨纵向滚动槽与无溢出/多条溢出全状态垂直右轴锁定的端到端验收场景。
internal static partial class ReminderCenterCreamPolishAndRightAxisScenario
{
    internal const string FactName = "ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock";
    internal const string FactMeaning =
        "提醒中心采用暖奶油窗底与清透暖瓷卡片色温层级、顶栏计数胶囊与幽灵收起、12/8 DIP 同心圆角、紧凑主次与第二行幽灵延伸动作及 460x520 首屏双卡容量；" +
        "外置窄轨纵向滚动槽按可见性动态同步 12/2 DIP 右边距，使单条无溢出与十条以上溢出在 460/400 DIP 宽度下卡片右外缘均与收起按钮右外缘对齐在 0.5 DIP 内，" +
        "静止浅陶土滑块保 8 DIP 间隙、悬停命中轨或拖动展开点亮强调色并适配系统对比度与边缘渐隐（#370/#375）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, theme => Run(theme, FactMeaning), weightMs: 22000)
    ];

    private static readonly DateTimeOffset BaseUtc = new(2038, 7, 10, 9, 0, 0, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        try
        {
            VerifyHierarchyHeaderRadiiGhostActionsAndCapacity(theme, failures);
            VerifyOutsetScrollRailRightAxisLockMotionContextHintAndHighContrast(theme, failures);
            ReminderCenterCoastAndLongTitleScenario.Run(theme, failures);
            ReminderCenterSnoozePresetsAndCustomScenario.Run(theme, failures);
            ReminderDeliveryAndBatchRetryScenario.Run(theme, failures);
            ReminderSourceAndCompleteScenario.Run(theme, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"提醒中心端到端验收异常：{exception.Message}");
        }
        finally
        {
            theme.Apply();
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；{string.Join(" | ", failures)}");
    }

    private static void VerifyHierarchyHeaderRadiiGhostActionsAndCapacity(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var baselinePaletteSubscribers = CountPaletteChangedSubscribers();
        var center = new ReminderCenterWindow();
        PrepareOffscreen(center);
        try
        {
            var noteKey = new ActiveReminderOccurrenceKey("e2e-note-01", BaseUtc.AddHours(-36));
            var secondNoteKey = new ActiveReminderOccurrenceKey("e2e-note-02", BaseUtc.AddMinutes(-25));
            var thirdNoteKey = new ActiveReminderOccurrenceKey("e2e-note-03", BaseUtc.AddSeconds(-30));
            center.AddEntry(new ReminderCenterItem(
                noteKey,
                new NoteRecord(
                    "e2e-note-record-01",
                    "核对本周发版清单第 1 项",
                    "2038-07-09",
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                0,
                0));
            center.AddEntry(new ReminderCenterItem(
                secondNoteKey,
                new NoteRecord(
                    "e2e-note-record-02",
                    "核对本周发版清单第 2 项",
                    "2038-07-10",
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                1,
                0));
            center.AddEntry(new ReminderCenterItem(
                thirdNoteKey,
                new NoteRecord(
                    "e2e-note-record-03",
                    "核对本周发版清单第 3 项",
                    "2038-07-10",
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                2,
                0));

            center.Show();
            center.SetDeliveryReady(noteKey);
            center.SetDeliveryReady(secondNoteKey);
            center.SetDeliveryReady(thirdNoteKey);
            center.UpdateTime(BaseUtc);
            Settle(center);

            var surface = (Border)center.Content;
            var pageBrush = RequiredSolidBrush(center, "ReminderPageBrush");
            var cardBrush = RequiredSolidBrush(center, "ReminderCardBrush");
            var whisperBrush = RequiredSolidBrush(center, "WhisperBorderBrush");
            var cardAltBrush = RequiredSolidBrush(center, "CardAltBrush");
            var capsuleBrush = RequiredSolidBrush(center, "SecondaryCapsuleBrush");
            var capsuleBorderBrush = RequiredSolidBrush(center, "SecondaryCapsuleBorderBrush");
            var peachLineBrush = RequiredSolidBrush(center, "PeachLineBrush");
            var inkBrush = RequiredSolidBrush(center, "InkBrush");
            var bodyBrush = RequiredSolidBrush(center, "BodyBrush");
            var mutedBrush = RequiredSolidBrush(center, "MutedBrush");
            var dangerBrush = RequiredSolidBrush(center, "DangerBrush");
            var inlineEditBrush = RequiredSolidBrush(center, "InlineActionEditBrush");
            var overlayHoverBrush = RequiredSolidBrush(center, "OverlayHoverBrush");
            var capsuleHoverBrush = RequiredSolidBrush(center, "SecondaryCapsuleHoverBrush");
            var capsuleHoverBorderBrush = RequiredSolidBrush(center, "SecondaryCapsuleHoverBorderBrush");
            var activeBrush = RequiredSolidBrush(center, "ActiveBrush");

            Check(
                pageBrush.Color == Color.FromArgb(0xFF, 0xEE, 0xEA, 0xF9) &&
                cardBrush.Color == Color.FromArgb(0xFF, 0xFF, 0xFE, 0xFD) &&
                ReferenceEquals(surface.Background, pageBrush),
                $"暮雾紫窗底或珠光白卡片色值不符：page={pageBrush.Color}，card={cardBrush.Color}",
                failures);

            // 对比度门槛 >= 4.5:1
            foreach (var fg in new[] { inkBrush, bodyBrush, mutedBrush, dangerBrush, inlineEditBrush })
            {
                Check(
                    ApplicationTheme.MeetsContrast(pageBrush, fg, 4.5) &&
                    ApplicationTheme.MeetsContrast(cardBrush, fg, 4.5),
                    $"窗底或卡片表面对 {fg.Color} 的对比度低于 4.5:1",
                    failures);
            }
            Check(
                ApplicationTheme.MeetsContrast(capsuleBrush, inkBrush, 4.5) &&
                ApplicationTheme.MeetsContrast(capsuleHoverBrush, inkBrush, 4.5) &&
                ApplicationTheme.MeetsContrast(overlayHoverBrush, inlineEditBrush, 4.5) &&
                ApplicationTheme.MeetsContrast(cardAltBrush, inkBrush, 4.5),
                "计数胶囊、收起悬停、第二行幽灵动作悬停或稍后提醒轻瓷底对比度未达 4.5:1",
                failures);

            // 首屏双卡容量（460 x 520 DIP 下装入 3 条标准单行便签提醒）
            VerifyThreeEntryTwoCardFirstScreenCapacity(center, failures);
            var scroller = VisualDescendants<ScrollViewer>(center)
                .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
            var cards = center.OrderedKeys
                .Select(key => VisualDescendants<Border>(scroller).Single(b => b.Tag is ActiveReminderOccurrenceKey k && k == key))
                .ToArray();

            // 跨天相对时间四档进位展示：36 小时 -> 已过 1 天，25 分钟 -> 已过 25 分钟，30 秒 -> 刚刚
            var firstBadge = FindByAutomationId<Border>(cards[0], "ReminderEntryPendingBadge");
            var secondBadge = FindByAutomationId<Border>(cards[1], "ReminderEntryPendingBadge");
            var thirdBadge = FindByAutomationId<Border>(cards[2], "ReminderEntryPendingBadge");
            Check(
                AutomationProperties.GetName(firstBadge) == "已过 1 天" &&
                AutomationProperties.GetName(secondBadge) == "已过 25 分钟" &&
                AutomationProperties.GetName(thirdBadge) == "刚刚",
                $"相对时间四档进位展示异常：{AutomationProperties.GetName(firstBadge)} / {AutomationProperties.GetName(secondBadge)} / {AutomationProperties.GetName(thirdBadge)}",
                failures);

            // 顶栏计数胶囊、34 DIP 全部知道了与 34 DIP 珍珠白收起胶囊
            var countBadge = FindByAutomationId<Border>(center, "ReminderCenterCountBadge");
            var countLabel = (TextBlock)countBadge.Child;
            var ackAll = FindByAutomationId<Button>(center, "ReminderCenterAcknowledgeAll");
            var minimize = FindByAutomationId<Button>(center, "ReminderCenterMinimizeToTaskbar");
            minimize.ApplyTemplate();
            var minimizeSurface = minimize.Template?.FindName("Surface", minimize) as Border;
            Check(
                ReferenceEquals(countBadge.Background, capsuleBrush) &&
                ReferenceEquals(countBadge.BorderBrush, peachLineBrush) &&
                countBadge.BorderThickness == new Thickness(1) &&
                countBadge.CornerRadius == new CornerRadius(9) &&
                countLabel.FontWeight == FontWeights.SemiBold &&
                ReferenceEquals(countLabel.Foreground, inkBrush) &&
                Typography.GetNumeralAlignment(countLabel) == FontNumeralAlignment.Tabular &&
                Math.Abs(ackAll.MinHeight - 34) <= 0.01 &&
                Math.Abs(minimize.MinHeight - 34) <= 0.01 &&
                minimize.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue &&
                minimize.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue &&
                minimize.Cursor == Cursors.Hand &&
                minimize.FocusVisualStyle is null &&
                ReferenceEquals(minimize.Background, capsuleBrush) &&
                ReferenceEquals(minimize.BorderBrush, capsuleBorderBrush) &&
                minimizeSurface is not null &&
                ReferenceEquals(minimizeSurface.Background, capsuleBrush) &&
                ReferenceEquals(minimizeSurface.BorderBrush, capsuleBorderBrush) &&
                ReferenceEquals(minimize.Foreground, inkBrush),
                "顶栏计数胶囊或收起胶囊按钮常态样式不符（含本地 Cursor/FocusVisualStyle 冗余检查）",
                failures);

            // 同心圆角（12 DIP 卡片 > 8 DIP 40x40 来源图标）、去重计划时间与两行按钮（34 DIP 主次 + 30 DIP 幽灵）
            var sourceIcon = FindByAutomationId<Border>(cards[0], "ReminderEntrySourceIcon");
            var divider = VisualDescendants<Border>(cards[0]).Single(b =>
                b.TemplatedParent is null && b.Child is null && Math.Abs(b.Height - 1) < 0.01);
            var scheduleFlow = FindByAutomationId<WrapPanel>(cards[0], "ReminderEntryScheduleFlow");
            var snoozeBtn = FindByAutomationId<Button>(cards[0], "ReminderEntrySnoozeButton");
            snoozeBtn.ApplyTemplate();
            var snoozeSurface = snoozeBtn.Template?.FindName("Surface", snoozeBtn) as Border;
            var completeBtn = VisualDescendants<Button>(cards[0])
                .Single(b => AutomationProperties.GetName(b).StartsWith("完成便签：", StringComparison.Ordinal));
            var openSourceBtn = VisualDescendants<Button>(cards[0])
                .Single(b => AutomationProperties.GetName(b).StartsWith("打开便签来源：", StringComparison.Ordinal));
            completeBtn.ApplyTemplate();
            var completeSurface = completeBtn.Template?.FindName("Surface", completeBtn) as Border;
            var completeInteraction = completeBtn.Template?.FindName("InteractionSurface", completeBtn) as FrameworkElement;
            var completeFocusRing = completeBtn.Template?.FindName("FocusRing", completeBtn) as Border;

            Check(
                ReferenceEquals(cards[0].Background, cardBrush) &&
                ReferenceEquals(cards[0].BorderBrush, whisperBrush) &&
                cards[0].CornerRadius == new CornerRadius(12) &&
                sourceIcon.CornerRadius == new CornerRadius(8) &&
                Math.Abs(sourceIcon.ActualWidth - 40) <= 0.1 &&
                Math.Abs(sourceIcon.ActualHeight - 40) <= 0.1 &&
                cards[0].CornerRadius.TopLeft > sourceIcon.CornerRadius.TopLeft &&
                ReferenceEquals(divider.Background, whisperBrush) &&
                !VisualDescendants<System.Windows.Shapes.Path>(scheduleFlow).Any() &&
                snoozeSurface is not null &&
                ReferenceEquals(snoozeSurface.Background, cardAltBrush) &&
                ReferenceEquals(snoozeSurface.BorderBrush, capsuleBorderBrush) &&
                Math.Abs(completeBtn.MinHeight - 30) <= 0.01 &&
                Math.Abs(openSourceBtn.MinHeight - 30) <= 0.01 &&
                completeBtn.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue &&
                completeBtn.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue &&
                openSourceBtn.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue &&
                openSourceBtn.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue &&
                completeBtn.Cursor == Cursors.Hand &&
                completeBtn.FocusVisualStyle is null &&
                openSourceBtn.Cursor == Cursors.Hand &&
                openSourceBtn.FocusVisualStyle is null &&
                completeSurface is { Background: SolidColorBrush { Color.A: 0 }, BorderBrush: SolidColorBrush { Color.A: 0 } } &&
                ReferenceEquals(completeBtn.Foreground, inlineEditBrush),
                "同心圆角、柔边分隔线、计划时间去重、稍后提醒浅暖瓷底或第二行幽灵按钮规格不符（含本地 Cursor/FocusVisualStyle 冗余检查）",
                failures);

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                try
                {
                    MotionBehavior.SetInputForValidation(completeInteraction!, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(center.Dispatcher);
                    center.UpdateLayout();
                    Check(
                        ReferenceEquals(completeSurface!.Background, overlayHoverBrush) &&
                        ReferenceEquals(completeSurface.BorderBrush, capsuleHoverBorderBrush),
                        "第二行幽灵按钮悬停未浮现 OverlayHoverBrush 与 SecondaryCapsuleHoverBorderBrush",
                        failures);
                }
                finally
                {
                    MotionBehavior.ClearInputForValidation(completeInteraction!);
                    WindowValidationInput.Pump(center.Dispatcher);
                }
            }

            var originalOffsetBeforeFocus = scroller.VerticalOffset;
            try
            {
                center.Activate();
                Keyboard.Focus(completeBtn);
                FocusVisualState.SetIsKeyboardFocusVisible(completeBtn, true);
                WindowValidationInput.Pump(center.Dispatcher);
                center.UpdateLayout();
                Check(
                    KeyboardFocusPolicy.KeyboardFocusDrawnOnce(completeBtn) &&
                    completeFocusRing is not null &&
                    ReferenceEquals(completeFocusRing.BorderBrush, activeBrush) &&
                    completeFocusRing.BorderThickness == new Thickness(2),
                    "第二行幽灵按钮键盘聚焦未显示单层 2 DIP ActiveBrush 焦点环",
                    failures);
            }
            finally
            {
                FocusVisualState.SetIsKeyboardFocusVisible(completeBtn, false);
                Keyboard.ClearFocus();
                scroller.ScrollToVerticalOffset(originalOffsetBeforeFocus);
                theme.Apply();
                Settle(center);
            }
        }
        finally
        {
            CloseAndVerifyUnloaded(center, baselinePaletteSubscribers, "HierarchyAndCapacity", failures);
        }
    }

    private static void VerifyOutsetScrollRailRightAxisLockMotionContextHintAndHighContrast(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var baselinePaletteSubscribers = CountPaletteChangedSubscribers();
        var center = new ReminderCenterWindow();
        PrepareOffscreen(center);
        try
        {
            var singleKey = new ActiveReminderOccurrenceKey("axis-lock-rule-00", BaseUtc.AddDays(-9));
            center.AddEntry(new ReminderCenterItem(
                singleKey,
                new NoteRecord(
                    "axis-lock-note-00",
                    "单条无溢出右轴锁定验证条目",
                    "2038-07-01",
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                0,
                0));
            center.Show();
            center.SetDeliveryReady(singleKey);
            center.UpdateTime(BaseUtc);
            Settle(center);

            var surface = (Border)center.Content;
            var header = FindByAutomationId<Border>(center, "ReminderCenterDragHeader");
            var minimize = FindByAutomationId<Button>(center, "ReminderCenterMinimizeToTaskbar");
            var scroller = VisualDescendants<ScrollViewer>(center)
                .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
            var itemsHost = (StackPanel)scroller.Content;
            scroller.ApplyTemplate();
            var presenter = scroller.Template?.FindName("PART_ScrollContentPresenter", scroller) as ScrollContentPresenter;

            VerifyOutsetScrollRailRootMargins(center, failures);

            var singleBadge = FindByAutomationId<Border>(center, "ReminderEntryPendingBadge");
            Check(
                AutomationProperties.GetName(singleBadge) == "已过 9 天",
                $"满 216 小时（9 天）相对时间应显示已过 9 天，实际 {AutomationProperties.GetName(singleBadge)}",
                failures);

            // A. 单条无溢出状态（460 DIP 与 400 DIP）
            VerifySingleEntryNonOverflowRightAxis(
                center,
                checkPresenterMaskNull: true,
                failures,
                out var nonOverflowWidthAt460,
                out var nonOverflowWidthAt400);

            // B. 12 条（>= 10 条）纵向溢出状态（460 DIP 与 400 DIP，含顶/中/底滚动偏移）
            var extraKeys = new List<ActiveReminderOccurrenceKey>();
            for (var index = 1; index < 12; index++)
            {
                var key = new ActiveReminderOccurrenceKey($"axis-lock-rule-{index:00}", BaseUtc.AddMinutes(-index));
                extraKeys.Add(key);
                center.AddEntry(new ReminderCenterItem(
                    key,
                    index % 2 == 1
                        ? new CountdownReminderSource(new CountdownRecord(
                            $"axis-lock-countdown-{index:00}",
                            $"提醒中心多条积压右轴锁定倒计时 {index + 1:00}",
                            BaseUtc.AddDays(index),
                            Array.Empty<string>()))
                        : new NoteReminderSource(new NoteRecord(
                            $"axis-lock-note-{index:00}",
                            $"提醒中心多条积压右轴锁定便签 {index + 1:00}",
                            "2038-07-10",
                            false,
                            Array.Empty<string>(),
                            Array.Empty<ReminderRule>())),
                    index,
                    0));
                center.SetDeliveryReady(key);
            }
            center.UpdateTime(BaseUtc);

            VerifyOverflowOutsetRailAndRightAxis(
                center,
                nonOverflowWidthAt460,
                nonOverflowWidthAt400,
                failures);

            // C. 460 DIP 下核验滑块 8 DIP / 2 DIP 清晰间隙、浅陶土静止色、悬停命中轨与拖动展开动画 + ActiveBrush 点亮、边缘渐隐与系统对比度往返
            center.Width = 460;
            scroller.ScrollToTop();
            Settle(center);
            scroller.ApplyTemplate();
            var verticalBar = (ScrollBar)scroller.Template!.FindName("PART_VerticalScrollBar", scroller);
            verticalBar.ApplyTemplate();
            var verticalTrack = (Track)verticalBar.Template!.FindName("PART_Track", verticalBar);
            var verticalThumb = verticalTrack.Thumb!;
            verticalThumb.ApplyTemplate();
            var verticalThumbSurface = (Border)verticalThumb.Template!.FindName("ThumbSurface", verticalThumb);
            var firstVisibleCard = VisualDescendants<Border>(scroller).First(b => b.Tag is ActiveReminderOccurrenceKey);
            var cardRightEdge = BoundsIn(firstVisibleCard, surface).Right;
            var expectedRestingBrush = RequiredSolidBrush(center, "SecondaryCapsuleHoverBorderBrush");
            var expectedActiveBrush = RequiredSolidBrush(center, "ActiveBrush");

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                Settle(center);
                var restingBounds = verticalThumbSurface.TransformToAncestor(surface)
                    .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                var restingGap = restingBounds.Left - cardRightEdge;
                Check(
                    Math.Abs(restingBounds.Width - 4.0) <= 0.2 &&
                    Math.Abs(restingGap - 8.0) <= 0.5 &&
                    verticalThumbSurface.Background is SolidColorBrush { Color: var restColor } &&
                    restColor == expectedRestingBrush.Color,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"静止态滑块宽度/间隙/浅陶土色不符：w={restingBounds.Width:0.##}，gap={restingGap:0.##}，bg={verticalThumbSurface.Background}"),
                    failures);

                var samples = new List<double>();
                var neverOverlappedCard = true;
                verticalBar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                {
                    RoutedEvent = Mouse.MouseEnterEvent,
                    Source = verticalBar
                });
                var expanded = WindowValidationInput.PumpRenderedFrames(
                    center.Dispatcher,
                    2000,
                    () =>
                    {
                        var bounds = verticalThumbSurface.TransformToAncestor(surface)
                            .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                        samples.Add(bounds.Width);
                        if (bounds.Left < cardRightEdge + 1.5)
                        {
                            neverOverlappedCard = false;
                        }
                        return Math.Abs(bounds.Width - 10.0) <= 0.2;
                    });
                var hoverBounds = verticalThumbSurface.TransformToAncestor(surface)
                    .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                var hoverGap = hoverBounds.Left - cardRightEdge;
                var hadIntermediate = samples.Any(w => w > 4.2 && w < 9.8);
                Check(
                    expanded.Completed &&
                    hadIntermediate &&
                    neverOverlappedCard &&
                    Math.Abs(hoverGap - 2.0) <= 0.5 &&
                    verticalThumbSurface.Background is SolidColorBrush { Color: var hoverColor } &&
                    hoverColor == expectedActiveBrush.Color,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"悬停命中轨展开动效或颜色/间隙异常：completed={expanded.Completed}，intermediate={hadIntermediate}，" +
                        $"neverOverlapped={neverOverlappedCard}，gap={hoverGap:0.##}，bg={verticalThumbSurface.Background}"),
                    failures);

                verticalBar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                {
                    RoutedEvent = Mouse.MouseLeaveEvent,
                    Source = verticalBar
                });
                _ = WindowValidationInput.PumpRenderedFrames(
                    center.Dispatcher,
                    2000,
                    () =>
                    {
                        var bounds = verticalThumbSurface.TransformToAncestor(surface)
                            .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                        return Math.Abs(bounds.Width - 4.0) <= 0.2;
                    });

                scroller.ScrollToTop();
                Settle(center);
                var offsetBeforeDrag = scroller.VerticalOffset;
                var dragSamples = new List<double>();
                var dragNeverOverlappedCard = true;
                var dragDelta = Math.Max(24, verticalTrack.ActualHeight / 3);
                verticalThumb.RaiseEvent(new DragStartedEventArgs(0, 0)
                {
                    RoutedEvent = Thumb.DragStartedEvent,
                    Source = verticalThumb
                });
                var dragExpanded = WindowValidationInput.PumpRenderedFrames(
                    center.Dispatcher,
                    2000,
                    () =>
                    {
                        var bounds = verticalThumbSurface.TransformToAncestor(surface)
                            .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                        dragSamples.Add(bounds.Width);
                        if (bounds.Left < cardRightEdge + 1.5)
                        {
                            dragNeverOverlappedCard = false;
                        }
                        return Math.Abs(bounds.Width - 10.0) <= 0.2;
                    });
                verticalThumb.RaiseEvent(new DragDeltaEventArgs(0, dragDelta)
                {
                    RoutedEvent = Thumb.DragDeltaEvent,
                    Source = verticalThumb
                });
                Settle(center);
                var dragBounds = verticalThumbSurface.TransformToAncestor(surface)
                    .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                var dragGap = dragBounds.Left - cardRightEdge;
                var dragHadIntermediate = dragSamples.Any(w => w > 4.2 && w < 9.8);
                Check(
                    dragExpanded.Completed &&
                    dragHadIntermediate &&
                    dragNeverOverlappedCard &&
                    Math.Abs(dragBounds.Width - 10.0) <= 0.2 &&
                    Math.Abs(dragGap - 2.0) <= 0.5 &&
                    scroller.VerticalOffset > offsetBeforeDrag + 0.5 &&
                    verticalThumbSurface.Background is SolidColorBrush { Color: var dragColor } &&
                    dragColor == expectedActiveBrush.Color,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"拖动滑块展开动效/间隙/滚动推进/ActiveBrush 异常：completed={dragExpanded.Completed}，intermediate={dragHadIntermediate}，" +
                        $"neverOverlapped={dragNeverOverlappedCard}，w={dragBounds.Width:0.##}，gap={dragGap:0.##}，offset={scroller.VerticalOffset:0.##}，bg={verticalThumbSurface.Background}"),
                    failures);

                verticalThumb.RaiseEvent(new DragCompletedEventArgs(0, dragDelta, canceled: false)
                {
                    RoutedEvent = Thumb.DragCompletedEvent,
                    Source = verticalThumb
                });
                var dragCollapsed = WindowValidationInput.PumpRenderedFrames(
                    center.Dispatcher,
                    2000,
                    () =>
                    {
                        var bounds = verticalThumbSurface.TransformToAncestor(surface)
                            .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                        return Math.Abs(bounds.Width - 4.0) <= 0.2;
                    });
                var afterDragBounds = verticalThumbSurface.TransformToAncestor(surface)
                    .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                Check(
                    dragCollapsed.Completed &&
                    Math.Abs((afterDragBounds.Left - cardRightEdge) - 8.0) <= 0.5 &&
                    verticalThumbSurface.Background is SolidColorBrush { Color: var afterDragColor } &&
                    afterDragColor == expectedRestingBrush.Color,
                    $"结束拖动后未收回到 4 DIP/8 DIP 间隙与浅陶土色：w={afterDragBounds.Width:0.##}，bg={verticalThumbSurface.Background}",
                    failures);
                scroller.ScrollToTop();
                Settle(center);
            }

            // 共享滚动上下文渐隐：真实溢出中段有上下渐隐，到底立即清除下缘渐隐，且绝不覆盖顶栏
            scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
            Settle(center);
            var middleMaskReady = WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => presenter?.OpacityMask is LinearGradientBrush mask &&
                      mask.GradientStops.OrderBy(s => s.Offset).First().Color.A < byte.MaxValue &&
                      mask.GradientStops.OrderBy(s => s.Offset).Last().Color.A < byte.MaxValue,
                2200);
            Check(
                middleMaskReady && header.OpacityMask is null,
                "纵向溢出中段未按既有阈值生成上下边缘渐隐，或错误影响了顶栏",
                failures);
            scroller.ScrollToVerticalOffset(scroller.ScrollableHeight);
            Settle(center);
            Check(
                presenter?.OpacityMask is not LinearGradientBrush bottomMask ||
                bottomMask.GradientStops.OrderBy(s => s.Offset).Last().Color.A == byte.MaxValue,
                "滚动到底后下缘渐隐未立即清除",
                failures);

            // 系统对比度运行中开启与关闭：静止映射 WindowText、悬停/拖动映射 Highlight、渐隐清除，关闭后完整恢复
            scroller.ScrollToVerticalOffset(scroller.ScrollableHeight / 2);
            Settle(center);
            _ = WindowValidationInput.WaitUntil(center.Dispatcher, () => presenter?.OpacityMask is not null, 2200);
            var hcPalette = new ApplicationTheme.SystemContrastPalette(
                Window: Color.FromRgb(0x0B, 0x10, 0x18),
                WindowText: Color.FromRgb(0xFA, 0xFC, 0xFF),
                Control: Color.FromRgb(0x1C, 0x25, 0x33),
                ControlText: Color.FromRgb(0xFA, 0xFC, 0xFF),
                Highlight: Color.FromRgb(0xFF, 0xD6, 0x0A),
                HighlightText: Colors.Black,
                GrayText: Color.FromRgb(0x8A, 0x96, 0xA6));
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    hc.ChangeColors(hcPalette);
                    Settle(center);
                    Check(
                        presenter?.OpacityMask is null &&
                        surface.Background is SolidColorBrush { Color: var hcPage } && hcPage == hcPalette.Window &&
                        firstVisibleCard.Background is SolidColorBrush { Color: var hcCard } && hcCard == hcPalette.Window &&
                        firstVisibleCard.BorderBrush is SolidColorBrush { Color: var hcCardBorder } && hcCardBorder == hcPalette.WindowText &&
                        verticalThumbSurface.Background is SolidColorBrush { Color: var hcThumbIdle } && hcThumbIdle == hcPalette.WindowText,
                        $"系统对比度开启后窗底/卡片/渐隐或滚动条静止 WindowText 映射异常：thumb={verticalThumbSurface.Background}",
                        failures);

                    verticalBar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                    {
                        RoutedEvent = Mouse.MouseEnterEvent,
                        Source = verticalBar
                    });
                    WindowValidationInput.Pump(center.Dispatcher);
                    var hcHoverBounds = verticalThumbSurface.TransformToAncestor(surface)
                        .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                    Check(
                        Math.Abs(hcHoverBounds.Width - 10.0) <= 0.2 &&
                        Math.Abs((hcHoverBounds.Left - cardRightEdge) - 2.0) <= 0.5 &&
                        hcHoverBounds.Left >= cardRightEdge + 1.5 &&
                        verticalThumbSurface.Background is SolidColorBrush { Color: var hcThumbHover } &&
                        hcThumbHover == hcPalette.Highlight,
                        $"系统对比度下悬停命中轨展开宽/间隙或 Highlight 映射异常：w={hcHoverBounds.Width:0.##}，gap={hcHoverBounds.Left - cardRightEdge:0.##}，thumb={verticalThumbSurface.Background}",
                        failures);

                    verticalBar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                    {
                        RoutedEvent = Mouse.MouseLeaveEvent,
                        Source = verticalBar
                    });
                    WindowValidationInput.Pump(center.Dispatcher);

                    scroller.ScrollToTop();
                    Settle(center);
                    var hcOffsetBeforeDrag = scroller.VerticalOffset;
                    var hcDragDelta = Math.Max(24, verticalTrack.ActualHeight / 3);
                    verticalThumb.RaiseEvent(new DragStartedEventArgs(0, 0)
                    {
                        RoutedEvent = Thumb.DragStartedEvent,
                        Source = verticalThumb
                    });
                    verticalThumb.RaiseEvent(new DragDeltaEventArgs(0, hcDragDelta)
                    {
                        RoutedEvent = Thumb.DragDeltaEvent,
                        Source = verticalThumb
                    });
                    Settle(center);
                    var hcDragBounds = verticalThumbSurface.TransformToAncestor(surface)
                        .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                    Check(
                        Math.Abs(hcDragBounds.Width - 10.0) <= 0.2 &&
                        Math.Abs((hcDragBounds.Left - cardRightEdge) - 2.0) <= 0.5 &&
                        hcDragBounds.Left >= cardRightEdge + 1.5 &&
                        scroller.VerticalOffset > hcOffsetBeforeDrag + 0.5 &&
                        verticalThumbSurface.Background is SolidColorBrush { Color: var hcThumbDrag } &&
                        hcThumbDrag == hcPalette.Highlight,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"系统对比度下拖动滑块 10 DIP 宽/2 DIP 间隙/滚动推进或 Highlight 映射异常：w={hcDragBounds.Width:0.##}，gap={hcDragBounds.Left - cardRightEdge:0.##}，offset={scroller.VerticalOffset:0.##}，thumb={verticalThumbSurface.Background}"),
                        failures);

                    verticalThumb.RaiseEvent(new DragCompletedEventArgs(0, hcDragDelta, canceled: false)
                    {
                        RoutedEvent = Thumb.DragCompletedEvent,
                        Source = verticalThumb
                    });
                    Settle(center);
                    var hcAfterDragBounds = verticalThumbSurface.TransformToAncestor(surface)
                        .TransformBounds(new Rect(new Point(0, 0), verticalThumbSurface.RenderSize));
                    Check(
                        Math.Abs(hcAfterDragBounds.Width - 4.0) <= 0.2 &&
                        Math.Abs((hcAfterDragBounds.Left - cardRightEdge) - 8.0) <= 0.5 &&
                        verticalThumbSurface.Background is SolidColorBrush { Color: var hcThumbRestored } &&
                        hcThumbRestored == hcPalette.WindowText,
                        $"系统对比度下结束拖动后未恢复 4 DIP 与 WindowText：w={hcAfterDragBounds.Width:0.##}，thumb={verticalThumbSurface.Background}",
                        failures);

                    scroller.ScrollToTop();
                    Settle(center);

                    var hcComplete = FindEntryButton(firstVisibleCard, "完成便签：")!;
                    var hcOpenSource = FindEntryButton(firstVisibleCard, "打开便签来源：")!;
                    foreach (var ghost in new[] { hcComplete, hcOpenSource })
                    {
                        ghost.ApplyTemplate();
                        var ghostSurface = (Border)ghost.Template!.FindName("Surface", ghost);
                        var ghostFocusCapsule = (Border)ghost.Template.FindName("FocusCapsule", ghost);
                        var ghostFocusRing = (Border)ghost.Template.FindName("FocusRing", ghost);
                        var ghostInteraction = (FrameworkElement)ghost.Template.FindName("InteractionSurface", ghost);

                        try
                        {
                            MotionBehavior.SetInputForValidation(ghostInteraction, isMouseOver: true, isPressed: false);
                            WindowValidationInput.Pump(center.Dispatcher);
                            center.UpdateLayout();
                            Check(
                                ghostSurface.Background is SolidColorBrush { Color: var hcGhostHoverBg } &&
                                hcGhostHoverBg == hcPalette.Window &&
                                hcGhostHoverBg != hcPalette.Control &&
                                ghostSurface.BorderBrush is SolidColorBrush { Color: var hcGhostHoverBorder } &&
                                hcGhostHoverBorder == hcPalette.Highlight &&
                                ghost.Foreground is SolidColorBrush { Color: var hcGhostHoverFg } &&
                                hcGhostHoverFg == hcPalette.WindowText,
                                $"系统对比度下第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」悬停未映射 Window 底与 Highlight 边：bg={ghostSurface.Background}，border={ghostSurface.BorderBrush}",
                                failures);
                        }
                        finally
                        {
                            MotionBehavior.ClearInputForValidation(ghostInteraction);
                            WindowValidationInput.Pump(center.Dispatcher);
                            center.UpdateLayout();
                        }

                        var ghostScrollBefore = scroller.VerticalOffset;
                        try
                        {
                            center.Activate();
                            Keyboard.Focus(ghost);
                            FocusVisualState.SetIsKeyboardFocusVisible(ghost, true);
                            WindowValidationInput.Pump(center.Dispatcher);
                            center.UpdateLayout();
                            Check(
                                ghostSurface.Background is SolidColorBrush { Color: var hcGhostFocusSurfaceBg } &&
                                hcGhostFocusSurfaceBg == hcPalette.Window &&
                                ghostFocusCapsule.Background is SolidColorBrush { Color: var hcGhostFocusCapsuleBg } &&
                                hcGhostFocusCapsuleBg == hcPalette.Window &&
                                hcGhostFocusCapsuleBg != hcPalette.Control &&
                                ghostFocusCapsule.BorderBrush is SolidColorBrush { Color: var hcGhostFocusCapsuleBorder } &&
                                hcGhostFocusCapsuleBorder == hcPalette.Highlight &&
                                ghostFocusRing.BorderBrush is SolidColorBrush { Color: var hcGhostRing } &&
                                hcGhostRing == hcPalette.Highlight &&
                                ghostFocusRing.BorderThickness == new Thickness(2) &&
                                ghost.Foreground is SolidColorBrush { Color: var hcGhostFocusFg } &&
                                hcGhostFocusFg == hcPalette.WindowText,
                                $"系统对比度下第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」键盘聚焦 Surface/FocusCapsule 未映射 Window 底与 Highlight 边/2 DIP 环：surfaceBg={ghostSurface.Background}，capsuleBg={ghostFocusCapsule.Background}",
                                failures);
                        }
                        finally
                        {
                            FocusVisualState.SetIsKeyboardFocusVisible(ghost, false);
                            Keyboard.ClearFocus();
                            scroller.ScrollToVerticalOffset(ghostScrollBefore);
                            Settle(center);
                        }
                    }
                }

                theme.Apply();
                Settle(center);
                Check(
                    surface.Background is SolidColorBrush { Color: var dayPage } &&
                    dayPage == Color.FromArgb(0xFF, 0xEE, 0xEA, 0xF9) &&
                    firstVisibleCard.Background is SolidColorBrush { Color: var dayCard } &&
                    dayCard == Color.FromArgb(0xFF, 0xFF, 0xFE, 0xFD) &&
                    verticalThumbSurface.Background is SolidColorBrush { Color: var dayThumb } &&
                    dayThumb == expectedRestingBrush.Color,
                    "关闭系统对比度后未完整恢复暮雾紫窗底、珠光白卡片与滚动滑块",
                    failures);
            }

            // D. 移除多余条目回到单条无溢出状态：条目宿主右边距恢复 12 DIP，右轴依然严格锁定（<= 0.5 DIP）
            foreach (var extraKey in extraKeys)
            {
                center.RemoveEntry(extraKey);
            }
            Settle(center);
            var finalCard = VisualDescendants<Border>(scroller).Single(b => b.Tag is ActiveReminderOccurrenceKey);
            Check(
                scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible &&
                itemsHost.Margin == new Thickness(0, 0, 12, 0) &&
                Math.Abs(BoundsIn(finalCard, surface).Right - BoundsIn(minimize, surface).Right) <= 0.5 &&
                Math.Abs(finalCard.ActualWidth - nonOverflowWidthAt460) <= 0.5 &&
                presenter?.OpacityMask is null,
                $"12->1 移除回无溢出后右边距或右轴未恢复：vis={scroller.ComputedVerticalScrollBarVisibility}，hostMargin={itemsHost.Margin}",
                failures);
        }
        finally
        {
            CloseAndVerifyUnloaded(center, baselinePaletteSubscribers, "OutsetScrollRailAndRightAxis", failures);
        }
    }

    private static void VerifyThreeEntryTwoCardFirstScreenCapacity(
        ReminderCenterWindow window,
        ICollection<string> failures)
    {
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        var cards = window.OrderedKeys
            .Select(key => VisualDescendants<Border>(scroller).Single(b => b.Tag is ActiveReminderOccurrenceKey k && k == key))
            .ToArray();
        if (cards.Length != 3)
        {
            failures.Add($"首屏双卡容量探针要求 3 张卡片，实际 {cards.Length}");
            return;
        }

        var c0 = BoundsIn(cards[0], scroller);
        var c1 = BoundsIn(cards[1], scroller);
        var c2 = BoundsIn(cards[2], scroller);
        Check(
            Math.Abs(window.ActualWidth - 460) <= 1.0 &&
            Math.Abs(window.ActualHeight - 520) <= 1.0 &&
            Math.Abs(scroller.VerticalOffset) <= 0.5 &&
            c0.Height <= 202.5 &&
            c1.Height <= 202.5 &&
            c0.Top >= -0.5 &&
            c1.Bottom <= scroller.ViewportHeight + 0.5 &&
            c2.Top >= c1.Bottom + 7.5 &&
            c2.Top <= scroller.ViewportHeight - 4.0 &&
            c2.Bottom > scroller.ViewportHeight + 20.0 &&
            scroller.ScrollableHeight > 0,
            string.Create(
                CultureInfo.InvariantCulture,
                $"默认 460x520 首屏双卡容量不符：size=({window.ActualWidth:0.##}x{window.ActualHeight:0.##})，viewportH={scroller.ViewportHeight:0.##}，scrollableH={scroller.ScrollableHeight:0.##}，c0={c0}，c1={c1}，c2={c2}"),
            failures);
    }

    private static void VerifyOutsetScrollRailRootMargins(
        ReminderCenterWindow window,
        ICollection<string> failures)
    {
        var surface = (Border)window.Content;
        var root = FindByAutomationId<Grid>(window, "ReminderCenterContentRoot");
        var header = FindByAutomationId<Border>(window, "ReminderCenterDragHeader");
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        Check(
            root.Margin == new Thickness(14) &&
            header.Margin.Right == 0 &&
            scroller.Margin == new Thickness(0, 0, -12, 0) &&
            BoundsIn(scroller, surface).Top >= BoundsIn(header, surface).Bottom - 0.5,
            $"根内容网格或外置滚动视口边距不符：root={root.Margin}，scroller={scroller.Margin}",
            failures);
    }

    private static void VerifySingleEntryNonOverflowRightAxis(
        ReminderCenterWindow window,
        bool checkPresenterMaskNull,
        ICollection<string> failures,
        out double cardWidthAt460,
        out double cardWidthAt400)
    {
        cardWidthAt460 = 0;
        cardWidthAt400 = 0;
        var surface = (Border)window.Content;
        var header = FindByAutomationId<Border>(window, "ReminderCenterDragHeader");
        var minimize = FindByAutomationId<Button>(window, "ReminderCenterMinimizeToTaskbar");
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        var itemsHost = (StackPanel)scroller.Content;
        scroller.ApplyTemplate();
        var presenter = scroller.Template?.FindName("PART_ScrollContentPresenter", scroller) as ScrollContentPresenter;

        var originalWidth = window.Width;
        try
        {
            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                Settle(window);
                var innerRight = surface.ActualWidth - surface.BorderThickness.Right - surface.Padding.Right;
                var cards = VisualDescendants<Border>(scroller)
                    .Where(b => b.Tag is ActiveReminderOccurrenceKey && b.IsVisible)
                    .ToArray();
                if (cards.Length != 1)
                {
                    failures.Add($"单条无溢出（宽 {width:0}）卡片数量应为 1，实际 {cards.Length}");
                    continue;
                }

                var card = cards[0];
                var cardBounds = BoundsIn(card, surface);
                var minimizeBounds = BoundsIn(minimize, surface);
                var headerBounds = BoundsIn(header, surface);
                var scrollerBounds = BoundsIn(scroller, surface);
                if (Math.Abs(width - 460) < 0.1)
                {
                    cardWidthAt460 = card.ActualWidth;
                }
                else
                {
                    cardWidthAt400 = card.ActualWidth;
                }

                Check(
                    scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible &&
                    itemsHost.Margin == new Thickness(0, 0, 12, 0) &&
                    Math.Abs(headerBounds.Right - (innerRight - 14)) <= 0.5 &&
                    Math.Abs(scrollerBounds.Right - (innerRight - 2)) <= 0.5 &&
                    Math.Abs(cardBounds.Right - minimizeBounds.Right) <= 0.5 &&
                    (!checkPresenterMaskNull || presenter?.OpacityMask is null),
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"单条无溢出（宽 {width:0}）右轴或渐隐状态异常：vis={scroller.ComputedVerticalScrollBarVisibility}，" +
                        $"hostMargin={itemsHost.Margin}，cardRight={cardBounds.Right:0.##}，minRight={minimizeBounds.Right:0.##}，mask={presenter?.OpacityMask is not null}"),
                    failures);
            }
        }
        finally
        {
            window.Width = originalWidth;
            Settle(window);
        }
    }

    private static void VerifyOverflowOutsetRailAndRightAxis(
        ReminderCenterWindow window,
        double expectedCardWidthAt460,
        double expectedCardWidthAt400,
        ICollection<string> failures)
    {
        var surface = (Border)window.Content;
        var minimize = FindByAutomationId<Button>(window, "ReminderCenterMinimizeToTaskbar");
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        var itemsHost = (StackPanel)scroller.Content;
        var expectedRestingBrush = RequiredSolidBrush(window, "SecondaryCapsuleHoverBorderBrush");

        var originalWidth = window.Width;
        var originalOffset = scroller.VerticalOffset;
        try
        {
            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                scroller.ScrollToTop();
                Settle(window);

                var innerRight = surface.ActualWidth - surface.BorderThickness.Right - surface.Padding.Right;
                scroller.ApplyTemplate();
                var bar = scroller.Template?.FindName("PART_VerticalScrollBar", scroller) as ScrollBar;
                bar?.ApplyTemplate();
                var hitRail = bar?.Template?.FindName("SharedScrollBarHitRail", bar) as FrameworkElement;
                var track = bar?.Template?.FindName("PART_Track", bar) as Track;
                var thumb = track?.Thumb;
                thumb?.ApplyTemplate();
                var thumbSurface = thumb?.Template?.FindName("ThumbSurface", thumb) as Border;
                var minimizeBounds = BoundsIn(minimize, surface);

                Check(
                    scroller.ScrollableHeight > 20 &&
                    scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible &&
                    itemsHost.Margin == new Thickness(0, 0, 2, 0) &&
                    bar is { IsVisible: true } &&
                    hitRail is not null &&
                    thumbSurface is not null &&
                    Math.Abs(hitRail.ActualWidth - 10) <= 0.2 &&
                    Math.Abs(BoundsIn(hitRail, surface).Right - (innerRight - 2)) <= 0.5 &&
                    Math.Abs(BoundsIn(hitRail, surface).Left - (minimizeBounds.Right + 2)) <= 0.5,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"12 条溢出（宽 {width:0}）外置滚动命中轨或宿主右边距异常：vis={scroller.ComputedVerticalScrollBarVisibility}，" +
                        $"hostMargin={itemsHost.Margin}，rail={(hitRail is null ? Rect.Empty : BoundsIn(hitRail, surface))}，minRight={minimizeBounds.Right:0.##}"),
                    failures);

                if (thumbSurface is not null)
                {
                    var topFirstCard = VisualDescendants<Border>(scroller)
                        .First(border => border.Tag is ActiveReminderOccurrenceKey && border.IsVisible);
                    var restingBounds = thumbSurface.TransformToAncestor(surface)
                        .TransformBounds(new Rect(new Point(0, 0), thumbSurface.RenderSize));
                    var restingGap = restingBounds.Left - BoundsIn(topFirstCard, surface).Right;
                    Check(
                        Math.Abs(restingBounds.Width - 4.0) <= 0.2 &&
                        Math.Abs(restingGap - 8.0) <= 0.5 &&
                        thumbSurface.Background is SolidColorBrush { Color: var restColor } &&
                        restColor == expectedRestingBrush.Color,
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"12 条溢出（宽 {width:0}）静止滑块宽度/8 DIP 间隙/浅陶土色异常：w={restingBounds.Width:0.##}，gap={restingGap:0.##}，bg={thumbSurface.Background}"),
                        failures);
                }

                foreach (var targetOffset in new[] { 0d, scroller.ScrollableHeight / 2, scroller.ScrollableHeight })
                {
                    scroller.ScrollToVerticalOffset(targetOffset);
                    Settle(window);
                    var visibleCards = VisualDescendants<Border>(scroller)
                        .Where(border => border.Tag is ActiveReminderOccurrenceKey && border.IsVisible)
                        .Where(border =>
                        {
                            var rect = BoundsIn(border, scroller);
                            return rect.Bottom > 0.5 && rect.Top < scroller.ViewportHeight - 0.5;
                        })
                        .ToArray();
                    var expectedCardWidth = Math.Abs(width - 460) < 0.1 ? expectedCardWidthAt460 : expectedCardWidthAt400;
                    Check(
                        visibleCards.Length >= 2 &&
                        visibleCards.All(card =>
                            Math.Abs(BoundsIn(card, surface).Right - minimizeBounds.Right) <= 0.5 &&
                            Math.Abs(card.ActualWidth - expectedCardWidth) <= 0.5),
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"12 条溢出（宽 {width:0}，offset={targetOffset:0.#}）可见卡右外缘与收起按钮偏差超过 0.5 DIP"),
                        failures);
                }
            }
        }
        finally
        {
            window.Width = originalWidth;
            scroller.ScrollToVerticalOffset(originalOffset);
            Settle(window);
        }
    }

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

    private static void CloseAndVerifyUnloaded(
        ReminderCenterWindow window,
        int baselinePaletteSubscribers,
        string scope,
        ICollection<string> failures)
    {
        if (!window.Dispatcher.HasShutdownStarted)
        {
            window.ForceClose();
            WindowValidationInput.Pump(window.Dispatcher);
        }

        var subscribersAfter = CountPaletteChangedSubscribers();
        if (window.IsLoaded || window.IsVisible || subscribersAfter != baselinePaletteSubscribers)
        {
            failures.Add(
                $"ReminderCenterWindow ({scope}) 关闭后未完全卸载或泄漏了 PaletteChanged 订阅：isLoaded={window.IsLoaded}，isVisible={window.IsVisible}，before={baselinePaletteSubscribers}，after={subscribersAfter}");
        }
    }

    private static void Must(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static Button? FindEntryButton(DependencyObject row, string accessibleNamePrefix) =>
        VisualDescendants<Button>(row).SingleOrDefault(button =>
            AutomationProperties.GetName(button).StartsWith(accessibleNamePrefix, StringComparison.Ordinal));

    private static bool ButtonHasIconAndText(Button button, string text) =>
        button.Content is StackPanel panel &&
        panel.Children.Count == 2 &&
        panel.Children[0] is FrameworkElement icon &&
        icon is not TextBlock &&
        panel.Children[1] is TextBlock label &&
        string.Equals(label.Text, text, StringComparison.Ordinal);

    private static bool ButtonHasIconTextAndChevron(Button button, string text) =>
        button.Content is StackPanel panel &&
        panel.Children.Count == 3 &&
        panel.Children[0] is FrameworkElement icon &&
        icon is not TextBlock &&
        panel.Children[1] is TextBlock label &&
        string.Equals(label.Text, text, StringComparison.Ordinal) &&
        panel.Children[2] is System.Windows.Shapes.Path chevron &&
        !chevron.IsHitTestVisible;

    private static Rect BoundsIn(FrameworkElement element, UIElement ancestor) =>
        new(element.TranslatePoint(new Point(0, 0), ancestor), new Size(element.ActualWidth, element.ActualHeight));

    private static SolidColorBrush RequiredSolidBrush(FrameworkElement owner, string key) =>
        owner.FindResource(key) as SolidColorBrush
        ?? throw new InvalidOperationException($"缺少窗口 SolidColorBrush 资源：{key}");

    private static T FindByAutomationId<T>(DependencyObject root, string automationId) where T : DependencyObject =>
        VisualDescendants<T>(root).Single(candidate =>
            string.Equals(AutomationProperties.GetAutomationId(candidate), automationId, StringComparison.Ordinal));

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
        window.Topmost = false;
    }

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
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
