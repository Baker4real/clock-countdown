using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #358：从真实 WPF 视觉树测量可见 Surface、外扩焦点环和文本首字符原点。
// 模板属性只作辅助诊断；通过判定必须来自布局矩形、TextBoxView 变换和焦点环实际像素。
internal static class ControlBoxModelScenario
{
    internal const string FormAlignmentFactName = "FormControlSurfaceAlignmentAndFocusRingOutset";
    internal const string FormAlignmentFactMeaning =
        "全局基础按钮与管理窗口主次按钮可见面填满标称框，单层键盘焦点环宽 2 DIP，管理主行动外扩 4 DIP，其他按钮外扩 3 DIP，四边实际像素不被裁剪。" +
        "倒计时、筛选日期、标签新建与显示设置同行输入和动作顶底差不超过 0.5 DIP。便签正文 46 DIP，日期和保存取消 40 DIP，提醒和标签 41 DIP，顶对齐（#358/#363/#389）";
    internal const string TextPaddingFactName = "TextBoxSinglePaddingAndPlaceholderAlignment";
    internal const string TextPaddingFactMeaning =
        "共享 TextBox 与日期文本宿主只消费一次 Padding；月薪、上下班、新标签/改名/搜索、便签、快速新增、提醒时刻与数值间隔实测文字左起点为 11..12 DIP，" +
        "倒计时名称/时刻与管理窗便签搜索的正文和 36 DIP 占位在 1 DIP 内重合，悬浮搜索正文/占位为 32 DIP，首字符切换不跳动且不遮碰图标（#358/#366）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FormAlignmentFactName,
            FormAlignmentFactMeaning,
            () => RunFormAlignment(FormAlignmentFactMeaning),
            weightMs: 2000),
        FactDescriptor.Single(
            TextPaddingFactName,
            TextPaddingFactMeaning,
            theme => RunTextPadding(theme, TextPaddingFactMeaning),
            weightMs: 2000)
    ];

    private const double GeometryTolerance = 0.5;
    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) RunFormAlignment(string meaning)
    {
        var failures = new List<string>();
        var tempRoot = NewTempRoot("form-alignment");
        MainWindow? main = null;
        Window? gallery = null;
        HolidayCalendar? calendar = null;
        using var animation = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
        try
        {
            var workspace = LoadWorkspace(tempRoot);
            calendar = new HolidayCalendar(AppContext.BaseDirectory);
            main = CreateMainWindow(workspace, calendar, tempRoot);
            ShowWindow(main);
            main.SetCountdownEditorExpanded(true);
            Settle(main);

            var layout = Required<Canvas>(main, "MainLayoutSurface");
            RequireAlignedRow(
                "倒计时名称/日期/动作行 40 DIP",
                layout,
                40,
                new Control[]
                {
                    Required<TextBox>(main, "CountdownName"),
                    Required<DatePicker>(main, "CountdownDate"),
                    Required<Button>(main, "SaveCountdownButton"),
                    Required<Button>(main, "CountdownEditorExpandButton")
                },
                failures);
            RequireAlignedRow(
                "倒计时时刻/标签行 41 DIP",
                layout,
                41,
                new Control[]
                {
                    Required<TextBox>(main, "CountdownTime"),
                    Required<TagSelector>(main, "CountdownTags").PopupTrigger
                },
                failures);

            new MainWindowEmptyStateProbe(main).ShowWorkspace(WorkspaceKind.Notes);
            Settle(main);
            RequireAlignedRow(
                "便签正文/日期/动作行",
                layout,
                expectedHeight: null,
                new Control[]
                {
                    Required<TextBox>(main, "NoteText"),
                    Required<DatePicker>(main, "NoteDate"),
                    Required<Button>(main, "SaveNoteButton")
                },
                failures,
                alignBottom: false);
            RequireAlignedRow(
                "便签提醒/标签行",
                layout,
                expectedHeight: null,
                new Control[]
                {
                    Required<Button>(main, "ManageNoteReminderRulesButton"),
                    Required<TagSelector>(main, "NoteTags").PopupTrigger
                },
                failures);

            main.FilterPopup.IsOpen = true;
            Settle(main);
            var filterRoot = RequiredPopupRoot(main.FilterPopup);
            RequireAlignedRow(
                "筛选便签日期行 40 DIP",
                filterRoot,
                40,
                new Control[]
                {
                    Required<DatePicker>(main, "NoteDateFilter"),
                    Required<Button>(main, "ClearNoteDateFilter")
                },
                failures);
            main.FilterPopup.IsOpen = false;
            Settle(main);

            main.TagManagerPopup.IsOpen = true;
            Settle(main);
            RequireAlignedRow(
                "标签管理新建行 40 DIP",
                RequiredPopupRoot(main.TagManagerPopup),
                40,
                new Control[]
                {
                    Required<TextBox>(main, "NewTagInput"),
                    Required<Button>(main, "CreateTagButton")
                },
                failures);
            main.TagManagerPopup.IsOpen = false;
            Settle(main);

            main.PreferencesPopup.IsOpen = true;
            Settle(main);
            var preferencesRoot = RequiredPopupRoot(main.PreferencesPopup);
            RequireAlignedRow(
                "显示设置精度/月薪行",
                preferencesRoot,
                expectedHeight: null,
                new Control[]
                {
                    Required<ComboBox>(main, "DisplayPrecision"),
                    Required<TextBox>(main, "MonthlySalary")
                },
                failures);
            RequireAlignedRow(
                "显示设置上下班时间行",
                preferencesRoot,
                expectedHeight: null,
                new Control[]
                {
                    Required<TextBox>(main, "WorkStart"),
                    Required<TextBox>(main, "WorkEnd")
                },
                failures);
            var savePreferences = Required<Button>(main, "SavePreferencesButton");
            RequireSurfaceFillsControl(savePreferences, preferencesRoot, "显示设置保存动作", failures);

            VerifyButtonTemplateGallery(main, ref gallery, failures);
            if (gallery is not null)
            {
                gallery.Close();
                WindowValidationInput.Pump(gallery.Dispatcher);
                gallery = null;
            }
            main.PreferencesPopup.IsOpen = false;
            new MainWindowEmptyStateProbe(main).ShowWorkspace(WorkspaceKind.Countdowns);
            main.Activate();
            Settle(main);
            VerifyRenderedFocusOutset(
                main,
                Required<Button>(main, "SaveCountdownButton"),
                layout,
                "MainActionFocusBrush",
                "管理窗口添加倒计时焦点环不被父容器裁剪",
                failures);
            main.PreferencesPopup.IsOpen = true;
            Settle(main);
            VerifyRenderedFocusOutset(
                main,
                savePreferences,
                preferencesRoot,
                "MainActionFocusBrush",
                "显示设置主行动保存按钮焦点环不被弹层裁剪",
                failures);
        }
        catch (Exception exception)
        {
            failures.Add($"表单 Surface/焦点场景异常：{exception}");
        }
        finally
        {
            if (gallery is not null)
            {
                gallery.Close();
                WindowValidationInput.Pump(gallery.Dispatcher);
            }
            if (main is not null)
            {
                main.FilterPopup.IsOpen = false;
                main.TagManagerPopup.IsOpen = false;
                main.PreferencesPopup.IsOpen = false;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }
            calendar?.Dispose();
            TryDeleteDirectory(tempRoot);
        }

        return Result(meaning, failures);
    }

    internal static (bool Passed, string Explanation) RunTextPadding(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        var tempRoot = NewTempRoot("text-padding");
        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderRulesEditorWindow? editor = null;
        ReminderCenterWindow? center = null;
        HolidayCalendar? calendar = null;
        try
        {
            using var animation = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();
            var workspace = LoadWorkspace(tempRoot);
            var createTag = workspace.Apply(new CreateTagChange("工作", "#F4B183"));
            if (!createTag.Succeeded)
            {
                throw new InvalidOperationException($"无法建立标签改名夹具：{createTag.Error}");
            }

            calendar = new HolidayCalendar(AppContext.BaseDirectory);
            main = CreateMainWindow(workspace, calendar, tempRoot);
            ShowWindow(main);
            var name = Required<TextBox>(main, "CountdownName");
            const string nameHint = "例如：生日、考试、旅行…";
            using (ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                Settle(main);
                var hint = FindSiblingText(name, nameHint);
                if (hint is not { IsVisible: true, Foreground: SolidColorBrush hintBrush } ||
                    hintBrush.Color != SystemColors.WindowTextColor ||
                    name.Foreground is not SolidColorBrush textBrush || textBrush.Color != SystemColors.WindowTextColor)
                {
                    failures.Add("系统对比度下倒计时名称的可见占位与正文必须使用 WindowText。");
                }
            }
            VerifyIconInput(main, name, "名称", nameHint, failures);
            main.SetCountdownEditorExpanded(true);
            Settle(main);
            VerifyIconInput(main, Required<TextBox>(main, "CountdownTime"), "10:20:30", "HH:mm:ss", failures);

            new MainWindowEmptyStateProbe(main).ShowWorkspace(WorkspaceKind.Notes);
            Settle(main);
            VerifyPlainInput(main, Required<TextBox>(main, "NoteText"), "便签正文", "写下要记住的事情吧…", failures);
            VerifyIconInput(main, Required<TextBox>(main, "NoteSearch"), "搜索", "搜索关键词…", failures);

            main.PreferencesPopup.IsOpen = true;
            Settle(main);
            VerifyPlainInput(main, Required<TextBox>(main, "MonthlySalary"), "12345", placeholderText: null, failures);
            VerifyPlainInput(main, Required<TextBox>(main, "WorkStart"), "08:30", "HH:mm", failures);
            VerifyPlainInput(main, Required<TextBox>(main, "WorkEnd"), "18:00", "HH:mm", failures);
            main.PreferencesPopup.IsOpen = false;
            Settle(main);

            main.TagManagerPopup.IsOpen = true;
            Settle(main);
            VerifyPlainInput(main, Required<TextBox>(main, "NewTagInput"), "新标签", placeholderText: null, failures);
            var rename = VisualDescendants<TextBox>(Required<StackPanel>(main, "TagManagerRows")).FirstOrDefault()
                ?? throw new InvalidOperationException("标签管理没有真实改名输入框。");
            VerifyPlainInput(main, rename, "改名", placeholderText: null, failures);
            main.TagManagerPopup.IsOpen = false;
            Settle(main);

            new MainWindowEmptyStateProbe(main).ShowWorkspace(WorkspaceKind.Countdowns);
            Settle(main);
            var tags = Required<TagSelector>(main, "CountdownTags");
            tags.IsPopupOpen = true;
            Settle(main);
            VerifyPlainInput(main, tags.PopupInitialFocus, "标签搜索", placeholderText: null, failures);
            tags.IsPopupOpen = false;
            Settle(main);

            floating = new FloatingWindow(workspace, calendar, new StubManagerHost(), AppContext.BaseDirectory);
            ShowWindow(floating);
            floating.FloatingNotesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);
            floating.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);
            VerifyPlainInput(
                floating,
                floating.FloatingNoteText,
                "快速新增正文",
                "写下要记住的事情吧…",
                failures);
            floating.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);
            VerifyIconInput(
                floating,
                floating.FloatingNoteSearch,
                "搜索",
                "搜索便签",
                failures,
                expectedLeft: 32);

            editor = new ReminderRulesEditorWindow(
                Array.Empty<ReminderRule>(), new FixedClock(FixtureUtc), countdownTargetUtc: FixtureUtc.AddDays(1))
            {
                Owner = main
            };
            ShowWindow(editor);
            var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");
            mode.SelectedIndex = 0;
            Settle(editor);
            VerifyPlainInput(
                editor,
                FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime"),
                "10:30",
                "HH:mm",
                failures);
            mode.SelectedIndex = 1;
            Settle(editor);
            FindByAutomationId<ComboBox>(editor, "ReminderRuleInterval").SelectedIndex = 3;
            Settle(editor);
            VerifyPlainInput(
                editor,
                FindByAutomationId<TextBox>(editor, "ReminderRuleCustomInterval"),
                "25",
                placeholderText: null,
                failures);
            mode.SelectedIndex = 2; // 倒计时规则比便签规则多一项「截止前提醒」。
            Settle(editor);
            VerifyPlainInput(
                editor,
                FindByAutomationId<TextBox>(editor, "ReminderRuleRelativeOffsetMinutes"),
                "15",
                placeholderText: null,
                failures);
            mode.SelectedIndex = 3;
            Settle(editor);
            FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarFrequency").SelectedIndex = 0;
            var calendarInterval = FindByAutomationId<TextBox>(editor, "ReminderRuleCalendarInterval");
            calendarInterval.BringIntoView();
            Settle(editor);
            VerifyPlainInput(
                editor,
                calendarInterval,
                "2",
                placeholderText: null,
                failures);

            center = new ReminderCenterWindow();
            var key = new ActiveReminderOccurrenceKey("padding-snooze", FixtureUtc);
            center.AddEntry(new ReminderCenterItem(key,
                new NoteRecord("padding-note", "稍后时刻", "2038-07-08", false, [], Array.Empty<ReminderRule>()), 0, 0));
            ShowWindow(center);
            center.SetDeliveryReady(key);
            Settle(center);
            var snooze = FindByAutomationId<Button>(center, "ReminderEntrySnoozeButton");
            ValidationExercises.SelectReminderSnoozeMenuItem(center, snooze,
                snooze.ContextMenu ?? throw new InvalidOperationException("提醒中心缺少稍后菜单。"),
                ReminderSnoozeOption.Custom);
            Settle(center);
            VerifyPlainInput(center, FindByAutomationId<TextBox>(center, "ReminderEntryCustomSnoozeTime"),
                "10:30", "HH:mm", failures);
            VerifyTextBoxContentHostPaddingLifecycle(main, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"文本单次 Padding 场景异常：{exception}");
        }
        finally
        {
            theme.Apply();
            if (center is not null)
            {
                center.ForceClose();
                WindowValidationInput.Pump(center.Dispatcher);
            }
            if (editor is not null)
            {
                editor.Close();
                WindowValidationInput.Pump(editor.Dispatcher);
            }
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }
            if (main is not null)
            {
                main.CountdownTags.IsPopupOpen = false;
                main.TagManagerPopup.IsOpen = false;
                main.PreferencesPopup.IsOpen = false;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }
            calendar?.Dispose();
            TryDeleteDirectory(tempRoot);
        }

        return Result(meaning, failures);
    }

    private static void VerifyButtonTemplateGallery(
        MainWindow main,
        ref Window? gallery,
        ICollection<string> failures)
    {
        var localResources = Required<Grid>(main, "MainContentProjection");
        var styles = new[]
        {
            new ButtonStyleCase("App.Button", (Style)Application.Current.FindResource(typeof(Button)), "ActiveBrush"),
            new ButtonStyleCase("App.PrimaryButton", (Style)Application.Current.FindResource("PrimaryButton"), "MainActionFocusBrush"),
            new ButtonStyleCase("App.FloatingAccentButton", (Style)Application.Current.FindResource("FloatingAccentButton"), "MainActionFocusBrush"),
            new ButtonStyleCase("App.FloatingHeaderIconButton", (Style)Application.Current.FindResource("FloatingHeaderIconButton"), "ActiveBrush"),
            new ButtonStyleCase("MainEmptyStateGuideButton", (Style)localResources.FindResource("MainEmptyStateGuideButton"), "ActiveBrush"),
            new ButtonStyleCase("MainNoteDateDisclosureButton", (Style)localResources.FindResource("MainNoteDateDisclosureButton"), "ActiveBrush"),
            new ButtonStyleCase("MainPrimaryButton", (Style)localResources.FindResource("MainPrimaryButton"), "MainActionFocusBrush"),
            new ButtonStyleCase("MainSecondarySolidButton", (Style)localResources.FindResource("MainSecondarySolidButton"), "ActiveBrush")
        };
        var panel = new StackPanel();
        var cases = new List<(ButtonStyleCase Case, Button Button, Border Host)>();
        foreach (var styleCase in styles)
        {
            var button = new Button
            {
                Content = styleCase.Name,
                Style = styleCase.Style,
                Width = 132,
                Height = 40
            };
            var host = new Border
            {
                Padding = new Thickness(10),
                Margin = new Thickness(4),
                Child = button
            };
            host.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
            panel.Children.Add(host);
            cases.Add((styleCase, button, host));
        }

        gallery = new Window
        {
            Width = 180,
            SizeToContent = SizeToContent.Height,
            Content = panel,
            Owner = main
        };
        ShowWindow(gallery);
        foreach (var (styleCase, button, host) in cases)
        {
            RequireSurfaceFillsControl(button, host, styleCase.Name, failures);
            button.ApplyTemplate();
            if (button.Template?.FindName("FocusRing", button) is not Border ring)
            {
                failures.Add($"{styleCase.Name} 缺少 FocusRing。");
                continue;
            }
            var outset = styleCase.Name == "MainPrimaryButton" ? 4 : 3;
            if (ring.Margin != new Thickness(-outset) ||
                ring.BorderThickness != new Thickness(2))
            {
                failures.Add($"{styleCase.Name} 焦点环不是 2 DIP 厚、-3 DIP 外扩：Margin={ring.Margin}，BorderThickness={ring.BorderThickness}。");
            }
            var ringBounds = Bounds(ring, button);
            var expectedRing = new Rect(-outset, -outset, button.ActualWidth + 2 * outset, button.ActualHeight + 2 * outset);
            if (!RectNear(ringBounds, expectedRing, 0.5))
            {
                failures.Add($"{styleCase.Name} 焦点环实测未外扩 3 DIP：actual={ringBounds}，expected={expectedRing}。");
            }
            VerifyRenderedFocusOutset(gallery, button, host, styleCase.FocusBrushKey, styleCase.Name, failures);
        }
    }

    private static void VerifyRenderedFocusOutset(
        Window window,
        Button button,
        FrameworkElement captureRoot,
        string focusBrushKey,
        string label,
        ICollection<string> failures)
    {
        window.Activate();
        Keyboard.Focus(button);
        FocusVisualState.SetIsKeyboardFocusVisible(button, true);
        Settle(window);
        button.ApplyTemplate();
        if (button.Template?.FindName("FocusRing", button) is not Border ring ||
            button.Template.FindName("Surface", button) is not Border surface)
        {
            failures.Add($"{label}：缺少真实 FocusRing/Surface。");
            return;
        }
        if (!button.IsKeyboardFocused || !KeyboardFocusPolicy.KeyboardFocusDrawnOnce(button))
        {
            failures.Add($"{label}：真实键盘焦点不是单层模板描边。");
        }
        if (button.FindResource(focusBrushKey) is not SolidColorBrush expected)
        {
            failures.Add($"{label}：找不到焦点画刷 {focusBrushKey}。");
            return;
        }

        var ringBounds = Bounds(ring, captureRoot);
        var surfaceBounds = Bounds(surface, captureRoot);
        if (ringBounds.Top > surfaceBounds.Top - 2.5 ||
            ringBounds.Left > surfaceBounds.Left - 2.5 ||
            ringBounds.Bottom < surfaceBounds.Bottom + 2.5 ||
            ringBounds.Right < surfaceBounds.Right + 2.5)
        {
            failures.Add($"{label}：焦点环未完整位于 Surface 四边外侧：ring={ringBounds}，surface={surfaceBounds}。");
        }

        var directEffectSurface = captureRoot.Effect is not null;
        // #360：Effect Surface 沿用 ValidationReport.CaptureVisual 的 96 DPI 直渲；其它离屏宿主保留真实 DPI。
        var dpi = directEffectSurface ? new DpiScale(1, 1) : VisualTreeHelper.GetDpi(captureRoot);
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(captureRoot.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(captureRoot.ActualHeight * dpi.DpiScaleY)),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        if (directEffectSurface)
        {
            bitmap.Render(captureRoot);
        }
        else
        {
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawRectangle(
                    new VisualBrush(captureRoot),
                    null,
                    new Rect(0, 0, captureRoot.ActualWidth, captureRoot.ActualHeight));
            }
            bitmap.Render(drawing);
        }
        if (directEffectSurface)
        {
            // 聚焦色同样用于文字。只量焦点环附近的像素，避免把面板内其它文字并入外包框。
            var region = new Int32Rect((int)Math.Floor(ringBounds.Left) - 1, (int)Math.Floor(ringBounds.Top) - 1,
                (int)Math.Ceiling(ringBounds.Width) + 2, (int)Math.Ceiling(ringBounds.Height) + 2);
            if (!HasFourRenderedSides(new CroppedBitmap(bitmap, region), expected.Color))
                failures.Add($"{label}：实际 {focusBrushKey} 焦点色未构成完整上/下/左/右四边，可能被 Effect 重投影或父容器裁切。");
        }
        else
        {
            var strokeBands = new[]
            {
                new Rect(ringBounds.Left, ringBounds.Top, ringBounds.Width, 2),
                new Rect(ringBounds.Left, ringBounds.Bottom - 2, ringBounds.Width, 2),
                new Rect(ringBounds.Left, ringBounds.Top, 2, ringBounds.Height),
                new Rect(ringBounds.Right - 2, ringBounds.Top, 2, ringBounds.Height)
            };
            foreach (var band in strokeBands)
            {
                if (!ContainsColor(bitmap, band, dpi, expected.Color))
                    failures.Add($"{label}：外扩环描带 {band} 没有实测 {focusBrushKey} {expected.Color} 像素，可能被父容器裁剪。");
            }
        }
        FocusVisualState.SetIsKeyboardFocusVisible(button, false);
    }

    private static double VerifyTextTransition(
        Window window,
        TextBox input,
        string sample,
        string? placeholderText,
        ICollection<string> failures,
        double? expectedHintLeft = null)
    {
        var label = Label(input);
        if (placeholderText is not null && input.IsKeyboardFocused) Keyboard.ClearFocus();
        input.Text = string.Empty;
        Settle(window);
        var emptyGeometry = MeasureTextGeometry(input, label, failures);
        double? placeholderLeft = null;
        if (placeholderText is not null)
        {
            var placeholder = FindSiblingText(input, placeholderText)
                ?? throw new InvalidOperationException($"{label} 缺少占位提示 {placeholderText}。");
            if (input.IsKeyboardFocused || input.Text.Length != 0 || !placeholder.IsVisible)
            {
                failures.Add($"{label}：未能观察到空值未聚焦的占位提示。");
            }
            var idleLeft = OffsetFromInput(input, placeholder);
            placeholderLeft = idleLeft;
            if (expectedHintLeft is { } expected && Math.Abs(idleLeft - expected) > GeometryTolerance)
            {
                failures.Add($"{label}：占位提示实测左起点 {idleLeft:0.###} DIP，不是 {expected:0.###} DIP。");
            }

            Keyboard.Focus(input);
            Settle(window);
            var focused = MeasureTextGeometry(input, label, failures);
            var focusedLeft = OffsetFromInput(input, placeholder);
            if (!input.IsKeyboardFocused || !KeyboardFocusPolicy.KeyboardFocusDrawnOnce(input) ||
                input.Text.Length != 0 || !placeholder.IsVisible)
            {
                failures.Add($"{label}：空值聚焦时缺少键盘焦点、单层描边或占位提示。");
            }

            // 先只输入一个字符，防止完整样本掩盖首个字符触发的布局变化。
            input.Text = sample[..1];
            input.CaretIndex = 0;
            Settle(window);
            var first = MeasureTextGeometry(input, label, failures);
            if (!input.IsKeyboardFocused || input.Text != sample[..1] || placeholder.IsVisible)
            {
                failures.Add($"{label}：首字符输入后焦点丢失、文本错误或占位未隐藏。");
            }
            var leftEdges = new[] { idleLeft, focusedLeft, focused.Caret.Left, first.Caret.Left };
            if (leftEdges.Max() - leftEdges.Min() > 1)
            {
                failures.Add($"{label}：占位未聚焦/聚焦、光标、首字符左缘不齐：{idleLeft}/{focusedLeft}/{focused.Caret.Left}/{first.Caret.Left} DIP。");
            }
            if (Math.Abs(focused.Caret.Height - first.Caret.Height) > GeometryTolerance ||
                Math.Abs(focused.Caret.Top - first.Caret.Top) > GeometryTolerance)
            {
                failures.Add($"{label}：首字符输入前后光标高度或纵向位置变化：{focused.Caret} -> {first.Caret}。");
            }
        }

        input.Text = sample;
        input.CaretIndex = 0;
        Settle(window);
        var textGeometry = MeasureTextGeometry(input, label, failures);
        var textLeft = textGeometry.Caret.Left;
        if (input.Text.Length == 0) failures.Add($"{label}：样本文字为空，无法验证正文左缘。");
        if (Math.Abs(emptyGeometry.ViewLeft - textGeometry.ViewLeft) > 0.05)
        {
            failures.Add($"{label}：空态到首字符的文本视图原点跳动 {emptyGeometry.ViewLeft:0.###} -> {textGeometry.ViewLeft:0.###} DIP。");
        }
        if (placeholderLeft is { } hint && Math.Abs(hint - textLeft) > 1.0)
        {
            failures.Add($"{label}：正文与占位左起点不重合：placeholder={hint:0.###}，text={textLeft:0.###} DIP。");
        }
        return textLeft;
    }

    private static void VerifyPlainInput(
        Window window,
        TextBox input,
        string sample,
        string? placeholderText,
        ICollection<string> failures)
    {
        var textLeft = VerifyTextTransition(window, input, sample, placeholderText, failures);
        if (textLeft < 10.95 || textLeft > 12.05)
        {
            failures.Add($"{Label(input)}：无图标正文实测左起点 {textLeft:0.###} DIP，不在 11..12 DIP。");
        }
    }

    private static void VerifyIconInput(
        Window window,
        TextBox input,
        string sample,
        string placeholderText,
        ICollection<string> failures,
        double expectedLeft = 36)
    {
        var label = Label(input);
        var textLeft = VerifyTextTransition(window, input, sample, placeholderText, failures, expectedLeft);
        if (Math.Abs(textLeft - expectedLeft) > 1.0)
        {
            failures.Add($"{label}：带图标正文实测左起点 {textLeft:0.###} DIP，预期 {expectedLeft:0.###} DIP。");
        }

        var icon = VisualTreeHelper.GetParent(input) is DependencyObject parent
            ? VisualDescendants<System.Windows.Shapes.Path>(parent).FirstOrDefault(path => path.IsVisible)
            : null;
        if (icon is null)
        {
            failures.Add($"{label}：找不到真实前导图标。");
            return;
        }
        var root = RootVisual(input);
        var iconBounds = Bounds(icon, root);
        var textAbsoluteLeft = input.TransformToAncestor(root).Transform(new Point()).X + textLeft;
        if (iconBounds.Right > textAbsoluteLeft - 3)
        {
            failures.Add($"{label}：首字符遮碰前导图标：icon={iconBounds}，textLeft={textAbsoluteLeft:0.###}。");
        }
    }

    private static TextGeometry MeasureTextGeometry(TextBox input, string label, ICollection<string> failures)
    {
        input.ApplyTemplate();
        input.UpdateLayout();
        if (input.Template?.FindName("PART_ContentHost", input) is not ScrollViewer host)
        {
            throw new InvalidOperationException($"{label}：缺少 ScrollViewer PART_ContentHost。");
        }
        if (host.Padding != default)
        {
            failures.Add($"{label}：PART_ContentHost 自身仍消费 Padding={host.Padding}，与 Margin={host.Margin} 双计。");
        }
        var view = VisualDescendants<FrameworkElement>(input)
            .FirstOrDefault(element => string.Equals(element.GetType().Name, "TextBoxView", StringComparison.Ordinal));
        if (view is null)
        {
            throw new InvalidOperationException($"{label}：真实视觉树没有 TextBoxView。");
        }
        var origin = view.TransformToAncestor(input).Transform(new Point());
        // 位置 0 的插入矩形才是实际左缘；视图原点只用于检查布局稳定性。
        var caret = input.GetRectFromCharacterIndex(0);
        if ((input.Text.Length != 0 || input.IsKeyboardFocused) &&
            (caret.IsEmpty || !double.IsFinite(caret.Left) || !double.IsFinite(caret.Top) ||
             !double.IsFinite(caret.Height) || caret.Height <= 0))
        {
            throw new InvalidOperationException($"{label}：无法测量首字符或光标矩形（长度 {input.Text.Length}，聚焦 {input.IsKeyboardFocused}）。");
        }
        return new TextGeometry(origin.X, caret);
    }

    // #427：验证 TextBoxContentHostPaddingPolicy 在初始折叠再展开场景下仍清除双倍 Padding，
    // 卸载后不再残留全局 LayoutUpdated 回调并可被 GC 回收，重新挂载后再次生效。
    private static void VerifyTextBoxContentHostPaddingLifecycle(
        Window owner,
        ICollection<string> failures)
    {
        var anchor = new Button { Content = "anchor", Width = 60, Height = 32 };
        var panel = new StackPanel();
        panel.Children.Add(anchor);
        var hostWindow = new Window
        {
            Width = 260,
            Height = 160,
            Content = panel,
            Owner = owner
        };

        try
        {
            ShowWindow(hostWindow);

            var collapsedBox = new TextBox
            {
                Width = 180,
                Height = 40,
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(collapsedBox);
            Settle(hostWindow);

            collapsedBox.Visibility = Visibility.Visible;
            Settle(hostWindow);
            VerifyPlainInput(hostWindow, collapsedBox, "展开校验", placeholderText: null, failures);

            if (collapsedBox.Template?.FindName("PART_ContentHost", collapsedBox) is not ScrollViewer host)
            {
                failures.Add("折叠展开 TextBox 缺少 PART_ContentHost。");
                return;
            }

            // 正向对照：仍在视觉树内加载时，写入非零 host.Padding 后触发布局必须被策略清零。
            host.Padding = new Thickness(9, 0, 0, 0);
            panel.Margin = new Thickness(1);
            Settle(hostWindow);
            if (host.Padding != default)
            {
                failures.Add($"加载态 TextBox PART_ContentHost.Padding 未在布局后被策略清零：actual={host.Padding}。");
            }

            // 卸载验证：移出视觉树后，宿主窗口触发布局不得再回调已卸载控件的 LayoutUpdated。
            Keyboard.Focus(anchor);
            Settle(hostWindow);
            panel.Children.Remove(collapsedBox);
            Settle(hostWindow);

            var sentinelPadding = new Thickness(9, 0, 0, 0);
            host.Padding = sentinelPadding;
            panel.Margin = new Thickness(2);
            Settle(hostWindow);
            panel.Margin = new Thickness(0);
            Settle(hostWindow);
            if (host.Padding != sentinelPadding)
            {
                failures.Add(
                    $"卸载后 TextBox PART_ContentHost 仍残留全局 LayoutUpdated 回调并改写了 Padding：expected={sentinelPadding}，actual={host.Padding}。");
            }

            // 复用验证：重新挂回视觉树（模拟弹层关闭后再打开）后策略再次清零。
            panel.Children.Add(collapsedBox);
            Settle(hostWindow);
            if (host.Padding != default)
            {
                failures.Add($"重新挂载 TextBox 后 PART_ContentHost.Padding 未重新清零：actual={host.Padding}。");
            }

            Keyboard.Focus(anchor);
            Settle(hostWindow);
            panel.Children.Remove(collapsedBox);
            Settle(hostWindow);

            // GC 回收验证：独立卸载的 TextBox 与 PART_ContentHost 不再被全局 ContextLayoutManager 强引用钉死。
            var (weakBox, weakHost, loadedPaddingCleared) =
                CreateAndUnloadEphemeralTextBox(hostWindow, panel);
            if (!loadedPaddingCleared)
            {
                failures.Add("临时卸载验证 TextBox 加载后 PART_ContentHost.Padding 未清零。");
            }

            for (var attempt = 0; attempt < 8 && (weakBox.IsAlive || weakHost.IsAlive); attempt++)
            {
                panel.Margin = new Thickness(attempt % 2);
                Settle(hostWindow);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            }

            if (weakHost.IsAlive || weakBox.IsAlive)
            {
                failures.Add(
                    $"卸载后的 TextBox/PART_ContentHost 仍被强引用滞留无法 GC 回收（hostAlive={weakHost.IsAlive}，boxAlive={weakBox.IsAlive}）。");
            }
        }
        finally
        {
            hostWindow.Close();
            WindowValidationInput.Pump(hostWindow.Dispatcher);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Box, WeakReference Host, bool LoadedPaddingCleared)
        CreateAndUnloadEphemeralTextBox(Window hostWindow, StackPanel panel)
    {
        var box = new TextBox
        {
            Width = 180,
            Height = 40,
            Visibility = Visibility.Collapsed
        };
        panel.Children.Add(box);
        Settle(hostWindow);
        box.Visibility = Visibility.Visible;
        Settle(hostWindow);

        var host = box.Template?.FindName("PART_ContentHost", box) as ScrollViewer
            ?? throw new InvalidOperationException("临时卸载验证 TextBox 缺少 PART_ContentHost。");
        var cleared = host.Padding == default;
        var weakBox = new WeakReference(box);
        var weakHost = new WeakReference(host);

        panel.Children.Remove(box);
        Settle(hostWindow);
        return (weakBox, weakHost, cleared);
    }

    private static void RequireAlignedRow(
        string label,
        Visual root,
        double? expectedHeight,
        IReadOnlyList<Control> controls,
        ICollection<string> failures,
        bool alignBottom = true)
    {
        var rects = controls.Select(control => Bounds(RequiredSurface(control), root)).ToArray();
        var topDelta = rects.Max(rect => rect.Top) - rects.Min(rect => rect.Top);
        var bottomDelta = rects.Max(rect => rect.Bottom) - rects.Min(rect => rect.Bottom);
        if (topDelta > GeometryTolerance || alignBottom && bottomDelta > GeometryTolerance)
        {
            failures.Add($"{label} 可见 Surface 上下缘有台阶：topDelta={topDelta:0.###}，bottomDelta={bottomDelta:0.###}，{DescribeRects(controls, rects)}。");
        }
        if (expectedHeight is { } height)
        {
            for (var index = 0; index < rects.Length; index++)
            {
                if (Math.Abs(rects[index].Height - height) > GeometryTolerance)
                {
                    failures.Add($"{label}：{Label(controls[index])} 可见高 {rects[index].Height:0.###} DIP，不是 {height:0.###} DIP。");
                }
            }
        }
        for (var index = 0; index < controls.Count; index++)
        {
            RequireSurfaceFillsControl(controls[index], root, $"{label}/{Label(controls[index])}", failures);
        }
    }

    private static void RequireSurfaceFillsControl(
        Control control,
        Visual root,
        string label,
        ICollection<string> failures)
    {
        control.ApplyTemplate();
        control.UpdateLayout();
        var surface = RequiredSurface(control);
        var surfaceRect = Bounds(surface, root);
        var controlRect = Bounds(control, root);
        if (!RectNear(surfaceRect, controlRect, 0.05))
        {
            failures.Add($"{label}：可见 Surface 未填满控件标称框：control={controlRect}，surface={surfaceRect}，Margin={surface.Margin}。");
        }
    }

    private static Border RequiredSurface(Control control)
    {
        control.ApplyTemplate();
        return control.Template?.FindName("EnamelSupport", control) as Border
            ?? control.Template?.FindName("Surface", control) as Border
            ?? throw new InvalidOperationException($"{Label(control)} 缺少可见 Surface。");
    }

    private static bool ContainsColor(
        RenderTargetBitmap bitmap,
        Rect region,
        DpiScale dpi,
        Color expected)
    {
        const double samplingOutset = 0.75;
        var left = Math.Clamp((int)Math.Floor((region.Left - samplingOutset) * dpi.DpiScaleX), 0, bitmap.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor((region.Top - samplingOutset) * dpi.DpiScaleY), 0, bitmap.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling((region.Right + samplingOutset) * dpi.DpiScaleX), left + 1, bitmap.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling((region.Bottom + samplingOutset) * dpi.DpiScaleY), top + 1, bitmap.PixelHeight);
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                if (ColorNear(ReadPixel(bitmap, x, y), expected)) return true;
            }
        }
        return false;
    }

    private static bool HasFourRenderedSides(BitmapSource bitmap, Color expected)
    {
        var bounds = FindColorBounds(bitmap, expected);
        if (bounds is not { } rect || rect.Width < 4 || rect.Height < 4) return false;
        var left = (int)rect.Left;
        var top = (int)rect.Top;
        var right = (int)rect.Right - 1;
        var bottom = (int)rect.Bottom - 1;
        bool Horizontal(int y) => Enumerable.Range(left, (int)rect.Width)
            .Count(x => ColorNear(ReadPixel(bitmap, x, y), expected)) >= rect.Width * 0.5;
        bool Vertical(int x) => Enumerable.Range(top, (int)rect.Height)
            .Count(y => ColorNear(ReadPixel(bitmap, x, y), expected)) >= rect.Height * 0.5;
        return new[] { top, top + 1 }.Any(Horizontal) &&
               new[] { bottom - 1, bottom }.Any(Horizontal) &&
               new[] { left, left + 1 }.Any(Vertical) &&
               new[] { right - 1, right }.Any(Vertical);
    }

    private static Rect? FindColorBounds(BitmapSource bitmap, Color expected)
    {
        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < bitmap.PixelHeight; y++)
        for (var x = 0; x < bitmap.PixelWidth; x++)
        {
            if (!ColorNear(ReadPixel(bitmap, x, y), expected)) continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }
        return right < 0 ? null : new Rect(left, top, right - left + 1, bottom - top + 1);
    }

    private static Color ReadPixel(BitmapSource bitmap, int x, int y)
    {
        var bytes = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    private static bool ColorNear(Color actual, Color expected) =>
        Math.Abs(actual.A - expected.A) <= 12 &&
        Math.Abs(actual.R - expected.R) <= 12 &&
        Math.Abs(actual.G - expected.G) <= 12 &&
        Math.Abs(actual.B - expected.B) <= 12;

    private static bool RectNear(Rect actual, Rect expected, double tolerance) =>
        Math.Abs(actual.Left - expected.Left) <= tolerance &&
        Math.Abs(actual.Top - expected.Top) <= tolerance &&
        Math.Abs(actual.Width - expected.Width) <= tolerance &&
        Math.Abs(actual.Height - expected.Height) <= tolerance;

    private static string DescribeRects(IReadOnlyList<Control> controls, IReadOnlyList<Rect> rects) =>
        string.Join("; ", controls.Select((control, index) => $"{Label(control)}={rects[index]}"));

    private static TextBlock? FindSiblingText(FrameworkElement input, string text)
    {
        return VisualTreeHelper.GetParent(input) is DependencyObject parent
            ? VisualDescendants<TextBlock>(parent).FirstOrDefault(candidate => candidate.Text == text)
            : null;
    }

    private static double OffsetFromInput(FrameworkElement input, FrameworkElement target)
    {
        var root = RootVisual(input);
        var inputLeft = input.TransformToAncestor(root).Transform(new Point()).X;
        var targetLeft = target.TransformToAncestor(root).Transform(new Point()).X;
        return targetLeft - inputLeft;
    }

    private static Visual RootVisual(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element)?.RootVisual is Visual sourceRoot)
        {
            return sourceRoot;
        }
        DependencyObject current = element;
        while (VisualTreeHelper.GetParent(current) is { } parent)
        {
            current = parent;
        }
        return current as Visual ?? throw new InvalidOperationException($"{Label(element)} 没有视觉根。");
    }

    private static FrameworkElement RequiredPopupRoot(Popup popup) =>
        popup.Child as FrameworkElement ?? throw new InvalidOperationException($"{popup.Name} 没有可见内容根。");

    private static DesktopWorkspace LoadWorkspace(string tempRoot)
    {
        return DesktopWorkspace.Load(
            Path.Combine(tempRoot, "settings.json"),
            new SettingsStore(clock: new FixedClock(FixtureUtc)));
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string tempRoot)
    {
        return new MainWindow(
            workspace,
            calendar,
            new DiagnosticLogger(Path.Combine(tempRoot, "diagnostic.jsonl")),
            AppContext.BaseDirectory);
    }

    private static void ShowWindow(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0.01;
        window.Topmost = false;
        window.Show();
        window.Activate();
        Settle(window);
    }

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static string Label(DependencyObject element) =>
        element is FrameworkElement framework && !string.IsNullOrWhiteSpace(framework.Name)
            ? framework.Name
            : AutomationProperties.GetAutomationId(element) is { Length: > 0 } id
                ? id
                : element.GetType().Name;

    private static string NewTempRoot(string scenario)
    {
        var path = Path.Combine(Path.GetTempPath(), $"MinminCountdown-358-{scenario}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 临时夹具清理失败不改变几何结论。
        }
    }

    private static (bool Passed, string Explanation) Result(string meaning, List<string> failures) =>
        failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败 {failures.Count} 项：{string.Join(" | ", failures)}");

    private sealed record TextGeometry(double ViewLeft, Rect Caret);

    private sealed record ButtonStyleCase(string Name, Style Style, string FocusBrushKey);

    private sealed class StubManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace)
        {
        }

        public void RevealPreferences(WorkspaceKind workspace)
        {
        }
    }
}
