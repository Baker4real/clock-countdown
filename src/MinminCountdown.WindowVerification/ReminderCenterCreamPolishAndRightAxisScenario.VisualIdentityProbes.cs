using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class ReminderCenterCreamPolishAndRightAxisScenario
{
    internal static bool ProbeEntryVisualIdentity()
    {
        // #250：计划时间取两位月与两位日（最宽的完整日期），两条提醒让列表出现纵向滚动条。
        var noteKey = new ActiveReminderOccurrenceKey(
            "identity-note-rule",
            new DateTimeOffset(2031, 12, 25, 1, 0, 0, TimeSpan.Zero));
        var countdownKey = new ActiveReminderOccurrenceKey(
            "identity-countdown-rule",
            new DateTimeOffset(2031, 12, 25, 2, 0, 0, TimeSpan.Zero));
        var baselinePaletteSubscribers = CountPaletteChangedSubscribers();
        var window = new ReminderCenterWindow();
        PrepareOffscreen(window);
        window.AddEntry(new ReminderCenterItem(
            noteKey,
            new NoteRecord(
                "identity-note",
                "视觉标识探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            0,
            0));
        window.AddEntry(new ReminderCenterItem(
            countdownKey,
            new CountdownReminderSource(new CountdownRecord(
                "identity-countdown",
                "视觉标识探针倒计时",
                new DateTimeOffset(2031, 5, 1, 0, 0, 0, TimeSpan.Zero),
                Array.Empty<string>())),
            1,
            0));
        try
        {
            window.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var warningTint = Application.Current.FindResource("WarningTintBrush");
            var warningAccent = Application.Current.FindResource("WarningAccentBrush");
            var reminderCard = Application.Current.FindResource("ReminderCardBrush");
            var reminderPage = Application.Current.FindResource("ReminderPageBrush");
            var whisperBorder = Application.Current.FindResource("WhisperBorderBrush");
            var cardAltBrush = Application.Current.FindResource("CardAltBrush");
            var secondaryCapsuleBorder = Application.Current.FindResource("SecondaryCapsuleBorderBrush");
            var sourceNoteIcon = Application.Current.FindResource("SourceNoteIconBrush");
            var noteLineBrush = Application.Current.FindResource("NoteLineBrush");
            var pinkTintSoft = Application.Current.FindResource("PinkTintSoftBrush");
            var pinkAccentStrong = Application.Current.FindResource("PinkAccentStrongBrush");
            var inkBrush = Application.Current.FindResource("InkBrush");
            var mutedBrush = Application.Current.FindResource("MutedBrush");
            var expectedMinorFontSize = (double)Application.Current.FindResource("SecondaryWindowMinorFontSize");
            if (reminderPage is not SolidColorBrush { IsFrozen: true } pageSolid ||
                pageSolid.Color != Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF) ||
                reminderCard is not SolidColorBrush { IsFrozen: true } cardSolid ||
                cardSolid.Color != Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA) ||
                whisperBorder is not SolidColorBrush { IsFrozen: true } whisperSolid ||
                whisperSolid.Color != Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0) ||
                cardAltBrush is not SolidColorBrush { IsFrozen: true } cardAltSolid ||
                cardAltSolid.Color != Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5) ||
                secondaryCapsuleBorder is not SolidColorBrush { IsFrozen: true } snoozeBorderSolid ||
                snoozeBorderSolid.Color != Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0) ||
                window.Content is not Border surface ||
                !ReferenceEquals(surface.Background, reminderPage))
            {
                return false;
            }

            foreach (var (key, isCountdown) in new[] { (noteKey, false), (countdownKey, true) })
            {
                var row = VisualDescendants<Border>(window).Single(border =>
                    border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == key);
                if (!ReferenceEquals(row.Background, reminderCard) ||
                    row.BorderThickness != new Thickness(1) ||
                    !ReferenceEquals(row.BorderBrush, whisperBorder) ||
                    row.CornerRadius != new CornerRadius(12))
                {
                    return false;
                }

                var badge = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(border),
                        "ReminderEntryPendingBadge",
                        StringComparison.Ordinal));
                var badgeText = badge is null
                    ? null
                    : VisualDescendants<TextBlock>(badge).SingleOrDefault(text =>
                        string.Equals(text.Text, "刚刚", StringComparison.Ordinal));
                if (badge is null ||
                    badge.Focusable ||
                    !ReferenceEquals(badge.Background, warningTint) ||
                    badgeText is null ||
                    !ReferenceEquals(badgeText.Foreground, warningAccent))
                {
                    return false;
                }

                // #223/#307/#373：相对时间徽章保留 13 x 13 DIP 矢量时钟 Path 与暖琥珀配色。
                var badgePanel = badge.Child as StackPanel;
                var badgeMark = badgePanel is { Children.Count: 2 } badgeIconText
                    ? badgeIconText.Children[0] as FrameworkElement
                    : null;
                if (badgeMark is not System.Windows.Shapes.Path badgeClock ||
                    VisualDescendants<TextBlock>(badgeMark).Any() ||
                    badgeClock.Width != 13 ||
                    badgeClock.Height != 13 ||
                    badgeClock.Stretch != Stretch.Uniform ||
                    !ReferenceEquals(badgeClock.Data, IconGeometries.Resolve(IconGeometries.Clock)) ||
                    !ReferenceEquals(badgeClock.Stroke, warningAccent))
                {
                    return false;
                }

                var iconBlock = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(border),
                        "ReminderEntrySourceIcon",
                        StringComparison.Ordinal));
                var expectedIconBrush = isCountdown ? pinkTintSoft : sourceNoteIcon;
                var expectedIconBorder = isCountdown ? pinkAccentStrong : noteLineBrush;
                var expectedIconSize = isCountdown ? 17 : 18;
                var iconMark = iconBlock is null
                    ? null
                    : VisualDescendants<System.Windows.Shapes.Path>(iconBlock).SingleOrDefault();
                // #367/#372：40 x 40 来源容器保留 1 DIP 暖边并统一 8 DIP 卡片圆角（小于外层卡片 12 DIP 圆角）；便签文档显式 18 x 18 等比居中。
                if (iconBlock is null ||
                    iconBlock.Focusable ||
                    iconBlock.ActualWidth != 40 ||
                    iconBlock.ActualHeight != 40 ||
                    iconBlock.CornerRadius != new CornerRadius(8) ||
                    row.CornerRadius.TopLeft <= iconBlock.CornerRadius.TopLeft ||
                    iconBlock.BorderThickness != new Thickness(1) ||
                    !ReferenceEquals(iconBlock.Background, expectedIconBrush) ||
                    !ReferenceEquals(iconBlock.BorderBrush, expectedIconBorder) ||
                    iconMark is null ||
                    iconMark.Width != expectedIconSize ||
                    iconMark.Height != expectedIconSize ||
                    iconMark.Stretch != Stretch.Uniform ||
                    (!isCountdown &&
                     (iconMark.HorizontalAlignment != HorizontalAlignment.Center ||
                      iconMark.VerticalAlignment != VerticalAlignment.Center)) ||
                    !string.IsNullOrEmpty(AutomationProperties.GetName(iconBlock)) ||
                    !AutomationProperties.GetName(row).StartsWith(
                        isCountdown ? "倒计时提醒：" : "便签提醒：",
                        StringComparison.Ordinal))
                {
                    return false;
                }

                var scheduleFlow = VisualDescendants<WrapPanel>(row).SingleOrDefault(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryScheduleFlow",
                        StringComparison.Ordinal));
                var scheduledParts = scheduleFlow?.Children.OfType<TextBlock>().ToArray();
                Must(scheduledParts is { Length: 2 } &&
                    scheduledParts[0].Text == $"计划：{DateDisplay.FullMoment(key.ScheduledUtc)}" &&
                    scheduledParts[1].Text == "（北京时间）" &&
                    scheduledParts[0].TextWrapping == TextWrapping.NoWrap &&
                    scheduledParts[1].TextWrapping == TextWrapping.NoWrap &&
                    Math.Abs(scheduledParts[0].FontSize - expectedMinorFontSize) <= 0.01 &&
                    Math.Abs(scheduledParts[1].FontSize - expectedMinorFontSize) <= 0.01 &&
                    ReferenceEquals(scheduledParts[0].Foreground, mutedBrush) &&
                    ReferenceEquals(scheduledParts[1].Foreground, mutedBrush),
                    "#367/#373：提醒中心原计划须由完整时刻与不可拆字的北京时间两段组成，且字号统一消费 SecondaryWindowMinorFontSize (13 DIP) 与 MutedBrush。");
                var resolvedScheduleFlow = scheduleFlow!;
                var resolvedScheduledParts = scheduledParts!;
                var scheduledSameLine = Math.Abs(
                    resolvedScheduledParts[0].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y -
                    resolvedScheduledParts[1].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y) <= 0.5;
                Must(scheduledSameLine,
                    "#367/#373：默认 460 DIP 下原计划完整值与北京时区必须自然同行。" +
                    $"moment=({resolvedScheduledParts[0].ActualWidth:0.##},{resolvedScheduledParts[0].ActualHeight:0.##})，" +
                    $"zone=({resolvedScheduledParts[1].ActualWidth:0.##},{resolvedScheduledParts[1].ActualHeight:0.##})，" +
                    $"flow={resolvedScheduleFlow.ActualWidth:0.##}，" +
                    $"momentY={resolvedScheduledParts[0].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y:0.##}，" +
                    $"zoneY={resolvedScheduledParts[1].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y:0.##}。");
                var scheduledFitsCard = resolvedScheduledParts.All(part =>
                    part.ActualWidth > 0 &&
                    part.TranslatePoint(new Point(part.ActualWidth, 0), row).X <=
                        row.ActualWidth - row.BorderThickness.Right - row.Padding.Right + 0.5);
                var dividerBorder = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    border.TemplatedParent is null &&
                    border.Child is null &&
                    Math.Abs(border.Height - 1) < 0.01);
                var divider = dividerBorder is not null &&
                    ReferenceEquals(dividerBorder.Background, whisperBorder);
                var legacySnoozeFrame = VisualDescendants<Grid>(row).SingleOrDefault(grid =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(grid),
                        "ReminderEntrySnoozeChoiceFrame",
                        StringComparison.Ordinal));
                var snoozeButton = FindEntryButton(row, "稍后提醒：");
                snoozeButton?.ApplyTemplate();
                var snoozeSurface = snoozeButton?.Template?.FindName("Surface", snoozeButton) as Border;
                var snoozeMenuButtonMatches =
                    legacySnoozeFrame is null &&
                    snoozeButton is not null &&
                    snoozeButton.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue &&
                    snoozeButton.ReadLocalValue(Control.BorderBrushProperty) == DependencyProperty.UnsetValue &&
                    ReferenceEquals(snoozeButton.Background, cardAltBrush) &&
                    ReferenceEquals(snoozeButton.BorderBrush, secondaryCapsuleBorder) &&
                    snoozeSurface is not null &&
                    ReferenceEquals(snoozeSurface.Background, cardAltBrush) &&
                    ReferenceEquals(snoozeSurface.BorderBrush, secondaryCapsuleBorder) &&
                    ButtonHasIconTextAndChevron(snoozeButton, "稍后提醒") &&
                    snoozeButton.Content is StackPanel snoozeContent &&
                    snoozeContent.Children[2] is System.Windows.Shapes.Path chevron &&
                    ReferenceEquals(chevron.Stroke, inkBrush) &&
                    snoozeButton.ContextMenu is MotionContextMenu { Items.Count: 6 } snoozeMenu &&
                    PopupMotionBehavior.GetIsContextMenuEnabled(snoozeMenu) &&
                    snoozeMenu.Items[4] is Separator { Focusable: false };
                var openSourceButton = FindEntryButton(row, "打开");
                var openSourceIcon = openSourceButton is null
                    ? null
                    : VisualDescendants<System.Windows.Shapes.Path>(openSourceButton).FirstOrDefault();
                var secondaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsSecondaryRow",
                        StringComparison.Ordinal));
                var primaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsPrimaryRow",
                        StringComparison.Ordinal));
                var actionContent = primaryActions.Parent as Panel;
                var scheduleDeduplicatedOnContentAxis =
                    actionContent is not null &&
                    ReferenceEquals(resolvedScheduleFlow.Parent, actionContent) &&
                    !VisualDescendants<System.Windows.Shapes.Path>(resolvedScheduleFlow).Any() &&
                    !VisualDescendants<System.Windows.Shapes.Ellipse>(resolvedScheduleFlow).Any() &&
                    VisualDescendants<System.Windows.Shapes.Path>(actionContent)
                        .Count(path => ReferenceEquals(path.Data, IconGeometries.Resolve(IconGeometries.Clock))) == 1;
                Must(scheduleDeduplicatedOnContentAxis,
                    "#373：原计划时间行必须移除前导重复时钟图标并直接挂载于内容列左轴，仅右上角相对时间胶囊保留唯一时钟图标。");
                var secondarySharesLeftAxis = actionContent is not null &&
                    secondaryActions.HorizontalAlignment == HorizontalAlignment.Left &&
                    Math.Abs(secondaryActions.TranslatePoint(new Point(0, 0), actionContent).X) <= 0.5;
                if (!scheduleDeduplicatedOnContentAxis || !scheduledFitsCard || !divider || !snoozeMenuButtonMatches ||
                    !secondarySharesLeftAxis ||
                    openSourceIcon is null ||
                    openSourceIcon.Width != 14 ||
                    openSourceIcon.Height != 14 ||
                    openSourceIcon.Stretch != Stretch.Uniform)
                {
                    return false;
                }
            }

            if (!VerifyReminderCenterHeaderCountPillAndGhostMinimize(window, surface) ||
                !VerifyReminderCenterSharedLeftAxisAndScheduleWrapping(window) ||
                !VerifyReminderCenterCompactPrimaryGhostSecondaryAndTwoCardCapacity(window, surface, noteKey, countdownKey) ||
                !VerifyReminderCenterOutsetScrollRailAndRightAxisLock())
            {
                return false;
            }

            return VerifyReminderCenterSurfacesContrastMotionAndHighContrast(window, surface, noteKey, countdownKey);
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.ForceClose();
                WindowValidationInput.Pump(window.Dispatcher);
            }

            if (!window.Dispatcher.HasShutdownStarted)
            {
                var subscribersAfterClose = CountPaletteChangedSubscribers();
                Must(
                    !window.IsLoaded && !window.IsVisible && subscribersAfterClose == baselinePaletteSubscribers,
                    $"#370：ProbeEntryVisualIdentity 提醒中心关闭后未完全卸载或泄漏了 PaletteChanged 订阅（isLoaded={window.IsLoaded}，isVisible={window.IsVisible}，before={baselinePaletteSubscribers}，after={subscribersAfterClose}）。");
            }
        }
    }

    private static bool VerifyReminderCenterSurfacesContrastMotionAndHighContrast(
        ReminderCenterWindow window,
        Border surface,
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey)
    {
        window.SetDeliveryReady(noteKey);
        window.ShowDeliveryFailure(countdownKey);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();

        var noteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == noteKey);
        var countdownRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == countdownKey);
        var heading = VisualDescendants<TextBlock>(window).Single(text => text.Text == "提醒中心");
        var noteSourceText = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "便签");
        var countdownSourceText = VisualDescendants<TextBlock>(countdownRow).Single(text => text.Text == "倒计时");
        var noteTitleText = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "视觉标识探针便签");
        var noteScheduledMoment = VisualDescendants<TextBlock>(noteRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryScheduledMoment");
        var noteScheduledZone = VisualDescendants<TextBlock>(noteRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryScheduledTimeZone");
        var deliveryError = VisualDescendants<TextBlock>(countdownRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryDeliveryError");
        if (!deliveryError.IsVisible)
        {
            return false;
        }

        // #372：清透暖瓷卡片 (#FFFFFDFA) 与暖奶油窗底 (#FFFDF6EF) 上的主文字、辅助时间文字、来源类别文字及危险砖红错误文字对比度均 >= 4.5:1。
        foreach (var textElement in new[]
                 {
                     heading,
                     noteTitleText,
                     noteSourceText,
                     countdownSourceText,
                     noteScheduledMoment,
                     noteScheduledZone,
                     deliveryError
                 })
        {
            if (!ApplicationTheme.MeetsContrast(surface.Background, textElement.Foreground, 4.5) ||
                !ApplicationTheme.MeetsContrast(noteRow.Background, textElement.Foreground, 4.5))
            {
                return false;
            }
        }

        // #372：第一行「稍后提醒」复用共享次级胶囊悬停/按压平滑过渡，且不就地修改冻结画刷。
        var noteSnooze = FindEntryButton(noteRow, "稍后提醒：")!;
        noteSnooze.ApplyTemplate();
        var noteSnoozeSurface = (Border)noteSnooze.Template.FindName("Surface", noteSnooze);
        var noteSnoozeInteraction = (FrameworkElement)noteSnooze.Template.FindName("InteractionSurface", noteSnooze);
        var cardAlt = (SolidColorBrush)Application.Current.FindResource("CardAltBrush");
        var capsuleBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleBorderBrush");
        var hoverFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
        {
            using var motionTheme = new ApplicationTheme(Application.Current.Resources);
            try
            {
                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                {
                    motionTheme.Apply();
                    MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    var hoverAnimated =
                        DependencyPropertyHelper.GetValueSource(noteSnoozeSurface, Border.BackgroundProperty).IsAnimated &&
                        DependencyPropertyHelper.GetValueSource(noteSnoozeSurface, Border.BorderBrushProperty).IsAnimated;
                    MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    if (!hoverAnimated)
                    {
                        return false;
                    }
                }

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    motionTheme.Apply();
                    MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    if (!ReferenceEquals(noteSnoozeSurface.Background, hoverFill) ||
                        !ReferenceEquals(noteSnoozeSurface.BorderBrush, hoverBorder))
                    {
                        MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                        return false;
                    }

                    MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: true);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var pressScaleMatches = noteSnoozeSurface.RenderTransform is ScaleTransform scale &&
                        Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                        Math.Abs(scale.ScaleY - 0.97) < 0.001;
                    if (!ReferenceEquals(noteSnoozeSurface.Background, pressedFill) || !pressScaleMatches)
                    {
                        MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                        return false;
                    }

                    MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    if (!ReferenceEquals(noteSnoozeSurface.Background, cardAlt) ||
                        !ReferenceEquals(noteSnoozeSurface.BorderBrush, capsuleBorder) ||
                        !cardAlt.IsFrozen ||
                        !capsuleBorder.IsFrozen ||
                        !hoverFill.IsFrozen ||
                        !hoverBorder.IsFrozen ||
                        !pressedFill.IsFrozen)
                    {
                        return false;
                    }
                }
            }
            finally
            {
                motionTheme.Apply();
            }
        }

        // #372：运行中开启与关闭系统对比度主题时，窗底、卡片、柔边分隔线、来源图标容器与按钮全部即时切换并完整恢复日间原色。
        var hcPalette = new ApplicationTheme.SystemContrastPalette(
            Window: Color.FromRgb(0x0A, 0x12, 0x1E),
            WindowText: Colors.White,
            Control: Color.FromRgb(0x1E, 0x2B, 0x3C),
            ControlText: Colors.White,
            Highlight: Color.FromRgb(0xFF, 0xE6, 0x00),
            HighlightText: Colors.Black,
            GrayText: Color.FromRgb(0x88, 0x99, 0xAA));
        var noteDivider = VisualDescendants<Border>(noteRow).Single(border =>
            border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
        var countdownDivider = VisualDescendants<Border>(countdownRow).Single(border =>
            border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
        var noteIconBlock = VisualDescendants<Border>(noteRow).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderEntrySourceIcon");
        var countdownIconBlock = VisualDescendants<Border>(countdownRow).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderEntrySourceIcon");
        var noteIconPath = VisualDescendants<System.Windows.Shapes.Path>(noteIconBlock).Single();
        var countdownIconPath = VisualDescendants<System.Windows.Shapes.Path>(countdownIconBlock).Single();
        var noteAcknowledge = FindEntryButton(noteRow, "知道了：")!;
        noteAcknowledge.ApplyTemplate();
        var noteAcknowledgeSurface = (Border)noteAcknowledge.Template.FindName("Surface", noteAcknowledge);
        var noteComplete = FindEntryButton(noteRow, "完成便签：")!;
        noteComplete.ApplyTemplate();
        var noteCompleteSurface = (Border)noteComplete.Template.FindName("Surface", noteComplete);
        var noteCompleteFocusCapsule = (Border)noteComplete.Template.FindName("FocusCapsule", noteComplete);
        var noteCompleteRing = noteComplete.Template.FindName("FocusRing", noteComplete) as Border;
        var noteCompleteInteraction = (FrameworkElement)noteComplete.Template.FindName("InteractionSurface", noteComplete);
        var noteCompleteIconShapes = VisualDescendants<System.Windows.Shapes.Shape>(noteComplete).ToArray();
        var noteOpenSource = FindEntryButton(noteRow, "打开")!;
        noteOpenSource.ApplyTemplate();
        var noteOpenSourceSurface = (Border)noteOpenSource.Template.FindName("Surface", noteOpenSource);
        var noteOpenSourceFocusCapsule = (Border)noteOpenSource.Template.FindName("FocusCapsule", noteOpenSource);
        var noteOpenSourceRing = noteOpenSource.Template.FindName("FocusRing", noteOpenSource) as Border;
        var noteOpenSourceInteraction = (FrameworkElement)noteOpenSource.Template.FindName("InteractionSurface", noteOpenSource);
        var noteOpenSourceIcon = VisualDescendants<System.Windows.Shapes.Path>(noteOpenSource).Single();
        var countdownSnooze = FindEntryButton(countdownRow, "稍后提醒：")!;
        countdownSnooze.ApplyTemplate();
        var countdownSnoozeSurface = (Border)countdownSnooze.Template.FindName("Surface", countdownSnooze);
        var disabledNoteKey = new ActiveReminderOccurrenceKey(
            "identity-disabled-note-rule",
            new DateTimeOffset(2031, 12, 25, 3, 0, 0, TimeSpan.Zero));
        window.AddEntry(new ReminderCenterItem(
            disabledNoteKey,
            new NoteRecord(
                "identity-disabled-note",
                "高对比禁用幽灵按钮探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            2,
            0));
        window.ShowDeliveryFailure(disabledNoteKey);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();
        var disabledNoteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == disabledNoteKey);
        var disabledComplete = FindEntryButton(disabledNoteRow, "完成便签：")!;
        disabledComplete.ApplyTemplate();
        var disabledCompleteSurface = (Border)disabledComplete.Template.FindName("Surface", disabledComplete);
        var disabledCompleteIconShapes = VisualDescendants<System.Windows.Shapes.Shape>(disabledComplete).ToArray();
        var countBadge = VisualDescendants<Border>(window).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderCenterCountBadge");
        var countText = (TextBlock)countBadge.Child;
        var minimize = VisualDescendants<Button>(window).Single(button =>
            AutomationProperties.GetAutomationId(button) == "ReminderCenterMinimizeToTaskbar");
        minimize.ApplyTemplate();
        var minimizeSurface = (Border)minimize.Template.FindName("Surface", minimize);
        var minimizeIcon = VisualDescendants<System.Windows.Shapes.Path>(minimize).Single();

        static bool HasSolidColor(Brush? brush, Color expected) =>
            brush is SolidColorBrush solid && solid.Color == expected;

        try
        {
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(hcPalette);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                var ghostRestingMatches =
                    hcPalette.Window != hcPalette.Control &&
                    HasSolidColor(noteCompleteSurface.Background, hcPalette.Window) &&
                    HasSolidColor(noteCompleteSurface.BorderBrush, hcPalette.WindowText) &&
                    HasSolidColor(noteComplete.Foreground, hcPalette.WindowText) &&
                    noteCompleteIconShapes.Length == 2 &&
                    noteCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, hcPalette.WindowText)) &&
                    HasSolidColor(noteOpenSourceSurface.Background, hcPalette.Window) &&
                    HasSolidColor(noteOpenSourceSurface.BorderBrush, hcPalette.WindowText) &&
                    HasSolidColor(noteOpenSource.Foreground, hcPalette.WindowText) &&
                    HasSolidColor(noteOpenSourceIcon.Stroke, hcPalette.WindowText) &&
                    !disabledComplete.IsEnabled &&
                    HasSolidColor(disabledCompleteSurface.Background, hcPalette.Control) &&
                    HasSolidColor(disabledCompleteSurface.BorderBrush, hcPalette.GrayText) &&
                    HasSolidColor(disabledComplete.Foreground, hcPalette.GrayText) &&
                    disabledCompleteIconShapes.Length == 2 &&
                    disabledCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, hcPalette.GrayText));

                var ghostHoverMatches = true;
                using (var animScope = ApplicationTheme.HasAnimationPreferenceOverrideForValidation
                           ? null
                           : ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    foreach (var (ghostBtn, ghostSurface, ghostInteraction) in new[]
                             {
                                 (noteComplete, noteCompleteSurface, noteCompleteInteraction),
                                 (noteOpenSource, noteOpenSourceSurface, noteOpenSourceInteraction)
                             })
                    {
                        try
                        {
                            MotionBehavior.SetInputForValidation(ghostInteraction, isMouseOver: true, isPressed: false);
                            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                            window.UpdateLayout();
                            ghostHoverMatches &=
                                HasSolidColor(ghostSurface.Background, hcPalette.Window) &&
                                !HasSolidColor(ghostSurface.Background, hcPalette.Control) &&
                                HasSolidColor(ghostSurface.BorderBrush, hcPalette.Highlight) &&
                                HasSolidColor(ghostBtn.Foreground, hcPalette.WindowText);
                        }
                        finally
                        {
                            MotionBehavior.ClearInputForValidation(ghostInteraction);
                            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                            window.UpdateLayout();
                        }
                    }
                }

                var scroller = VisualDescendants<ScrollViewer>(window)
                    .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
                var originalScrollOffset = scroller.VerticalOffset;
                var ghostKeyboardFocusMatches = true;
                foreach (var (ghostBtn, ghostSurface, ghostCapsule, ghostRing) in new[]
                         {
                             (noteComplete, noteCompleteSurface, noteCompleteFocusCapsule, noteCompleteRing),
                             (noteOpenSource, noteOpenSourceSurface, noteOpenSourceFocusCapsule, noteOpenSourceRing)
                         })
                {
                    try
                    {
                        window.Activate();
                        Keyboard.Focus(ghostBtn);
                        FocusVisualState.SetIsKeyboardFocusVisible(ghostBtn, true);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        window.UpdateLayout();
                        ghostKeyboardFocusMatches &=
                            HasSolidColor(ghostSurface.Background, hcPalette.Window) &&
                            !HasSolidColor(ghostSurface.Background, hcPalette.Control) &&
                            HasSolidColor(ghostCapsule.Background, hcPalette.Window) &&
                            !HasSolidColor(ghostCapsule.Background, hcPalette.Control) &&
                            HasSolidColor(ghostCapsule.BorderBrush, hcPalette.Highlight) &&
                            ghostRing is not null &&
                            HasSolidColor(ghostRing.BorderBrush, hcPalette.Highlight) &&
                            ghostRing.BorderThickness == new Thickness(2) &&
                            HasSolidColor(ghostBtn.Foreground, hcPalette.WindowText);
                    }
                    finally
                    {
                        FocusVisualState.SetIsKeyboardFocusVisible(ghostBtn, false);
                        Keyboard.ClearFocus();
                        scroller.ScrollToVerticalOffset(originalScrollOffset);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        window.UpdateLayout();
                    }
                }

                var ghostContrastMatches = ghostRestingMatches && ghostHoverMatches && ghostKeyboardFocusMatches;

                if (!ghostContrastMatches ||
                    !HasSolidColor(window.Background, hcPalette.Window) ||
                    !HasSolidColor(surface.Background, hcPalette.Window) ||
                    !HasSolidColor(countBadge.Background, hcPalette.Window) ||
                    !HasSolidColor(countBadge.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(countText.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(minimizeSurface.Background, hcPalette.Window) ||
                    !HasSolidColor(minimizeSurface.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(minimize.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(minimizeIcon.Stroke, hcPalette.WindowText) ||
                    !HasSolidColor(noteRow.Background, hcPalette.Window) ||
                    !HasSolidColor(noteRow.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(countdownRow.Background, hcPalette.Window) ||
                    !HasSolidColor(countdownRow.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteDivider.Background, hcPalette.WindowText) ||
                    !HasSolidColor(countdownDivider.Background, hcPalette.WindowText) ||
                    !HasSolidColor(noteIconBlock.Background, hcPalette.Window) ||
                    !HasSolidColor(noteIconBlock.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteIconPath.Stroke, hcPalette.WindowText) ||
                    !HasSolidColor(countdownIconBlock.Background, hcPalette.Window) ||
                    !HasSolidColor(countdownIconBlock.BorderBrush, hcPalette.Highlight) ||
                    !HasSolidColor(countdownIconPath.Stroke, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledgeSurface.Background, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledgeSurface.BorderBrush, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledge.Foreground, hcPalette.HighlightText) ||
                    !HasSolidColor(noteSnoozeSurface.Background, hcPalette.Window) ||
                    !HasSolidColor(noteSnoozeSurface.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteSnooze.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(countdownSnoozeSurface.Background, hcPalette.Control) ||
                    !HasSolidColor(countdownSnoozeSurface.BorderBrush, hcPalette.GrayText) ||
                    !HasSolidColor(countdownSnooze.Foreground, hcPalette.GrayText))
                {
                    return false;
                }
            }

            window.SetDeliveryReady(countdownKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            return HasSolidColor(window.Background, Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF)) &&
                   HasSolidColor(surface.Background, Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF)) &&
                   HasSolidColor(countBadge.Background, Color.FromArgb(0xFF, 0xFE, 0xF0, 0xF1)) &&
                   HasSolidColor(countBadge.BorderBrush, Color.FromArgb(0xFF, 0xF6, 0xDF, 0xD3)) &&
                   HasSolidColor(countText.Foreground, Color.FromArgb(0xFF, 0x3B, 0x19, 0x0D)) &&
                   minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(minimize.Foreground, Color.FromArgb(0xFF, 0x6B, 0x4A, 0x3C)) &&
                   HasSolidColor(minimizeIcon.Stroke, Color.FromArgb(0xFF, 0x6B, 0x4A, 0x3C)) &&
                   noteCompleteSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   noteCompleteSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(noteComplete.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   noteCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A))) &&
                   noteOpenSourceSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   noteOpenSourceSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(noteOpenSource.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   HasSolidColor(noteOpenSourceIcon.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   disabledCompleteSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   disabledCompleteSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(disabledComplete.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   disabledCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A))) &&
                   HasSolidColor(noteRow.Background, Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA)) &&
                   HasSolidColor(noteRow.BorderBrush, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(countdownRow.Background, Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA)) &&
                   HasSolidColor(countdownRow.BorderBrush, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(noteDivider.Background, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(countdownDivider.Background, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(noteIconBlock.Background, Color.FromArgb(0xFF, 0xFE, 0xD6, 0x7F)) &&
                   HasSolidColor(noteIconBlock.BorderBrush, Color.FromArgb(0xFF, 0xF6, 0xD9, 0xB2)) &&
                   HasSolidColor(noteIconPath.Stroke, Color.FromArgb(0xFF, 0xAD, 0x4A, 0x10)) &&
                   HasSolidColor(countdownIconBlock.Background, Color.FromArgb(0xFF, 0xFE, 0xF0, 0xF1)) &&
                   HasSolidColor(countdownIconBlock.BorderBrush, Color.FromArgb(0xFF, 0xC3, 0x39, 0x57)) &&
                   HasSolidColor(countdownIconPath.Stroke, Color.FromArgb(0xFF, 0xC3, 0x39, 0x57)) &&
                   noteAcknowledgeSurface.Background is LinearGradientBrush { IsFrozen: true, GradientStops.Count: 2 } restoredGradient &&
                   restoredGradient.GradientStops[0].Color == Color.FromArgb(0xFF, 0xBD, 0x40, 0x5C) &&
                   restoredGradient.GradientStops[1].Color == Color.FromArgb(0xFF, 0xC3, 0x39, 0x57) &&
                   HasSolidColor(noteSnoozeSurface.Background, Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5)) &&
                   HasSolidColor(noteSnoozeSurface.BorderBrush, Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0)) &&
                   HasSolidColor(countdownSnoozeSurface.Background, Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5)) &&
                   HasSolidColor(countdownSnoozeSurface.BorderBrush, Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0));
        }
        finally
        {
            window.RemoveEntry(disabledNoteKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool VerifyReminderCenterHeaderCountPillAndGhostMinimize(
        ReminderCenterWindow window,
        Border surface)
    {
        var pinkTintSoft = Application.Current.FindResource("PinkTintSoftBrush");
        var peachLine = Application.Current.FindResource("PeachLineBrush");
        var inkBrush = Application.Current.FindResource("InkBrush");
        var bodyBrush = Application.Current.FindResource("BodyBrush");
        var secondaryCapsule = Application.Current.FindResource("SecondaryCapsuleBrush");
        var secondaryCapsuleBorder = Application.Current.FindResource("SecondaryCapsuleBorderBrush");
        var hoverFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        var activeBrush = Application.Current.FindResource("ActiveBrush");

        var heading = VisualDescendants<TextBlock>(window.DragHeader)
            .Single(text => string.Equals(text.Text, "提醒中心", StringComparison.Ordinal));
        var countBadge = VisualDescendants<Border>(window.DragHeader).SingleOrDefault(border =>
            string.Equals(AutomationProperties.GetAutomationId(border), "ReminderCenterCountBadge", StringComparison.Ordinal));
        Must(
            countBadge is not null &&
            !countBadge.Focusable &&
            countBadge.Margin == new Thickness(10, 0, 0, 0) &&
            countBadge.Padding == new Thickness(9, 2, 9, 2) &&
            countBadge.CornerRadius == new CornerRadius(9) &&
            countBadge.BorderThickness == new Thickness(1) &&
            ReferenceEquals(countBadge.Background, pinkTintSoft) &&
            ReferenceEquals(countBadge.BorderBrush, peachLine),
            "#373：顶栏待处理数量未封装入 ReminderCenterCountBadge 圆角计数胶囊（左外边距 10、内边距 9x2、圆角 9、柔粉底配 1 DIP 暖边）。");
        var countText = countBadge!.Child as TextBlock;
        Must(
            countText is not null &&
            Math.Abs(countText.FontSize - 13) <= 0.01 &&
            countText.FontWeight == FontWeights.SemiBold &&
            ReferenceEquals(countText.Foreground, inkBrush) &&
            Typography.GetNumeralAlignment(countText) == FontNumeralAlignment.Tabular &&
            countText.TextWrapping == TextWrapping.NoWrap &&
            string.Equals(countText.Text, "2 条", StringComparison.Ordinal) &&
            string.Equals(AutomationProperties.GetName(countText), "共 2 条提醒", StringComparison.Ordinal) &&
            ApplicationTheme.MeetsContrast(countBadge.Background, countText.Foreground, 4.5),
            "#373：计数胶囊内部文字未采用 13 DIP 半粗体、深暖墨前景、表格数字对齐与单行不换行，或计数与无障碍名称绑定缺失。");

        var acknowledgeAll = VisualDescendants<Button>(window.DragHeader).SingleOrDefault(button =>
            string.Equals(AutomationProperties.GetAutomationId(button), "ReminderCenterAcknowledgeAll", StringComparison.Ordinal));
        Must(
            acknowledgeAll is not null &&
            Math.Abs(acknowledgeAll.MinHeight - 34) <= 0.01 &&
            acknowledgeAll.ActualHeight >= 33.9 &&
            acknowledgeAll.Padding == new Thickness(11, 0, 11, 0) &&
            ReferenceEquals(acknowledgeAll.Background, secondaryCapsule) &&
            ReferenceEquals(acknowledgeAll.BorderBrush, secondaryCapsuleBorder) &&
            ButtonHasIconAndText(acknowledgeAll, "全部知道了"),
            "#373：顶栏「全部知道了」未收敛为最小高度 34 DIP、水平内边距 11 DIP 的次级胶囊按钮。");

        var minimize = VisualDescendants<Button>(window.DragHeader).SingleOrDefault(button =>
            string.Equals(AutomationProperties.GetAutomationId(button), "ReminderCenterMinimizeToTaskbar", StringComparison.Ordinal));
        Must(
            minimize is not null &&
            string.Equals(AutomationProperties.GetName(minimize), "收起提醒中心到任务栏", StringComparison.Ordinal) &&
            Math.Abs(minimize.MinHeight - 34) <= 0.01 &&
            minimize.ActualHeight >= 33.9 &&
            ButtonHasIconAndText(minimize, "收起") &&
            ReferenceEquals(minimize.Foreground, bodyBrush) &&
            ApplicationTheme.MeetsContrast(surface.Background, minimize.Foreground, 4.5) &&
            ApplicationTheme.MeetsContrast(hoverFill, minimize.Foreground, 4.5),
            "#373：顶栏「收起」未重构为最小高度 34 DIP、BodyBrush 图文且对比度 >= 4.5:1 的轻量图标文字按钮。");
        var minimizeIcon = VisualDescendants<System.Windows.Shapes.Path>(minimize!).SingleOrDefault();
        Must(
            minimizeIcon is not null &&
            ReferenceEquals(minimizeIcon.Data, IconGeometries.Resolve(IconGeometries.Minimize)) &&
            ReferenceEquals(minimizeIcon.Stroke, bodyBrush),
            "#373：顶栏「收起」缺少横线矢量图标或图标未使用 BodyBrush 前景。");

        minimize!.ApplyTemplate();
        var minimizeSurface = minimize.Template?.FindName("Surface", minimize) as Border;
        var minimizeFocusCapsule = minimize.Template?.FindName("FocusCapsule", minimize) as Border;
        var minimizeFocusRing = minimize.Template?.FindName("FocusRing", minimize) as Border;
        var minimizeInteraction = minimize.Template?.FindName("InteractionSurface", minimize) as FrameworkElement;
        Must(
            minimize.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue &&
            minimize.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue &&
            minimize.Cursor == Cursors.Hand &&
            minimize.FocusVisualStyle is null &&
            minimize.Background is SolidColorBrush { Color.A: 0 } &&
            minimize.BorderBrush is SolidColorBrush { Color.A: 0 } &&
            minimize.BorderThickness == new Thickness(0) &&
            minimizeSurface is not null &&
            minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
            minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
            minimizeFocusCapsule is not null &&
            minimizeFocusRing is not null &&
            minimizeInteraction is not null,
            "#373：顶栏「收起」常态背景与边框必须全透明，且不得写入冗余本地 Cursor/FocusVisualStyle。");

        if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
        {
            using var motionTheme = new ApplicationTheme(Application.Current.Resources);
            try
            {
                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                {
                    motionTheme.Apply();
                    MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    var hoverAnimated =
                        DependencyPropertyHelper.GetValueSource(minimizeSurface!, Border.BackgroundProperty).IsAnimated &&
                        DependencyPropertyHelper.GetValueSource(minimizeSurface, Border.BorderBrushProperty).IsAnimated;
                    MotionBehavior.ClearInputForValidation(minimizeInteraction!);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    Must(hoverAnimated, "#373：顶栏「收起」指针悬停未平滑过渡暖胶囊底与细暖边。");
                }

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    motionTheme.Apply();
                    MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var hoverMatches =
                        ReferenceEquals(minimizeSurface!.Background, hoverFill) &&
                        ReferenceEquals(minimizeSurface.BorderBrush, hoverBorder) &&
                        minimizeSurface.BorderThickness == new Thickness(1);

                    MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: true);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var pressMatches =
                        ReferenceEquals(minimizeSurface.Background, pressedFill) &&
                        minimizeSurface.RenderTransform is ScaleTransform scale &&
                        Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                        Math.Abs(scale.ScaleY - 0.97) < 0.001;

                    MotionBehavior.ClearInputForValidation(minimizeInteraction!);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var restoredMatches =
                        minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
                        minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 };
                    Must(hoverMatches && pressMatches && restoredMatches,
                        "#373：顶栏「收起」悬停/按压终态或移开恢复全透明状态不符。");
                }
            }
            finally
            {
                motionTheme.Apply();
            }
        }

        bool keyboardFocusMatches;
        try
        {
            window.Activate();
            Keyboard.Focus(minimize);
            FocusVisualState.SetIsKeyboardFocusVisible(minimize, true);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            keyboardFocusMatches =
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(minimize) &&
                ReferenceEquals(minimizeFocusRing!.BorderBrush, activeBrush) &&
                minimizeFocusRing.BorderThickness == new Thickness(2) &&
                ReferenceEquals(minimizeFocusCapsule!.Background, hoverFill) &&
                ReferenceEquals(minimizeFocusCapsule.BorderBrush, hoverBorder) &&
                minimizeFocusCapsule.BorderThickness == new Thickness(1);
        }
        finally
        {
            FocusVisualState.SetIsKeyboardFocusVisible(minimize, false);
            Keyboard.ClearFocus();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }
        Must(keyboardFocusMatches,
            "#373：顶栏「收起」键盘聚焦未同时浮现暖胶囊底与细暖边并点亮单层 2 DIP ActiveBrush 焦点环。");

        var originalHeaderWidth = window.Width;
        try
        {
            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                var header = window.DragHeader;
                Rect HeaderRect(FrameworkElement element) =>
                    new(element.TranslatePoint(new Point(0, 0), header), new Size(element.ActualWidth, element.ActualHeight));
                var headingRect = HeaderRect(heading);
                var badgeRect = HeaderRect(countBadge);
                var ackRect = HeaderRect(acknowledgeAll!);
                var minRect = HeaderRect(minimize);
                var centerY = (headingRect.Top + headingRect.Bottom) / 2;
                var sameLineAndNoOverlap =
                    Math.Abs(window.ActualWidth - width) <= 1.0 &&
                    headingRect.Left >= -0.5 &&
                    headingRect.Right <= badgeRect.Left - 8.5 &&
                    badgeRect.Right <= ackRect.Left + 0.5 &&
                    ackRect.Right <= minRect.Left - 4.0 &&
                    minRect.Right <= header.ActualWidth + 0.5 &&
                    new[] { badgeRect, ackRect, minRect }.All(rect =>
                        Math.Abs(((rect.Top + rect.Bottom) / 2) - centerY) <= 2.0);
                var noTextClipped = new[]
                    {
                        (Container: (FrameworkElement)header, Text: heading),
                        (Container: countBadge, Text: countText!),
                        (Container: acknowledgeAll!, Text: VisualDescendants<TextBlock>(acknowledgeAll!).Single()),
                        (Container: minimize, Text: VisualDescendants<TextBlock>(minimize).Single())
                    }
                    .All(pair =>
                    {
                        var origin = pair.Text.TranslatePoint(new Point(0, 0), pair.Container);
                        return pair.Text.ActualWidth > 0 &&
                               pair.Text.ActualHeight > 0 &&
                               origin.X >= -0.5 &&
                               origin.Y >= -0.5 &&
                               origin.X + pair.Text.ActualWidth <= pair.Container.ActualWidth + 0.5 &&
                               origin.Y + pair.Text.ActualHeight <= pair.Container.ActualHeight + 0.5;
                    });
                Must(sameLineAndNoOverlap && noTextClipped,
                    $"#373：宽度 {width:0} DIP 下顶栏标题、计数胶囊、全部知道了与收起按钮出现重叠或裁切：" +
                    $"heading={headingRect}, badge={badgeRect}, ack={ackRect}, min={minRect}, headerWidth={header.ActualWidth:0.##}。");
            }
        }
        finally
        {
            window.Width = originalHeaderWidth;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }

        static MouseButtonEventArgs CreateHeaderMouseDown() =>
            new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent
            };
        var dragBefore = window.NativeWindowDragRequestCount;
        window.DragHeader.RaiseEvent(CreateHeaderMouseDown());
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(window.NativeWindowDragRequestCount == dragBefore + 1, "#373：顶栏空白处拖拽未正常生效。");

        acknowledgeAll!.RaiseEvent(CreateHeaderMouseDown());
        VisualDescendants<TextBlock>(acknowledgeAll).Single().RaiseEvent(CreateHeaderMouseDown());
        minimize.RaiseEvent(CreateHeaderMouseDown());
        VisualDescendants<TextBlock>(minimize).Single().RaiseEvent(CreateHeaderMouseDown());
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(window.NativeWindowDragRequestCount == dragBefore + 1,
            "#373：点击顶栏「全部知道了」或「收起」按钮误触发了窗口拖拽。");

        var originalWindowState = window.WindowState;
        try
        {
            minimize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            Must(window.WindowState == WindowState.Minimized, "#373：点击顶栏「收起」按钮未将窗口最小化。");
        }
        finally
        {
            window.WindowState = originalWindowState;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }
        return true;
    }

    private static bool VerifyReminderCenterSharedLeftAxisAndScheduleWrapping(ReminderCenterWindow window)
    {
        const string longTitle =
            "这是一条用于验证提醒中心共同左轴与计划时间流式换行的超长便签正文标题，确保超过两行折叠阈值并挂载展开全文按钮以完成七要素同轴核验";
        var longKey = new ActiveReminderOccurrenceKey(
            "identity-long-axis-rule",
            new DateTimeOffset(2031, 4, 5, 1, 30, 0, TimeSpan.Zero));
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        var originalWidth = window.Width;
        var originalScrollOffset = scroller.VerticalOffset;
        window.AddEntry(new ReminderCenterItem(
            longKey,
            new NoteRecord(
                "identity-long-axis-note",
                longTitle,
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            2,
            0));
        try
        {
            window.SetDeliveryReady(longKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            var row = VisualDescendants<Border>(window).Single(border =>
                border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == longKey);
            var snoozeButton = FindEntryButton(row, "稍后提醒：")
                ?? throw new InvalidOperationException("#373：缺少稍后提醒按钮。");
            var snoozeMenu = snoozeButton.ContextMenu
                ?? throw new InvalidOperationException("#373：缺少稍后提醒菜单。");
            ValidationExercises.SelectReminderSnoozeMenuItem(window, snoozeButton, snoozeMenu, ReminderSnoozeOption.Custom);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            var sourceLabel = VisualDescendants<TextBlock>(row)
                .Single(text => string.Equals(text.Text, "便签", StringComparison.Ordinal));
            var title = VisualDescendants<TextBlock>(row)
                .Single(text => string.Equals(text.Text, longTitle, StringComparison.Ordinal));
            var disclosure = VisualDescendants<Button>(row).SingleOrDefault(button =>
                string.Equals(AutomationProperties.GetAutomationId(button), "ReminderEntryTitleDisclosure", StringComparison.Ordinal));
            var scheduleFlow = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryScheduleFlow", StringComparison.Ordinal));
            var moment = VisualDescendants<TextBlock>(scheduleFlow).Single(text =>
                string.Equals(AutomationProperties.GetAutomationId(text), "ReminderEntryScheduledMoment", StringComparison.Ordinal));
            var zone = VisualDescendants<TextBlock>(scheduleFlow).Single(text =>
                string.Equals(AutomationProperties.GetAutomationId(text), "ReminderEntryScheduledTimeZone", StringComparison.Ordinal));
            var primaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryActionsPrimaryRow", StringComparison.Ordinal));
            var secondaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryActionsSecondaryRow", StringComparison.Ordinal));
            var customPanel = VisualDescendants<StackPanel>(row).SingleOrDefault(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryCustomSnoozePanel", StringComparison.Ordinal));
            Must(disclosure is { IsVisible: true } && customPanel is { IsVisible: true },
                "#373：长标题展开按钮或自定义稍后表单未可见挂载。");

            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                double LeftInWindow(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), window).X;
                var axisXs = new (string Name, double X)[]
                {
                    ("source", LeftInWindow(sourceLabel)),
                    ("title", LeftInWindow(title)),
                    ("disclosure", LeftInWindow(disclosure!)),
                    ("scheduleFlow", LeftInWindow(scheduleFlow)),
                    ("moment", LeftInWindow(moment)),
                    ("primaryRow", LeftInWindow(primaryActions)),
                    ("primaryFirst", LeftInWindow((FrameworkElement)primaryActions.Children[0])),
                    ("secondaryRow", LeftInWindow(secondaryActions)),
                    ("secondaryFirst", LeftInWindow((FrameworkElement)secondaryActions.Children[0])),
                    ("customPanel", LeftInWindow(customPanel!))
                };
                var minX = axisXs.Min(item => item.X);
                var maxX = axisXs.Max(item => item.X);
                Must(maxX - minX <= 0.5,
                    $"#373：宽度 {width:0} DIP 下来源类别、正文标题、长标题展开按钮、计划时间行、两行动作组及自定义稍后表单未共享同一内容左轴（偏差 {maxX - minX:0.###} > 0.5 DIP）：" +
                    string.Join(", ", axisXs.Select(item => $"{item.Name}={item.X:0.##}")));

                var momentOrigin = moment.TranslatePoint(new Point(0, 0), scheduleFlow);
                var zoneOrigin = zone.TranslatePoint(new Point(0, 0), scheduleFlow);
                if (Math.Abs(width - 460) < 0.1)
                {
                    Must(Math.Abs(momentOrigin.Y - zoneOrigin.Y) <= 0.5 &&
                         zoneOrigin.X >= momentOrigin.X + moment.ActualWidth - 0.5,
                        $"#373：460 DIP 下原计划时刻与（北京时间）未自然同行：moment=({momentOrigin.X:0.##},{momentOrigin.Y:0.##},{moment.ActualWidth:0.##}), " +
                        $"zone=({zoneOrigin.X:0.##},{zoneOrigin.Y:0.##},{zone.ActualWidth:0.##}), flowWidth={scheduleFlow.ActualWidth:0.##}。");
                }
                else
                {
                    Must(zoneOrigin.Y > momentOrigin.Y + 0.5 &&
                         Math.Abs(LeftInWindow(zone) - LeftInWindow(sourceLabel)) <= 0.5,
                        $"#373：400 DIP 下（北京时间）未整段换入次行左对齐：moment=({momentOrigin.X:0.##},{momentOrigin.Y:0.##},{moment.ActualWidth:0.##}), " +
                        $"zone=({zoneOrigin.X:0.##},{zoneOrigin.Y:0.##},{zone.ActualWidth:0.##}), flowWidth={scheduleFlow.ActualWidth:0.##}。");
                }
            }

            return true;
        }
        finally
        {
            window.RemoveEntry(longKey);
            window.Width = originalWidth;
            scroller.ScrollToVerticalOffset(originalScrollOffset);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }
    }

    private static bool VerifyReminderCenterCompactPrimaryGhostSecondaryAndTwoCardCapacity(
        ReminderCenterWindow window,
        Border surface,
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey)
    {
        var noteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == noteKey);
        var countdownRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == countdownKey);
        var inlineEditBrush = (SolidColorBrush)Application.Current.FindResource("InlineActionEditBrush");
        var overlayHover = (SolidColorBrush)Application.Current.FindResource("OverlayHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        var activeBrush = Application.Current.FindResource("ActiveBrush");

        // 1. 送达确认前：知道了、稍后提醒、完成便签处于禁用且完成便签降透；打开来源可用且可聚焦，Esc 落到打开来源。
        var noteAck = FindEntryButton(noteRow, "知道了：")!;
        var noteSnooze = FindEntryButton(noteRow, "稍后提醒：")!;
        var noteComplete = FindEntryButton(noteRow, "完成便签：")!;
        var noteOpenSource = FindEntryButton(noteRow, "打开便签来源：")!;
        var countdownOpenSource = FindEntryButton(countdownRow, "打开倒计时来源：")!;
        Must(
            !noteAck.IsEnabled &&
            !noteSnooze.IsEnabled &&
            !noteComplete.IsEnabled &&
            noteOpenSource.IsEnabled &&
            noteOpenSource.Focusable &&
            noteOpenSource.IsTabStop,
            "#374：送达确认前必须禁用知道了、稍后提醒与完成便签，并保持打开来源可用且可聚焦。");
        var scroller = VisualDescendants<ScrollViewer>(window)
            .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
        var originalScrollOffset = scroller.VerticalOffset;
        try
        {
            window.Activate();
            Keyboard.ClearFocus();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            WindowValidationInput.RaiseKey(window, Key.Escape);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            Must(
                ReferenceEquals(Keyboard.FocusedElement, noteOpenSource),
                $"#374：知道了被禁用时按 Esc 必须将焦点移至首条目的打开来源，实际焦点为 {Keyboard.FocusedElement}。");

            // 2. 确认首条便签送达后：Esc 移至首条目知道了；连续 Tab 顺序覆盖两行动作。
            window.SetDeliveryReady(noteKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            WindowValidationInput.RaiseKey(window, Key.Escape);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            Must(
                ReferenceEquals(Keyboard.FocusedElement, noteAck),
                $"#374：知道了可用时按 Esc 必须将焦点移至首条目的知道了，实际焦点为 {Keyboard.FocusedElement}。");
            var tabNext = new TraversalRequest(FocusNavigationDirection.Next);
            Must(
                noteAck.MoveFocus(tabNext) &&
                ReferenceEquals(Keyboard.FocusedElement, noteSnooze) &&
                noteSnooze.MoveFocus(tabNext) &&
                ReferenceEquals(Keyboard.FocusedElement, noteComplete) &&
                noteComplete.MoveFocus(tabNext) &&
                ReferenceEquals(Keyboard.FocusedElement, noteOpenSource),
                "#374：便签提醒两行动作（含第二行幽灵按钮）未保持条目内连续 Tab 顺序。");
        }
        finally
        {
            Keyboard.ClearFocus();
            scroller.ScrollToVerticalOffset(originalScrollOffset);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }

        // 3. 第一行紧凑主次按钮（34 DIP）与收紧后的纵向间距（5 / 5 / 8 DIP）。
        foreach (var (row, isNote) in new[] { (noteRow, true), (countdownRow, false) })
        {
            var title = VisualDescendants<TextBlock>(row).Single(text =>
                text.Text == (isNote ? "视觉标识探针便签" : "视觉标识探针倒计时"));
            var scheduleFlow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryScheduleFlow");
            var primaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsPrimaryRow");
            var secondaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsSecondaryRow");
            var ack = FindEntryButton(row, "知道了：")!;
            var snooze = FindEntryButton(row, "稍后提醒：")!;
            Must(
                title.Margin == new Thickness(0, 5, 0, 0) &&
                Math.Abs(scheduleFlow.Margin.Top - 5) <= 0.01 &&
                primaryRow.Margin == new Thickness(0, 8, 0, 0) &&
                Math.Abs(secondaryRow.Margin.Top - 8) <= 0.01,
                $"#374：卡片内部纵向间距未收紧为标题 5、计划时间 5、第一行 8、第二行 8 DIP：" +
                $"title={title.Margin}, schedule={scheduleFlow.Margin}, primary={primaryRow.Margin}, secondary={secondaryRow.Margin}。");
            Must(
                Math.Abs(ack.MinHeight - 34) <= 0.01 &&
                ack.ActualHeight >= 33.9 && ack.ActualHeight <= 34.5 &&
                Math.Abs(ack.MinWidth - 84) <= 0.01 &&
                ack.Padding == new Thickness(10, 0, 10, 0) &&
                Math.Abs(ack.Margin.Right - 8) <= 0.01 &&
                Math.Abs(snooze.MinHeight - 34) <= 0.01 &&
                snooze.ActualHeight >= 33.9 && snooze.ActualHeight <= 34.5 &&
                Math.Abs(snooze.MinWidth - 108) <= 0.01 &&
                snooze.Padding == new Thickness(10, 0, 10, 0),
                $"#374：第一行按钮未收敛为 34 DIP 紧凑规格（知道了 MinWidth=84 Padding=10,0；稍后提醒 MinWidth=108 Padding=10,0）：" +
                $"ack=({ack.MinWidth},{ack.MinHeight},{ack.ActualHeight:0.##},{ack.Padding}), " +
                $"snooze=({snooze.MinWidth},{snooze.MinHeight},{snooze.ActualHeight:0.##},{snooze.Padding})。");
        }

        // 4. 第二行轻量幽灵图标文字按钮（30 DIP，14 x 14 等比图标，常态全透明零外框，InlineActionEditBrush >= 4.5:1，120ms 蜜桃浅底悬停 + 0.97 微缩放 + 单层 2 DIP 焦点环）。
        Must(
            FindEntryButton(countdownRow, "完成便签：") is null,
            "#374：倒计时来源不得渲染完成便签按钮。");
        Must(
            noteComplete.Content is StackPanel { Children.Count: 2 } completeContent &&
            completeContent.Children[0] is Grid { Width: 14, Height: 14 } checkCircleHost &&
            checkCircleHost.Children.OfType<System.Windows.Shapes.Ellipse>().SingleOrDefault() is { Width: 14, Height: 14, Stretch: Stretch.Uniform } &&
            checkCircleHost.Children.OfType<System.Windows.Shapes.Path>().SingleOrDefault() is
                { Stretch: Stretch.Uniform } checkTick &&
            ReferenceEquals(checkTick.Data, IconGeometries.Resolve(IconGeometries.Checkmark)) &&
            checkTick.Data.IsFrozen,
            "#374：完成便签前导图标不是 14 x 14 DIP 等比圆圈对勾图标（复用冻结 IconCheckmarkGeometry）。");

        foreach (var ghost in new[] { noteComplete, noteOpenSource, countdownOpenSource })
        {
            ghost.ApplyTemplate();
            var ghostSurface = ghost.Template?.FindName("Surface", ghost) as Border;
            var ghostFocusCapsule = ghost.Template?.FindName("FocusCapsule", ghost) as Border;
            var ghostFocusRing = ghost.Template?.FindName("FocusRing", ghost) as Border;
            var ghostInteraction = ghost.Template?.FindName("InteractionSurface", ghost) as FrameworkElement;
            var ghostLabel = VisualDescendants<TextBlock>(ghost).Single();
            var ghostShapes = VisualDescendants<System.Windows.Shapes.Shape>(ghost).ToArray();

            Must(
                Math.Abs(ghost.MinHeight - 30) <= 0.01 &&
                ghost.ActualHeight >= 29.9 && ghost.ActualHeight <= 30.5 &&
                Math.Abs(ghost.MinWidth) <= 0.01 &&
                ghost.Padding == new Thickness(8, 0, 8, 0) &&
                ghost.ReadLocalValue(FrameworkElement.CursorProperty) == DependencyProperty.UnsetValue &&
                ghost.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue &&
                ghost.Cursor == Cursors.Hand &&
                ghost.FocusVisualStyle is null &&
                ghost.Background is SolidColorBrush { Color.A: 0 } &&
                ghost.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                ghost.BorderThickness == new Thickness(0) &&
                ghostSurface is not null &&
                ghostSurface.Background is SolidColorBrush { Color.A: 0 } &&
                ghostSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                ghostFocusCapsule is not null &&
                ghostFocusRing is not null &&
                ghostInteraction is not null &&
                ReferenceEquals(ghost.Foreground, inlineEditBrush) &&
                ReferenceEquals(ghostLabel.Foreground, inlineEditBrush) &&
                ghostShapes.Length > 0 &&
                ghostShapes.All(shape => ReferenceEquals(shape.Stroke, inlineEditBrush)) &&
                ApplicationTheme.MeetsContrast(noteRow.Background, ghost.Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(surface.Background, ghost.Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(overlayHover, ghost.Foreground, 4.5),
                $"#374：第二行动作「{AutomationProperties.GetName(ghost)}」未重构为 MinHeight=30、MinWidth=0、Padding=8,0、常态全透明零外框、InlineActionEditBrush 图文（对比度 >= 4.5:1）的轻量幽灵按钮。");

            if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
            {
                using var motionTheme = new ApplicationTheme(Application.Current.Resources);
                try
                {
                    using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                    {
                        motionTheme.Apply();
                        var hoverDurationMs = Application.Current.TryFindResource("MotionHoverDuration") is Duration d && d.HasTimeSpan
                            ? d.TimeSpan.TotalMilliseconds
                            : -1;
                        Must(Math.Abs(hoverDurationMs - 120) <= 0.1, $"#374：MotionHoverDuration 应为 120ms，实际为 {hoverDurationMs}ms。");

                        MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: false);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        var hoverAnimated =
                            DependencyPropertyHelper.GetValueSource(ghostSurface!, Border.BackgroundProperty).IsAnimated &&
                            DependencyPropertyHelper.GetValueSource(ghostSurface, Border.BorderBrushProperty).IsAnimated;
                        MotionBehavior.ClearInputForValidation(ghostInteraction!);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        Must(hoverAnimated, $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」悬停未执行 120ms 平滑过渡。");
                    }

                    using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                    {
                        motionTheme.Apply();
                        MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: false);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        window.UpdateLayout();
                        var hoverMatches =
                            ReferenceEquals(ghostSurface!.Background, overlayHover) &&
                            ReferenceEquals(ghostSurface.BorderBrush, hoverBorder) &&
                            ghostSurface.BorderThickness == new Thickness(1);

                        MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: true);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        window.UpdateLayout();
                        var pressMatches =
                            ReferenceEquals(ghostSurface.Background, pressedFill) &&
                            ghostSurface.RenderTransform is ScaleTransform scale &&
                            Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                            Math.Abs(scale.ScaleY - 0.97) < 0.001;

                        MotionBehavior.ClearInputForValidation(ghostInteraction!);
                        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                        window.UpdateLayout();
                        var restoredMatches =
                            ghostSurface.Background is SolidColorBrush { Color.A: 0 } &&
                            ghostSurface.BorderBrush is SolidColorBrush { Color.A: 0 };
                        Must(hoverMatches && pressMatches && restoredMatches,
                            $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」悬停 OverlayHoverBrush+1 DIP 细暖边、按压 0.97 微缩放或恢复全透明状态不符。");
                    }
                }
                finally
                {
                    motionTheme.Apply();
                }
            }

            var ghostOriginalOffset = scroller.VerticalOffset;
            bool focusMatches;
            try
            {
                Keyboard.Focus(ghost);
                FocusVisualState.SetIsKeyboardFocusVisible(ghost, true);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                focusMatches =
                    KeyboardFocusPolicy.KeyboardFocusDrawnOnce(ghost) &&
                    ReferenceEquals(ghostFocusRing!.BorderBrush, activeBrush) &&
                    ghostFocusRing.BorderThickness == new Thickness(2) &&
                    ReferenceEquals(ghostFocusCapsule!.Background, overlayHover) &&
                    ReferenceEquals(ghostFocusCapsule.BorderBrush, hoverBorder) &&
                    ghostFocusCapsule.BorderThickness == new Thickness(1);
            }
            finally
            {
                FocusVisualState.SetIsKeyboardFocusVisible(ghost, false);
                Keyboard.ClearFocus();
                scroller.ScrollToVerticalOffset(ghostOriginalOffset);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
            }
            Must(focusMatches,
                $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」键盘聚焦未点亮单层 2 DIP ActiveBrush 焦点环与柔和蜜桃浅底胶囊。");
        }

        // 5. 460 DIP 与 400 DIP 宽度下便签与倒计时两行按钮均恰为两行、互不重叠不裁切，倒计时仅渲染打开来源且紧贴左轴。
        var originalTwoRowWidth = window.Width;
        try
        {
            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                foreach (var (row, isNote) in new[] { (noteRow, true), (countdownRow, false) })
                {
                    var primaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                        AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsPrimaryRow");
                    var secondaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                        AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsSecondaryRow");
                    var contentPanel = (Panel)primaryRow.Parent;
                    Rect InContent(FrameworkElement element) =>
                        new(element.TranslatePoint(new Point(0, 0), contentPanel), new Size(element.ActualWidth, element.ActualHeight));

                    var p0 = InContent((FrameworkElement)primaryRow.Children[0]);
                    var p1 = InContent((FrameworkElement)primaryRow.Children[1]);
                    var s0 = InContent((FrameworkElement)secondaryRow.Children[0]);
                    Must(
                        Math.Abs(p0.Left) <= 0.5 &&
                        Math.Abs(p0.Top - p1.Top) <= 1.0 &&
                        p0.Right <= p1.Left + 0.5 &&
                        p1.Right <= contentPanel.ActualWidth + 0.5 &&
                        s0.Top >= Math.Max(p0.Bottom, p1.Bottom) - 0.5 &&
                        Math.Abs(s0.Left) <= 0.5 &&
                        s0.Right <= contentPanel.ActualWidth + 0.5,
                        $"#374：宽度 {width:0} DIP 下提醒操作区第一行或第二行首项出现折行、重叠、裁切或脱离左轴。");
                    if (isNote)
                    {
                        var s1 = InContent((FrameworkElement)secondaryRow.Children[1]);
                        Must(
                            secondaryRow.Children.Count == 2 &&
                            Math.Abs(s0.Top - s1.Top) <= 1.0 &&
                            s0.Right <= s1.Left + 0.5 &&
                            s1.Right <= contentPanel.ActualWidth + 0.5,
                            $"#374：宽度 {width:0} DIP 下便签第二行两个幽灵按钮发生折行、重叠或裁切：s0={s0}, s1={s1}, contentW={contentPanel.ActualWidth:0.##}。");
                    }
                    else
                    {
                        Must(
                            secondaryRow.Children.Count == 1 &&
                            Math.Abs(secondaryRow.ActualWidth - s0.Width) <= 0.5 &&
                            s0.Width < contentPanel.ActualWidth - 1.0,
                            $"#374：宽度 {width:0} DIP 下倒计时第二行未仅渲染打开来源或发生了居中/拉伸：rowW={secondaryRow.ActualWidth:0.##}, btn={s0}。");
                    }
                }
            }
        }
        finally
        {
            window.Width = originalTwoRowWidth;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }

        // 6. 默认 460 x 520 DIP 窗口装入三条标准单行标题便签来源提醒条目时，首屏完整容纳前两张卡片（无纵向裁切）并自然露出第三张卡片顶缘。
        var capacityFailures = new List<string>();
        var capacityPaletteSubscribersBefore = CountPaletteChangedSubscribers();
        var capacityWindow = new ReminderCenterWindow();
        PrepareOffscreen(capacityWindow);
        try
        {
            for (var index = 0; index < 3; index++)
            {
                var itemKey = new ActiveReminderOccurrenceKey(
                    $"capacity-note-rule-{index}",
                    new DateTimeOffset(2031, 12, 25, 1, index, 0, TimeSpan.Zero));
                capacityWindow.AddEntry(new ReminderCenterItem(
                    itemKey,
                    new NoteRecord(
                        $"capacity-note-{index}",
                        $"核对本周例会纪要第 {index + 1} 项",
                        "2031-12-25",
                        false,
                        Array.Empty<string>(),
                        NoReminder.Instance),
                    index,
                    0));
                capacityWindow.SetDeliveryReady(itemKey);
            }

            capacityWindow.Show();
            Settle(capacityWindow);
            VerifyThreeEntryTwoCardFirstScreenCapacity(capacityWindow, capacityFailures);
        }
        finally
        {
            CloseAndVerifyUnloaded(capacityWindow, capacityPaletteSubscribersBefore, "TwoCardCapacityProbe", capacityFailures);
        }

        Must(capacityFailures.Count == 0, $"#374：{string.Join(" | ", capacityFailures)}");
        return true;
    }

    private static bool VerifyReminderCenterOutsetScrollRailAndRightAxisLock()
    {
        var rightAxisFailures = new List<string>();
        var baseUtc = new DateTimeOffset(2031, 12, 25, 1, 0, 0, TimeSpan.Zero);
        var baselinePaletteSubscribers = CountPaletteChangedSubscribers();
        var window = new ReminderCenterWindow();
        PrepareOffscreen(window);
        try
        {
            var firstKey = new ActiveReminderOccurrenceKey("right-axis-rule-00", baseUtc);
            window.AddEntry(new ReminderCenterItem(
                firstKey,
                new NoteRecord(
                    "right-axis-note-00",
                    "验证单条无溢出与多条溢出右轴对齐第 1 项",
                    "2031-12-25",
                    false,
                    Array.Empty<string>(),
                    NoReminder.Instance),
                0,
                0));
            window.SetDeliveryReady(firstKey);
            window.Show();
            Settle(window);

            VerifyOutsetScrollRailRootMargins(window, rightAxisFailures);
            VerifySingleEntryNonOverflowRightAxis(
                window,
                checkPresenterMaskNull: false,
                rightAxisFailures,
                out var cardWidthAt460,
                out var cardWidthAt400);

            for (var index = 1; index < 12; index++)
            {
                var key = new ActiveReminderOccurrenceKey($"right-axis-rule-{index:00}", baseUtc.AddMinutes(index));
                window.AddEntry(new ReminderCenterItem(
                    key,
                    index % 3 == 0
                        ? new CountdownReminderSource(new CountdownRecord(
                            $"right-axis-countdown-{index:00}",
                            $"季度里程碑第 {index + 1} 阶段截止",
                            baseUtc.AddDays(index + 1),
                            Array.Empty<string>()))
                        : new NoteReminderSource(new NoteRecord(
                            $"right-axis-note-{index:00}",
                            $"验证多条溢出右轴对齐第 {index + 1} 项",
                            "2031-12-25",
                            false,
                            Array.Empty<string>(),
                            NoReminder.Instance)),
                    index,
                    0));
                window.SetDeliveryReady(key);
            }

            VerifyOverflowOutsetRailAndRightAxis(
                window,
                cardWidthAt460,
                cardWidthAt400,
                rightAxisFailures);
        }
        finally
        {
            CloseAndVerifyUnloaded(window, baselinePaletteSubscribers, "OutsetScrollRailProbe", rightAxisFailures);
        }

        Must(rightAxisFailures.Count == 0, $"#375：{string.Join(" | ", rightAxisFailures)}");
        return true;
    }
}
