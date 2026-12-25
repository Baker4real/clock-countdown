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

// #401（PRD #377 · 故事 25、26、33 · 稿 18、19、25）：
// 提醒中心双来源四档稍后预设、跨午夜 09:00、暮蓝/珠光局部菜单配色与高对比往返、
// 键盘跳分隔线与 Esc 返焦、首次选自定义懒展开（复用 #397 日历与 HH:mm 时间键入）、
// 400 DIP 窄宽下时区/日期/时分/确认/取消完整可读可达、非法与过去时刻就近纠错与刷新保输入、
// 防重入/重复激活单次提交、不完成便签不改基础规则，以及可控时钟完整闭环验收。
internal static class ReminderCenterSnoozePresetsAndCustomScenario
{
    private const string NoteTitle = "回家路上取冲洗好的照片。";
    private const string CountdownTitle = "插画展闭幕";
    private const string IncompleteCustomError = "请选择完整的自定义稍后日期和时间。";
    private const string NotInFutureCustomError = "自定义稍后时间必须晚于当前北京时间。";

    // 2026-07-17 16:30:00 +08:00（与稿 18 / 稿 19 一致）
    private static readonly DateTimeOffset DuskDueUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow.ToUniversalTime();
    }

    internal static void Run(ApplicationTheme theme, ICollection<string> failures)
    {
        var captureDir = CreateCaptureDirectory();
        VerifyPresetsMenuPaletteKeyboardAndLazyCustomOnBothSources(theme, captureDir, failures);
        VerifyNarrow400DipCustomFormValidationAndRefreshPreservation(theme, captureDir, failures);
        VerifyReentrancyDomainSemanticsAndControllableClockLifecycle(theme, captureDir, failures);
    }

    // AC1（稿 18、稿 25）：双来源四档预设（含跨午夜 09:00）、暮蓝/珠光菜单配色与高对比往返、
    // 触发点锚定、方向键跳分隔线、Esc 返焦，以及首次选自定义才懒展开（复用 #397 日历与 HH:mm）。
    private static void VerifyPresetsMenuPaletteKeyboardAndLazyCustomOnBothSources(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();

        // 1. 460 DIP 菜单配色、锚定、高对比往返、方向键跳分隔线、Esc 返焦与懒展开 + #397 日历复验 + 实拍（稿 18 / 稿 25）。
        var noteKey = new ActiveReminderOccurrenceKey("prd401-ac1-note", DuskDueUtc);
        var countdownKey = new ActiveReminderOccurrenceKey("prd401-ac1-cd", DuskDueUtc.AddSeconds(5));
        var center = new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 40,
            Top = 40,
            Opacity = 0.01,
            Topmost = false
        };
        ContextMenu? activeMenu = null;
        IDisposable? menuInput = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            center.AddEntry(new ReminderCenterItem(
                noteKey,
                new NoteRecord("prd401-ac1-note-rec", NoteTitle, "2026-07-17", false, [], NoReminder.Instance),
                0,
                0));
            center.AddEntry(new ReminderCenterItem(
                countdownKey,
                new CountdownReminderSource(new CountdownRecord("prd401-ac1-cd-rec", CountdownTitle, DuskDueUtc.AddDays(3), [])),
                1,
                0));
            center.Show();
            center.SetDeliveryReady(noteKey);
            center.SetDeliveryReady(countdownKey);
            center.UpdateTime(DuskDueUtc.AddMinutes(1));
            Settle(center);

            var noteRow = FindRow(center, noteKey);
            var countdownRow = FindRow(center, countdownKey);
            var noteRowInitialHeight = noteRow.ActualHeight;

            // 未点「自定义」前，双来源条目均不得预创建任何自定义表单控件，不占行高。
            Check(
                !VisualDescendants<DatePicker>(center).Any() &&
                !VisualDescendants<TextBox>(center).Any(b =>
                    AutomationProperties.GetAutomationId(b) == "ReminderEntryCustomSnoozeTime") &&
                !VisualDescendants<Button>(center).Any(b =>
                    AutomationProperties.GetAutomationId(b) is "ReminderEntryCustomSnoozeConfirm" or "ReminderEntryCustomSnoozeCancel") &&
                !VisualDescendants<FrameworkElement>(center).Any(e =>
                    AutomationProperties.GetAutomationId(e) is "ReminderEntryCustomSnoozeHeader" or "ReminderEntryCustomSnoozeTimeZone"),
                "#401 AC1：未点击「自定义」前预创建了自定义稍后表单控件。",
                failures);

            var snoozeBtn = FindByAutomationId<Button>(noteRow, "ReminderEntrySnoozeButton");
            var snoozeMenu = snoozeBtn.ContextMenu
                ?? throw new InvalidOperationException("#401 AC1：稍后按钮缺少 ContextMenu。");
            activeMenu = snoozeMenu;

            ActivateForKeyboard(center);
            Keyboard.Focus(snoozeBtn);
            Settle(center);
            WindowValidationInput.RaiseKey(snoozeBtn, Key.Enter);
            Settle(center);

            Check(
                snoozeMenu.IsOpen &&
                ReferenceEquals(snoozeMenu.PlacementTarget, snoozeBtn) &&
                snoozeMenu.Placement == PlacementMode.Bottom,
                $"#401 AC1：稍后菜单未从触发按钮下方展开：open={snoozeMenu.IsOpen}, targetMatch={ReferenceEquals(snoozeMenu.PlacementTarget, snoozeBtn)}, placement={snoozeMenu.Placement}",
                failures);

            var items = snoozeMenu.Items.OfType<MenuItem>().ToArray();
            var separator = snoozeMenu.Items.Count == 6 ? snoozeMenu.Items[4] as Separator : null;
            Check(
                items.Length == 5 &&
                items.Select(static i => i.Header as string).SequenceEqual(
                    ["10 分钟后", "30 分钟后", "1 小时后", "明天 09:00", "自定义"],
                    StringComparer.Ordinal) &&
                separator is { Focusable: false } &&
                !KeyboardNavigation.GetIsTabStop(separator),
                "#401 AC1：稍后菜单五项顺序或不可聚焦分隔线位置不符。",
                failures);

            // 暮蓝/珠光局部菜单配色与高对比往返。
            var pearl = ApplicationTheme.DayColorFor("PearlBrush");
            var edge = ApplicationTheme.DayColorFor("MainCoastEdgeBrush");
            var duskInk = ApplicationTheme.DayColorFor("DuskInkBrush");
            var mist = ApplicationTheme.DayColorFor("LavenderMistBrush");

            menuInput = WindowValidationInput.AcquireContextMenuInputForValidation(snoozeMenu);
            if (!items[0].IsKeyboardFocused)
            {
                Keyboard.Focus(snoozeMenu);
                Settle(center);
                WindowValidationInput.RaiseKey(snoozeMenu, Key.Down);
                Settle(center);
            }

            // 移到「30 分钟后」匹配稿 18 实拍高亮态。
            WindowValidationInput.RaiseKey(items[0], Key.Down);
            Settle(center);

            separator?.ApplyTemplate();
            var separatorLine = separator is null ? null : VisualDescendants<Border>(separator).SingleOrDefault();
            Check(
                snoozeMenu.Background is SolidColorBrush { Color: var menuBg } && menuBg == pearl &&
                snoozeMenu.BorderBrush is SolidColorBrush { Color: var menuBorder } && menuBorder == edge &&
                separatorLine?.Background is SolidColorBrush { Color: var sepBg } && sepBg == edge &&
                items[0].Foreground is SolidColorBrush { Color: var restFg } && restFg == duskInk &&
                items[1].IsKeyboardFocused &&
                items[1].IsHighlighted &&
                items[1].Background is SolidColorBrush { Color: var hlBg } && hlBg == mist &&
                items[1].Foreground is SolidColorBrush { Color: var hlFg } && hlFg == duskInk &&
                ApplicationTheme.MeetsContrast(items[1].Background, items[1].Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(snoozeMenu.Background, items[0].Foreground, 4.5),
                $"#401 AC1：稍后菜单未使用暮蓝/珠光局部配色或对比度不足：bg={snoozeMenu.Background}, border={snoozeMenu.BorderBrush}, hlBg={items[1].Background}, hlFg={items[1].Foreground}",
                failures);

            // 触发按钮位置锚定几何实测 + 稿 18 144 DPI 合成实拍。
            var root = (FrameworkElement)center.Content;
            var triggerBounds = BoundsIn(snoozeBtn, root);
            var menuOrigin = root.PointFromScreen(snoozeMenu.PointToScreen(new Point(0, 0)));
            Check(
                menuOrigin.Y >= triggerBounds.Bottom - 8 &&
                Math.Abs(menuOrigin.X - (triggerBounds.Left - 10)) <= 16,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#401 AC1：稍后菜单未贴合触发按钮位置展开：trigger={triggerBounds}, menuOrigin=({menuOrigin.X:0.##},{menuOrigin.Y:0.##})"),
                failures);

            CaptureAt144Dpi(center, captureDir, "460-snooze-menu-open", snoozeMenu.Parent as Popup, failures);

            // 方向键跳过分隔线（明天 09:00 -> 自定义，再向上返回 明天 09:00）。
            WindowValidationInput.RaiseKey(items[1], Key.Down); // -> 1 小时后
            Settle(center);
            WindowValidationInput.RaiseKey(items[2], Key.Down); // -> 明天 09:00
            Settle(center);
            Check(items[3].IsKeyboardFocused, "#401 AC1：方向键未到达「明天 09:00」。", failures);
            WindowValidationInput.RaiseKey(items[3], Key.Down); // 跳过分隔线 -> 自定义
            Settle(center);
            Check(
                items[4].IsKeyboardFocused && !ReferenceEquals(Keyboard.FocusedElement, separator),
                $"#401 AC1：向下方向键未跳过分隔线直达「自定义」：focused={Keyboard.FocusedElement}",
                failures);
            WindowValidationInput.RaiseKey(items[4], Key.Up); // 跳过分隔线 -> 明天 09:00
            Settle(center);
            Check(
                items[3].IsKeyboardFocused && !ReferenceEquals(Keyboard.FocusedElement, separator),
                $"#401 AC1：向上方向键未跳过分隔线回到「明天 09:00」：focused={Keyboard.FocusedElement}",
                failures);

            // 系统高对比度往返验证。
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
                var menuSurface = VisualDescendants<Border>(snoozeMenu).FirstOrDefault();
                Check(
                    snoozeMenu.Background is SolidColorBrush { Color: var hcMenuBg } && hcMenuBg == hcPalette.Window &&
                    snoozeMenu.BorderBrush is SolidColorBrush { Color: var hcMenuBorder } && hcMenuBorder == hcPalette.WindowText &&
                    items[3].Background is SolidColorBrush { Color: var hcItemBg } && hcItemBg == hcPalette.Highlight &&
                    items[3].Foreground is SolidColorBrush { Color: var hcItemFg } && hcItemFg == hcPalette.HighlightText &&
                    menuSurface?.Effect is null,
                    $"#401 AC1：高对比度下稍后菜单未映射系统色或未清除阴影：bg={snoozeMenu.Background}, itemBg={items[3].Background}",
                    failures);
            }
            theme.Apply();
            Settle(center);
            Check(
                snoozeMenu.Background is SolidColorBrush { Color: var restoredMenuBg } && restoredMenuBg == pearl &&
                items[3].Background is SolidColorBrush { Color: var restoredItemBg } && restoredItemBg == mist &&
                items[3].Foreground is SolidColorBrush { Color: var restoredItemFg } && restoredItemFg == duskInk,
                "#401 AC1：退出高对比度后稍后菜单未恢复暮蓝/珠光局部配色。",
                failures);

            // Esc 关闭并精确返焦原稍后触发按钮。
            WindowValidationInput.RaiseKey(items[3], Key.Escape);
            Settle(center);
            menuInput.Dispose();
            menuInput = null;
            Check(
                !snoozeMenu.IsOpen && ReferenceEquals(Keyboard.FocusedElement, snoozeBtn),
                $"#401 AC1：按 Esc 关闭稍后菜单后未精确返焦稍后触发按钮：open={snoozeMenu.IsOpen}, focused={Keyboard.FocusedElement}",
                failures);

            // 首次点击「自定义」才懒展开，复用 #397 日历与 HH:mm，且另一条目仍未预创建。
            ValidationExercises.SelectReminderSnoozeMenuItem(center, snoozeBtn, snoozeMenu, ReminderSnoozeOption.Custom);
            Settle(center);

            var customDate = VisualDescendants<DatePicker>(noteRow).SingleOrDefault() as WpfUiDatePicker;
            var customTime = VisualDescendants<TextBox>(noteRow)
                .SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "ReminderEntryCustomSnoozeTime");
            Check(
                customDate is { IsVisible: true } &&
                customTime is { IsVisible: true } &&
                TimeInputBehavior.GetIsEnabled(customTime) &&
                TimeInputBehavior.GetFormat(customTime) == TimeInputFormat.HourMinute &&
                noteRow.ActualHeight > noteRowInitialHeight + 60 &&
                !VisualDescendants<DatePicker>(countdownRow).Any(),
                "#401 AC1：首次选择「自定义」未懒展开复用 #397 日历与 HH:mm，或误影响其他条目。",
                failures);

            // 打开日历核对 7×6 月视图网格、暮蓝/珠光日历面板及 #397 稿 25 实拍。
            if (customDate is not null)
            {
                customDate.SelectedDate = new DateTime(2026, 7, 19);
                Settle(center);
                customDate.IsDropDownOpen = true;
                Settle(center);
                customDate.ApplyTemplate();
                var calendar = PickerTemplateParts.GetCalendar(customDate);
                var calendarPopup = customDate.Template?.FindName("PART_Popup", customDate) as Popup;
                var dayButtons = calendar is null ? [] : VisualDescendants<CalendarDayButton>(calendar).ToArray();
                Check(
                    calendar is not null &&
                    calendarPopup is { IsOpen: true } &&
                    dayButtons.Length == 42 &&
                    calendar.Background is SolidColorBrush { Color: var calBg } && calBg == pearl &&
                    calendar.BorderBrush is SolidColorBrush { Color: var calBorder } && calBorder == edge,
                    $"#401 AC1：自定义稍后日历未呈现 7×6 网格或暮蓝珠光表面：days={dayButtons.Length}, bg={calendar?.Background}, border={calendar?.BorderBrush}",
                    failures);

                CaptureAt144Dpi(center, captureDir, "460-custom-calendar-open", calendarPopup, failures);

                customDate.IsDropDownOpen = false;
                Settle(center);
            }
        }
        finally
        {
            menuInput?.Dispose();
            if (activeMenu is { IsOpen: true })
            {
                PopupMotionBehavior.CloseContextMenu(activeMenu, immediate: true);
            }
            center.ForceClose();
            WindowValidationInput.Pump(center.Dispatcher);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                $"#401 AC1：菜单/日历验证关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }

        // 2. 双来源（便签 + 倒计时）全四档预设单次选择 + 跨午夜 23:30 / 23:55 / 00:05(UTC前一日) / 跨年 12-31 23:55 精确计算。
        var presetCases = new (ReminderSourceKind Kind, string Header, DateTimeOffset ActionUtc, DateTimeOffset ExpectedUntilUtc, string Label)[]
        {
            // 便签四档预设（16:31 北京时间）
            (ReminderSourceKind.Note, "10 分钟后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 16, 41, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "便签-10分钟"),
            (ReminderSourceKind.Note, "30 分钟后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 17, 1, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "便签-30分钟"),
            (ReminderSourceKind.Note, "1 小时后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 17, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "便签-1小时"),
            (ReminderSourceKind.Note, "明天 09:00",
                new DateTimeOffset(2026, 7, 17, 23, 30, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 18, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "便签-跨午夜23:30明天09:00"),
            // 倒计时四档预设 + 23:55 / 00:05(UTC仍为前一日) / 跨年 12-31 23:55
            (ReminderSourceKind.Countdown, "10 分钟后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 16, 41, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "倒计时-10分钟"),
            (ReminderSourceKind.Countdown, "30 分钟后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 17, 1, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "倒计时-30分钟"),
            (ReminderSourceKind.Countdown, "1 小时后",
                new DateTimeOffset(2026, 7, 17, 16, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 17, 17, 31, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "倒计时-1小时"),
            (ReminderSourceKind.Countdown, "明天 09:00",
                new DateTimeOffset(2026, 7, 17, 23, 55, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 18, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "倒计时-跨午夜23:55明天09:00"),
            (ReminderSourceKind.Note, "明天 09:00",
                new DateTimeOffset(2026, 7, 18, 0, 5, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2026, 7, 19, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "便签-凌晨00:05(UTC前一日)明天09:00"),
            (ReminderSourceKind.Countdown, "明天 09:00",
                new DateTimeOffset(2026, 12, 31, 23, 55, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
                "倒计时-跨年12-31_23:55明天09:00")
        };

        foreach (var (kind, header, actionUtc, expectedUntilUtc, label) in presetCases)
        {
            VerifySinglePresetSelection(theme, kind, header, actionUtc, expectedUntilUtc, label, failures);
        }
    }

    private static void VerifySinglePresetSelection(
        ApplicationTheme theme,
        ReminderSourceKind kind,
        string header,
        DateTimeOffset actionUtc,
        DateTimeOffset expectedUntilUtc,
        string label,
        ICollection<string> failures)
    {
        var dueUtc = actionUtc.AddMinutes(-1);
        var settingsPath = CreateTempSettingsPath($"preset-{kind}");
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(dueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            string ruleId;
            if (kind == ReminderSourceKind.Note)
            {
                RequireApply(workspace, new SaveNoteChange(
                    null,
                    $"#401 {label}",
                    ChinaStandardTime.ToBeijingTime(dueUtc).Date,
                    false,
                    [],
                    ReminderSchedule.CreateRepeating(dueUtc, 30)), label, failures);
                ruleId = workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single().Id;
            }
            else
            {
                var relRule = new FixedIntervalReminderRule($"cd-rule-{Guid.NewGuid():N}", dueUtc, new ReminderInterval(30));
                RequireApply(workspace, new SaveCountdownChange(
                    null,
                    $"#401 {label}",
                    dueUtc.AddDays(10),
                    [],
                    [relRule]), label, failures);
                ruleId = relRule.Id;
            }

            var key = new ActiveReminderOccurrenceKey(ruleId, dueUtc);
            clock.UtcNow = dueUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(dueUtc);
            var center = coordinator.ActiveSurface as ReminderCenterWindow ?? throw new InvalidOperationException($"#401 {label}：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsSnoozeEnabled(key), 2000);
            Settle(center);

            var baseRuleBefore = kind == ReminderSourceKind.Note
                ? workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single()
                : workspace.Snapshot.Settings.Countdowns.Single().ReminderRules.Single();

            // 推进到精确操作时刻后单次点击菜单项立即稍后。
            clock.UtcNow = actionUtc;
            var row = FindRow(center, key);
            var snoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
            var snoozeMenu = snoozeBtn.ContextMenu!;
            ActivateForKeyboard(center);
            WindowValidationInput.InvokeButton(snoozeBtn);
            Settle(center);
            var targetItem = snoozeMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, header));
            targetItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, targetItem));
            Settle(center);

            var state = workspace.Snapshot.Settings.ReminderStates[ruleId];
            var persisted = new SettingsStore(clock: clock).Load(settingsPath).Settings.ReminderStates[ruleId];
            var baseRuleAfter = kind == ReminderSourceKind.Note
                ? workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single()
                : workspace.Snapshot.Settings.Countdowns.Single().ReminderRules.Single();
            var noteStillIncomplete = kind != ReminderSourceKind.Note ||
                !workspace.Snapshot.Settings.Notes.Single().IsCompleted;

            Check(
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0 &&
                state.ActiveSnooze?.SnoozeUntilUtc == expectedUntilUtc &&
                persisted == state &&
                noteStillIncomplete &&
                Equals(baseRuleBefore, baseRuleAfter),
                $"#401 AC1/AC3 [{label}]：一次选择稍后结果或领域不变量不符：entries={coordinator.ActiveEntryCount}, " +
                $"actual={state.ActiveSnooze?.SnoozeUntilUtc:O}, expected={expectedUntilUtc:O}, noteIncomplete={noteStillIncomplete}",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            DeleteSettingsFiles(settingsPath);
        }
    }

    // AC2（稿 19）：400 DIP 窄宽下时区（北京时间）、日期、时分、确认/取消全部可读可达无裁切；
    // 非法格式、缺日期、不晚于当前北京时间均就近报错、聚焦首错、保留输入；
    // 后台相对时间刷新绝不清空或打断用户输入与错误态；修正后清除错误并顺利提交。
    private static void VerifyNarrow400DipCustomFormValidationAndRefreshPreservation(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("narrow-400");
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            RequireApply(workspace, new SaveNoteChange(
                null,
                NoteTitle,
                new DateTime(2026, 7, 17),
                false,
                [],
                ReminderSchedule.CreateRepeating(DuskDueUtc, 30)), "400 DIP 夹具便签", failures);
            var rule = workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single();
            var key = new ActiveReminderOccurrenceKey(rule.Id, DuskDueUtc);

            // 16:31 北京时间（计划 16:30 -> 1 分钟前）
            var nowUtc = DuskDueUtc.AddMinutes(1);
            clock.UtcNow = nowUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(nowUtc);
            var center = coordinator.ActiveSurface as ReminderCenterWindow ?? throw new InvalidOperationException("#401 AC2：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsSnoozeEnabled(key), 2000);
            center.UpdateTime(nowUtc);
            Settle(center);

            // 切换到最小宽度 400 DIP 并展开自定义表单。
            center.Width = 400;
            Settle(center);
            Check(
                Math.Abs(center.ActualWidth - 400) <= 1.0,
                $"#401 AC2：最小宽度应为 400 DIP，实际为 {center.ActualWidth:0.##}。",
                failures);

            var row = FindRow(center, key);
            var snoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
            var snoozeMenu = snoozeBtn.ContextMenu!;
            ValidationExercises.SelectReminderSnoozeMenuItem(center, snoozeBtn, snoozeMenu, ReminderSnoozeOption.Custom);
            Settle(center);

            var customPanel = FindByAutomationId<StackPanel>(row, "ReminderEntryCustomSnoozePanel");
            var customHeader = FindByAutomationId<WrapPanel>(row, "ReminderEntryCustomSnoozeHeader");
            var customTimeZone = FindByAutomationId<TextBlock>(row, "ReminderEntryCustomSnoozeTimeZone");
            var customDate = VisualDescendants<DatePicker>(row).Single();
            var customTime = FindByAutomationId<TextBox>(row, "ReminderEntryCustomSnoozeTime");
            var customConfirm = FindByAutomationId<Button>(row, "ReminderEntryCustomSnoozeConfirm");
            var customCancel = FindByAutomationId<Button>(row, "ReminderEntryCustomSnoozeCancel");
            var customError = FindByAutomationId<TextBlock>(row, "ReminderEntryCustomError");
            var contentPanel = (Panel)FindByAutomationId<WrapPanel>(row, "ReminderEntryActionsPrimaryRow").Parent;
            var surface = (Border)center.Content;

            // 1. 400 DIP 几何、左轴、无裁切、无重叠、完整可读（含时区说明「北京时间」）与命中可达。
            Check(
                customTimeZone.IsVisible &&
                customTimeZone.Text.Contains("北京时间", StringComparison.Ordinal) &&
                customDate.IsVisible &&
                customTime.IsVisible &&
                customConfirm.IsVisible &&
                customCancel.IsVisible,
                "#401 AC2：400 DIP 下自定义表单缺少时区（北京时间）、日期、时分、确认或取消控件。",
                failures);

            var checkTargets = new (string Name, FrameworkElement Element)[]
            {
                ("header", customHeader),
                ("timezone", customTimeZone),
                ("date", customDate),
                ("time", customTime),
                ("confirm", customConfirm),
                ("cancel", customCancel)
            };
            var contentWidth = contentPanel.ActualWidth;
            var rects = checkTargets.Select(t => (t.Name, Rect: BoundsIn(t.Element, contentPanel))).ToArray();
            foreach (var (name, rect) in rects)
            {
                Check(
                    rect.Width > 0 && rect.Height > 0 &&
                    rect.Left >= -0.5 && rect.Right <= contentWidth + 0.5,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"#401 AC2：400 DIP 下 {name} 越界或被裁切：rect={rect}, contentWidth={contentWidth:0.##}"),
                    failures);
            }

            // 确认与取消、时间框在 400 DIP 下均无相互重叠且在同一行（保证错误行紧贴下方 <= 16 DIP）。
            var rowControls = new (string Name, FrameworkElement Element)[]
            {
                ("date", customDate),
                ("time", customTime),
                ("confirm", customConfirm),
                ("cancel", customCancel)
            };
            var rowRects = rowControls.Select(c => (c.Name, Rect: BoundsIn(c.Element, contentPanel))).ToArray();
            for (var i = 0; i < rowRects.Length; i++)
            {
                for (var j = i + 1; j < rowRects.Length; j++)
                {
                    var inter = Rect.Intersect(rowRects[i].Rect, rowRects[j].Rect);
                    Check(
                        inter.IsEmpty || inter.Width <= 0.5 || inter.Height <= 0.5,
                        $"#401 AC2：400 DIP 下 {rowRects[i].Name} 与 {rowRects[j].Name} 重叠：{rowRects[i].Rect} vs {rowRects[j].Rect}",
                        failures);
                }
            }

            var confirmTop = BoundsIn(customConfirm, contentPanel).Top;
            var cancelTop = BoundsIn(customCancel, contentPanel).Top;
            var timeTop = BoundsIn(customTime, contentPanel).Top;
            Check(
                Math.Abs(confirmTop - cancelTop) <= 4.0 &&
                Math.Abs(timeTop - confirmTop) <= 4.0 &&
                Math.Abs(BoundsIn(customHeader, contentPanel).Left) <= 0.5 &&
                Math.Abs(BoundsIn(customDate, contentPanel).Left) <= 0.5,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#401 AC2：400 DIP 下时间/确认/取消未保持同行紧凑排布或偏离左轴：timeTop={timeTop:0.##}, confirmTop={confirmTop:0.##}, cancelTop={cancelTop:0.##}"),
                failures);

            // 400 DIP 命中可达：对日期、时间、确认、取消中心点执行真实 InputHitTest。
            foreach (var (name, control) in new (string, FrameworkElement)[]
                     {
                         ("date", customDate),
                         ("time", customTime),
                         ("confirm", customConfirm),
                         ("cancel", customCancel)
                     })
            {
                var r = BoundsIn(control, surface);
                var hit = surface.InputHitTest(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)) as DependencyObject;
                Check(
                    hit is not null && (ReferenceEquals(hit, control) || control.IsAncestorOf(hit)),
                    $"#401 AC2：400 DIP 下 {name} 中心点命中测试未落入控件自身：hit={hit}",
                    failures);
            }

            // 2. 非法时间格式（"25:00"）：就近标错、自动聚焦首错 customTime、保留用户输入、后台相对时间刷新绝不清空输入与错误。
            ActivateForKeyboard(center);
            var draftDate = new DateTime(2026, 7, 17);
            customDate.SelectedDate = draftDate;
            customTime.Text = "25:00";
            Keyboard.Focus(customConfirm);
            Settle(center);
            var beforeCanonical = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);

            WindowValidationInput.InvokeButton(customConfirm);
            Settle(center);
            Check(
                customError.IsVisible &&
                customError.Text == IncompleteCustomError &&
                InputErrorState.GetHasError(customTime) &&
                !InputErrorState.GetHasError(customDate) &&
                customTime.IsKeyboardFocusWithin &&
                customTime.Text == "25:00" &&
                customDate.SelectedDate == draftDate &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == beforeCanonical,
                $"#401 AC2：非法时间格式纠错异常：errVis={customError.IsVisible}, errText={customError.Text}, " +
                $"timeErr={InputErrorState.GetHasError(customTime)}, focused={Keyboard.FocusedElement}, text={customTime.Text}",
                failures);

            // 相对时间后台刷新（已过 1 分钟 -> 已过 2 分钟 -> 已过 1 小时 -> 已过 1 天）：
            // 绝不清空非法输入 "25:00"、绝不清除错误提示、绝不折叠表单、绝不夺走焦点！
            var pendingBadge = FindByAutomationId<Border>(row, "ReminderEntryPendingBadge");
            foreach (var (elapsed, expectedBadge) in new (TimeSpan, string)[]
                     {
                         (TimeSpan.FromMinutes(2), "已过 2 分钟"),
                         (TimeSpan.FromHours(1), "已过 1 小时"),
                         (TimeSpan.FromDays(1), "已过 1 天")
                     })
            {
                center.UpdateTime(DuskDueUtc + elapsed);
                Settle(center);
                Check(
                    AutomationProperties.GetName(pendingBadge) == expectedBadge &&
                    customPanel.Visibility == Visibility.Visible &&
                    customDate.SelectedDate == draftDate &&
                    customTime.Text == "25:00" &&
                    customError.IsVisible &&
                    customError.Text == IncompleteCustomError &&
                    InputErrorState.GetHasError(customTime) &&
                    customTime.IsKeyboardFocusWithin,
                    $"#401 AC2：相对时间刷新({expectedBadge})清空或打断了非法输入/错误态/焦点：badge={AutomationProperties.GetName(pendingBadge)}, text={customTime.Text}, err={customError.IsVisible}, focused={Keyboard.FocusedElement}",
                    failures);
            }

            // 恢复 1 分钟前以对齐稿 19 实拍时间语境。
            center.UpdateTime(nowUtc);
            Settle(center);

            // 3. 仅日期为空提交 -> 自动聚焦首个错误字段 customDate（PART_Button），保留合法时间输入。
            customDate.SelectedDate = null;
            customTime.Text = "18:00";
            Keyboard.Focus(customConfirm);
            Settle(center);
            WindowValidationInput.InvokeButton(customConfirm);
            Settle(center);
            Check(
                customError.IsVisible &&
                InputErrorState.GetHasError(customDate) &&
                !InputErrorState.GetHasError(customTime) &&
                customDate.IsKeyboardFocusWithin &&
                customTime.Text == "18:00",
                $"#401 AC2：缺日期提交未聚焦首错日期或丢失时间输入：dateFocus={customDate.IsKeyboardFocusWithin}, timeText={customTime.Text}",
                failures);

            // 4. 不晚于当前北京时间（16:15 < 16:31，同稿 19；以及等于当前时刻 16:31）：标错、保留输入、错误位于字段下方且在 400 DIP 完整可见 + 144 DPI 实拍稿 19。
            customDate.SelectedDate = new DateTime(2026, 7, 17);
            customTime.Text = "16:15";
            Keyboard.Focus(customConfirm);
            Settle(center);
            WindowValidationInput.InvokeButton(customConfirm);
            Settle(center);

            var inputsBottom = Math.Max(BoundsIn(customTime, row).Bottom, BoundsIn(customConfirm, row).Bottom);
            var errorBoundsInRow = BoundsIn(customError, row);
            var errorBoundsInContent = BoundsIn(customError, contentPanel);
            Check(
                customError.IsVisible &&
                customError.Text == NotInFutureCustomError &&
                InputErrorState.GetHasError(customDate) &&
                InputErrorState.GetHasError(customTime) &&
                customDate.IsKeyboardFocusWithin &&
                customDate.SelectedDate == new DateTime(2026, 7, 17) &&
                customTime.Text == "16:15" &&
                errorBoundsInRow.Top >= inputsBottom - 0.5 &&
                errorBoundsInRow.Top <= inputsBottom + 16 &&
                errorBoundsInContent.Left >= -0.5 &&
                errorBoundsInContent.Right <= contentWidth + 0.5 &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == beforeCanonical,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"#401 AC2：400 DIP 过去时刻错误态位置/焦点/保留值异常：err={customError.Text}, top={errorBoundsInRow.Top:0.##}, inputsBottom={inputsBottom:0.##}, right={errorBoundsInContent.Right:0.##}/{contentWidth:0.##}"),
                failures);

            // 聚焦时间框便于稿 19 实拍清晰展示出错红框与文字。
            Keyboard.Focus(customTime);
            Settle(center);
            CaptureAt144Dpi(center, captureDir, "400-custom-snooze-error", openPopup: null, failures);

            // 相对时间在有效输入草稿期间再次推进 -> 保留用户输入草稿不丢。
            var futureBeijing = new DateTimeOffset(2026, 7, 17, 17, 45, 0, TimeSpan.FromHours(8));
            customDate.SelectedDate = futureBeijing.Date;
            customTime.Text = "17:45";
            Settle(center);
            Check(
                !customError.IsVisible &&
                !InputErrorState.GetHasError(customDate) &&
                !InputErrorState.GetHasError(customTime),
                "#401 AC2：修正为合法未来时刻后未立即清除错误提示与错误边框。",
                failures);

            center.UpdateTime(DuskDueUtc.AddMinutes(5));
            Settle(center);
            Check(
                AutomationProperties.GetName(pendingBadge) == "已过 5 分钟" &&
                customDate.SelectedDate == futureBeijing.Date &&
                customTime.Text == "17:45" &&
                customPanel.Visibility == Visibility.Visible,
                "#401 AC2：相对时间刷新期间丢失了合法未来输入草稿。",
                failures);

            CaptureAt144Dpi(center, captureDir, "400-custom-snooze-valid", openPopup: null, failures);

            // 提交合法未来时刻 -> 精准持久化并关闭空中心。
            WindowValidationInput.InvokeButton(customConfirm);
            Settle(center);
            var state = workspace.Snapshot.Settings.ReminderStates[rule.Id];
            Check(
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0 &&
                state.ActiveSnooze?.SnoozeUntilUtc == futureBeijing.ToUniversalTime(),
                $"#401 AC2：修正为合法未来时刻后提交失败或持久化时刻不符：entries={coordinator.ActiveEntryCount}, until={state.ActiveSnooze?.SnoozeUntilUtc:O}",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#401 AC2：400 DIP 自定义验证关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    // AC3：重复激活/长按 IsRepeat/重入仅产生一次稍后；不完成便签、不改基础规则；
    // 可控时钟完整闭环（取消无副作用并返焦 -> 跨午夜明天 09:00 & 自定义稍后 -> 未到点静默 -> 到点重现 -> 知道了移除且基础规则继续有效）。
    private static void VerifyReentrancyDomainSemanticsAndControllableClockLifecycle(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();

        // A. 独立窗口同步重入探针：在 SnoozeRequested 回调内部再次触发预设或自定义确认必须被防重入守卫拦截。
        var reentrantKey = new ActiveReminderOccurrenceKey("prd401-reentrant-rule", DuskDueUtc);
        var reentrantWindow = new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory);
        PrepareOffscreen(reentrantWindow);
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            reentrantWindow.AddEntry(new ReminderCenterItem(
                reentrantKey,
                new NoteRecord("prd401-reentrant-note", "重入守卫探针", "2026-07-17", false, [], NoReminder.Instance),
                0,
                0));
            reentrantWindow.Show();
            reentrantWindow.SetDeliveryReady(reentrantKey);
            Settle(reentrantWindow);

            var presetCalls = 0;
            var customCalls = 0;
            reentrantWindow.SnoozeRequested += (_, args) =>
            {
                if (args.Option == ReminderSnoozeOption.TenMinutes)
                {
                    presetCalls++;
                    if (presetCalls == 1)
                    {
                        // 重入调用必须被吞掉，不得产生第二次事件。
                        reentrantWindow.RequestSnooze(reentrantKey, ReminderSnoozeOption.TenMinutes);
                    }
                }
                else if (args.Option == ReminderSnoozeOption.Custom)
                {
                    customCalls++;
                    if (customCalls == 1)
                    {
                        reentrantWindow.RequestSnooze(reentrantKey, ReminderSnoozeOption.Custom, DuskDueUtc.AddHours(2));
                    }
                }
            };

            Check(
                reentrantWindow.RequestSnooze(reentrantKey, ReminderSnoozeOption.TenMinutes) &&
                presetCalls == 1,
                $"#401 AC3：预设稍后同步重入未被阻断：presetCalls={presetCalls}",
                failures);
            Check(
                reentrantWindow.RequestSnooze(reentrantKey, ReminderSnoozeOption.Custom, DuskDueUtc.AddHours(2)) &&
                customCalls == 1,
                $"#401 AC3：自定义稍后同步重入未被阻断：customCalls={customCalls}",
                failures);
        }
        finally
        {
            reentrantWindow.ForceClose();
            WindowValidationInput.Pump(reentrantWindow.Dispatcher);
        }

        // B. 键盘长按 IsRepeat（customTime Enter / customConfirm Enter&Space / 菜单项 Enter&Space）+ 快速双发连点仅一次提交。
        VerifyRepeatKeyAndDoubleActivationSingleCommit(theme, isCustom: false, failures);
        VerifyRepeatKeyAndDoubleActivationSingleCommit(theme, isCustom: true, failures);

        // C. 可控时钟完整闭环：23:55 跨午夜、双来源并列、取消与 Esc 无副作用并返焦、稍后、到点重现、知道了移除且基础规则继续有效。
        var settingsPath = CreateTempSettingsPath("clock-lifecycle");
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            // 2026-07-17 23:55:00 +08:00（跨午夜前 5 分钟）
            var lateNightBeijing = new DateTimeOffset(2026, 7, 17, 23, 55, 0, TimeSpan.FromHours(8));
            var lateNightUtc = lateNightBeijing.ToUniversalTime();
            var clock = new MutableClock(lateNightUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            var noteRule = new FixedIntervalReminderRule("prd401-life-note-rule", lateNightUtc, new ReminderInterval(1440));
            var countdownRule = new FixedIntervalReminderRule("prd401-life-cd-rule", lateNightUtc, new ReminderInterval(1440));
            RequireApply(workspace, new SaveNoteChange(
                null,
                "跨午夜复查部署单",
                new DateTime(2026, 7, 17),
                false,
                [],
                [noteRule]), "闭环便签", failures);
            RequireApply(workspace, new SaveCountdownChange(
                null,
                "季度发布窗口",
                lateNightUtc.AddDays(5),
                [],
                [countdownRule]), "闭环倒计时", failures);

            var noteKey = new ActiveReminderOccurrenceKey(noteRule.Id, lateNightUtc);
            var countdownKey = new ActiveReminderOccurrenceKey(countdownRule.Id, lateNightUtc);
            var noteRuleOriginal = workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single();
            var countdownRuleOriginal = workspace.Snapshot.Settings.Countdowns.Single().ReminderRules.Single();

            clock.UtcNow = lateNightUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(lateNightUtc);
            var center = coordinator.ActiveSurface as ReminderCenterWindow ?? throw new InvalidOperationException("#401 AC3：闭环提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.EntryCount == 2 && center.IsSnoozeEnabled(noteKey) && center.IsSnoozeEnabled(countdownKey),
                2000);
            Settle(center);

            // 1) 自定义表单点击「取消」：无副作用、收起表单、精确返焦稍后触发按钮。
            var noteRow = FindRow(center, noteKey);
            var noteSnoozeBtn = FindByAutomationId<Button>(noteRow, "ReminderEntrySnoozeButton");
            var noteSnoozeMenu = noteSnoozeBtn.ContextMenu!;
            var beforeCancelCanonical = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);

            ValidationExercises.SelectReminderSnoozeMenuItem(center, noteSnoozeBtn, noteSnoozeMenu, ReminderSnoozeOption.Custom);
            Settle(center);
            var customPanel = FindByAutomationId<StackPanel>(noteRow, "ReminderEntryCustomSnoozePanel");
            var customDate = VisualDescendants<DatePicker>(noteRow).Single();
            var customTime = FindByAutomationId<TextBox>(noteRow, "ReminderEntryCustomSnoozeTime");
            var customCancel = FindByAutomationId<Button>(noteRow, "ReminderEntryCustomSnoozeCancel");
            customDate.SelectedDate = new DateTime(2026, 7, 18);
            customTime.Text = "10:15";
            Settle(center);

            ActivateForKeyboard(center);
            WindowValidationInput.InvokeButton(customCancel);
            Settle(center);
            Check(
                customPanel.Visibility == Visibility.Collapsed &&
                ReferenceEquals(Keyboard.FocusedElement, noteSnoozeBtn) &&
                coordinator.ActiveEntryCount == 2 &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == beforeCancelCanonical &&
                workspace.Snapshot.Settings.ReminderStates[noteRule.Id].ActiveSnooze is null,
                $"#401 AC3：点击自定义稍后「取消」产生副作用或未返焦稍后按钮：vis={customPanel.Visibility}, focused={Keyboard.FocusedElement}",
                failures);

            // 2) 再次展开自定义表单，在面板内按 Esc（日历关闭状态）同样取消并返焦稍后按钮、无副作用。
            ValidationExercises.SelectReminderSnoozeMenuItem(center, noteSnoozeBtn, noteSnoozeMenu, ReminderSnoozeOption.Custom);
            Settle(center);
            Check(
                customDate.SelectedDate is null && string.IsNullOrEmpty(customTime.Text),
                "#401 AC3：取消后重新打开自定义表单残留了上次未提交草稿。",
                failures);
            Keyboard.Focus(customTime);
            Settle(center);
            WindowValidationInput.RaiseKey(customTime, Key.Escape);
            Settle(center);
            Check(
                customPanel.Visibility == Visibility.Collapsed &&
                ReferenceEquals(Keyboard.FocusedElement, noteSnoozeBtn) &&
                coordinator.ActiveEntryCount == 2 &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == beforeCancelCanonical,
                $"#401 AC3：自定义表单内按 Esc 未取消表单或未返焦稍后按钮：vis={customPanel.Visibility}, focused={Keyboard.FocusedElement}",
                failures);

            // 3) 23:55 北京时间下对便签选「明天 09:00」 -> 2026-07-18 09:00:00 +08:00；对倒计时自定义 2026-07-18 09:30。
            var expectedTomorrowNineUtc = new DateTimeOffset(2026, 7, 18, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
            var expectedCustomCountdownUtc = new DateTimeOffset(2026, 7, 18, 9, 30, 0, TimeSpan.FromHours(8)).ToUniversalTime();

            ValidationExercises.SelectReminderSnoozeMenuItem(center, noteSnoozeBtn, noteSnoozeMenu, ReminderSnoozeOption.TomorrowAtNine);
            Settle(center);

            var noteStateAfterSnooze = workspace.Snapshot.Settings.ReminderStates[noteRule.Id];
            Check(
                coordinator.ActiveEntryCount == 1 &&
                noteStateAfterSnooze.ActiveSnooze?.SnoozeUntilUtc == expectedTomorrowNineUtc &&
                !workspace.Snapshot.Settings.Notes.Single().IsCompleted &&
                Equals(workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single(), noteRuleOriginal),
                $"#401 AC3：23:55 便签「明天 09:00」计算或领域不变量失败：until={noteStateAfterSnooze.ActiveSnooze?.SnoozeUntilUtc:O}",
                failures);

            var cdRow = FindRow(center, countdownKey);
            var cdSnoozeBtn = FindByAutomationId<Button>(cdRow, "ReminderEntrySnoozeButton");
            var cdSnoozeMenu = cdSnoozeBtn.ContextMenu!;
            ValidationExercises.SelectReminderSnoozeMenuItem(center, cdSnoozeBtn, cdSnoozeMenu, ReminderSnoozeOption.Custom);
            Settle(center);
            var cdCustomDate = VisualDescendants<DatePicker>(cdRow).Single();
            var cdCustomTime = FindByAutomationId<TextBox>(cdRow, "ReminderEntryCustomSnoozeTime");
            var cdCustomConfirm = FindByAutomationId<Button>(cdRow, "ReminderEntryCustomSnoozeConfirm");
            cdCustomDate.SelectedDate = new DateTime(2026, 7, 18);
            cdCustomTime.Text = "09:30";
            Settle(center);
            CaptureAt144Dpi(center, captureDir, "460-countdown-custom-snooze", openPopup: null, failures);
            WindowValidationInput.InvokeButton(cdCustomConfirm);
            Settle(center);

            var cdStateAfterSnooze = workspace.Snapshot.Settings.ReminderStates[countdownRule.Id];
            Check(
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0 &&
                cdStateAfterSnooze.ActiveSnooze?.SnoozeUntilUtc == expectedCustomCountdownUtc &&
                Equals(workspace.Snapshot.Settings.Countdowns.Single().ReminderRules.Single(), countdownRuleOriginal),
                $"#401 AC3：倒计时自定义稍后未生效或关闭空中心失败：entries={coordinator.ActiveEntryCount}, until={cdStateAfterSnooze.ActiveSnooze?.SnoozeUntilUtc:O}",
                failures);

            // 4) 推进时钟至 08:59:59（未到稍后点）-> 提醒中心保持关闭；推进至 09:00:00 -> 便签提醒再次出现！
            clock.UtcNow = expectedTomorrowNineUtc.AddSeconds(-1);
            coordinator.Tick(clock.UtcNow);
            Check(
                coordinator.ActiveEntryCount == 0 && coordinator.ActiveSurfaceCount == 0,
                "#401 AC3：稍后时刻前 1 秒提前触发了提醒。",
                failures);

            clock.UtcNow = expectedTomorrowNineUtc;
            coordinator.Tick(clock.UtcNow);
            var reopenedCenter = coordinator.ActiveSurface as ReminderCenterWindow;
            Check(reopenedCenter is not null, "#401 AC3：推进时钟至明天 09:00 稍后时刻后提醒中心未再次出现。", failures);
            if (reopenedCenter is not null)
            {
                Settle(reopenedCenter);
                WindowValidationInput.WaitUntil(
                    reopenedCenter.Dispatcher,
                    () => reopenedCenter.EntryCount == 1 && reopenedCenter.IsAcknowledgeEnabled(noteKey),
                    2000);
                Settle(reopenedCenter);
                Check(
                    reopenedCenter.EntryCount == 1 &&
                    reopenedCenter.OrderedKeys[0] == noteKey,
                    $"#401 AC3：次日 09:00 重现条目不符：count={reopenedCenter.EntryCount}",
                    failures);

                // 点击「知道了」移除条目并关闭空中心；便签仍未完成，基础 60 分钟重复规则依然有效！
                var ackBtn = VisualDescendants<Button>(reopenedCenter)
                    .Single(b => (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("知道了：", StringComparison.Ordinal));
                WindowValidationInput.InvokeButton(ackBtn);
                Settle(reopenedCenter);
                var noteStateAfterAck = workspace.Snapshot.Settings.ReminderStates[noteRule.Id];
                Check(
                    coordinator.ActiveEntryCount == 0 &&
                    coordinator.ActiveSurfaceCount == 0 &&
                    noteStateAfterAck.LastDispositionOccurrenceKey == ReminderOccurrenceKey.Create(noteRule, lateNightUtc).ToString() &&
                    !workspace.Snapshot.Settings.Notes.Single().IsCompleted &&
                    Equals(workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single(), noteRuleOriginal),
                    "#401 AC3：重现后点击「知道了」未移除条目或错误改写了便签/基础规则。",
                    failures);
            }

            // 5) 推进至 09:30 -> 倒计时自定义稍后重现 -> 知道了移除；继续推进到便签下一基础周期 09:55 -> 证明基础重复规则仍正常运行！
            clock.UtcNow = expectedCustomCountdownUtc;
            coordinator.Tick(clock.UtcNow);
            var cdReopened = coordinator.ActiveSurface as ReminderCenterWindow;
            Check(cdReopened is not null, "#401 AC3：推进时钟至倒计时自定义稍后时刻后未再次出现。", failures);
            if (cdReopened is not null)
            {
                Settle(cdReopened);
                WindowValidationInput.WaitUntil(
                    cdReopened.Dispatcher,
                    () => cdReopened.EntryCount == 1 && cdReopened.IsAcknowledgeEnabled(countdownKey),
                    2000);
                Settle(cdReopened);
                Check(cdReopened.RequestAcknowledgement(countdownKey), "#401 AC3：倒计时重现后「知道了」失败。", failures);
                Settle(cdReopened);
                Check(
                    coordinator.ActiveEntryCount == 0 &&
                    coordinator.ActiveSurfaceCount == 0 &&
                    Equals(workspace.Snapshot.Settings.Countdowns.Single().ReminderRules.Single(), countdownRuleOriginal),
                    "#401 AC3：倒计时重现后「知道了」未收起空中心或改动了基础规则。",
                    failures);
            }

            // 验证便签与倒计时基础 24 小时重复规则在「知道了」之后继续按原周期（次日 23:55 北京时间）触发。
            var nextBaseCycleUtc = lateNightUtc.AddDays(1);
            clock.UtcNow = nextBaseCycleUtc;
            coordinator.Tick(clock.UtcNow);
            var nextCycleCenter = coordinator.ActiveSurface as ReminderCenterWindow;
            var expectedNextNoteKey = new ActiveReminderOccurrenceKey(noteRule.Id, nextBaseCycleUtc);
            var expectedNextCountdownKey = new ActiveReminderOccurrenceKey(countdownRule.Id, nextBaseCycleUtc);
            Check(nextCycleCenter is not null, "#401 AC3：稍后并知道了之后，基础重复规则未在下一周期继续触发。", failures);
            if (nextCycleCenter is not null)
            {
                Settle(nextCycleCenter);
                WindowValidationInput.WaitUntil(
                    nextCycleCenter.Dispatcher,
                    () => nextCycleCenter.EntryCount == 2 &&
                          nextCycleCenter.IsAcknowledgeEnabled(expectedNextNoteKey) &&
                          nextCycleCenter.IsAcknowledgeEnabled(expectedNextCountdownKey),
                    2000);
                Check(
                    nextCycleCenter.OrderedKeys.Contains(expectedNextNoteKey) &&
                    nextCycleCenter.OrderedKeys.Contains(expectedNextCountdownKey),
                    "#401 AC3：基础重复规则下一周期 occurrence 不匹配。",
                    failures);
            }
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#401 AC3：可控时钟闭环验证关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    private static void VerifyRepeatKeyAndDoubleActivationSingleCommit(
        ApplicationTheme theme,
        bool isCustom,
        ICollection<string> failures)
    {
        var settingsPath = CreateTempSettingsPath(isCustom ? "repeat-custom" : "repeat-preset");
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            RequireApply(workspace, new SaveNoteChange(
                null,
                isCustom ? "自定义防重入探针" : "预设防重入探针",
                new DateTime(2026, 7, 17),
                false,
                [],
                ReminderSchedule.CreateRepeating(DuskDueUtc, 30)), "防重入夹具", failures);
            var rule = workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single();
            var key = new ActiveReminderOccurrenceKey(rule.Id, DuskDueUtc);

            clock.UtcNow = DuskDueUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(DuskDueUtc);
            var center = coordinator.ActiveSurface as ReminderCenterWindow ?? throw new InvalidOperationException("#401 AC3：防重入提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsSnoozeEnabled(key), 2000);
            Settle(center);

            var stateCommits = 0;
            workspace.StateChanged += (_, _) => stateCommits++;

            var row = FindRow(center, key);
            var snoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
            var snoozeMenu = snoozeBtn.ContextMenu!;
            ActivateForKeyboard(center);

            if (!isCustom)
            {
                WindowValidationInput.InvokeButton(snoozeBtn);
                Settle(center);
                var tenMinItem = snoozeMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "10 分钟后"));
                // 1) 长按 Enter / Space (IsRepeat=true) 必须被拦截，0 次提交。
                var repeatEnterHandled = RaisePreviewKeyWithRepeat(tenMinItem, Key.Enter, isRepeat: true);
                var repeatSpaceHandled = RaisePreviewKeyWithRepeat(tenMinItem, Key.Space, isRepeat: true);
                Settle(center);
                Check(
                    repeatEnterHandled && repeatSpaceHandled && stateCommits == 0 && coordinator.ActiveEntryCount == 1,
                    $"#401 AC3：稍后菜单项长按 IsRepeat 未被拦截：enter={repeatEnterHandled}, space={repeatSpaceHandled}, commits={stateCommits}",
                    failures);

                // 2) 连续双发 Click -> 仅提交 1 次稍后变更。
                tenMinItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, tenMinItem));
                tenMinItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, tenMinItem));
                Settle(center);
                Check(
                    stateCommits == 1 && coordinator.ActiveEntryCount == 0,
                    $"#401 AC3：预设稍后连续双发产生了 {stateCommits} 次提交（应为 1 次）。",
                    failures);
            }
            else
            {
                ValidationExercises.SelectReminderSnoozeMenuItem(center, snoozeBtn, snoozeMenu, ReminderSnoozeOption.Custom);
                Settle(center);
                var customDate = VisualDescendants<DatePicker>(row).Single();
                var customTime = FindByAutomationId<TextBox>(row, "ReminderEntryCustomSnoozeTime");
                var customConfirm = FindByAutomationId<Button>(row, "ReminderEntryCustomSnoozeConfirm");
                var futureBeijing = ChinaStandardTime.ToBeijingTime(DuskDueUtc.AddMinutes(40));
                customDate.SelectedDate = futureBeijing.Date;
                customTime.Text = futureBeijing.ToString("HH:mm", CultureInfo.InvariantCulture);
                Settle(center);

                // 1) 时间框长按 Enter (IsRepeat=true) 与确认按钮长按 Enter/Space (IsRepeat=true) 均拦截，0 次提交。
                Keyboard.Focus(customTime);
                Settle(center);
                var timeRepeatHandled = RaisePreviewKeyWithRepeat(customTime, Key.Enter, isRepeat: true);
                Keyboard.Focus(customConfirm);
                Settle(center);
                var confirmRepeatEnter = RaisePreviewKeyWithRepeat(customConfirm, Key.Enter, isRepeat: true);
                var confirmRepeatSpace = RaisePreviewKeyWithRepeat(customConfirm, Key.Space, isRepeat: true);
                Settle(center);
                Check(
                    timeRepeatHandled && confirmRepeatEnter && confirmRepeatSpace &&
                    stateCommits == 0 && coordinator.ActiveEntryCount == 1,
                    $"#401 AC3：自定义稍后长按 IsRepeat 未被拦截：timeEnter={timeRepeatHandled}, confirmEnter={confirmRepeatEnter}, confirmSpace={confirmRepeatSpace}, commits={stateCommits}",
                    failures);

                // 2) 连续双发确认按钮 Invoke（两发在首帧泵送前同时入队，模拟真实快速双击）-> 仅产生 1 次提交且安全关闭空中心。
                var firstInvoked = WindowValidationInput.InvokeButton(customConfirm);
                var secondInvoked = WindowValidationInput.InvokeButton(customConfirm);
                Settle(center);
                Check(
                    firstInvoked && secondInvoked && stateCommits == 1 && coordinator.ActiveEntryCount == 0,
                    $"#401 AC3：自定义稍后确认连续双发异常：first={firstInvoked}, second={secondInvoked}, commits={stateCommits}, entries={coordinator.ActiveEntryCount}。",
                    failures);
            }
        }
        finally
        {
            coordinator?.Dispose();
            DeleteSettingsFiles(settingsPath);
        }
    }

    private static ReminderDeliveryCoordinator CreateCoordinator(DesktopWorkspace workspace) =>
        new(
            workspace,
            () => new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 40,
                Top = 40,
                Opacity = 0.01,
                Topmost = false
            });

    private static bool RaisePreviewKeyWithRepeat(UIElement target, Key key, bool isRepeat)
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
        if (isRepeat)
        {
            var setRepeat = typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
            if (setRepeat is not null)
            {
                setRepeat.Invoke(args, [true]);
            }
            else
            {
                var field = typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs.IsRepeat。");
                field.SetValue(args, true);
            }
        }

        target.RaiseEvent(args);
        return args.Handled;
    }

    private static string CaptureAt144Dpi(
        Window window,
        string directory,
        string name,
        Popup? openPopup,
        ICollection<string> failures)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        var widthDip = Math.Max(1.0, root.ActualWidth);
        var heightDip = Math.Max(1.0, root.ActualHeight);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * scale));

        var baseShot = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        baseShot.Render(root);

        BitmapSource finalShot = baseShot;
        if (openPopup is { IsOpen: true, Child: FrameworkElement popupChild })
        {
            popupChild.UpdateLayout();
            var slot = popupChild.Margin;
            var outerSlot = OverlaySurfaceMaterial.MeasureOuterSlot(popupChild);
            var outerDipW = Math.Max(1.0, outerSlot.Width);
            var outerDipH = Math.Max(1.0, outerSlot.Height);
            var outerPxW = Math.Max(1, (int)Math.Ceiling(outerDipW * scale));
            var outerPxH = Math.Max(1, (int)Math.Ceiling(outerDipH * scale));
            var popupShot = new RenderTargetBitmap(outerPxW, outerPxH, dpi, dpi, PixelFormats.Pbgra32);
            popupShot.Render(popupChild);

            var childTopLeftDip = root.PointFromScreen(popupChild.PointToScreen(new Point(0, 0)));
            var outerTopLeftDip = new Point(childTopLeftDip.X - slot.Left, childTopLeftDip.Y - slot.Top);
            var canvasW = Math.Max(widthDip, outerTopLeftDip.X + outerDipW);
            var canvasH = Math.Max(heightDip, outerTopLeftDip.Y + outerDipH);
            var canvasPxW = Math.Max(1, (int)Math.Ceiling(canvasW * scale));
            var canvasPxH = Math.Max(1, (int)Math.Ceiling(canvasH * scale));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(baseShot, new Rect(0, 0, widthDip, heightDip));
                dc.DrawImage(popupShot, new Rect(outerTopLeftDip.X, outerTopLeftDip.Y, outerDipW, outerDipH));
            }

            var composited = new RenderTargetBitmap(canvasPxW, canvasPxH, dpi, dpi, PixelFormats.Pbgra32);
            composited.Render(visual);
            finalShot = composited;
        }

        var fullPath = Path.Combine(directory, $"{name}.png");
        using (var stream = File.Create(fullPath))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(finalShot));
            encoder.Save(stream);
        }

        Check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"#401 144 DPI 实拍写入失败：{fullPath}", failures);
        return fullPath;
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
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-reminder-snooze-401");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static Border FindRow(DependencyObject root, ActiveReminderOccurrenceKey key) =>
        VisualDescendants<Border>(root)
            .Single(candidate => candidate.Tag is ActiveReminderOccurrenceKey k && k == key);

    private static T FindByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject =>
        VisualDescendants<T>(root)
            .Single(candidate => string.Equals(AutomationProperties.GetAutomationId(candidate), id, StringComparison.Ordinal));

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
            failures.Add($"#401 夹具 {label} 失败：{result.Error}");
        }
    }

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

    private static string CreateTempSettingsPath(string tag) =>
        Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-401-{tag}-{Guid.NewGuid():N}.settings.json");

    private static void Check(bool condition, string failure, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(failure);
        }
    }
}
