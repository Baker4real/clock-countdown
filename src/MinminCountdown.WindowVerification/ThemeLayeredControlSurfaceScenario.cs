using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #357：从真实控件模板测量三级边界、主行动渐变、状态反馈和系统高对比往返。
internal static class ThemeLayeredControlSurfaceScenario
{
    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
    private static readonly SystemContrastPaletteFixture HighContrastPalette = new(
        System.Windows.Media.Color.FromRgb(0x0A, 0x10, 0x1C),
        Colors.White,
        System.Windows.Media.Color.FromRgb(0x1E, 0x29, 0x3B),
        Colors.White,
        Colors.Yellow,
        Colors.Black,
        Colors.Gray);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        MainWindow? main = null;
        ReminderRulesEditorWindow? editor = null;
        ReminderCenterWindow? reminderCenter = null;
        int? reminderPaletteSubscribersBefore = null;
        var settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-theme-layers-{Guid.NewGuid():N}.settings.json");
        var diagnosticPath = settingsPath + ".diagnostic.jsonl";
        try
        {
            using var animation = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();
            VerifyDayResources(theme, failures);
            VerifyAmendedMeasurementsAndNegativeControls(failures);
            main = CreateMainWindow(settingsPath, diagnosticPath);
            var name = Required<TextBox>(main, "CountdownName");
            var date = Required<DatePicker>(main, "CountdownDate");
            var mainPrimary = Required<Button>(main, "SaveCountdownButton");
            var mainSecondary = Required<Button>(main, "FilterButton");

            VerifyInput(main, name, "Main.TextBox", failures);
            VerifyInput(main, date, "Main.DatePicker", failures);
            // #360 安全槽扩大弹层布局范围；输入 hover 探针先在没有遮挡的主窗完成，再打开设置层。
            main.PreferencesPopup.IsOpen = true;
            SettleLayout(main);
            // #362：保存设置升级为 MainPrimaryButton；显式取消承接原暖奶油次级模板覆盖。
            var mainSolidSecondary = Required<Button>(main, "CancelPreferencesButton");
            VerifySecondary(main, mainSecondary, "MainSecondaryButton", "BackgroundBrush", failures);
            VerifySecondary(main, mainSolidSecondary, "MainSecondarySolidButton", "BackgroundBrush", failures);
            VerifyPrimary(main, mainPrimary, "MainPrimaryButton", failures);
            VerifySharedOverlayHover(main, date, failures);

            editor = new ReminderRulesEditorWindow(Array.Empty<ReminderRule>(), new FixedClock(FixtureUtc))
            {
                Owner = main,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            editor.Show();
            WindowValidationInput.Pump(editor.Dispatcher);
            editor.UpdateLayout();
            var combo = ByAutomationId<ComboBox>(editor, "ReminderRuleMode");
            var globalSecondary = ByAutomationId<Button>(editor, "SaveReminderRuleButton");
            var globalPrimary = ByAutomationId<Button>(editor, "AcceptReminderRulesButton");
            VerifyInput(editor, combo, "Global.ComboBox", failures);
            VerifySecondary(editor, globalSecondary, "SecondaryButton", "CanvasBrush", failures);
            VerifyPrimary(editor, globalPrimary, "PrimaryButton", failures);

            var reminderNoteKey = new ActiveReminderOccurrenceKey("theme-layers-note-rule", FixtureUtc.AddMinutes(-5));
            var reminderCountdownKey = new ActiveReminderOccurrenceKey("theme-layers-countdown-rule", FixtureUtc.AddMinutes(-2));
            reminderPaletteSubscribersBefore = CountPaletteChangedSubscribers();
            reminderCenter = CreateReminderCenterWindow(reminderNoteKey, reminderCountdownKey);
            VerifyReminderCenterSurfacesAndSnoozeButton(reminderCenter, reminderNoteKey, reminderCountdownKey, failures);

            VerifyHighContrastAndRestore(theme, main, editor, reminderCenter, reminderNoteKey, reminderCountdownKey,
                name, date, combo, mainPrimary, globalPrimary, mainSecondary, mainSolidSecondary, globalSecondary, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"主题分层场景异常：{exception}");
        }
        finally
        {
            theme.Apply();
            if (reminderCenter is not null)
            {
                reminderCenter.ForceClose();
                WindowValidationInput.Pump(reminderCenter.Dispatcher);
                var subscribersAfterReminderClose = CountPaletteChangedSubscribers();
                if (reminderCenter.IsLoaded ||
                    reminderCenter.IsVisible ||
                    (reminderPaletteSubscribersBefore.HasValue && subscribersAfterReminderClose != reminderPaletteSubscribersBefore.Value))
                {
                    failures.Add(
                        $"ReminderCenterWindow 关闭后未完全卸载或泄漏了 PaletteChanged 订阅（isLoaded={reminderCenter.IsLoaded}，before={reminderPaletteSubscribersBefore}，after={subscribersAfterReminderClose}）。");
                }
            }
            if (editor is not null)
            {
                editor.Close();
                WindowValidationInput.Pump(editor.Dispatcher);
            }
            if (main is not null)
            {
                main.PreferencesPopup.IsOpen = false;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }
            DeleteSettingsFiles(settingsPath);
            if (File.Exists(diagnosticPath)) File.Delete(diagnosticPath);
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；{string.Join(" | ", failures)}");
    }

    private static void VerifyDayResources(ApplicationTheme theme, ICollection<string> failures)
    {
        foreach (var (key, color) in new[]
                 {
                     ("WhisperBorderBrush", "#F2DCD0"),
                     ("ReminderPageBrush", "#FDF6EF"),
                     ("ReminderCardBrush", "#FFFDFA"),
                     ("SecondaryCapsuleBrush", "#F9EAE1"),
                     ("SecondaryCapsuleBorderBrush", "#EBCAC0"),
                     ("SecondaryCapsuleHoverBrush", "#FCEEE7"),
                     ("SecondaryCapsuleHoverBorderBrush", "#CFA090"),
                     ("SecondaryCapsulePressedBrush", "#F6D6C8"),
                     ("InputSlotBrush", "#FFFFFF"),
                     ("InputSlotBorderBrush", "#C99686"),
                     ("InputSlotInsetBrush", "#0A3B190D"),
                     ("InputSlotHoverBorderBrush", "#B07868"),
                     ("MainActionBrush", "#C33957"),
                     ("MainActionHoverBrush", "#B82E4C"),
                     ("MainActionPressedBrush", "#A62642"),
                     ("MainActionFocusBrush", "#C33957"),
                     ("MainActionTextBrush", "#FFFDFB")
                 })
        {
            var actual = Application.Current.TryFindResource(key);
            if (actual is not SolidColorBrush solid || !solid.IsFrozen || solid.Color != Color(color))
            {
                failures.Add($"{key} 不是冻结的题定纯色 {color}，actual={Describe(actual as Brush)}。");
            }
        }

        VerifyGradient(Application.Current.TryFindResource("MainActionGradientBrush") as Brush,
            "MainActionGradientBrush", "#BD405C", "#C33957", failures);
        VerifyGradient(Application.Current.TryFindResource("MainActionHoverGradientBrush") as Brush,
            "MainActionHoverGradientBrush", "#C23A58", "#B82E4C", failures);
        if (Application.Current.TryFindResource("MainActionInnerHighlightBrush") is not SolidColorBrush highlight ||
            !highlight.IsFrozen || highlight.Color != Color("#38FFFFFF"))
        {
            failures.Add("MainActionInnerHighlightBrush 不是冻结的 #38FFFFFF。");
        }

        var gradientIdentity = Application.Current.TryFindResource("MainActionGradientBrush");
        var solidIdentity = Application.Current.TryFindResource("MainActionBrush");
        theme.Apply();
        if (!ReferenceEquals(gradientIdentity, Application.Current.TryFindResource("MainActionGradientBrush")) ||
            !ReferenceEquals(solidIdentity, Application.Current.TryFindResource("MainActionBrush")))
        {
            failures.Add("同日重复 Apply 不应替换内容未变化的冻结渐变/纯色资源实例。");
        }
    }

    private static void VerifyAmendedMeasurementsAndNegativeControls(ICollection<string> failures)
    {
        // 用户 2026-11-27 对 #357/#356 的验收改定及独立复算值；旧冲突值必须继续触发对应失败。
        const double tolerance = 0.0000001;
        void RequireMeasurement(string label, double actual, double expected)
        {
            if (Math.Abs(actual - expected) > tolerance)
                failures.Add($"{label} 复算漂移：expected={expected:0.#######}，actual={actual:0.#######}。");
        }

        var text = Color("#FFFDFB");
        RequireMeasurement("改定常态顶端 #BD405C 对比度 5.1078084",
            ContrastRatio(Color("#BD405C"), text), 5.1078084);
        RequireMeasurement("改定常态底端 #C33957 对比度 5.1183792",
            ContrastRatio(Color("#C33957"), text), 5.1183792);
        RequireMeasurement("改定 hover 顶端 #C23A58 对比度 5.1225474",
            ContrastRatio(Color("#C23A58"), text), 5.1225474);
        RequireMeasurement("改定 hover 底端 #B82E4C 对比度 5.8572837",
            ContrastRatio(Color("#B82E4C"), text), 5.8572837);

        var normalLuminance = RelativeLuminance(Color("#F9EAE1"));
        var hoverLuminance = RelativeLuminance(Color("#FCEEE7"));
        RequireMeasurement("改定次级 hover #FCEEE7 相对亮度 0.8761404", hoverLuminance, 0.8761404);
        RequireMeasurement("改定次级 hover 升亮幅度 3.7815232%",
            (hoverLuminance / normalLuminance - 1) * 100, 3.7815232);
        RequireMeasurement("改定次级 hover 浓墨对比度 13.9182863",
            ContrastRatio(Color("#3B190D"), Color("#FCEEE7")), 13.9182863);

        var oldPrimaryContrast = ContrastRatio(Color("#DF4C6C"), text);
        if (oldPrimaryContrast >= 5.1)
            failures.Add("旧冲突主按钮顶端 #DF4C6C 负控制未识别 <5.1:1。");
        RequireMeasurement("旧冲突主按钮顶端 #DF4C6C 对比度 3.8410265", oldPrimaryContrast, 3.8410265);
        var oldHoverLuminance = RelativeLuminance(Color("#FDE6DC"));
        if (oldHoverLuminance > normalLuminance)
            failures.Add("旧冲突次级 hover #FDE6DC 负控制未识别相对亮度下降。");
        RequireMeasurement("旧冲突次级 hover #FDE6DC 相对亮度 0.8264358", oldHoverLuminance, 0.8264358);
    }

    private static void VerifyInput(Window host, Control input, string label, ICollection<string> failures)
    {
        Keyboard.ClearFocus();
        WindowValidationInput.Pump(host.Dispatcher);
        input.ApplyTemplate();
        host.UpdateLayout();
        if (input.Template?.FindName("Surface", input) is not Border surface)
        {
            failures.Add($"{label} 缺少真实 Surface。");
            return;
        }
        var fill = ExpectedBrush("InputSlotBrush", "#FFFFFF");
        var border = host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("MainCoastFieldBrush", "#807B96") : ExpectedBrush("InputSlotBorderBrush", "#C99686");
        RequireSameBrush(surface.Background, fill, $"{label} 常态白槽", failures);
        RequireSameBrush(surface.BorderBrush, border, $"{label} 常态玫瑰陶土边", failures);
        if (Math.Abs(surface.BorderThickness.Left - 1) > 0.01 ||
            Math.Abs(surface.BorderThickness.Top - 1) > 0.01)
        {
            failures.Add($"{label} 常态边厚不是 1 DIP：{surface.BorderThickness}。");
        }
        VerifyInset(host, input, surface, label, failures);

        WithPointerHover(host, input, () =>
        {
            RequireSameBrush(surface.BorderBrush, host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("EnamelTopBrush", "#585383") : ExpectedBrush("InputSlotHoverBorderBrush", "#B07868"),
                $"{label} 悬停边", failures);
            RequireSameBrush(surface.Background, fill, $"{label} 悬停仍保持白槽", failures);
        }, failures);

        Keyboard.Focus(input);
        WindowValidationInput.Pump(host.Dispatcher);
        host.UpdateLayout();
        if (!input.IsKeyboardFocusWithin)
        {
            failures.Add($"{label} 没有取得真实键盘焦点。");
        }
        RequireSameBrush(surface.BorderBrush, (Brush)host.FindResource("MainActionFocusBrush"),
            $"{label} 聚焦主行动边", failures);
        if (Math.Abs(surface.BorderThickness.Left - 2) > 0.01 ||
            Math.Abs(surface.BorderThickness.Top - 2) > 0.01 || input.FocusVisualStyle is not null)
        {
            failures.Add($"{label} 聚焦不是模板单层 2 DIP 边：{surface.BorderThickness}。");
        }
        Keyboard.ClearFocus();
        WindowValidationInput.Pump(host.Dispatcher);
    }

    private static void VerifySharedOverlayHover(
        MainWindow main,
        DatePicker date,
        ICollection<string> failures)
    {
        var precision = Required<ComboBox>(main, "DisplayPrecision");
        var originalDate = date.SelectedDate;
        var originalDisplayDate = date.DisplayDate;
        var preferencesOpen = main.PreferencesPopup.IsOpen;
        try
        {
            precision.IsDropDownOpen = true;
            SettleLayout(main);
            var comboPopup = precision.Template?.FindName("PART_Popup", precision) as Popup
                ?? throw new InvalidOperationException("共享下拉缺少 PART_Popup。");
            VerifyPickerThemes(main, highContrast =>
            {
                var comboItems = VisualDescendants<ComboBoxItem>(comboPopup.Child)
                    .Where(item => item.IsVisible).ToArray();
                foreach (var item in comboItems) item.ApplyTemplate();
                var selected = comboItems.Single(item => item.IsSelected);
                var unselected = comboItems.FirstOrDefault(item => !item.IsSelected && !item.IsHighlighted && !item.IsMouseOver)
                    ?? throw new InvalidOperationException("共享下拉缺少未选中且未高亮的选项。");
                VerifyPickerHover(main, "下拉", unselected, selected, highContrast, failures);
            });
            precision.IsDropDownOpen = false;
            SettleLayout(main);

            var today = DateTime.Today;
            date.SelectedDate = today.AddDays(today.Day < DateTime.DaysInMonth(today.Year, today.Month) ? 1 : -1);
            date.IsDropDownOpen = true;
            SettleLayout(main);
            var calendarPopup = date.Template?.FindName("PART_Popup", date) as Popup
                ?? throw new InvalidOperationException("共享日历缺少 PART_Popup。");
            var calendar = (Calendar)calendarPopup.Child;
            calendar.DisplayDate = today;
            calendar.SelectedDate = date.SelectedDate;
            SettleLayout(main);
            calendar.UpdateLayout();
            WindowValidationInput.Pump(main.Dispatcher);
            VerifyPickerThemes(main, highContrast =>
            {
                var days = VisualDescendants<CalendarDayButton>(calendar)
                    .Where(button => button.IsVisible && !button.IsBlackedOut && !button.IsInactive).ToArray();
                var ordinary = days.FirstOrDefault(button => !button.IsToday && !button.IsSelected && !button.IsMouseOver)
                    ?? throw new InvalidOperationException($"日历缺少普通日：mode={calendar.DisplayMode}, days={days.Length}");
                VerifyPickerHover(main, "日期", ordinary, days.Single(button => button.IsSelected),
                    highContrast, failures, days.Single(button => button.IsToday));
                VerifyCalendarMonthAndYearButtons(main, calendar, highContrast, failures);
            });
        }
        catch (Exception exception)
        {
            failures.Add($"共享下拉/日历 hover 验证异常：{exception.Message}");
        }
        finally
        {
            precision.IsDropDownOpen = false;
            date.IsDropDownOpen = false;
            date.SelectedDate = originalDate;
            date.DisplayDate = originalDisplayDate;
            main.PreferencesPopup.IsOpen = preferencesOpen;
            SettleLayout(main);
        }
    }

    private static void VerifyPickerThemes(MainWindow main, Action<bool> verify)
    {
        verify(false);
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(
                HighContrastPalette.Window, HighContrastPalette.WindowText, HighContrastPalette.Control,
                HighContrastPalette.ControlText, HighContrastPalette.Highlight,
                HighContrastPalette.HighlightText, HighContrastPalette.GrayText));
            SettleLayout(main);
            verify(true);
        }
        SettleLayout(main);
        verify(false);
    }

    private static void VerifyCalendarMonthAndYearButtons(
        MainWindow main,
        Calendar calendar,
        bool highContrast,
        ICollection<string> failures)
    {
        var originalMode = calendar.DisplayMode;
        var originalDisplayDate = calendar.DisplayDate;
        try
        {
            // #343：只切换实际弹层的 DisplayMode，不代替控件显示目标网格。
            foreach (var mode in new[] { CalendarMode.Year, CalendarMode.Decade })
            {
                calendar.DisplayMode = mode;
                SettleLayout(main);
                calendar.UpdateLayout();
                var buttons = VisualDescendants<CalendarButton>(calendar)
                    .Where(button => button.IsVisible && !button.IsInactive).ToArray();
                var unselected = buttons.FirstOrDefault(button => !button.HasSelectedDays && !button.IsMouseOver);
                var selected = buttons.FirstOrDefault(button => button.HasSelectedDays);
                if (calendar.DisplayMode != mode || unselected is null || selected is null ||
                    VisualDescendants<CalendarDayButton>(calendar).Any(button => button.IsVisible))
                {
                    failures.Add($"日历 {mode} 未显示独立的未选中和选中格：mode={calendar.DisplayMode}, buttons={buttons.Length}, highContrast={highContrast}。");
                    continue;
                }
                VerifyPickerHover(main, mode == CalendarMode.Year ? "月份" : "年份",
                    unselected, selected, highContrast, failures);
            }
        }
        finally
        {
            calendar.DisplayMode = originalMode;
            calendar.DisplayDate = originalDisplayDate;
            SettleLayout(main);
        }
    }

    private static void VerifyPickerHover(
        Window host,
        string label,
        Control unselected,
        Control selected,
        bool highContrast,
        ICollection<string> failures,
        CalendarDayButton? today = null)
    {
        var phase = (highContrast ? "系统高对比" : "日间") + label;
        var hoverBackground = highContrast ? HighContrastPalette.Highlight : Color("#FCEAE3");
        var hoverForeground = highContrast ? HighContrastPalette.HighlightText : Color("#313456");
        var selectedBackground = highContrast ? HighContrastPalette.Highlight :
            Color(selected is ComboBoxItem ? "#FEEFE1" : "#403969");
        var selectedForeground = highContrast ? HighContrastPalette.HighlightText :
            Color(selected is ComboBoxItem ? "#3B190D" : "#FFFEFD");

        void CheckColors(Control item, Color background, Color foreground, string state)
        {
            RequireSolidColor(RequiredSurface(item).Background, background, $"{phase}{state}背景", failures);
            RequireSolidColor(item.Foreground, foreground, $"{phase}{state}前景", failures);
        }

        var resting = RequiredSurface(unselected).Background;
        if (resting is not SolidColorBrush { Color.A: 0 })
            RequireSolidColor(resting, highContrast ? HighContrastPalette.Window : Color("#FFFFFE"),
                $"{phase}未选中常态背景", failures);
        RequireSolidColor(unselected.Foreground, highContrast ? HighContrastPalette.WindowText : Color("#313456"),
            $"{phase}未选中常态前景", failures);
        CheckColors(selected, selectedBackground, selectedForeground, "选中常态");
        WithPointerHover(host, unselected, () =>
            CheckColors(unselected, hoverBackground, hoverForeground, "未选中悬停"), failures);
        if (today is not null)
        {
            WithPointerHover(host, today, () =>
            {
                CheckColors(today, hoverBackground, hoverForeground, "今日悬停");
                RequireSolidColor(RequiredSurface(today).BorderBrush,
                    highContrast ? HighContrastPalette.Highlight : Color("#403969"),
                    $"{phase}今日悬停保留描边", failures);
            }, failures);
        }
        WithPointerHover(host, selected, () =>
            CheckColors(selected, selectedBackground, selectedForeground, "选中优先于悬停"), failures);
    }

    private static void VerifyInset(
        Window host,
        Control input,
        Border surface,
        string label,
        ICollection<string> failures)
    {
        if (input.Template?.FindName("InputSlotTopInset", input) is not Border inset)
        {
            failures.Add($"{label} 缺少 InputSlotTopInset 顶缘微内凹层。");
            return;
        }
        RequireSameBrush(inset.Background, host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("MainCoastTintBrush", "#E0DAF1") : ExpectedBrush("InputSlotInsetBrush", "#0A3B190D"),
            $"{label} 顶缘微内凹色", failures);
        host.UpdateLayout();
        if (Math.Abs(inset.ActualHeight - 1) > 0.01 || inset.ActualWidth <= 0 || inset.IsHitTestVisible)
        {
            failures.Add($"{label} 顶缘内凹层不是可测量的 1 DIP 非命中层：{inset.ActualWidth}x{inset.ActualHeight}。");
            return;
        }
        var outer = Bounds(surface, host);
        var inner = Bounds(inset, host);
        if (inner.Top < outer.Top - 0.01 || inner.Top > outer.Top + 2.01 ||
            inner.Left < outer.Left - 0.01 || inner.Right > outer.Right + 0.01)
        {
            failures.Add($"{label} 顶缘内凹层越出 Surface：outer={outer}，inner={inner}。");
        }
    }

    private static void VerifySecondary(
        Window host,
        Button button,
        string label,
        string outerBrushKey,
        ICollection<string> failures)
    {
        button.ApplyTemplate();
        host.UpdateLayout();
        if (button.Template?.FindName("Surface", button) is not Border surface ||
            button.Template.FindName("InteractionSurface", button) is not FrameworkElement interaction)
        {
            failures.Add($"{label} 缺少真实 Surface/InteractionSurface。");
            return;
        }
        var normal = host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("MainCoastCeramicBrush", "#F9F8FE") : ExpectedBrush("SecondaryCapsuleBrush", "#F9EAE1");
        var normalBorder = host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("MainCoastFieldBrush", "#807B96") : ExpectedBrush("SecondaryCapsuleBorderBrush", "#EBCAC0");
        RequireSameBrush(surface.Background, normal, $"{label} 常态软胶囊填充", failures);
        RequireSameBrush(surface.BorderBrush, normalBorder, $"{label} 常态轻柔暖边", failures);
        RequireSameBrush(button.Foreground, (Brush)host.FindResource("InkBrush"),
            $"{label} 浓墨图文标识", failures);
        if (surface.Background is SolidColorBrush background &&
            button.Foreground is SolidColorBrush foreground &&
            host.TryFindResource(outerBrushKey) is SolidColorBrush outer)
        {
            var textContrast = ContrastRatio(background.Color, foreground.Color);
            if (textContrast < 7) failures.Add($"{label} 浓墨图文对比度 {textContrast:0.####} < 7:1。");
            if (background.Color == outer.Color) failures.Add($"{label} 填充面与外侧 {outerBrushKey} 没有面差。");
        }
        else
        {
            failures.Add($"{label} 无法测量真实填充、文字和外侧表面。");
        }

        SetButtonInput(host, interaction, isMouseOver: true, isPressed: false);
        var hover = host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("PearlBrush", "#FFFEFD") : ExpectedBrush("SecondaryCapsuleHoverBrush", "#FCEEE7");
        RequireSameBrush(surface.Background, hover, $"{label} 悬停填充", failures);
        RequireSameBrush(surface.BorderBrush, host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("PlatformIndigoBrush", "#484371") : ExpectedBrush("SecondaryCapsuleHoverBorderBrush", "#CFA090"),
            $"{label} 悬停边", failures);
        if (hover is SolidColorBrush hoverSurface && button.Foreground is SolidColorBrush hoverForeground)
        {
            var hoverTextContrast = ContrastRatio(hoverSurface.Color, hoverForeground.Color);
            if (hoverTextContrast < 7)
                failures.Add($"{label} 悬停浓墨图文对比度 {hoverTextContrast:0.####} < 7:1。");
        }
        if (normal is SolidColorBrush rest && hover is SolidColorBrush hovered &&
            RelativeLuminance(hovered.Color) <= RelativeLuminance(rest.Color))
        {
            failures.Add($"{label} 悬停未升亮：normal={RelativeLuminance(rest.Color):0.######}，" +
                $"hover={RelativeLuminance(hovered.Color):0.######}。");
        }

        SetButtonInput(host, interaction, isMouseOver: true, isPressed: true);
        RequireSameBrush(surface.Background, host is MainWindow or ReminderRulesEditorWindow ? ExpectedBrush("MainCoastTintBrush", "#E0DAF1") : ExpectedBrush("SecondaryCapsulePressedBrush", "#F6D6C8"),
            $"{label} 按压填充", failures);
        MotionBehavior.ClearInputForValidation(interaction);
        WindowValidationInput.Pump(host.Dispatcher);
    }

    private static ReminderCenterWindow CreateReminderCenterWindow(
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey)
    {
        var center = new ReminderCenterWindow
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };
        center.AddEntry(new ReminderCenterItem(
            noteKey,
            new NoteRecord("theme-layers-note", "提醒中心暖瓷色温验证便签", "2038-07-08", false,
                Array.Empty<string>(), NoReminder.Instance),
            0,
            0));
        center.AddEntry(new ReminderCenterItem(
            countdownKey,
            new CountdownReminderSource(new CountdownRecord(
                "theme-layers-countdown",
                "提醒中心暖瓷色温验证倒计时",
                FixtureUtc.AddDays(3),
                Array.Empty<string>())),
            1,
            0));
        center.Show();
        center.SetDeliveryReady(noteKey);
        center.ShowDeliveryFailure(countdownKey);
        WindowValidationInput.Pump(center.Dispatcher);
        center.UpdateLayout();
        return center;
    }

    private static void VerifyReminderCenterSurfacesAndSnoozeButton(
        ReminderCenterWindow center,
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey,
        ICollection<string> failures)
    {
        if (center.Content is not Border pageSurface)
        {
            failures.Add("ReminderCenterWindow.Content 不是 Border。");
            return;
        }

        RequireSameBrush(pageSurface.Background, ExpectedBrush("LavenderMistBrush", "#EEEAF9"),
            "提醒中心暮雾紫窗底", failures);
        var whisperBorder = ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2");
        var reminderCard = ExpectedBrush("PearlBrush", "#FFFEFD");
        var noteRow = VisualDescendants<Border>(center).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey key && key == noteKey);
        var countdownRow = VisualDescendants<Border>(center).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey key && key == countdownKey);
        foreach (var (row, label) in new[] { (noteRow, "便签卡"), (countdownRow, "倒计时卡") })
        {
            RequireSameBrush(row.Background, reminderCard, $"提醒中心{label}珠光白底", failures);
            RequireSameBrush(row.BorderBrush, whisperBorder, $"提醒中心{label}冷紫细边", failures);
            if (row.CornerRadius != new CornerRadius(12) || row.BorderThickness != new Thickness(1))
                failures.Add($"提醒中心{label}圆角/边厚不符：radius={row.CornerRadius}，border={row.BorderThickness}。");
            var divider = VisualDescendants<Border>(row).SingleOrDefault(border =>
                border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
            RequireSameBrush(divider?.Background, whisperBorder, $"提醒中心{label}中部冷紫分隔线", failures);
            var sourceIcon = ByAutomationId<Border>(row, "ReminderEntrySourceIcon");
            if (sourceIcon.CornerRadius != new CornerRadius(8))
                failures.Add($"提醒中心{label}来源图标圆角应为 8 DIP，实际为 {sourceIcon.CornerRadius}。");
        }

        var noteIcon = ByAutomationId<Border>(noteRow, "ReminderEntrySourceIcon");
        RequireSameBrush(noteIcon.Background, ExpectedBrush("MainCoastTintBrush", "#E0DAF1"), "便签来源图标雾紫底", failures);
        RequireSameBrush(noteIcon.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"), "便签来源图标冷紫边", failures);
        var countdownIcon = ByAutomationId<Border>(countdownRow, "ReminderEntrySourceIcon");
        RequireSameBrush(countdownIcon.Background, ExpectedBrush("PinkTintSoftBrush", "#FEF0F1"), "倒计时来源图标柔粉底", failures);
        RequireSameBrush(countdownIcon.BorderBrush, ExpectedBrush("EnamelRoseBrush", "#AD304B"), "倒计时来源图标玫红边", failures);

        var snooze = ByAutomationId<Button>(noteRow, "ReminderEntrySnoozeButton");
        snooze.ApplyTemplate();
        center.UpdateLayout();
        if (snooze.Template?.FindName("Surface", snooze) is not Border surface ||
            snooze.Template.FindName("InteractionSurface", snooze) is not FrameworkElement interaction)
        {
            failures.Add("ReminderEntrySnoozeButton 缺少真实 Surface/InteractionSurface。");
            return;
        }
        if (snooze.ReadLocalValue(Control.BackgroundProperty) != DependencyProperty.UnsetValue ||
            snooze.ReadLocalValue(Control.BorderBrushProperty) != DependencyProperty.UnsetValue)
        {
            failures.Add("ReminderEntrySnoozeButton 不应以控件本地值覆盖 Background/BorderBrush，避免阻断禁用/高对比状态行为。");
        }

        var normalFill = ExpectedBrush("MainCoastCeramicBrush", "#F9F8FE");
        var normalBorder = ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2");
        RequireSameBrush(surface.Background, normalFill, "稍后提醒常态轻瓷填充", failures);
        RequireSameBrush(surface.BorderBrush, normalBorder, "稍后提醒常态冷紫细边", failures);
        if (surface.Background is SolidColorBrush snoozeBg &&
            snooze.Foreground is SolidColorBrush snoozeFg &&
            noteRow.Background is SolidColorBrush cardBg)
        {
            var snoozeContrast = ContrastRatio(snoozeBg.Color, snoozeFg.Color);
            if (snoozeContrast < 7)
                failures.Add($"稍后提醒暮蓝文字对比度 {snoozeContrast:0.####} < 7:1。");
            if (snoozeBg.Color == cardBg.Color)
                failures.Add("稍后提醒常态轻瓷底与外侧珠光白卡片缺少表面区分。");
        }

        SetButtonInput(center, interaction, isMouseOver: true, isPressed: false);
        RequireSameBrush(surface.Background, ExpectedBrush("MainCoastExpiredBrush", "#F6F4FA"), "稍后提醒悬停填充", failures);
        RequireSameBrush(surface.BorderBrush, ExpectedBrush("MainCoastFieldBrush", "#807B96"), "稍后提醒悬停边", failures);

        SetButtonInput(center, interaction, isMouseOver: true, isPressed: true);
        RequireSameBrush(surface.Background, ExpectedBrush("MainCoastTintBrush", "#E0DAF1"), "稍后提醒按压填充", failures);
        if (surface.RenderTransform is not ScaleTransform scale ||
            Math.Abs(scale.ScaleX - 0.97) > 0.001 ||
            Math.Abs(scale.ScaleY - 0.97) > 0.001)
        {
            failures.Add($"稍后提醒按压未复用 0.97 微缩放：{surface.RenderTransform}。");
        }
        MotionBehavior.ClearInputForValidation(interaction);
        WindowValidationInput.Pump(center.Dispatcher);
        center.UpdateLayout();
        RequireSameBrush(surface.Background, normalFill, "稍后提醒结束交互后恢复轻瓷填充", failures);
        RequireSameBrush(surface.BorderBrush, normalBorder, "稍后提醒结束交互后恢复冷紫细边", failures);

        var heading = VisualDescendants<TextBlock>(center).Single(text => text.Text == "提醒中心");
        var noteSource = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "便签");
        var countdownSource = VisualDescendants<TextBlock>(countdownRow).Single(text => text.Text == "倒计时");
        var noteTitle = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "提醒中心暖瓷色温验证便签");
        var scheduledMoment = ByAutomationId<TextBlock>(noteRow, "ReminderEntryScheduledMoment");
        var deliveryError = ByAutomationId<TextBlock>(countdownRow, "ReminderEntryDeliveryError");
        foreach (var (textElement, name) in new[]
                 {
                     (heading, "窗口主标题"),
                     (noteTitle, "卡片主文字"),
                     (noteSource, "便签来源类别文字"),
                     (countdownSource, "倒计时来源类别文字"),
                     (scheduledMoment, "辅助时间文字"),
                     (deliveryError, "危险错误文字")
                 })
        {
            if (textElement.Foreground is not SolidColorBrush fg ||
                pageSurface.Background is not SolidColorBrush pageBg ||
                noteRow.Background is not SolidColorBrush entryCardBg)
            {
                failures.Add($"提醒中心 {name} 缺少实心前景/背景画刷。");
                continue;
            }
            var cardRatio = ContrastRatio(entryCardBg.Color, fg.Color);
            var pageRatio = ContrastRatio(pageBg.Color, fg.Color);
            if (cardRatio < 4.5)
                failures.Add($"提醒中心 {name} 在清透暖瓷卡片上的对比度 {cardRatio:0.####} < 4.5:1。");
            if (pageRatio < 4.5)
                failures.Add($"提醒中心 {name} 在暖奶油窗底上的对比度 {pageRatio:0.####} < 4.5:1。");
        }

        var countBadge = ByAutomationId<Border>(center, "ReminderCenterCountBadge");
        RequireSameBrush(countBadge.Background, ExpectedBrush("PearlBrush", "#FFFEFD"), "顶栏计数胶囊珠光白底", failures);
        RequireSameBrush(countBadge.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"), "顶栏计数胶囊冷紫细边", failures);
        if (countBadge.Child is TextBlock countText &&
            countBadge.Background is SolidColorBrush badgeBg &&
            countText.Foreground is SolidColorBrush badgeFg)
        {
            RequireSameBrush(countText.Foreground, ExpectedBrush("DuskInkBrush", "#313456"), "顶栏计数胶囊暮蓝文字", failures);
            var badgeRatio = ContrastRatio(badgeBg.Color, badgeFg.Color);
            if (badgeRatio < 4.5)
                failures.Add($"顶栏计数胶囊文字对比度 {badgeRatio:0.####} < 4.5:1。");
        }
        else
        {
            failures.Add("顶栏计数胶囊缺少内部计数 TextBlock 或实心前景/背景画刷。");
        }

        var minimize = ByAutomationId<Button>(center, "ReminderCenterMinimizeToTaskbar");
        minimize.ApplyTemplate();
        center.UpdateLayout();
        if (minimize.Template?.FindName("Surface", minimize) is not Border minSurface ||
            minimize.Template.FindName("InteractionSurface", minimize) is not FrameworkElement minInteraction)
        {
            failures.Add("ReminderCenterMinimizeToTaskbar 缺少真实 Surface/InteractionSurface。");
            return;
        }
        RequireSameBrush(minimize.Foreground, ExpectedBrush("DuskInkBrush", "#313456"), "顶栏收起胶囊按钮暮蓝前景", failures);
        RequireSameBrush(minSurface.Background, ExpectedBrush("PearlBrush", "#FFFEFD"), "顶栏收起胶囊按钮常态珠光白底", failures);
        RequireSameBrush(minSurface.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"), "顶栏收起胶囊按钮常态冷紫细边", failures);
        SetButtonInput(center, minInteraction, isMouseOver: true, isPressed: false);
        RequireSameBrush(minSurface.Background, ExpectedBrush("MainCoastExpiredBrush", "#F6F4FA"), "顶栏收起悬停轻瓷底", failures);
        RequireSameBrush(minSurface.BorderBrush, ExpectedBrush("MainCoastFieldBrush", "#807B96"), "顶栏收起悬停细边", failures);
        if (minSurface.Background is SolidColorBrush minHoverBg && minimize.Foreground is SolidColorBrush minFg)
        {
            var minHoverRatio = ContrastRatio(minHoverBg.Color, minFg.Color);
            if (minHoverRatio < 4.5)
                failures.Add($"顶栏收起悬停态文字对比度 {minHoverRatio:0.####} < 4.5:1。");
        }
        MotionBehavior.ClearInputForValidation(minInteraction);
        WindowValidationInput.Pump(center.Dispatcher);
        center.UpdateLayout();
        RequireSameBrush(minSurface.Background, ExpectedBrush("PearlBrush", "#FFFEFD"), "顶栏收起移开后恢复常态珠光白底", failures);
        RequireSameBrush(minSurface.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"), "顶栏收起移开后恢复常态冷紫细边", failures);

        // #374：第一行 34 DIP 紧凑主次按钮与第二行 30 DIP 轻量幽灵延伸按钮（常态透明零外框、InlineActionEditBrush 图文对比度 >= 4.5:1、悬停 OverlayHoverBrush+细暖边、按压 0.97 微缩放）。
        var noteAck = VisualDescendants<Button>(noteRow)
            .Single(button => AutomationProperties.GetName(button).StartsWith("知道了：", StringComparison.Ordinal));
        VerifyPrimary(center, noteAck, "提醒中心知道了主按钮", failures);
        if (Math.Abs(noteAck.MinHeight - 34) > 0.01 || Math.Abs(noteAck.MinWidth - 84) > 0.01 ||
            noteAck.Padding != new Thickness(10, 0, 10, 0) ||
            Math.Abs(snooze.MinHeight - 34) > 0.01 || Math.Abs(snooze.MinWidth - 108) > 0.01 ||
            snooze.Padding != new Thickness(10, 0, 10, 0))
        {
            failures.Add($"提醒中心第一行按钮紧凑尺寸不符：ack=({noteAck.MinWidth},{noteAck.MinHeight},{noteAck.Padding})，snooze=({snooze.MinWidth},{snooze.MinHeight},{snooze.Padding})。");
        }

        var noteComplete = VisualDescendants<Button>(noteRow)
            .Single(button => AutomationProperties.GetName(button).StartsWith("完成便签：", StringComparison.Ordinal));
        var noteOpenSource = VisualDescendants<Button>(noteRow)
            .Single(button => AutomationProperties.GetName(button).StartsWith("打开便签来源：", StringComparison.Ordinal));
        var countdownOpenSource = VisualDescendants<Button>(countdownRow)
            .Single(button => AutomationProperties.GetName(button).StartsWith("打开倒计时来源：", StringComparison.Ordinal));
        var inlineEdit = ExpectedBrush("PlatformIndigoBrush", "#484371");
        var overlayHover = ExpectedBrush("MainCoastTintBrush", "#E0DAF1");
        var hoverBorder = ExpectedBrush("MainCoastFieldBrush", "#807B96");
        var pressedFill = ExpectedBrush("MainCoastTintBrush", "#E0DAF1");
        foreach (var (ghost, ghostName) in new[]
                 {
                     (noteComplete, "便签完成便签幽灵按钮"),
                     (noteOpenSource, "便签打开来源幽灵按钮"),
                     (countdownOpenSource, "倒计时打开来源幽灵按钮")
                 })
        {
            ghost.ApplyTemplate();
            center.UpdateLayout();
            if (ghost.Template?.FindName("Surface", ghost) is not Border ghostSurface ||
                ghost.Template.FindName("InteractionSurface", ghost) is not FrameworkElement ghostInteraction)
            {
                failures.Add($"{ghostName} 缺少真实 Surface/InteractionSurface。");
                continue;
            }
            if (Math.Abs(ghost.MinHeight - 30) > 0.01 || Math.Abs(ghost.MinWidth) > 0.01 ||
                ghost.Padding != new Thickness(8, 0, 8, 0) ||
                ghost.BorderThickness != new Thickness(0) ||
                ghostSurface.Background is not SolidColorBrush { Color.A: 0 } ||
                ghostSurface.BorderBrush is not SolidColorBrush { Color.A: 0 })
            {
                failures.Add($"{ghostName} 未满足 MinHeight=30、MinWidth=0、Padding=8,0 与常态全透明零外框。");
            }
            RequireSameBrush(ghost.Foreground, inlineEdit, $"{ghostName} 深暖棕图文前景", failures);
            foreach (var shape in VisualDescendants<System.Windows.Shapes.Shape>(ghost))
            {
                RequireSameBrush(shape.Stroke, inlineEdit, $"{ghostName} 图标描边", failures);
            }
            if (ghost.Foreground is SolidColorBrush ghostFg &&
                pageSurface.Background is SolidColorBrush pageBgBrush &&
                noteRow.Background is SolidColorBrush cardBgBrush &&
                overlayHover is SolidColorBrush hoverBgBrush)
            {
                if (ContrastRatio(cardBgBrush.Color, ghostFg.Color) < 4.5 ||
                    ContrastRatio(pageBgBrush.Color, ghostFg.Color) < 4.5 ||
                    ContrastRatio(hoverBgBrush.Color, ghostFg.Color) < 4.5)
                {
                    failures.Add($"{ghostName} 在卡片/窗底/蜜桃悬停底上的对比度低于 4.5:1。");
                }
            }

            SetButtonInput(center, ghostInteraction, isMouseOver: true, isPressed: false);
            RequireSameBrush(ghostSurface.Background, overlayHover, $"{ghostName} 悬停柔和蜜桃浅底", failures);
            RequireSameBrush(ghostSurface.BorderBrush, hoverBorder, $"{ghostName} 悬停 1 DIP 细暖边", failures);
            SetButtonInput(center, ghostInteraction, isMouseOver: true, isPressed: true);
            RequireSameBrush(ghostSurface.Background, pressedFill, $"{ghostName} 按压填充", failures);
            if (ghostSurface.RenderTransform is not ScaleTransform ghostScale ||
                Math.Abs(ghostScale.ScaleX - 0.97) > 0.001 ||
                Math.Abs(ghostScale.ScaleY - 0.97) > 0.001)
            {
                failures.Add($"{ghostName} 按压未执行 0.97 微缩放。");
            }
            MotionBehavior.ClearInputForValidation(ghostInteraction);
            WindowValidationInput.Pump(center.Dispatcher);
            center.UpdateLayout();
            if (ghostSurface.Background is not SolidColorBrush { Color.A: 0 } ||
                ghostSurface.BorderBrush is not SolidColorBrush { Color.A: 0 })
            {
                failures.Add($"{ghostName} 移开后未恢复全透明背景与边框。");
            }
        }
    }

    private static void VerifyPrimary(Window host, Button button, string label, ICollection<string> failures)
    {
        button.ApplyTemplate();
        host.UpdateLayout();
        if (button.Template?.FindName("Surface", button) is not Border surface ||
            button.Template.FindName("InteractionSurface", button) is not FrameworkElement interaction)
        {
            failures.Add($"{label} 缺少真实 Surface/InteractionSurface。");
            return;
        }
        var usesDuskEnamel = host is MainWindow or ReminderCenterWindow or ReminderRulesEditorWindow;
        var normal = usesDuskEnamel ? ExpectedGradient("FloatingEnamelBrush", "#585383", "#403969") : ExpectedGradient("MainActionGradientBrush", "#BD405C", "#C33957");
        VerifyGradient(surface.Background, $"{label} 常态", usesDuskEnamel ? "#585383" : "#BD405C", usesDuskEnamel ? "#403969" : "#C33957", failures);
        RequireSameBrush(button.Foreground, usesDuskEnamel ? ExpectedBrush("PearlBrush", "#FFFEFD") : ExpectedBrush("MainActionTextBrush", "#FFFDFB"),
            $"{label} 浅白文字", failures);
        if (normal is LinearGradientBrush gradient && button.Foreground is SolidColorBrush foreground)
        {
            var brightest = gradient.GradientStops
                .OrderByDescending(stop => RelativeLuminance(stop.Color)).First().Color;
            var ratio = ContrastRatio(brightest, foreground.Color);
            if (ratio < 5.1)
            {
                failures.Add($"{label} 文字在最亮渐变端 {brightest} 的对比度 {ratio:0.####} < 5.1:1。");
            }
        }
        VerifyInnerHighlight(host, surface, button, label, failures);

        SetButtonInput(host, interaction, isMouseOver: true, isPressed: false);
        VerifyGradient(surface.Background, $"{label} 悬停", usesDuskEnamel ? "#585383" : "#C23A58", usesDuskEnamel ? "#403969" : "#B82E4C", failures);
        SetButtonInput(host, interaction, isMouseOver: true, isPressed: true);
        RequireSameBrush(surface.Background, usesDuskEnamel ? ExpectedBrush("EnamelBaseBrush", "#403969") : ExpectedBrush("MainActionPressedBrush", "#A62642"),
            $"{label} 按压", failures);
        MotionBehavior.ClearInputForValidation(interaction);
        WindowValidationInput.Pump(host.Dispatcher);
    }

    private static void VerifyInnerHighlight(
        Window host,
        Border surface,
        Button button,
        string label,
        ICollection<string> failures)
    {
        if (button.Template?.FindName("InnerHighlight", button) is not Border highlight)
        {
            failures.Add($"{label} 缺少 InnerHighlight 顶缘内高光。");
            return;
        }
        var usesDuskEnamel = host is MainWindow or ReminderCenterWindow or ReminderRulesEditorWindow;
        RequireSameBrush(highlight.BorderBrush, usesDuskEnamel ? ExpectedBrush("MainEnamelGlintBrush", "#14FFFFFF") : ExpectedBrush("MainActionInnerHighlightBrush", "#38FFFFFF"),
            $"{label} 内高光色", failures);
        host.UpdateLayout();
        if (Math.Abs(highlight.ActualHeight - 1) > 0.01 ||
            Math.Abs(highlight.BorderThickness.Top - 1) > 0.01 || highlight.IsHitTestVisible)
        {
            failures.Add($"{label} 内高光不是 1 DIP 非命中顶缘：{highlight.ActualHeight}，{highlight.BorderThickness}。");
            return;
        }
        var outer = Bounds(surface, host);
        var inner = Bounds(highlight, host);
        if (inner.Top < outer.Top - 0.01 || inner.Left < outer.Left - 0.01 ||
            inner.Right > outer.Right + 0.01 || inner.Bottom > outer.Bottom + 0.01)
        {
            failures.Add($"{label} 内高光越出圆角 Surface：outer={outer}，inner={inner}。");
        }
    }

    private static void VerifyHighContrastAndRestore(
        ApplicationTheme theme,
        MainWindow main,
        Window editor,
        ReminderCenterWindow reminderCenter,
        ActiveReminderOccurrenceKey reminderNoteKey,
        ActiveReminderOccurrenceKey reminderCountdownKey,
        Control name,
        Control date,
        Control combo,
        Button mainPrimary,
        Button globalPrimary,
        Button mainSecondary,
        Button mainSolidSecondary,
        Button globalSecondary,
        ICollection<string> failures)
    {
        void ResetPointerAndFocus()
        {
            WithPointerHover(main, mainPrimary, static () => { }, failures, requireTargetHover: false);
            WithPointerHover(editor, globalPrimary, static () => { }, failures, requireTargetHover: false);
            Keyboard.ClearFocus();
            WindowValidationInput.Pump(main.Dispatcher);
            WindowValidationInput.Pump(editor.Dispatcher);
            main.UpdateLayout();
            editor.UpdateLayout();
        }

        ResetPointerAndFocus();
        // #362：编辑器激活会按既有窗外轻触契约关闭设置层；重新经真实主窗打开后再测其次级按钮高对比资源。
        main.Activate();
        main.PreferencesPopup.IsOpen = true;
        SettleLayout(main);
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(
                HighContrastPalette.Window, HighContrastPalette.WindowText, HighContrastPalette.Control,
                HighContrastPalette.ControlText, HighContrastPalette.Highlight,
                HighContrastPalette.HighlightText, HighContrastPalette.GrayText));
            theme.Apply();
            SettleLayout(main);
            WindowValidationInput.Pump(editor.Dispatcher);
            editor.UpdateLayout();
            foreach (var (button, label) in new[] { (mainPrimary, "MainPrimaryButton"), (globalPrimary, "PrimaryButton") })
            {
                button.ApplyTemplate();
                var surface = (Border?)button.Template?.FindName("Surface", button);
                RequireSolidColor(surface?.Background, HighContrastPalette.Highlight,
                    $"系统高对比 {label} Highlight 实心底", failures);
                RequireSolidColor(button.Foreground, HighContrastPalette.HighlightText,
                    $"系统高对比 {label} HighlightText", failures);
                var highlight = (Border?)button.Template?.FindName("InnerHighlight", button);
                if (highlight is null || highlight.Visibility != Visibility.Collapsed)
                    failures.Add($"系统高对比 {label} 内高光未按父票隐藏。");
            }
            foreach (var (input, label) in new[] { (name, "TextBox"), (date, "DatePicker"), (combo, "ComboBox") })
            {
                input.ApplyTemplate();
                var surface = (Border?)input.Template?.FindName("Surface", input);
                RequireSolidColor(surface?.Background, HighContrastPalette.Window,
                    $"系统高对比 {label} Window 输入槽", failures);
                var expectedBorder = input.IsMouseOver || input.IsKeyboardFocusWithin
                    ? HighContrastPalette.Highlight
                    : HighContrastPalette.WindowText;
                RequireSolidColor(surface?.BorderBrush, expectedBorder,
                    $"系统高对比 {label} 状态硬边（hover={input.IsMouseOver}，focus={input.IsKeyboardFocusWithin}）", failures);
            }
            foreach (var (button, label) in new[]
                     {
                         (mainSecondary, "MainSecondaryButton"),
                         (mainSolidSecondary, "MainSecondarySolidButton"),
                         (globalSecondary, "SecondaryButton")
                     })
            {
                button.ApplyTemplate();
                var surface = (Border?)button.Template?.FindName("Surface", button);
                RequireSolidColor(surface?.BorderBrush, HighContrastPalette.WindowText,
                    $"系统高对比 {label} WindowText 硬边", failures);
            }
            RequireSolidColor(Application.Current.TryFindResource("WhisperBorderBrush") as Brush,
                HighContrastPalette.WindowText, "系统高对比容器柔边 WindowText", failures);

            WindowValidationInput.Pump(reminderCenter.Dispatcher);
            reminderCenter.UpdateLayout();
            var reminderPageSurface = (Border)reminderCenter.Content;
            var reminderNoteRow = VisualDescendants<Border>(reminderCenter).Single(border =>
                border.Tag is ActiveReminderOccurrenceKey key && key == reminderNoteKey);
            var reminderCountdownRow = VisualDescendants<Border>(reminderCenter).Single(border =>
                border.Tag is ActiveReminderOccurrenceKey key && key == reminderCountdownKey);
            var reminderNoteDivider = VisualDescendants<Border>(reminderNoteRow).Single(border =>
                border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
            var reminderNoteIcon = ByAutomationId<Border>(reminderNoteRow, "ReminderEntrySourceIcon");
            var reminderCountdownIcon = ByAutomationId<Border>(reminderCountdownRow, "ReminderEntrySourceIcon");
            var reminderNoteSnooze = ByAutomationId<Button>(reminderNoteRow, "ReminderEntrySnoozeButton");
            var reminderDisabledSnooze = ByAutomationId<Button>(reminderCountdownRow, "ReminderEntrySnoozeButton");
            reminderNoteSnooze.ApplyTemplate();
            reminderDisabledSnooze.ApplyTemplate();
            RequireSolidColor(reminderPageSurface.Background, HighContrastPalette.Window, "系统高对比提醒中心窗底 Window", failures);
            RequireSolidColor(reminderNoteRow.Background, HighContrastPalette.Window, "系统高对比提醒中心卡片 Window", failures);
            RequireSolidColor(reminderNoteRow.BorderBrush, HighContrastPalette.WindowText, "系统高对比提醒中心卡片柔边 WindowText", failures);
            RequireSolidColor(reminderNoteDivider.Background, HighContrastPalette.WindowText, "系统高对比提醒中心分隔线 WindowText", failures);
            RequireSolidColor(reminderNoteIcon.Background, HighContrastPalette.Window, "系统高对比便签来源图标底 Window", failures);
            RequireSolidColor(reminderNoteIcon.BorderBrush, HighContrastPalette.WindowText, "系统高对比便签来源图标边 WindowText", failures);
            RequireSolidColor(reminderCountdownIcon.Background, HighContrastPalette.Window, "系统高对比倒计时来源图标底 Window", failures);
            RequireSolidColor(reminderCountdownIcon.BorderBrush, HighContrastPalette.Highlight, "系统高对比倒计时来源图标边 Highlight", failures);
            RequireSolidColor(RequiredSurface(reminderNoteSnooze).Background, HighContrastPalette.Window, "系统高对比稍后提醒常态底 Window", failures);
            RequireSolidColor(RequiredSurface(reminderNoteSnooze).BorderBrush, HighContrastPalette.WindowText, "系统高对比稍后提醒常态边 WindowText", failures);
            RequireSolidColor(RequiredSurface(reminderDisabledSnooze).Background, HighContrastPalette.Control, "系统高对比稍后提醒禁用底 Control", failures);
            RequireSolidColor(RequiredSurface(reminderDisabledSnooze).BorderBrush, HighContrastPalette.GrayText, "系统高对比稍后提醒禁用边 GrayText", failures);

            if (HighContrastPalette.Window == HighContrastPalette.Control)
            {
                failures.Add("系统高对比测试调色板必须保证 Window != Control，以区分活动窗口表面与禁用/控件表面。");
            }

            var reminderNoteComplete = VisualDescendants<Button>(reminderNoteRow)
                .Single(button => AutomationProperties.GetName(button).StartsWith("完成便签：", StringComparison.Ordinal));
            var reminderNoteOpenSource = VisualDescendants<Button>(reminderNoteRow)
                .Single(button => AutomationProperties.GetName(button).StartsWith("打开便签来源：", StringComparison.Ordinal));
            var reminderCountdownOpenSource = VisualDescendants<Button>(reminderCountdownRow)
                .Single(button => AutomationProperties.GetName(button).StartsWith("打开倒计时来源：", StringComparison.Ordinal));
            foreach (var (ghost, ghostLabel) in new[]
                     {
                         (reminderNoteComplete, "便签完成便签幽灵按钮"),
                         (reminderNoteOpenSource, "便签打开来源幽灵按钮"),
                         (reminderCountdownOpenSource, "倒计时打开来源幽灵按钮")
                     })
            {
                ghost.ApplyTemplate();
                reminderCenter.UpdateLayout();
                if (ghost.Template?.FindName("Surface", ghost) is not Border ghostSurface ||
                    ghost.Template.FindName("FocusCapsule", ghost) is not Border ghostFocusCapsule ||
                    ghost.Template.FindName("FocusRing", ghost) is not Border ghostFocusRing ||
                    ghost.Template.FindName("InteractionSurface", ghost) is not FrameworkElement ghostInteraction)
                {
                    failures.Add($"系统高对比 {ghostLabel} 缺少真实模板部件。");
                    continue;
                }

                RequireSolidColor(ghostSurface.Background, HighContrastPalette.Window, $"系统高对比 {ghostLabel} 常态底 Window", failures);
                RequireSolidColor(ghostSurface.BorderBrush, HighContrastPalette.WindowText, $"系统高对比 {ghostLabel} 常态边 WindowText", failures);
                RequireSolidColor(ghost.Foreground, HighContrastPalette.WindowText, $"系统高对比 {ghostLabel} 常态前景 WindowText", failures);

                try
                {
                    SetButtonInput(reminderCenter, ghostInteraction, isMouseOver: true, isPressed: false);
                    RequireSolidColor(ghostSurface.Background, HighContrastPalette.Window,
                        $"系统高对比 {ghostLabel} 悬停 Surface 底 Window（非 Control）", failures);
                    RequireSolidColor(ghostSurface.BorderBrush, HighContrastPalette.Highlight,
                        $"系统高对比 {ghostLabel} 悬停 Surface 边 Highlight", failures);
                    RequireSolidColor(ghost.Foreground, HighContrastPalette.WindowText,
                        $"系统高对比 {ghostLabel} 悬停前景 WindowText", failures);
                }
                finally
                {
                    MotionBehavior.ClearInputForValidation(ghostInteraction);
                    WindowValidationInput.Pump(reminderCenter.Dispatcher);
                    reminderCenter.UpdateLayout();
                }

                try
                {
                    reminderCenter.Activate();
                    Keyboard.Focus(ghost);
                    FocusVisualState.SetIsKeyboardFocusVisible(ghost, true);
                    WindowValidationInput.Pump(reminderCenter.Dispatcher);
                    reminderCenter.UpdateLayout();
                    RequireSolidColor(ghostSurface.Background, HighContrastPalette.Window,
                        $"系统高对比 {ghostLabel} 键盘聚焦 Surface 底 Window（非 Control）", failures);
                    RequireSolidColor(ghostFocusCapsule.Background, HighContrastPalette.Window,
                        $"系统高对比 {ghostLabel} 键盘聚焦 FocusCapsule 底 Window（非 Control）", failures);
                    RequireSolidColor(ghostFocusCapsule.BorderBrush, HighContrastPalette.Highlight,
                        $"系统高对比 {ghostLabel} 键盘聚焦 FocusCapsule 边 Highlight", failures);
                    RequireSolidColor(ghostFocusRing.BorderBrush, HighContrastPalette.Highlight,
                        $"系统高对比 {ghostLabel} 键盘聚焦 FocusRing 边 Highlight", failures);
                    if (ghostFocusRing.BorderThickness != new Thickness(2))
                    {
                        failures.Add($"系统高对比 {ghostLabel} 键盘聚焦 FocusRing 粗细应为 2 DIP，实际为 {ghostFocusRing.BorderThickness}。");
                    }
                    RequireSolidColor(ghost.Foreground, HighContrastPalette.WindowText,
                        $"系统高对比 {ghostLabel} 键盘聚焦前景 WindowText", failures);
                }
                finally
                {
                    FocusVisualState.SetIsKeyboardFocusVisible(ghost, false);
                    Keyboard.ClearFocus();
                    WindowValidationInput.Pump(reminderCenter.Dispatcher);
                    reminderCenter.UpdateLayout();
                }
            }
        }
        theme.Apply();
        ResetPointerAndFocus();
        SettleLayout(main);
        WindowValidationInput.Pump(editor.Dispatcher);
        editor.UpdateLayout();
        WindowValidationInput.Pump(reminderCenter.Dispatcher);
        reminderCenter.UpdateLayout();
        var restoredPageSurface = (Border)reminderCenter.Content;
        var restoredNoteRow = VisualDescendants<Border>(reminderCenter).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey key && key == reminderNoteKey);
        var restoredCountdownRow = VisualDescendants<Border>(reminderCenter).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey key && key == reminderCountdownKey);
        var restoredNoteDivider = VisualDescendants<Border>(restoredNoteRow).Single(border =>
            border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
        var restoredNoteIcon = ByAutomationId<Border>(restoredNoteRow, "ReminderEntrySourceIcon");
        var restoredCountdownIcon = ByAutomationId<Border>(restoredCountdownRow, "ReminderEntrySourceIcon");
        var restoredNoteSnooze = ByAutomationId<Button>(restoredNoteRow, "ReminderEntrySnoozeButton");
        RequireSameBrush(restoredPageSurface.Background, ExpectedBrush("LavenderMistBrush", "#EEEAF9"),
            "关闭系统高对比后提醒中心窗底 #EEEAF9", failures);
        RequireSameBrush(restoredNoteRow.Background, ExpectedBrush("PearlBrush", "#FFFEFD"),
            "关闭系统高对比后提醒中心卡片底 #FFFEFD", failures);
        RequireSameBrush(restoredNoteRow.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"),
            "关闭系统高对比后提醒中心卡片冷紫边 #D2CCE2", failures);
        RequireSameBrush(restoredNoteDivider.Background, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"),
            "关闭系统高对比后提醒中心分隔线 #D2CCE2", failures);
        RequireSameBrush(restoredNoteIcon.Background, ExpectedBrush("MainCoastTintBrush", "#E0DAF1"),
            "关闭系统高对比后便签来源图标雾紫底", failures);
        RequireSameBrush(restoredNoteIcon.BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"),
            "关闭系统高对比后便签来源图标冷紫边", failures);
        RequireSameBrush(restoredCountdownIcon.Background, ExpectedBrush("PinkTintSoftBrush", "#FEF0F1"),
            "关闭系统高对比后倒计时来源图标柔粉底", failures);
        RequireSameBrush(restoredCountdownIcon.BorderBrush, ExpectedBrush("EnamelRoseBrush", "#AD304B"),
            "关闭系统高对比后倒计时来源图标玫红边", failures);
        RequireSameBrush(RequiredSurface(restoredNoteSnooze).Background, ExpectedBrush("MainCoastCeramicBrush", "#F9F8FE"),
            "关闭系统高对比后稍后提醒轻瓷底", failures);
        RequireSameBrush(RequiredSurface(restoredNoteSnooze).BorderBrush, ExpectedBrush("MainCoastEdgeBrush", "#D2CCE2"),
            "关闭系统高对比后稍后提醒冷紫细边", failures);
        var restoredNoteComplete = VisualDescendants<Button>(restoredNoteRow)
            .Single(button => AutomationProperties.GetName(button).StartsWith("完成便签：", StringComparison.Ordinal));
        restoredNoteComplete.ApplyTemplate();
        if (restoredNoteComplete.Template?.FindName("Surface", restoredNoteComplete) is Border restoredGhostSurface &&
            restoredNoteComplete.Template.FindName("InteractionSurface", restoredNoteComplete) is FrameworkElement restoredGhostInteraction)
        {
            if (restoredGhostSurface.Background is not SolidColorBrush { Color.A: 0 } ||
                restoredGhostSurface.BorderBrush is not SolidColorBrush { Color.A: 0 })
            {
                failures.Add("关闭系统高对比后第二行幽灵按钮未恢复常态全透明零外框。");
            }
            try
            {
                SetButtonInput(reminderCenter, restoredGhostInteraction, isMouseOver: true, isPressed: false);
                RequireSameBrush(restoredGhostSurface.Background, ExpectedBrush("MainCoastTintBrush", "#E0DAF1"),
                    "关闭系统高对比后第二行幽灵按钮悬停雾紫底 #E0DAF1", failures);
            }
            finally
            {
                MotionBehavior.ClearInputForValidation(restoredGhostInteraction);
                WindowValidationInput.Pump(reminderCenter.Dispatcher);
                reminderCenter.UpdateLayout();
            }
        }
        VerifyGradient(Application.Current.TryFindResource("MainActionGradientBrush") as Brush,
            "关闭系统高对比后 MainActionGradientBrush", "#BD405C", "#C33957", failures);
        VerifyGradient(Application.Current.TryFindResource("MainActionHoverGradientBrush") as Brush,
            "关闭系统高对比后 MainActionHoverGradientBrush", "#C23A58", "#B82E4C", failures);
        foreach (var button in new[] { mainPrimary, globalPrimary })
        {
            button.ApplyTemplate();
            if ((Border?)button.Template?.FindName("InnerHighlight", button) is not { Visibility: Visibility.Visible })
                failures.Add($"关闭系统高对比后 {button.Name} 内高光未恢复。");
        }
        foreach (var input in new[] { name, date, combo })
        {
            input.ApplyTemplate();
            var surface = (Border?)input.Template?.FindName("Surface", input);
            RequireSameBrush(surface?.Background, ExpectedBrush("InputSlotBrush", "#FFFFFF"),
                $"关闭系统高对比后 {input.Name} 白槽", failures);
            var expectedBorderKey = input.IsKeyboardFocusWithin
                ? "MainActionFocusBrush"
                : input.IsMouseOver ? "InputSlotHoverBorderBrush" : "InputSlotBorderBrush";
            var expectedBorderColor = input.IsKeyboardFocusWithin
                ? "#C33957"
                : input.IsMouseOver ? "#B07868" : "#C99686";
            if (ReferenceEquals(name, input) || ReferenceEquals(date, input) || ReferenceEquals(combo, input))
                (expectedBorderKey, expectedBorderColor) = input.IsKeyboardFocusWithin ? ("PlatformIndigoBrush", "#484371") :
                    input.IsMouseOver ? ("EnamelTopBrush", "#585383") : ("MainCoastFieldBrush", "#807B96");
            RequireSameBrush(surface?.BorderBrush, ExpectedBrush(expectedBorderKey, expectedBorderColor),
                $"关闭系统高对比后 {input.Name} 状态边（hover={input.IsMouseOver}，focus={input.IsKeyboardFocusWithin}）", failures);
        }

        if (main.PreferencesPopup.IsOpen)
        {
            PopupMotionBehavior.Close(main.PreferencesPopup, immediate: true);
            SettleLayout(main);
        }
    }

    private static MainWindow CreateMainWindow(string settingsPath, string diagnosticPath)
    {
        var workspace = DesktopWorkspace.Load(
            settingsPath,
            new SettingsStore(clock: new FixedClock(FixtureUtc)));
        var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        var main = new MainWindow(workspace, calendar, new DiagnosticLogger(diagnosticPath), AppContext.BaseDirectory)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };
        main.Closed += (_, _) => calendar.Dispose();
        main.Show();
        main.Activate();
        SettleLayout(main);
        return main;
    }

    private static void SetButtonInput(
        Window host,
        FrameworkElement interaction,
        bool isMouseOver,
        bool isPressed)
    {
        MotionBehavior.SetInputForValidation(interaction, isMouseOver, isPressed);
        WindowValidationInput.Pump(host.Dispatcher);
        host.UpdateLayout();
    }

    private static void WithPointerHover(
        Window host,
        Control target,
        Action verify,
        ICollection<string> failures,
        bool requireTargetHover = true)
    {
        target.BringIntoView();
        WindowValidationInput.Pump(host.Dispatcher);
        host.UpdateLayout();
        if (PresentationSource.FromVisual(target) is not HwndSource source ||
            source.RootVisual is not Visual root)
        {
            failures.Add($"{target.Name} 没有可用于悬停探针的 HWND。");
            return;
        }
        var point = target.TransformToAncestor(root).Transform(
            new Point(Math.Min(target.RenderSize.Width * 0.35, 24), target.RenderSize.Height / 2));
        point = source.CompositionTarget.TransformToDevice.Transform(point);
        var coordinates = new IntPtr(((int)point.Y << 16) | ((int)point.X & 0xffff));
        var isPopupSource = PresentationSource.FromVisual(host) is HwndSource hostSource && hostSource.Handle != source.Handle;
        if (!isPopupSource)
        {
            host.Activate();
        }
        // #360：独立 Popup 不激活主窗；Win32 capture 让隔离桌面的 WM_MOUSEMOVE 进入实际项。
        SetCapture(source.Handle);
        try
        {
            if (GetCapture() != source.Handle)
            {
                failures.Add($"{target.Name} 隔离窗口无法捕获悬停消息。");
                return;
            }
            SendMessage(source.Handle, 0x0200, IntPtr.Zero, coordinates);
            if (isPopupSource && !Mouse.Capture(target, CaptureMode.SubTree))
                failures.Add($"{target.Name}/{target.GetType().Name} 无法取得 WPF 子树指针捕获。");
            WindowValidationInput.Pump(host.Dispatcher);
            host.UpdateLayout();
            if (requireTargetHover && !target.IsMouseOver)
                failures.Add($"{target.Name}/{target.GetType().Name} 没有进入真实 IsMouseOver：size={target.RenderSize}, visible={target.IsVisible}, directlyOver={Mouse.DirectlyOver}。");
            verify();
        }
        finally
        {
            if (ReferenceEquals(Mouse.Captured, target)) Mouse.Capture(null);
            if (GetCapture() == source.Handle) ReleaseCapture();
            SendMessage(source.Handle, 0x02A3, IntPtr.Zero, IntPtr.Zero);
            WindowValidationInput.Pump(host.Dispatcher);
            host.UpdateLayout();
        }
    }

    private static Brush ExpectedBrush(string key, string color) =>
        Application.Current.TryFindResource(key) as Brush ?? new SolidColorBrush(Color(color));

    private static Brush ExpectedGradient(string key, string top, string bottom) =>
        Application.Current.TryFindResource(key) as Brush ?? new LinearGradientBrush(
            Color(top), Color(bottom), 90);

    private static void VerifyGradient(
        Brush? actual,
        string label,
        string top,
        string bottom,
        ICollection<string> failures)
    {
        if (actual is not LinearGradientBrush gradient || !gradient.IsFrozen ||
            gradient.StartPoint != new Point(0, 0) || gradient.EndPoint != new Point(0, 1) ||
            gradient.GradientStops.Count != 2 ||
            gradient.GradientStops[0].Offset != 0 || gradient.GradientStops[0].Color != Color(top) ||
            gradient.GradientStops[1].Offset != 1 || gradient.GradientStops[1].Color != Color(bottom))
        {
            failures.Add($"{label} 不是冻结纵向渐变 {top} -> {bottom}，actual={Describe(actual)}。");
        }
    }

    private static void RequireSameBrush(
        Brush? actual,
        Brush expected,
        string label,
        ICollection<string> failures)
    {
        var matches = ReferenceEquals(actual, expected) ||
            (actual is SolidColorBrush a && expected is SolidColorBrush b && a.Color == b.Color) ||
            (actual is LinearGradientBrush gradient && expected is LinearGradientBrush expectedGradient &&
             gradient.GradientStops.Select(stop => (stop.Offset, stop.Color)).SequenceEqual(
                 expectedGradient.GradientStops.Select(stop => (stop.Offset, stop.Color))));
        if (!matches) failures.Add($"{label} 不符：expected={Describe(expected)}，actual={Describe(actual)}。");
    }

    private static void RequireSolidColor(
        Brush? actual,
        Color expected,
        string label,
        ICollection<string> failures)
    {
        if (actual is not SolidColorBrush solid || solid.Color != expected)
            failures.Add($"{label} 不符：expected={expected}，actual={Describe(actual)}。");
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var a = RelativeLuminance(first);
        var b = RelativeLuminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var normalized = value / 255d;
            return normalized <= 0.04045
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static Color Color(string value) =>
        ColorConverter.ConvertFromString(value) is Color color
            ? color
            : throw new InvalidOperationException($"无效验收颜色 {value}。");

    private static string Describe(Brush? brush) => brush switch
    {
        null => "<null>",
        SolidColorBrush solid => $"{solid.Color};frozen={solid.IsFrozen}",
        LinearGradientBrush gradient => $"linear({string.Join(",", gradient.GradientStops.Select(stop => $"{stop.Offset}:{stop.Color}"))});frozen={gradient.IsFrozen}",
        _ => brush.ToString() ?? brush.GetType().Name
    };

    private static Border RequiredSurface(Control control) =>
        control.Template?.FindName("Surface", control) as Border
        ?? throw new InvalidOperationException($"{control.Name} 缺少 Surface。");

    private static T Required<T>(MainWindow main, string name) where T : FrameworkElement =>
        main.FindName(name) as T ?? throw new InvalidOperationException($"管理窗口缺少 {name}。");

    private static T ByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject =>
        VisualDescendants<DependencyObject>(root)
            .OfType<T>()
            .Single(candidate => AutomationProperties.GetAutomationId(candidate) == id);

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

    private sealed record SystemContrastPaletteFixture(
        Color Window, Color WindowText, Color Control, Color ControlText,
        Color Highlight, Color HighlightText, Color GrayText);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
