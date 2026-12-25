using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #322：规则编辑器单一实心主行动、未提交输入不丢、列表按内容取高、各工作区高度可达性与既有契约回归。
internal static class ReminderRulesEditorScenario
{
    internal const string PrimaryAndDirtyFactName = "ReminderRulesEditorSinglePrimaryActionAndDirtyAccept";
    internal const string PrimaryAndDirtyFactMeaning =
        "规则编辑器仅窗口级「完成」使用实心主行动，表单提交为次级按钮；有未提交输入时点「完成」自动提交有效输入、拦住无效输入并保留草稿，不悄悄丢弃（#322）";
    internal const string LayoutAndReachabilityFactName = "ReminderRulesEditorContentSizedListAndReachableActions";
    internal const string LayoutAndReachabilityFactMeaning =
        "规则编辑器在少规则与多规则下列表按内容取高、超上限后列表内滚动、列表与表单间距不超过区块间距、初始高度随内容且不超上限，688/826/1032 DIP 工作区高度下底部按钮与缩放手柄均可达，且取消、8 条上限与字段校验位置不变（#322）";
    internal const string HeaderCardsPlaceholdersAndUnitsFactName = "ReminderRulesEditorHeaderCardsPlaceholdersAndUnits";
    internal const string HeaderCardsPlaceholdersAndUnitsFactMeaning =
        "提醒规则编辑器标题保留并将 0/8 条计数胶囊化，36x36 DIP 关闭按钮排除拖拽命中且与底部取消/Esc 一样放弃草稿；" +
        "空态暖白浅卡、规则卡与独立暖白表单卡分层，无 min/max 窗口样式；月日 13x13 glyph 与「选择月份/选择日期」静默占位在未选、选择及清空恢复时正确，" +
        "固定间隔和倒计时提前量显示分钟，日历周期单位实时切换天/周/个月/年（#367）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            PrimaryAndDirtyFactName,
            PrimaryAndDirtyFactMeaning,
            () => RunSinglePrimaryActionAndDirtyAccept(PrimaryAndDirtyFactMeaning),
            weightMs: 2000),
        FactDescriptor.Single(
            LayoutAndReachabilityFactName,
            LayoutAndReachabilityFactMeaning,
            () => RunContentSizedListAndReachableActions(LayoutAndReachabilityFactMeaning),
            weightMs: 2500),
        FactDescriptor.Single(
            HeaderCardsPlaceholdersAndUnitsFactName,
            HeaderCardsPlaceholdersAndUnitsFactMeaning,
            () => RunIssue367HeaderCardsPlaceholdersAndUnits(HeaderCardsPlaceholdersAndUnitsFactMeaning),
            weightMs: 16300)
    ];

    private const double MaximumInitialWindowHeight = 790;
    private const double WorkAreaMargin = 18;
    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);

    private static readonly (string Label, Rect WorkArea, double Dpi)[] SupportedMonitors =
    [
        ("1032-100", new Rect(0, 0, 1920, 1032), 1.0),
        ("826-125", new Rect(0, 0, 1536, 826), 1.25),
        ("688-150", new Rect(0, 0, 1280, 688), 1.5)
    ];

    internal static (bool Passed, string Explanation) RunSinglePrimaryActionAndDirtyAccept(string meaning)
    {
        var failures = new List<string>();
        var captureEvidence = CreateEvidenceWriter();

        CheckSinglePrimaryAction(failures, captureEvidence);
        CheckUncommittedInputOnAccept(failures);

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败：{string.Join(" | ", failures)}");
    }

    internal static (bool Passed, string Explanation) RunContentSizedListAndReachableActions(string meaning)
    {
        var failures = new List<string>();
        var captureEvidence = CreateEvidenceWriter();

        CheckContentSizedLayoutAndReachability(failures, captureEvidence);
        CheckSecondaryMonitorOwnerPlacement(failures);
        CheckCancelLimitAndValidationUnchanged(failures);

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败：{string.Join(" | ", failures)}");
    }

    // #367：由集成 owner 注册为 ReminderRulesEditorHeaderCardsPlaceholdersAndUnits。
    internal static (bool Passed, string Explanation) RunIssue367HeaderCardsPlaceholdersAndUnits(string meaning)
    {
        var failures = new List<string>();
        var captureEvidence = CreateEvidenceWriter();
        CheckIssue367HeaderEmptyStateAndCards(failures, captureEvidence);
        CheckIssue367PlaceholdersAndUnits(failures);
        CheckIssue367CloseDiscardsDraft(failures);
        CheckEscapeWhileEditingDiscardsDraft(failures);
        ReminderRulesDraftAndValidationScenario.RunAll(failures);
        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败：{string.Join(" | ", failures)}");
    }

    private static void CheckIssue367HeaderEmptyStateAndCards(
        List<string> failures,
        Action<Window, string>? captureEvidence)
    {
        using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(SupportedMonitors[0].WorkArea, SupportedMonitors[0].Dpi, SupportedMonitors[0].Dpi));
        var editor = CreateOffscreenEditor(Array.Empty<ReminderRule>(), new FixedClock(FixtureUtc));
        try
        {
            ShowAndSettle(editor);
            var close = FindByAutomationId<Button>(editor, "CloseReminderRulesEditorButton");
            CheckIssue367(
                close.ActualWidth == 36 && close.ActualHeight == 36 && close.IsVisible &&
                AutomationProperties.GetName(close) == "关闭提醒规则编辑器" &&
                ReferenceEquals(close.Command, FindByAutomationId<Button>(editor, "CancelReminderRulesButton").Command),
                "头部关闭钮不是 36 x 36、可访问名不符，或未复用底部取消的 CancelDraftCommand。",
                failures);
            CheckIssue367(close.Template?.FindName("Surface", close) is Border surface &&
                (surface.BorderThickness == new Thickness(0) ||
                 surface.BorderBrush is null or { Opacity: 0 } or SolidColorBrush { Color.A: 0 }),
                "头部关闭按钮常态仍显示边框。", failures);
            CheckIssue367(SecondaryWindowChrome.IsInteractiveDragSource(close, editor.DragHeader),
                "头部拖拽未排除关闭按钮命中。",
                failures);
            var style = GetWindowLong(new WindowInteropHelper(editor).Handle, -16);
            CheckIssue367((style & 0x00030000) == 0,
                $"规则编辑器仍带最小化或最大化窗口样式：0x{style:X8}。",
                failures);

            var countBadge = FindByAutomationId<Border>(editor, "ReminderRulesCountBadge");
            CheckIssue367(countBadge.Child == FindByAutomationId<TextBlock>(editor, "ReminderRulesCount") &&
                countBadge.CornerRadius == new CornerRadius(9) &&
                ReferenceEquals(countBadge.Background, editor.FindResource("PinkTintSoftBrush")),
                "0 / 8 条计数未收入胶囊。",
                failures);
            var empty = FindByAutomationId<Border>(editor, "ReminderRulesEmptyState");
            var emptyIcon = FindByAutomationId<System.Windows.Shapes.Path>(editor, "ReminderRulesEmptyStateIcon");
            var guide = FindByAutomationId<TextBlock>(editor, "ReminderRulesEmptyStateGuide");
            CheckIssue367(empty.Padding == new Thickness(14) && empty.BorderThickness == new Thickness(1) &&
                empty.CornerRadius == (CornerRadius)Application.Current.FindResource("RadiusOverlay") &&
                ReferenceEquals(empty.Background, editor.FindResource("PanelBrush")) &&
                emptyIcon.Width == 14 && emptyIcon.Height == 14 &&
                guide.IsVisible && !string.IsNullOrWhiteSpace(guide.Text) &&
                VisualDescendants<TextBlock>(empty).Count(text => text.IsVisible) >= 2,
                "无规则空态缺少暖白浅卡、14 DIP 图标或双行引导。",
                failures);

            var formCard = FindByAutomationId<Border>(editor, "ReminderRuleFormCard");
            var save = FindByAutomationId<Button>(editor, "SaveReminderRuleButton");
            var cancelEdit = FindByAutomationId<Button>(editor, "CancelReminderRuleEditButton");
            var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
            CheckIssue367(formCard.Padding == new Thickness(14) && formCard.BorderThickness == new Thickness(1) &&
                formCard.CornerRadius == (CornerRadius)Application.Current.FindResource("RadiusOverlay") &&
                ReferenceEquals(formCard.Background, editor.FindResource("PanelBrush")) &&
                VisualDescendants<Button>(formCard).Contains(save) &&
                VisualDescendants<Button>(formCard).Contains(cancelEdit) &&
                !VisualDescendants<Button>(formCard).Contains(accept),
                "表单与添加/保存/取消编辑未收入同一暖白卡，或窗口级完成被错误收入卡内。",
                failures);
            captureEvidence?.Invoke(editor, "issue367-rules-empty-and-form-card");

            InvokeButton(editor, save);
            SettleWindow(editor);
            var noteBrush = editor.FindResource("NoteBrush");
            var ruleCard = VisualDescendants<Border>(FindRulesScroller(editor)).FirstOrDefault(border =>
                ReferenceEquals(border.Background, noteBrush) && border.Child is Grid);
            CheckIssue367(ruleCard is not null && ruleCard.Padding == new Thickness(14) &&
                ruleCard.BorderThickness == new Thickness(1) &&
                ruleCard.CornerRadius == (CornerRadius)Application.Current.FindResource("RadiusOverlay"),
                "已有规则行未使用 1 DIP 边、14 padding、12 圆角卡片。",
                failures);
        }
        finally
        {
            CloseWindow(editor);
        }
    }

    private static void CheckIssue367PlaceholdersAndUnits(List<string> failures)
    {
        var editor = CreateOffscreenEditor(Array.Empty<ReminderRule>(), new FixedClock(FixtureUtc));
        try
        {
            ShowAndSettle(editor);
            FindByAutomationId<ComboBox>(editor, "ReminderRuleMode").SelectedIndex = 1;
            FindByAutomationId<ComboBox>(editor, "ReminderRuleInterval").SelectedIndex = 3;
            SettleWindow(editor);
            AssertIssue367UnitRow(
                FindByAutomationId<TextBox>(editor, "ReminderRuleCustomInterval"),
                FindByAutomationId<TextBlock>(editor, "ReminderRuleCustomIntervalUnit"),
                "分钟",
                "自定义固定间隔",
                failures);

            FindByAutomationId<ComboBox>(editor, "ReminderRuleMode").SelectedIndex = 2;
            var frequency = FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarFrequency");
            var calendarInterval = FindByAutomationId<TextBox>(editor, "ReminderRuleCalendarInterval");
            var calendarUnit = FindByAutomationId<TextBlock>(editor, "ReminderRuleCalendarIntervalUnit");
            foreach (var (index, unit) in new[] { (0, "天"), (1, "周"), (2, "个月"), (3, "年") })
            {
                frequency.SelectedIndex = index;
                SettleWindow(editor);
                AssertIssue367UnitRow(calendarInterval, calendarUnit, unit, $"日历周期 {unit}", failures);
            }

            var month = FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarMonth");
            var day = FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarDay");
            var monthPlaceholder = FindByAutomationId<SilentTextBlock>(editor, "ReminderRuleCalendarMonthPlaceholder");
            var dayPlaceholder = FindByAutomationId<SilentTextBlock>(editor, "ReminderRuleCalendarDayPlaceholder");
            month.SelectedIndex = -1;
            day.SelectedIndex = -1;
            SettleWindow(editor);
            CheckIssue367(monthPlaceholder.IsVisible && dayPlaceholder.IsVisible &&
                monthPlaceholder.Text == "选择月份" && dayPlaceholder.Text == "选择日期" &&
                !monthPlaceholder.IsHitTestVisible && !dayPlaceholder.IsHitTestVisible,
                "按年重复未选月日时未显示静默占位。",
                failures);
            CheckIssue367(
                ReadIssue367GlyphSize(month, "ReminderRuleCalendarMonthDropDownGlyph") == new Size(13, 13) &&
                ReadIssue367GlyphSize(day, "ReminderRuleCalendarDayDropDownGlyph") == new Size(13, 13),
                "月日下拉 glyph 不是 13 x 13 DIP。",
                failures);
            month.SelectedIndex = 2;
            day.SelectedIndex = 4;
            SettleWindow(editor);
            CheckIssue367(!monthPlaceholder.IsVisible && !dayPlaceholder.IsVisible,
                "选择月日后仍有占位遗留。",
                failures);
            month.SelectedIndex = -1;
            day.SelectedIndex = -1;
            SettleWindow(editor);
            CheckIssue367(monthPlaceholder.IsVisible && dayPlaceholder.IsVisible,
                "清空月日选择后占位未恢复。",
                failures);
        }
        finally
        {
            CloseWindow(editor);
        }

        var relativeEditor = CreateOffscreenEditor(
            Array.Empty<ReminderRule>(),
            new FixedClock(FixtureUtc),
            countdownTargetUtc: FixtureUtc.AddYears(2));
        try
        {
            ShowAndSettle(relativeEditor);
            FindByAutomationId<ComboBox>(relativeEditor, "ReminderRuleMode").SelectedIndex = 2;
            SettleWindow(relativeEditor);
            AssertIssue367UnitRow(
                FindByAutomationId<TextBox>(relativeEditor, "ReminderRuleRelativeOffsetMinutes"),
                FindByAutomationId<TextBlock>(relativeEditor, "ReminderRuleRelativeOffsetUnit"),
                "分钟",
                "倒计时提前分钟",
                failures);
        }
        finally
        {
            CloseWindow(relativeEditor);
        }
    }

    private static void CheckIssue367CloseDiscardsDraft(List<string> failures)
    {
        var due = FixtureUtc.AddHours(3);
        ReminderRule[] initial = [new AbsoluteOnceReminderRule("issue367-close-preserve", due)];
        var result = RunModal(
            initial,
            new FixedClock(FixtureUtc),
            null,
            editor =>
            {
                InvokeButton(editor, VisualDescendants<Button>(editor).First(button =>
                    string.Equals(button.Content as string, "删除", StringComparison.Ordinal)));
                InvokeButton(editor, FindByAutomationId<Button>(editor, "CloseReminderRulesEditorButton"));
            });
        CheckIssue367(result.DialogResult == false && result.Rules.Count == 1 && result.Rules[0].Id == initial[0].Id,
            "头部关闭未与底部取消/Esc 一样放弃草稿并保留调用方规则。",
            failures);
    }

    private static void CheckEscapeWhileEditingDiscardsDraft(List<string> failures)
    {
        // 经 WPF 输入管线分派，控件未消费的 Esc 才能走 IsCancel 的默认路径。
        static void PressEscape(UIElement target) => InputManager.Current.ProcessInput(new KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
            Source = target
        });

        static bool PopupClosed(Control picker) =>
            picker.Template?.FindName("PART_Popup", picker) is Popup popup && WindowValidationInput.WaitForPopupClosed(popup);

        ReminderRule[] initial = [new AbsoluteOnceReminderRule("escape-edit", FixtureUtc.AddHours(3))];
        var result = RunModal(initial, new FixedClock(FixtureUtc), null, editor =>
        {
            editor.Activate();
            InvokeButton(editor, VisualDescendants<Button>(editor).Single(button => Equals(button.Content, "编辑")));
            var cancelEdit = FindByAutomationId<Button>(editor, "CancelReminderRuleEditButton");
            var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");
            mode.Focus();
            mode.IsDropDownOpen = true;
            SettleWindow(editor);
            CheckIssue367(mode.IsDropDownOpen, "编辑态未打开规则类型下拉。", failures);
            PressEscape(mode);
            SettleWindow(editor);
            CheckIssue367(editor.IsVisible && PopupClosed(mode) && !mode.IsDropDownOpen && cancelEdit.IsVisible,
                "下拉打开时 Esc 应只关闭下拉，保留单条编辑态。", failures);
            if (!editor.IsVisible) return;

            var date = FindByAutomationId<DatePicker>(editor, "ReminderRuleFirstDueDate");
            date.IsDropDownOpen = true;
            SettleWindow(editor);
            var calendar = PickerTemplateParts.GetCalendar(date)
                ?? throw new InvalidOperationException("编辑态未找到日期弹层。");
            CheckIssue367(date.IsDropDownOpen, "编辑态未打开日期弹层。", failures);
            PressEscape(calendar);
            var calendarClosed = editor.IsVisible && PopupClosed(date);
            // OnCalendarClosed 在 ContextIdle 返焦箭头，等弹层真正关闭后再处理返焦，避免抢走下一次输入。
            SettleWindow(editor);
            CheckIssue367(calendarClosed && editor.IsVisible && !date.IsDropDownOpen && cancelEdit.IsVisible,
                "日历打开时 Esc 应只关闭日历，保留单条编辑态。", failures);
            if (!editor.IsVisible) return;

            var time = FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime");
            time.Focus();
            time.Text = "18:30";
            SettleWindow(editor);
            CheckIssue367(time.IsKeyboardFocusWithin && cancelEdit.IsVisible,
                $"未进入时刻框获焦的单条规则编辑态：焦点={Keyboard.FocusedElement?.GetType().Name}，日期获焦={date.IsKeyboardFocusWithin}，窗口激活={editor.IsActive}，取消编辑可见={cancelEdit.IsVisible}。", failures);

            PressEscape(time);
            SettleWindow(editor);
            if (editor.IsVisible)
            {
                failures.Add("编辑已有规则时按一次 Esc 未像窗口级取消一样关闭编辑器。");
                editor.Close();
            }
        });
        CheckIssue367(result.DialogResult == false && result.Rules.SequenceEqual(initial),
            "编辑态 Esc 未放弃草稿并保留调用方原规则。", failures);
    }

    private static void AssertIssue367UnitRow(
        TextBox input,
        TextBlock unit,
        string expectedText,
        string label,
        List<string> failures)
    {
        if (input.Parent is not Grid row || !ReferenceEquals(unit.Parent, row))
        {
            failures.Add($"{label}：输入框与单位不在同一行 Grid。");
            return;
        }
        var inputBounds = Bounds(input, row);
        var unitBounds = Bounds(unit, row);
        CheckIssue367(unit.Text == expectedText && unit.IsVisible &&
            unit.VerticalAlignment == VerticalAlignment.Center &&
            unitBounds.Left >= inputBounds.Right + 7.5 &&
            Math.Abs((inputBounds.Top + inputBounds.Height / 2) - (unitBounds.Top + unitBounds.Height / 2)) <= 1,
            $"{label}：单位应为右侧同行垂直居中的「{expectedText}」，实际为「{unit.Text}」，input={inputBounds}，unit={unitBounds}。",
            failures);
    }

    private static Size ReadIssue367GlyphSize(ComboBox comboBox, string automationId)
    {
        var glyph = VisualDescendants<System.Windows.Shapes.Path>(comboBox).FirstOrDefault(path =>
            string.Equals(AutomationProperties.GetAutomationId(path), automationId, StringComparison.Ordinal));
        return glyph is null ? new Size(-1, -1) : new Size(glyph.Width, glyph.Height);
    }

    private static void CheckIssue367(bool condition, string message, List<string> failures)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(IntPtr windowHandle, int index);

    private static void CheckSinglePrimaryAction(
        List<string> failures,
        Action<Window, string>? captureEvidence)
    {
        using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(SupportedMonitors[0].WorkArea, SupportedMonitors[0].Dpi, SupportedMonitors[0].Dpi));
        var rule = new AbsoluteOnceReminderRule("single-primary-rule", FixtureUtc.AddHours(2));
        var editor = CreateOffscreenEditor([rule], new FixedClock(FixtureUtc));
        try
        {
            ShowAndSettle(editor);

            AssertPrimaryButtonHierarchy(editor, "新增态", "添加规则", failures);

            var editButton = VisualDescendants<Button>(editor)
                .Single(button => string.Equals(button.Content as string, "编辑", StringComparison.Ordinal));
            InvokeButton(editor, editButton);
            AssertPrimaryButtonHierarchy(editor, "编辑态", "保存修改", failures);
            captureEvidence?.Invoke(editor, "rules-editor-edit-mode");

            using (ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                SettleWindow(editor);
                AssertPrimaryButtonHierarchy(editor, "系统对比度编辑态", "保存修改", failures, checkDayBrushes: false);
            }
            SettleWindow(editor);

            var cancelEdit = FindByAutomationId<Button>(editor, "CancelReminderRuleEditButton");
            InvokeButton(editor, cancelEdit);
            var copyButton = VisualDescendants<Button>(editor)
                .Single(button => string.Equals(button.Content as string, "复制", StringComparison.Ordinal));
            InvokeButton(editor, copyButton);
            AssertPrimaryButtonHierarchy(editor, "复制态", "保存副本", failures);
        }
        finally
        {
            CloseWindow(editor);
        }
    }

    private static void AssertPrimaryButtonHierarchy(
        ReminderRulesEditorWindow editor,
        string stateLabel,
        string expectedSaveLabel,
        List<string> failures,
        bool checkDayBrushes = true)
    {
        var primaryStyle = (Style)Application.Current.FindResource("PrimaryButton");
        var secondaryStyle = (Style)Application.Current.FindResource("SecondaryButton");
        var mainActionBrush = (Brush)editor.FindResource("MainActionGradientBrush");
        var secondaryBrush = (Brush)editor.FindResource("SecondaryCapsuleBrush");
        var secondaryBorderBrush = (Brush)editor.FindResource("SecondaryCapsuleBorderBrush");

        var visibleButtons = VisualDescendants<Button>(editor)
            .Where(button => button.IsVisible)
            .ToArray();
        foreach (var button in visibleButtons)
        {
            button.ApplyTemplate();
        }

        var solidPrimaryButtons = visibleButtons
            .Where(button =>
                ReferenceEquals(button.Style, primaryStyle) ||
                (checkDayBrushes &&
                 button.Template?.FindName("Surface", button) is Border surface &&
                 ReferenceEquals(surface.Background, mainActionBrush)))
            .ToArray();
        if (solidPrimaryButtons.Length != 1)
        {
            var ids = string.Join(
                ",",
                solidPrimaryButtons.Select(button =>
                    $"{AutomationProperties.GetAutomationId(button)}({button.Content})"));
            failures.Add($"{stateLabel}：期望恰有 1 个实心主行动按钮，实际 {solidPrimaryButtons.Length} 个 [{ids}]");
        }
        else
        {
            var solePrimary = solidPrimaryButtons[0];
            if (!string.Equals(
                    AutomationProperties.GetAutomationId(solePrimary),
                    "AcceptReminderRulesButton",
                    StringComparison.Ordinal) ||
                !string.Equals(solePrimary.Content as string, "完成", StringComparison.Ordinal))
            {
                failures.Add(
                    $"{stateLabel}：唯一实心主行动应为「完成」(AcceptReminderRulesButton)，" +
                    $"实际为 {AutomationProperties.GetAutomationId(solePrimary)}({solePrimary.Content})");
            }
        }

        var saveButton = FindByAutomationId<Button>(editor, "SaveReminderRuleButton");
        if (!saveButton.IsVisible || !saveButton.IsEnabled)
        {
            failures.Add($"{stateLabel}：表单提交按钮不可见或不可用");
        }

        if (!string.Equals(saveButton.Content as string, expectedSaveLabel, StringComparison.Ordinal))
        {
            failures.Add($"{stateLabel}：表单提交文案期望「{expectedSaveLabel}」，实际「{saveButton.Content}」");
        }

        if (!ReferenceEquals(saveButton.Style, secondaryStyle))
        {
            failures.Add($"{stateLabel}：表单提交按钮未使用 SecondaryButton 次级样式");
        }

        if (checkDayBrushes)
        {
            if (saveButton.Template?.FindName("Surface", saveButton) is not Border saveSurface ||
                !BrushColorEquals(saveSurface.Background, secondaryBrush) ||
                !BrushColorEquals(saveSurface.BorderBrush, secondaryBorderBrush))
            {
                failures.Add($"{stateLabel}：表单提交按钮渲染底色/边框未符合次级按钮样式");
            }
        }
    }

    private static void CheckUncommittedInputOnAccept(List<string> failures)
    {
        var clock = new FixedClock(FixtureUtc);
        var futureBeijing = ChinaStandardTime.ToBeijingTime(FixtureUtc).AddDays(1);
        var due1 = new DateTimeOffset(futureBeijing.Year, futureBeijing.Month, futureBeijing.Day, 10, 30, 0, futureBeijing.Offset);

        // 1. 新增态有有效未提交输入，直接点「完成」-> 自动提交该规则，不丢弃。
        var addResult = RunModal(
            Array.Empty<ReminderRule>(),
            clock,
            new ValidationGuidSource(Guid.Parse("11111111-1111-1111-1111-111111111111")),
            editor =>
            {
                SetSchedule(editor, modeIndex: 1, due1, intervalIndex: 2, customInterval: string.Empty);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
            });
        var dirtyAddCommitted = addResult.DialogResult == true &&
            addResult.Rules.Count == 1 &&
            addResult.Rules[0] is FixedIntervalReminderRule { Interval.Minutes: 60 } addedFixed &&
            addedFixed.FirstDueUtc == due1.ToUniversalTime();
        if (!dirtyAddCommitted)
        {
            failures.Add($"新增态未提交有效输入点「完成」未提交规则（dialog={addResult.DialogResult}, count={addResult.Rules.Count}）");
        }

        // 2. 编辑态有有效未提交修改，直接点「完成」-> 原位提交修改并保留 rule ID，不丢弃。
        var existingRule = new AbsoluteOnceReminderRule("dirty-edit-rule", due1.ToUniversalTime());
        var dueEdited = due1.AddHours(2);
        var editResult = RunModal(
            [existingRule],
            clock,
            null,
            editor =>
            {
                var editButton = VisualDescendants<Button>(editor)
                    .Single(button => string.Equals(button.Content as string, "编辑", StringComparison.Ordinal));
                InvokeButton(editor, editButton);
                SetSchedule(editor, modeIndex: 0, dueEdited, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
            });
        var dirtyEditCommitted = editResult.DialogResult == true &&
            editResult.Rules.Count == 1 &&
            editResult.Rules[0] is AbsoluteOnceReminderRule editedOnce &&
            string.Equals(editedOnce.Id, existingRule.Id, StringComparison.Ordinal) &&
            editedOnce.ScheduledUtc == dueEdited.ToUniversalTime();
        if (!dirtyEditCommitted)
        {
            failures.Add($"编辑态未提交有效修改点「完成」未保留原 ID 提交（dialog={editResult.DialogResult}, count={editResult.Rules.Count}）");
        }

        // 3. 复制态有有效未提交修改，直接点「完成」-> 提交新副本并保留原规则。
        var dueCopied = due1.AddHours(4);
        var copyResult = RunModal(
            [existingRule],
            clock,
            new ValidationGuidSource(Guid.Parse("22222222-2222-2222-2222-222222222222")),
            editor =>
            {
                var copyButton = VisualDescendants<Button>(editor)
                    .Single(button => string.Equals(button.Content as string, "复制", StringComparison.Ordinal));
                InvokeButton(editor, copyButton);
                SetSchedule(editor, modeIndex: 0, dueCopied, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
            });
        var dirtyCopyCommitted = copyResult.DialogResult == true &&
            copyResult.Rules.Count == 2 &&
            copyResult.Rules.Any(rule => string.Equals(rule.Id, existingRule.Id, StringComparison.Ordinal)) &&
            copyResult.Rules.Any(rule =>
                !string.Equals(rule.Id, existingRule.Id, StringComparison.Ordinal) &&
                rule is AbsoluteOnceReminderRule copiedOnce &&
                copiedOnce.ScheduledUtc == dueCopied.ToUniversalTime());
        if (!dirtyCopyCommitted)
        {
            failures.Add($"复制态未提交有效修改点「完成」未保存副本（dialog={copyResult.DialogResult}, count={copyResult.Rules.Count}）");
        }

        // 4. 有无效未提交输入时点「完成」-> 拦住关闭、显示字段错误并保留未提交输入，修正后再点「完成」成功提交。
        var invalidBlocked = false;
        var invalidResult = RunModal(
            Array.Empty<ReminderRule>(),
            clock,
            new ValidationGuidSource(Guid.Parse("33333333-3333-3333-3333-333333333333")),
            editor =>
            {
                SetSchedule(editor, modeIndex: 1, due1, intervalIndex: 3, customInterval: "0");
                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));

                var intervalError = FindByAutomationId<TextBlock>(editor, "ReminderRuleIntervalError");
                var customInterval = FindByAutomationId<TextBox>(editor, "ReminderRuleCustomInterval");
                invalidBlocked = editor.IsVisible &&
                    editor.ResultRules.Count == 0 &&
                    intervalError.IsVisible &&
                    string.Equals(intervalError.Text, "自定义提醒必须是 1 到 1440 分钟。", StringComparison.Ordinal) &&
                    string.Equals(customInterval.Text, "0", StringComparison.Ordinal);

                customInterval.Text = "25";
                SettleWindow(editor);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
            });
        var invalidRecovered = invalidBlocked &&
            invalidResult.DialogResult == true &&
            invalidResult.Rules.Count == 1 &&
            invalidResult.Rules[0] is FixedIntervalReminderRule { Interval.Minutes: 25 };
        if (!invalidRecovered)
        {
            failures.Add(
                $"无效未提交输入点「完成」未拦住关闭或未保留输入（blocked={invalidBlocked}, dialog={invalidResult.DialogResult}, count={invalidResult.Rules.Count}）");
        }

        // 5. 未改表单任何输入时点「完成」-> 接受现有列表，不把默认预填误当成新规则。
        var cleanResult = RunModal(
            Array.Empty<ReminderRule>(),
            clock,
            null,
            editor => InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton")));
        var cleanNoPhantom = cleanResult.DialogResult == true && cleanResult.Rules.Count == 0;
        if (!cleanNoPhantom)
        {
            failures.Add($"未修改表单时点「完成」误生成了规则（dialog={cleanResult.DialogResult}, count={cleanResult.Rules.Count}）");
        }

        Console.Error.WriteLine(
            $"RULE_EDITOR_322_DIRTY_ACCEPT_PROBE: add={dirtyAddCommitted}; edit={dirtyEditCommitted}; copy={dirtyCopyCommitted}; invalidBlocked={invalidBlocked}; invalidRecovered={invalidRecovered}; cleanNoPhantom={cleanNoPhantom}");
    }

    private static void CheckContentSizedLayoutAndReachability(
        List<string> failures,
        Action<Window, string>? captureEvidence)
    {
        var blockGap = (double)Application.Current.FindResource("SpacingBlockGap");
        var clock = new FixedClock(FixtureUtc);
        var eightRules = CreateEightRules(FixtureUtc);

        // A. 标准 1032 DIP 工作区：0 / 1 / 2 / 8 条规则、手动拉高少规则窗、0 条切日历高表单。
        using (MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(SupportedMonitors[0].WorkArea, SupportedMonitors[0].Dpi, SupportedMonitors[0].Dpi)))
        {
            var zeroHeight = MeasureRulesLayout(
                Array.Empty<ReminderRule>(),
                clock,
                SupportedMonitors[0].WorkArea,
                "1032-0条",
                expectScroll: false,
                blockGap,
                failures,
                captureLabel: "rules-editor-0-rules",
                captureEvidence: captureEvidence,
                afterInitialCheck: editor =>
                {
                    if (editor.ActualHeight >= 500)
                    {
                        failures.Add($"1032-0条：初始窗口高度未随内容收紧（actual={editor.ActualHeight:0.##}，期望 < 500）");
                    }

                    // 0 条紧凑窗切换到日历每周高表单时，窗口自动增高且底部按钮和缩放手柄仍可达。
                    FindByAutomationId<ComboBox>(editor, "ReminderRuleMode").SelectedIndex = 2;
                    FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarFrequency").SelectedIndex = 1;
                    SettleWindow(editor);
                    if (editor.ActualHeight <= 350 || editor.ActualHeight > MaximumInitialWindowHeight + 0.5)
                    {
                        failures.Add($"1032-0条切日历：窗口高度异常（actual={editor.ActualHeight:0.##}）");
                    }

                    AssertBottomControlsAndGripReachable(editor, SupportedMonitors[0].WorkArea, "1032-0条切日历", failures);
                });

            var oneHeight = MeasureRulesLayout(
                eightRules.Take(1).ToArray(),
                clock,
                SupportedMonitors[0].WorkArea,
                "1032-1条",
                expectScroll: false,
                blockGap,
                failures,
                captureLabel: "rules-editor-1-rule",
                captureEvidence: captureEvidence,
                afterInitialCheck: editor =>
                {
                    // #367：双行空态浅卡与单规则行高度可以相近；2 条相对 1 条的增长仍必须可观察。
                    if (editor.ActualHeight < zeroHeight - 10 || editor.ActualHeight >= 560)
                    {
                        failures.Add(
                            $"1032-1条：初始高度未随内容合理收紧（zero={zeroHeight:0.##}, one={editor.ActualHeight:0.##}）");
                    }

                    // 用户手动拉高少规则窗口时，列表与表单之间仍不出现大块空白，底部动作与缩放手柄仍可达。
                    editor.Height = 620;
                    SettleWindow(editor);
                    AssertGapWithinBlockGap(editor, "1032-1条手动拉高", expectScroll: false, blockGap, failures);
                    AssertBottomControlsAndGripReachable(editor, SupportedMonitors[0].WorkArea, "1032-1条手动拉高", failures);
                });

            var twoHeight = MeasureRulesLayout(
                eightRules.Take(2).ToArray(),
                clock,
                SupportedMonitors[0].WorkArea,
                "1032-2条",
                expectScroll: false,
                blockGap,
                failures);
            if (twoHeight <= oneHeight + 20)
            {
                failures.Add($"1032-2条：初始高度未随 2 条规则增长（one={oneHeight:0.##}, two={twoHeight:0.##}）");
            }

            MeasureRulesLayout(
                eightRules,
                clock,
                SupportedMonitors[0].WorkArea,
                "1032-8条",
                expectScroll: true,
                blockGap,
                failures,
                captureLabel: "rules-editor-8-rules-1032",
                captureEvidence: captureEvidence,
                afterInitialCheck: editor =>
                {
                    var scroller = FindRulesScroller(editor);
                    scroller.ScrollToEnd();
                    SettleWindow(editor);
                    var host = (Panel)scroller.Content;
                    var lastCard = (FrameworkElement)host.Children[host.Children.Count - 1];
                    var lastBounds = Bounds(lastCard, scroller);
                    if (lastBounds.Top < -1 || lastBounds.Bottom > scroller.ViewportHeight + 1.5)
                    {
                        failures.Add(
                            $"1032-8条：滚动到底后末条规则未落进列表视口（card=[{lastBounds.Top:0.##},{lastBounds.Bottom:0.##}], viewport={scroller.ViewportHeight:0.##}）");
                    }
                });
        }

        // B. 支持的工作区高度 826 DIP 与 688 DIP：少规则与多规则（含日历每周+双错误行）全部可达。
        foreach (var (label, workArea, dpi) in SupportedMonitors.Skip(1))
        {
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(workArea, dpi, dpi));
            _ = MeasureRulesLayout(
                eightRules.Take(1).ToArray(),
                clock,
                workArea,
                $"{label}-1条",
                expectScroll: false,
                blockGap,
                failures);

            _ = MeasureRulesLayout(
                eightRules,
                clock,
                workArea,
                $"{label}-8条",
                expectScroll: true,
                blockGap,
                failures,
                afterInitialCheck: editor =>
                {
                    // 编辑第 6 条每周规则并触发间隔+星期两个表单错误，验证短屏在最高表单下底部按钮与缩放手柄仍可达。
                    var editWeekly = VisualDescendants<Button>(editor)
                        .Single(button =>
                            string.Equals(button.Content as string, "编辑", StringComparison.Ordinal) &&
                            string.Equals(button.Tag as string, "rule-322-6", StringComparison.Ordinal));
                    InvokeButton(editor, editWeekly);
                    FindByAutomationId<TextBox>(editor, "ReminderRuleCalendarInterval").Text = "0";
                    foreach (var day in Enum.GetValues<DayOfWeek>())
                    {
                        FindByAutomationId<CheckBox>(editor, $"ReminderRuleCalendarWeekday{day}").IsChecked = false;
                    }
                    InvokeButton(editor, FindByAutomationId<Button>(editor, "SaveReminderRuleButton"));

                    var expectedMaxHeight = Math.Min(MaximumInitialWindowHeight, workArea.Height - WorkAreaMargin * 2);
                    if (editor.ActualHeight > expectedMaxHeight + 0.5)
                    {
                        failures.Add(
                            $"{label}-8条日历错误：窗口高度越上限（actual={editor.ActualHeight:0.##}, max={expectedMaxHeight:0.##}）");
                    }

                    AssertGapWithinBlockGap(editor, $"{label}-8条日历错误", expectScroll: true, blockGap, failures);
                    AssertBottomControlsAndGripReachable(editor, workArea, $"{label}-8条日历错误", failures);
                    if (string.Equals(label, "688-150", StringComparison.Ordinal))
                    {
                        captureEvidence?.Invoke(editor, "rules-editor-8-rules-calendar-error-688");
                        CheckMinimumSizeReachability(editor, failures);
                    }
                });
        }
    }

    private static void CheckMinimumSizeReachability(ReminderRulesEditorWindow editor, List<string> failures)
    {
        editor.SizeToContent = SizeToContent.Manual;
        editor.Width = editor.MinWidth;
        editor.Height = editor.MinHeight;
        SettleWindow(editor);
        if (Math.Abs(editor.ActualWidth - editor.MinWidth) > 0.5 ||
            Math.Abs(editor.ActualHeight - editor.MinHeight) > 0.5)
        {
            failures.Add($"每周规则编辑器未缩至最小尺寸：实际 {editor.RenderSize}，期望 {editor.MinWidth}x{editor.MinHeight}。");
        }

        string[] ids =
        [
            "ReminderRuleMode", "ReminderRuleFirstDueDate", "ReminderRuleFirstDueTime",
            "ReminderRuleCalendarFrequency", "ReminderRuleCalendarInterval",
            .. Enum.GetValues<DayOfWeek>().Select(day => $"ReminderRuleCalendarWeekday{day}"),
            "SaveReminderRuleButton", "CancelReminderRuleEditButton", "AcceptReminderRulesButton", "CancelReminderRulesButton"
        ];
        var lastEdit = VisualDescendants<Button>(FindRulesScroller(editor)).Last(button => Equals(button.Content, "编辑"));
        var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
        var cancel = FindByAutomationId<Button>(editor, "CancelReminderRulesButton");
        var footer = (Bounds(accept, editor), Bounds(cancel, editor));
        foreach (var control in ids.Select(id => FindByAutomationId<Control>(editor, id)).Prepend(lastEdit))
        {
            var id = control == lastEdit ? "末条规则编辑" : AutomationProperties.GetAutomationId(control);
            control.BringIntoView();
            SettleWindow(editor);
            if ((Bounds(accept, editor), Bounds(cancel, editor)) != footer)
            {
                failures.Add($"最小尺寸下滚到 {id} 时窗口级完成、取消未保持原位。");
            }

            // 窗口内的矩形仍可能被中间滚动视口裁切；从窗口命中，不能只对控件自身做命中测试。
            var bounds = Bounds(control, editor);
            var viewport = new Rect(editor.RenderSize);
            for (var parent = VisualTreeHelper.GetParent(control); parent is not null && parent != editor;
                 parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is FrameworkElement clip && (clip is ScrollContentPresenter || clip.ClipToBounds))
                {
                    viewport.Intersect(Bounds(clip, editor));
                }
            }
            if (!viewport.IsEmpty)
            {
                viewport.Inflate(0.5, 0.5);
            }
            var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            if (!control.IsVisible || !control.IsEnabled || bounds.Width <= 0 || bounds.Height <= 0 ||
                !viewport.Contains(bounds) || editor.InputHitTest(center) is not Visual hit ||
                (hit != control && !control.IsAncestorOf(hit)))
            {
                failures.Add($"最小尺寸每周规则编辑态：{id} 滚入后仍被裁切或不可操作，控件={bounds}，视口={viewport}。");
            }
        }
    }

    private static double MeasureRulesLayout(
        IReadOnlyList<ReminderRule> rules,
        IClock clock,
        Rect workArea,
        string scenarioLabel,
        bool expectScroll,
        double blockGap,
        List<string> failures,
        string? captureLabel = null,
        Action<Window, string>? captureEvidence = null,
        Action<ReminderRulesEditorWindow>? afterInitialCheck = null)
    {
        var editor = CreateOffscreenEditor(rules, clock);
        try
        {
            ShowAndSettle(editor);
            var expectedMaxHeight = Math.Min(MaximumInitialWindowHeight, workArea.Height - WorkAreaMargin * 2);
            if (editor.ActualHeight > expectedMaxHeight + 0.5)
            {
                failures.Add(
                    $"{scenarioLabel}：窗口初始高度超过上限（actual={editor.ActualHeight:0.##}, max={expectedMaxHeight:0.##}）");
            }

            AssertGapWithinBlockGap(editor, scenarioLabel, expectScroll, blockGap, failures);
            AssertBottomControlsAndGripReachable(editor, workArea, scenarioLabel, failures);

            if (captureLabel is not null)
            {
                captureEvidence?.Invoke(editor, captureLabel);
            }

            var initialHeight = editor.ActualHeight;
            afterInitialCheck?.Invoke(editor);
            return initialHeight;
        }
        finally
        {
            CloseWindow(editor);
        }
    }

    private static void AssertGapWithinBlockGap(
        ReminderRulesEditorWindow editor,
        string scenarioLabel,
        bool expectScroll,
        double blockGap,
        List<string> failures)
    {
        var scroller = FindRulesScroller(editor);
        var formCard = VisualDescendants<Border>(editor).Single(border =>
            string.Equals(AutomationProperties.GetAutomationId(border), "ReminderRuleFormCard", StringComparison.Ordinal));

        var hasScroll = scroller.ScrollableHeight > 0.5;
        if (expectScroll && !hasScroll)
        {
            failures.Add(
                $"{scenarioLabel}：多规则时列表未进入内部滚动（scrollable={scroller.ScrollableHeight:0.##}, viewport={scroller.ViewportHeight:0.##}, extent={scroller.ExtentHeight:0.##}）");
        }
        else if (!expectScroll && hasScroll)
        {
            failures.Add(
                $"{scenarioLabel}：少规则时列表不应滚动（scrollable={scroller.ScrollableHeight:0.##}）");
        }

        if (expectScroll && scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible)
        {
            failures.Add($"{scenarioLabel}：多规则滚动时纵向滚动条未显示");
        }

        double listVisualBottom;
        if (expectScroll)
        {
            listVisualBottom = Bounds(scroller, editor).Bottom;
        }
        else
        {
            var host = scroller.Content as Panel
                ?? throw new InvalidOperationException("规则列表容器不是 Panel。");
            var lastVisibleChild = host.Children
                .OfType<FrameworkElement>()
                .LastOrDefault(child => child.IsVisible);
            if (lastVisibleChild is null)
            {
                failures.Add($"{scenarioLabel}：规则列表没有可见内容");
                return;
            }

            listVisualBottom = Bounds(lastVisibleChild, editor).Bottom;
        }

        var formTop = Bounds(formCard, editor).Top;
        var gap = formTop - listVisualBottom;
        if (gap < -0.5 || gap > blockGap + 1.0)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{scenarioLabel}：列表与表单间距超出一个区块间距（gap={gap:0.##} DIP，期望 0..{blockGap:0.##} DIP）"));
        }
    }

    private static void AssertBottomControlsAndGripReachable(
        ReminderRulesEditorWindow editor,
        Rect workArea,
        string scenarioLabel,
        List<string> failures)
    {
        if (!WindowInsideRect(workArea, editor))
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{scenarioLabel}：窗口越出工作区（window={editor.Left:0.##},{editor.Top:0.##},{editor.ActualWidth:0.##}×{editor.ActualHeight:0.##}; workArea={workArea}）"));
        }

        foreach (var automationId in new[] { "CloseReminderRulesEditorButton", "SaveReminderRuleButton", "AcceptReminderRulesButton", "CancelReminderRulesButton" })
        {
            var button = FindByAutomationId<Button>(editor, automationId);
            if (!IsReachable(editor, button))
            {
                var bounds = Bounds(button, editor);
                failures.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{scenarioLabel}：按钮 {automationId} 不可达（visible={button.IsVisible}, bounds={bounds}, window={editor.RenderSize}）"));
            }
        }

        var grip = VisualDescendants<ResizeGrip>(editor).FirstOrDefault();
        if (grip is null || !IsReachable(editor, grip))
        {
            failures.Add($"{scenarioLabel}：窗口缩放手柄 ResizeGrip 不可达");
        }
    }

    private static void CheckSecondaryMonitorOwnerPlacement(List<string> failures)
    {
        var owner = new Window
        {
            Width = 600,
            Height = 400,
            Left = -1400,
            Top = 80,
            ShowInTaskbar = false,
            ShowActivated = false,
            Opacity = 0
        };
        ReminderRulesEditorWindow? editor = null;
        try
        {
            using var monitors = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1),
                new MonitorWorkArea(new Rect(-1536, 0, 1536, 688), 1.5, 1.5));
            owner.Show();
            editor = new ReminderRulesEditorWindow(Array.Empty<ReminderRule>(), new FixedClock(FixtureUtc))
            {
                Owner = owner,
                ShowActivated = false,
                Opacity = 0
            };
            editor.Show();
            WindowValidationInput.Pump(editor.Dispatcher);

            var area = new Rect(-1536, 0, 1536, 688);
            var contains = WindowInsideRect(area, editor);
            var heightOk = editor.ActualHeight <= 652.5;
            var leftNegative = editor.Left < 0;
            var acceptOk = IsReachable(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
            var cancelOk = IsReachable(editor, FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
            var grip = VisualDescendants<ResizeGrip>(editor).FirstOrDefault();
            var gripOk = grip is not null && IsReachable(editor, grip);
            if (!contains || !heightOk || !leftNegative || !acceptOk || !cancelOk || !gripOk)
            {
                var gripBounds = grip is null ? Rect.Empty : Bounds(grip, editor);
                failures.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"副屏所有者居中放置失败：contains={contains}, heightOk={heightOk}, leftNeg={leftNegative}, " +
                    $"accept={acceptOk}, cancel={cancelOk}, grip={gripOk}, " +
                    $"editor=({editor.Left:0.##},{editor.Top:0.##},{editor.ActualWidth:0.##}x{editor.ActualHeight:0.##}), " +
                    $"renderSize=({editor.RenderSize.Width:0.##}x{editor.RenderSize.Height:0.##}), " +
                    $"gripBounds=({gripBounds.Left:0.##},{gripBounds.Top:0.##},{gripBounds.Right:0.##},{gripBounds.Bottom:0.##}), " +
                    $"owner=({owner.Left:0.##},{owner.Top:0.##},{owner.ActualWidth:0.##}x{owner.ActualHeight:0.##})"));
            }
        }
        finally
        {
            if (editor is not null)
            {
                CloseWindow(editor);
            }
            CloseWindow(owner);
        }
    }

    private static void CheckCancelLimitAndValidationUnchanged(List<string> failures)
    {
        var clock = new FixedClock(FixtureUtc);
        var futureBeijing = ChinaStandardTime.ToBeijingTime(FixtureUtc).AddDays(1);
        var due1 = new DateTimeOffset(futureBeijing.Year, futureBeijing.Month, futureBeijing.Day, 10, 0, 0, futureBeijing.Offset);

        // 1. 取消不改变调用方草稿（即使已删规则且表单有未提交输入）。
        ReminderRule[] initialPair =
        [
            new AbsoluteOnceReminderRule("cancel-keep-1", due1.ToUniversalTime()),
            new AbsoluteOnceReminderRule("cancel-keep-2", due1.AddHours(1).ToUniversalTime())
        ];
        var cancelResult = RunModal(
            initialPair,
            clock,
            null,
            editor =>
            {
                var firstDelete = VisualDescendants<Button>(editor)
                    .First(button => string.Equals(button.Content as string, "删除", StringComparison.Ordinal));
                InvokeButton(editor, firstDelete);
                SetSchedule(editor, modeIndex: 1, due1.AddHours(3), intervalIndex: 0, customInterval: string.Empty);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
            });
        var cancelPreserved = cancelResult.DialogResult == false &&
            cancelResult.Rules.Count == 2 &&
            cancelResult.Rules.Select(rule => rule.Id).SequenceEqual(initialPair.Select(rule => rule.Id));
        if (!cancelPreserved)
        {
            failures.Add($"取消草稿未原样保留初始规则（dialog={cancelResult.DialogResult}, count={cancelResult.Rules.Count}）");
        }

        // 2. 最多 8 条规则：新增第 9 条无论点表单按钮还是点「完成」均在集合错误处拒绝。
        var eightRules = CreateEightRules(FixtureUtc);
        var ninthRejectedOnSave = false;
        var ninthRejectedOnAccept = false;
        var limitResult = RunModal(
            eightRules,
            clock,
            new ValidationGuidSource(Guid.Parse("99999999-9999-9999-9999-999999999999")),
            editor =>
            {
                SetSchedule(editor, modeIndex: 0, due1.AddDays(12), intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, FindByAutomationId<Button>(editor, "SaveReminderRuleButton"));
                var collectionError = FindByAutomationId<TextBlock>(editor, "ReminderRuleCollectionError");
                var countText = FindByAutomationId<TextBlock>(editor, "ReminderRulesCount");
                ninthRejectedOnSave = collectionError.IsVisible &&
                    string.Equals(collectionError.Text, "每条记录最多只能包含 8 条提醒规则。", StringComparison.Ordinal) &&
                    string.Equals(countText.Text, "8 / 8 条", StringComparison.Ordinal);

                InvokeButton(editor, FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
                ninthRejectedOnAccept = editor.IsVisible &&
                    collectionError.IsVisible &&
                    string.Equals(countText.Text, "8 / 8 条", StringComparison.Ordinal);

                InvokeButton(editor, FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
            });
        if (!ninthRejectedOnSave || !ninthRejectedOnAccept || limitResult.Rules.Count != 8)
        {
            failures.Add(
                $"8 条规则上限契约变更（saveRejected={ninthRejectedOnSave}, acceptRejected={ninthRejectedOnAccept}, count={limitResult.Rules.Count}）");
        }

        // 3. 各字段校验与错误位置不变（首次提醒、自定义间隔、倒计时提前分钟、日历间隔、日历选择器）。
        var validationEditor = CreateOffscreenEditor(
            Array.Empty<ReminderRule>(),
            clock,
            countdownTargetUtc: FixtureUtc.AddMinutes(30));
        try
        {
            ShowAndSettle(validationEditor);

            // 首次提醒过去时间
            var pastBeijing = ChinaStandardTime.ToBeijingTime(FixtureUtc.AddMinutes(-5));
            SetSchedule(validationEditor, modeIndex: 0, pastBeijing, intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(validationEditor, FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton"));
            AssertFieldErrorAtInputRow(
                validationEditor,
                "ReminderRuleFirstDueError",
                "首次提醒时间必须晚于当前北京时间。",
                failures);

            // 固定间隔非法自定义值
            SetSchedule(validationEditor, modeIndex: 1, due1, intervalIndex: 3, customInterval: "0");
            InvokeButton(validationEditor, FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton"));
            AssertFieldErrorAtInputRow(
                validationEditor,
                "ReminderRuleIntervalError",
                "自定义提醒必须是 1 到 1440 分钟。",
                failures);

            // 倒计时相对偏移导致派生时刻过去
            FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleMode").SelectedIndex = 2;
            FindByAutomationId<TextBox>(validationEditor, "ReminderRuleRelativeOffsetMinutes").Text = "60";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton"));
            AssertFieldErrorAtInputRow(
                validationEditor,
                "ReminderRuleRelativeOffsetError",
                "派生时间晚于当前北京时间",
                failures,
                containsMatch: true);

            // 日历间隔非法
            FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleMode").SelectedIndex = 3;
            FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleCalendarFrequency").SelectedIndex = 0;
            FindByAutomationId<TextBox>(validationEditor, "ReminderRuleCalendarInterval").Text = "0";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton"));
            AssertFieldErrorAtInputRow(
                validationEditor,
                "ReminderRuleCalendarIntervalError",
                "1 到 999",
                failures,
                containsMatch: true);

            // 日历每周未选星期
            FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleCalendarFrequency").SelectedIndex = 1;
            FindByAutomationId<TextBox>(validationEditor, "ReminderRuleCalendarInterval").Text = "1";
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                FindByAutomationId<CheckBox>(validationEditor, $"ReminderRuleCalendarWeekday{day}").IsChecked = false;
            }
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton"));
            AssertFieldErrorAtInputRow(
                validationEditor,
                "ReminderRuleCalendarSelectorError",
                "至少选择一个星期",
                failures,
                containsMatch: true);
        }
        finally
        {
            CloseWindow(validationEditor);
        }
    }

    private static void AssertFieldErrorAtInputRow(
        ReminderRulesEditorWindow editor,
        string errorAutomationId,
        string expectedText,
        List<string> failures,
        bool containsMatch = false)
    {
        var error = FindByAutomationId<TextBlock>(editor, errorAutomationId);
        var textMatches = containsMatch
            ? error.Text.Contains(expectedText, StringComparison.Ordinal)
            : string.Equals(error.Text, expectedText, StringComparison.Ordinal);
        if (!error.IsVisible || !textMatches)
        {
            failures.Add($"{errorAutomationId} 未按预期显示（visible={error.IsVisible}, text=「{error.Text}」）");
            return;
        }

        if (error.Parent is not Grid row ||
            Grid.GetRow(error) != 1 ||
            Grid.GetColumn(error) != 1 ||
            !row.Children.Cast<UIElement>().Any(child => Grid.GetRow(child) == 0 && Grid.GetColumn(child) == 1 && child.IsVisible))
        {
            failures.Add($"{errorAutomationId} 未紧贴对应输入控件下一行显示");
        }
    }

    private static ReminderRule[] CreateEightRules(DateTimeOffset nowUtc)
    {
        var startDate = DateOnly.FromDateTime(ChinaStandardTime.ToBeijingTime(nowUtc).Date).AddDays(1);
        return
        [
            new AbsoluteOnceReminderRule("rule-322-1", nowUtc.AddDays(1)),
            new AbsoluteOnceReminderRule("rule-322-2", nowUtc.AddDays(2).AddHours(1)),
            new AbsoluteOnceReminderRule("rule-322-3", nowUtc.AddDays(3).AddHours(2)),
            new AbsoluteOnceReminderRule("rule-322-4", nowUtc.AddDays(4).AddHours(3)),
            new FixedIntervalReminderRule("rule-322-5", nowUtc.AddHours(2), new ReminderInterval(30)),
            new CalendarReminderRule(
                "rule-322-6",
                CalendarFrequency.Weekly,
                1,
                startDate,
                new TimeOnly(9, 0),
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Thursday])),
            new CalendarReminderRule(
                "rule-322-7",
                CalendarFrequency.Monthly,
                1,
                startDate,
                new TimeOnly(18, 0),
                new MonthlyCalendarSelector(null, true)),
            new CalendarReminderRule(
                "rule-322-8",
                CalendarFrequency.Yearly,
                1,
                startDate,
                new TimeOnly(9, 30),
                new YearlyCalendarSelector(8, 15, false))
        ];
    }

    private static ModalEditorResult RunModal(
        IReadOnlyList<ReminderRule> initialRules,
        IClock clock,
        IGuidSource? guidSource,
        Action<ReminderRulesEditorWindow> interact)
    {
        var editor = CreateOffscreenEditor(initialRules, clock, guidSource);
        Exception? interactionException = null;
        try
        {
            editor.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    SettleWindow(editor);
                    interact(editor);
                }
                catch (Exception exception)
                {
                    interactionException = exception;
                    if (editor.IsVisible)
                    {
                        editor.Close();
                    }
                }
            }));
            var dialogResult = editor.ShowDialog();
            if (interactionException is not null)
            {
                throw new InvalidOperationException("规则编辑器模态交互抛出异常。", interactionException);
            }

            return new ModalEditorResult(dialogResult, editor.ResultRules);
        }
        finally
        {
            if (editor.IsVisible)
            {
                CloseWindow(editor);
            }
        }
    }

    private static ReminderRulesEditorWindow CreateOffscreenEditor(
        IReadOnlyList<ReminderRule> rules,
        IClock clock,
        IGuidSource? guidSource = null,
        DateTimeOffset? countdownTargetUtc = null)
    {
        return new ReminderRulesEditorWindow(
            rules,
            clock,
            guidSource,
            countdownTargetUtc: countdownTargetUtc)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0,
            Topmost = false
        };
    }

    private static void ShowAndSettle(ReminderRulesEditorWindow editor)
    {
        editor.Show();
        SettleWindow(editor);
    }

    private static void SettleWindow(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void CloseWindow(Window window)
    {
        window.Close();
        WindowValidationInput.Pump(window.Dispatcher);
    }

    private static void InvokeButton(Window window, Button button)
    {
        if (!WindowValidationInput.InvokeButton(button))
        {
            throw new InvalidOperationException(
                $"按钮「{AutomationProperties.GetAutomationId(button)}/{button.Content}」不支持真实 Invoke。");
        }

        SettleWindow(window);
    }

    private static void SetSchedule(
        ReminderRulesEditorWindow editor,
        int modeIndex,
        DateTimeOffset dueBeijing,
        int intervalIndex,
        string customInterval)
    {
        FindByAutomationId<ComboBox>(editor, "ReminderRuleMode").SelectedIndex = modeIndex;
        FindByAutomationId<DatePicker>(editor, "ReminderRuleFirstDueDate").SelectedDate = dueBeijing.Date;
        FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime").Text =
            dueBeijing.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        if (modeIndex == 1)
        {
            FindByAutomationId<ComboBox>(editor, "ReminderRuleInterval").SelectedIndex = intervalIndex;
            FindByAutomationId<TextBox>(editor, "ReminderRuleCustomInterval").Text = customInterval;
        }

        SettleWindow(editor);
    }

    private static ScrollViewer FindRulesScroller(ReminderRulesEditorWindow editor) =>
        VisualDescendants<ScrollViewer>(editor)
            .Single(scroll => string.Equals(
                AutomationProperties.GetName(scroll),
                "已配置提醒规则",
                StringComparison.Ordinal));

    private static T FindByAutomationId<T>(DependencyObject root, string automationId)
        where T : DependencyObject
    {
        var matches = VisualDescendants<T>(root)
            .Where(element => string.Equals(
                AutomationProperties.GetAutomationId(element),
                automationId,
                StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException(
                $"期望找到 1 个 {typeof(T).Name}({automationId})，实际找到 {matches.Length} 个。");
        }

        return matches[0];
    }

    private static bool WindowInsideRect(Rect area, Window window) =>
        window.Left >= area.Left - 0.5 &&
        window.Top >= area.Top - 0.5 &&
        window.Left + window.ActualWidth <= area.Right + 0.5 &&
        window.Top + window.ActualHeight <= area.Bottom + 0.5;

    private static bool IsReachable(Window window, FrameworkElement element)
    {
        if (!element.IsVisible || !element.IsEnabled || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        var bounds = Bounds(element, window);
        var windowBounds = new Rect(window.RenderSize);
        if (!windowBounds.Contains(bounds))
        {
            return false;
        }

        return element.InputHitTest(new Point(element.ActualWidth / 2, element.ActualHeight / 2)) is not null;
    }

    private static bool BrushColorEquals(Brush? actual, Brush? expected) =>
        actual is SolidColorBrush a &&
        expected is SolidColorBrush e &&
        a.Color == e.Color;

    private static readonly Lazy<string?> SharedEvidenceDirectory = new(() =>
    {
        var sourceRoot = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
        {
            return null;
        }

        var directory = Path.Combine(
            Path.GetFullPath(sourceRoot),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-rules-editor-322");
        Directory.CreateDirectory(directory);
        return directory;
    });

    private static Action<Window, string>? CreateEvidenceWriter()
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            return null;
        }
        var directory = SharedEvidenceDirectory.Value;
        if (directory is null)
        {
            return null;
        }
        return (window, label) =>
        {
            if (window.Content is not FrameworkElement root)
            {
                throw new InvalidOperationException("规则编辑器实拍缺少根视觉。");
            }

            var originalOpacity = window.Opacity;
            try
            {
                TextOptions.SetTextRenderingMode(root, TextRenderingMode.Aliased);
                TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
                if (window.Opacity == 0)
                {
                    window.Opacity = 0.01;
                    SettleWindow(window);
                }

                var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
                var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                bitmap.Freeze();

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = new FileStream(
                    Path.Combine(directory, label + ".png"),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None);
                encoder.Save(stream);
            }
            finally
            {
                window.Opacity = originalOpacity;
            }
        };
    }

    private sealed record ModalEditorResult(bool? DialogResult, IReadOnlyList<ReminderRule> Rules);

    private sealed class ValidationGuidSource(params Guid[] values) : IGuidSource
    {
        private readonly Queue<Guid> _values = new(values);

        public Guid NewGuid() => _values.Count > 0 ? _values.Dequeue() : Guid.NewGuid();
    }
}
