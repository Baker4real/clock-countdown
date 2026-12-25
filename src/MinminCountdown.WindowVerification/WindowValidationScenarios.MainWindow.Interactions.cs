using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal sealed partial class MainWindowValidationScenariosRunner
{
    // #152：主窗可操作性合同探针——常驻焦点环不挤布局、主按钮/置顶唯一焦点描边、
    // 未选中便签页签悬停不复用选中实心底、本地页签/帮助/单选/日期披露按压与禁用、
    // 帮助聚焦显示说明、默认缩放后命中 ≥24、筛选芯片与日历翻月紧凑几何。
    internal MainWindowInteractionStates ProbeMainWindowInteractionStates()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalExpanded = window.MainCountdownTimeTagRow.Visibility == Visibility.Visible;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.SetCountdownEditorExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);

            var focusRingsReserveSpace =
                FocusDoesNotChangeLayout(window.SaveCountdownButton, "FocusRing", "Surface") &&
                FocusDoesNotChangeLayout(window.TopmostCheck, "Box", "Box") &&
                FocusDoesNotChangeLayout(window.CountdownTab, "FocusRing", "Surface");

            // Check the same ownership/adorner contract used by production, then independently check geometry.
            var primaryAndPinSingleFocusStroke =
                WindowScenarioAccess.KeyboardPathControls(window).All(KeyboardFocusPolicy.HasValidAdornment) &&
                new FrameworkElement[] { window.SaveCountdownButton, window.SaveNoteButton, window.TopmostCheck,
                    window.CountdownTab, window.NotesTab, window.FilterButton, window.TagManagerButton, window.PreferencesButton }
                    .All(element => KeyboardFocusPolicy.UsesTemplateOrHostStroke(element) &&
                        KeyboardFocusPolicy.HasValidAdornment(element)) &&
                new DatePicker[] { window.CountdownDate, window.NoteDate }.All(picker =>
                {
                    picker.ApplyTemplate();
                    return picker.Template?.FindName("PART_Button", picker) is Control button &&
                        KeyboardFocusPolicy.HasValidAdornment(button);
                }) &&
                window.CountdownListRegion.FocusVisualStyle is Style regularStroke &&
                RegularFocusVisualThicknessIs(regularStroke, 2);

            var notesTabHoverDiffersFromSelected = NotesTabHoverDoesNotReuseSelectedFill();

            // #191：所有按钮的悬停反馈必须与常态有可感知的色差，并且沿暖粉
            // Card/ActiveHover 角色走统一状态语言；不能只依赖默认 WPF 蓝色。
            var hoverStateContrastIsPerceivable = HoverStateContrastIsPerceivable();

            // #191：按压只改变颜色，不改变边厚或控件外框。全局模板也必须
            // 预留 2px 透明环，避免从静止到按下时挤动同级元素。
            var pressedStateGeometryStable = PressedStateGeometryIsStable();

            // #191：焦点环由键盘焦点视觉样式提供，鼠标点击不应留下环；Tab
            // 路径仍须为可聚焦控件提供独立的键盘焦点样式。
            var mouseClickDoesNotLeaveFocusRing = MouseClickDoesNotLeaveFocusRing();
            var keyboardFocusRingShowsOnTab = KeyboardFocusRingShowsOnTab();

            // 选中页签保留 SemiBold；#337 的 PinkTint 底层胶囊与透明 Surface 由独立窗口事实验收。
            var selectedTabWeightDominates = SelectedTabWeightDominates();

            // 按压视觉无法在无鼠标隔离桌面驱动（ButtonBase 需真实 IsMouseOver 才置 IsPressed），
            // 改按模板触发器合同钉住：IsPressed → 状态环 ActiveBrush（与键盘焦点同语言）；禁用走运行态。
            var localControlsPressAndDisabled =
                TemplateHasPressRingTrigger(window.CountdownTab, "FocusRing") &&
                DisabledUses45Opacity(window.CountdownTab, "InteractionSurface") &&
                TemplateHasPressRingTrigger(window.CountdownReminderHelp, "FocusRing") &&
                DisabledUses45Opacity(window.CountdownReminderHelp, "Surface") &&
                TemplateHasPressRingTrigger(window.CountdownReminderNoRadio, "FocusRing") &&
                DisabledUses45Opacity(window.CountdownReminderNoRadio, "Surface") &&
                DateDisclosureTemplateHasPressAndDisabled();

            var segmentIndicators = ProbeSegmentIndicatorScenarios();

            // 聚焦帮助显示与悬停相同的说明（同一 ToolTip 即时打开），并提供帮助文本。
            window.SetCountdownEditorExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.Activate();
            var helpTooltip = window.CountdownReminderHelp.ToolTip as ToolTip;
            Keyboard.Focus(window.CountdownReminderHelp);
            WindowValidationInput.Pump(window.Dispatcher);
            var helpOpensOnFocus = helpTooltip is not null && helpTooltip.IsOpen;
            var helpTextProvided =
                helpTooltip?.Content is string tooltipText &&
                tooltipText.Length > 0 &&
                string.Equals(
                    AutomationProperties.GetHelpText(window.CountdownReminderHelp),
                    tooltipText,
                    StringComparison.Ordinal);
            Keyboard.Focus(window.CloseButton);
            WindowValidationInput.Pump(window.Dispatcher);
            var helpClosesOnBlur = helpTooltip is not null &&
                WindowValidationInput.WaitUntil(window.Dispatcher, () => !helpTooltip.IsOpen);
            var helpFocusShowsHelpText = helpOpensOnFocus && helpTextProvided && helpClosesOnBlur;
            if (!helpFocusShowsHelpText)
            {
                Console.Error.WriteLine("HELP_FOCUS_DIAGNOSTIC " +
                    System.Text.Json.JsonSerializer.Serialize(new { helpOpensOnFocus, helpTextProvided, helpClosesOnBlur }));
            }

            // #208: the 864 x 1000 canvas is laid out at 1:1 DIP, so the
            // compact controls keep their 28 DIP hit slots without a Viewbox.
            var scale = window.MainScaleViewport.ActualWidth > 0
                ? window.MainScaleViewport.ActualWidth / window.MainLayoutSurface.Width
                : 0;
            var compactHitTargetsMeetScaledFloor =
                Math.Abs(window.CountdownReminderHelp.ActualWidth - 28) <= 1 &&
                Math.Abs(window.CountdownReminderHelp.ActualHeight - 28) <= 1 &&
                Math.Abs(scale - 1) <= 0.02 &&
                28 * scale >= 24;

            // 筛选芯片与日历翻月按钮向同一紧凑下限靠拢（高度 36、相邻间距 8）。
            var chipsAndCalendarNavCompact =
                StyleHeightSetterIs("FilterOptionButton", 36) &&
                StyleSetterIs("CalendarNavigationButton", FrameworkElement.MinHeightProperty, 36) &&
                StyleSetterIs("CalendarNavigationButton", FrameworkElement.WidthProperty, 36) &&
                RequiredToggleButtonMargin("AllTagMode") &&
                RequiredToggleButtonMargin("NoteActiveFilter") &&
                FilterTagChipGapsMeetCompactSpacing();

            return new MainWindowInteractionStates(
                focusRingsReserveSpace,
                primaryAndPinSingleFocusStroke,
                notesTabHoverDiffersFromSelected,
                localControlsPressAndDisabled,
                helpFocusShowsHelpText,
                compactHitTargetsMeetScaledFloor,
                chipsAndCalendarNavCompact,
                hoverStateContrastIsPerceivable,
                pressedStateGeometryStable,
                mouseClickDoesNotLeaveFocusRing,
                keyboardFocusRingShowsOnTab,
                selectedTabWeightDominates,
                segmentIndicators.GeometryMatches,
                segmentIndicators.ReducedMotionIsImmediate,
                segmentIndicators.RapidSwitchStaysAligned);
        }
        finally
        {
            window.SetCountdownEditorExpanded(originalExpanded);
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    // 快速往返与关闭动画继续覆盖两个统一滑动胶囊实例的终态；几何、边框、
    // 动态计数和对比度由独立 WindowVerification 验收。
    private SegmentIndicatorScenarios ProbeSegmentIndicatorScenarios()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalCompleted = window.CompletedNotesSegment.IsChecked == true;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownTab = ObserveIndicator(
                window.CountdownTab, window.MainWorkspaceTabHost, window.MainWorkspaceTabIndicator);

            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var notesTab = ObserveIndicator(
                window.NotesTab, window.MainWorkspaceTabHost, window.MainWorkspaceTabIndicator);
            var activeSegment = ObserveIndicator(
                window.ActiveNotesSegment, window.NotesSegmentHost, window.NotesSegmentIndicator);

            window.SelectNotesSegment(showCompleted: true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var completedSegment = ObserveIndicator(
                window.CompletedNotesSegment, window.NotesSegmentHost, window.NotesSegmentIndicator);

            var rapidSwitchStaysAligned =
                window.SegmentIndicatorRapidSwitchIsStableForValidation;
            var reducedMotionIsImmediate =
                window.SegmentIndicatorReducedMotionIsImmediateForValidation;
            var observations = new[] { countdownTab, notesTab, activeSegment, completedSegment };

            return new SegmentIndicatorScenarios(
                observations.All(observation => observation),
                reducedMotionIsImmediate,
                rapidSwitchStaysAligned);
        }
        finally
        {
            window.SelectNotesSegment(originalCompleted);
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }

        bool ObserveIndicator(
            Control target,
            FrameworkElement root,
            Border border)
        {
            var aligned = WindowValidationInput.WaitUntil(
                window.Dispatcher,
                () => WindowScenarioAccess.SegmentIndicatorAligned(root, target, border));
            if (!aligned)
            {
                var targetBounds = target.TransformToAncestor(root).TransformBounds(new Rect(target.RenderSize));
                Console.Error.WriteLine("SEGMENT_GEOMETRY_DIAGNOSTIC " +
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        target.Name,
                        target.IsVisible,
                        Actual = border.TransformToAncestor(root)
                            .TransformBounds(new Rect(border.RenderSize))
                            .ToString(CultureInfo.InvariantCulture),
                        Target = targetBounds.ToString(CultureInfo.InvariantCulture)
                    }));
            }

            return aligned;
        }
    }

    // #242：应用自己处理的键盘路径（Ctrl+1/2、倒计时页 Ctrl+F、Ctrl+T、弹层焦点生命周期 Esc）
    // 显式要求即时：按键后的首个真实 Rendering 帧已是终态且没有动画时钟。鼠标点击页签与
    // 弹层仍以动画提交。两种客户区动画偏好各跑一遍；关闭动画时两条路径都直达终态。
    private MainKeyboardImmediateMotionScenarios ProbeKeyboardImmediateMotionScenarios(ApplicationTheme theme)
    {
        var originalWorkspace = window.CurrentWorkspace;
        var checks = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        try
        {
            window.Activate();
            foreach (var animationsEnabled in new[] { true, false })
            {
                var mode = animationsEnabled ? "Animated" : "Reduced";
                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(animationsEnabled))
                {
                    // 动效 token 只在 Apply 时按当前偏好写入资源。
                    theme.Apply();
                    checks[mode + "WorkspaceShortcutFirstFrame"] =
                        ProbeWorkspaceShortcutFirstFrame(WorkspaceKind.Countdowns, Key.D2) &&
                        ProbeWorkspaceShortcutFirstFrame(WorkspaceKind.Notes, Key.D1);
                    checks[mode + "WorkspaceClick"] = ProbeWorkspaceTabClick(animationsEnabled);
                    checks[mode + "FilterShortcutFirstFrame"] = ProbePopupShortcutFirstFrame(Key.F, window.FilterPopup);
                    checks[mode + "TagManagerShortcutFirstFrame"] =
                        ProbePopupShortcutFirstFrame(Key.T, window.TagManagerPopup);
                    checks[mode + "EscapeFromPopupFirstFrame"] = ProbeFilterEscapeFirstFrame(escapeFromTrigger: false);
                    checks[mode + "EscapeFromTriggerFirstFrame"] = ProbeFilterEscapeFirstFrame(escapeFromTrigger: true);
                    checks[mode + "FilterClick"] = ProbeFilterButtonClick(animationsEnabled);
                }
            }
        }
        finally
        {
            theme.Apply();
            WindowValidationInput.ClosePopupForCleanup(window.FilterPopup);
            WindowValidationInput.ClosePopupForCleanup(window.TagManagerPopup);
            ShowWorkspace(originalWorkspace);
            window.CountdownTab.Focus();
            WindowValidationInput.Pump(window.Dispatcher);
        }

        return new MainKeyboardImmediateMotionScenarios(checks);
    }

    private bool ProbeWorkspaceShortcutFirstFrame(WorkspaceKind startingWorkspace, Key key)
    {
        var expectedWorkspace = startingWorkspace == WorkspaceKind.Countdowns
            ? WorkspaceKind.Notes
            : WorkspaceKind.Countdowns;
        ShowWorkspace(startingWorkspace);
        if (!WaitForWorkspaceIndicatorAligned(WorkspaceTab(startingWorkspace)))
        {
            return false;
        }

        window.CountdownTab.Focus();
        WindowValidationInput.Pump(window.Dispatcher);
        var handled = WindowValidationInput.RaisePreviewKey(window.CountdownTab, key, ModifierKeys.Control);
        return handled && ObserveFirstRenderedFrame(() =>
            window.CurrentWorkspace == expectedWorkspace &&
            WorkspaceIndicatorImmediatelyAt(WorkspaceTab(expectedWorkspace)));
    }

    private bool ProbeWorkspaceTabClick(bool animationsEnabled)
    {
        ShowWorkspace(WorkspaceKind.Countdowns);
        if (!WaitForWorkspaceIndicatorAligned(window.CountdownTab))
        {
            return false;
        }

        window.NotesTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        // 鼠标路径保持既有提交时机：选中项完成排版后，在 Loaded 回调里开始移动。
        window.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
        var committedWithAnimation = WorkspaceIndicatorAnimating();
        var committedAtRest = WorkspaceIndicatorImmediatelyAt(window.NotesTab);
        var settled = window.CurrentWorkspace == WorkspaceKind.Notes && WaitForWorkspaceIndicatorAligned(window.NotesTab);
        return settled && (animationsEnabled ? committedWithAnimation : committedAtRest);
    }

    private bool ProbePopupShortcutFirstFrame(Key key, Popup popup)
    {
        ShowWorkspace(WorkspaceKind.Countdowns);
        WindowValidationInput.ClosePopupForCleanup(popup);
        window.CountdownTab.Focus();
        WindowValidationInput.Pump(window.Dispatcher);
        try
        {
            var handled = WindowValidationInput.RaisePreviewKey(window.CountdownTab, key, ModifierKeys.Control);
            return handled && ObserveFirstRenderedFrame(() =>
                popup.IsOpen &&
                !PopupMotionBehavior.IsClosing(popup) &&
                PopupSurfaceAtRest(popup, opacity: 1, offsetY: 0));
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(popup);
        }
    }

    private bool ProbeFilterEscapeFirstFrame(bool escapeFromTrigger)
    {
        ShowWorkspace(WorkspaceKind.Countdowns);
        WindowValidationInput.ClosePopupForCleanup(window.FilterPopup);
        window.CountdownTab.Focus();
        WindowValidationInput.Pump(window.Dispatcher);
        try
        {
            var filterInitialFocus = WindowScenarioAccess.FilterInitialFocusTarget(window);
            // 弹层打开后在 Input 优先级把焦点交给首项；等焦点进层再按 Esc。
            if (!WindowValidationInput.RaisePreviewKey(window.CountdownTab, Key.F, ModifierKeys.Control) ||
                !window.FilterPopup.IsOpen ||
                !WindowValidationInput.WaitUntil(window.Dispatcher, () => filterInitialFocus.IsKeyboardFocusWithin, 1000))
            {
                return false;
            }

            UIElement escapeSource = filterInitialFocus;
            if (escapeFromTrigger)
            {
                Keyboard.Focus(window.FilterButton);
                WindowValidationInput.Pump(window.Dispatcher);
                if (!window.FilterButton.IsKeyboardFocused || !window.FilterPopup.IsOpen)
                {
                    return false;
                }

                escapeSource = window.FilterButton;
            }

            // #244：关闭后的静止位在触发点一侧，按关闭前弹层与触发点的屏幕位置判定。
            var restOffsetY = PopupRestOffsetY(window.FilterPopup, window.FilterButton);
            var handled = WindowValidationInput.RaisePreviewKey(escapeSource, Key.Escape);
            var closedOnFirstFrame = restOffsetY is { } offsetY && ObserveFirstRenderedFrame(() =>
                !window.FilterPopup.IsOpen &&
                !PopupMotionBehavior.IsClosing(window.FilterPopup) &&
                PopupSurfaceAtRest(window.FilterPopup, opacity: 0, offsetY: offsetY));
            var focusReturned = WindowValidationInput.WaitUntil(window.Dispatcher, () =>
                window.FilterButton.IsKeyboardFocusWithin ||
                ReferenceEquals(FocusManager.GetFocusedElement(window), window.FilterButton), 1000);
            return handled && closedOnFirstFrame && focusReturned && !window.FilterPopup.IsOpen;
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(window.FilterPopup);
        }
    }

    private bool ProbeFilterButtonClick(bool animationsEnabled)
    {
        ShowWorkspace(WorkspaceKind.Countdowns);
        WindowValidationInput.ClosePopupForCleanup(window.FilterPopup);
        Keyboard.Focus(window.FilterButton);
        WindowValidationInput.Pump(window.Dispatcher);
        try
        {
            window.FilterButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var committedWithAnimation = window.FilterPopup.IsOpen && PopupSurfaceAnimating(window.FilterPopup);
            var committedAtRest = window.FilterPopup.IsOpen && PopupSurfaceAtRest(window.FilterPopup, opacity: 1, offsetY: 0);
            var settled = WindowValidationInput.WaitUntil(window.Dispatcher, () =>
                window.FilterPopup.IsOpen && PopupSurfaceAtRest(window.FilterPopup, opacity: 1, offsetY: 0), 1000);
            return settled && (animationsEnabled ? committedWithAnimation : committedAtRest);
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(window.FilterPopup);
        }
    }

    // 只在请求后的第一次 CompositionTarget.Rendering 回调里观察一次：之前的同步状态与之后
    // 稳定下来的状态都不算，用来判定“按键后的首帧”。
    private bool ObserveFirstRenderedFrame(Func<bool> observation)
    {
        var observed = false;
        var firstFrame = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 1000, () =>
        {
            observed = observation();
            return true;
        });
        return firstFrame.Completed && observed;
    }

    private ToggleButton WorkspaceTab(WorkspaceKind workspace) =>
        workspace == WorkspaceKind.Countdowns ? window.CountdownTab : window.NotesTab;

    private bool WorkspaceIndicatorAnimating() =>
        DependencyPropertyHelper.GetValueSource(
            window.MainWorkspaceTabIndicator,
            FrameworkElement.WidthProperty).IsAnimated ||
        window.MainWorkspaceTabIndicator.RenderTransform is Transform { HasAnimatedProperties: true };

    // 动画结束后 HoldEnd 时钟仍可能挂在 Width/RenderTransform 上，等待就位只看几何；
    // “没有动画时钟”只用来判定即时路径（即时提交会清掉两类旧时钟）。
    private bool WaitForWorkspaceIndicatorAligned(FrameworkElement tab) =>
        WindowValidationInput.WaitUntil(
            window.Dispatcher,
            () => WindowScenarioAccess.SegmentIndicatorAligned(
                window.MainWorkspaceTabHost,
                (Control)tab,
                window.MainWorkspaceTabIndicator),
            1000);

    private bool WorkspaceIndicatorImmediatelyAt(FrameworkElement tab) =>
        WindowScenarioAccess.SegmentIndicatorAligned(
            window.MainWorkspaceTabHost,
            (Control)tab,
            window.MainWorkspaceTabIndicator) && !WorkspaceIndicatorAnimating();

    private static bool PopupSurfaceAnimating(Popup popup) =>
        popup.Child is FrameworkElement visual &&
        (DependencyPropertyHelper.GetValueSource(visual, UIElement.OpacityProperty).IsAnimated ||
         PopupSurfaceTranslation(visual)?.HasAnimatedProperties == true);

    private static bool PopupSurfaceAtRest(Popup popup, double opacity, double offsetY) =>
        popup.Child is FrameworkElement visual &&
        PopupSurfaceTranslation(visual) is { } translation &&
        Math.Abs(visual.Opacity - opacity) <= 0.000001 &&
        Math.Abs(translation.Y - offsetY) <= 0.000001 &&
        !PopupSurfaceAnimating(popup);

    private static TranslateTransform? PopupSurfaceTranslation(FrameworkElement visual) =>
        visual.RenderTransform switch
        {
            TranslateTransform direct => direct,
            TransformGroup group => group.Children.OfType<TranslateTransform>().LastOrDefault(),
            _ => null
        };

    // #244：弹层在触发点下方时静止位是 -4，在上方时是 +4。弹层与触发点分属不同 HWND，
    // 只比较屏幕坐标的纵向中心；任一方没有连上窗口时取不到。
    private static double? PopupRestOffsetY(Popup popup, FrameworkElement trigger)
    {
        if (popup.Child is not FrameworkElement visual ||
            PresentationSource.FromVisual(visual) is null ||
            PresentationSource.FromVisual(trigger) is null)
        {
            return null;
        }

        static double CenterY(FrameworkElement element) =>
            (element.PointToScreen(new Point(0, 0)).Y +
             element.PointToScreen(new Point(0, element.ActualHeight)).Y) / 2;

        return CenterY(visual) < CenterY(trigger) ? 4 : -4;
    }

    // 聚焦前后控件外尺寸与状态部件边厚都不变——焦点环是常驻透明环，只换色不加厚。
    private bool FocusDoesNotChangeLayout(Control control, string ringName, string surfaceName)
    {
        control.ApplyTemplate();
        var ring = control.Template?.FindName(ringName, control) as Border;
        var surface = control.Template?.FindName(surfaceName, control) as FrameworkElement;
        if (ring is null || surface is null)
        {
            return false;
        }

        window.Activate();
        var widthBefore = control.ActualWidth;
        var heightBefore = control.ActualHeight;
        var ringThicknessBefore = ring.BorderThickness;
        var focusVisualBefore = control.FocusVisualStyle;
        Keyboard.Focus(control);
        WindowValidationInput.Pump(window.Dispatcher);
        var layoutStable =
            Math.Abs(control.ActualWidth - widthBefore) <= 0.01 &&
            Math.Abs(control.ActualHeight - heightBefore) <= 0.01 &&
            ring.BorderThickness == ringThicknessBefore &&
            ReferenceEquals(control.FocusVisualStyle, focusVisualBefore);
        Keyboard.Focus(window.CloseButton);
        WindowValidationInput.Pump(window.Dispatcher);
        return layoutStable;
    }

    // XAML 模板没有 FrameworkElementFactory（VisualTree 为 null），把模板临时挂到窗口内
    // 实例化后读取可视子 Border 的边厚，验证常规 FocusVisualStyle 是 2px 暖边。
    private bool RegularFocusVisualThicknessIs(Style focusVisual, double expected)
    {
        var template = focusVisual.Setters
            .OfType<Setter>()
            .Where(setter => setter.Property == Control.TemplateProperty)
            .Select(setter => setter.Value)
            .OfType<ControlTemplate>()
            .FirstOrDefault();
        if (template is null)
        {
            return false;
        }

        var host = new Control
        {
            Template = template,
            Width = 10,
            Height = 10,
            Opacity = 0,
            IsHitTestVisible = false,
            Focusable = false
        };
        window.MainContentProjection.Children.Add(host);
        try
        {
            host.ApplyTemplate();
            WindowValidationInput.Pump(window.Dispatcher);
            if (System.Windows.Media.VisualTreeHelper.GetChild(host, 0) is not Border border)
            {
                return false;
            }

            return Math.Max(
                Math.Max(border.BorderThickness.Left, border.BorderThickness.Right),
                Math.Max(border.BorderThickness.Top, border.BorderThickness.Bottom)) == expected;
        }
        finally
        {
            window.MainContentProjection.Children.Remove(host);
        }
    }

    // 未选中「便签」页签 hover 使用独立暖底/暖边；选中态显式解析透明资源，
    // 避免 checked+hover 回落到 hover，PinkTint 只由底层滑动胶囊绘制。
    private bool NotesTabHoverDoesNotReuseSelectedFill()
    {
        if (window.NotesTab.Template is not { } template)
        {
            return false;
        }

        Trigger? hoverTrigger = null;
        Trigger? checkedTrigger = null;
        foreach (var trigger in template.Triggers.OfType<Trigger>())
        {
            if (trigger.Property == UIElement.IsMouseOverProperty)
            {
                hoverTrigger = trigger;
            }

            if (trigger.Property == ToggleButton.IsCheckedProperty)
            {
                checkedTrigger = trigger;
            }
        }

        var motionSurface = template.FindName("InteractionSurface", window.NotesTab) as FrameworkElement;
        var motionUsesDistinctTokens = motionSurface is not null &&
            MotionBehavior.GetIsEnabled(motionSurface) &&
            string.Equals(
                MotionBehavior.GetHoverBackgroundResourceKey(motionSurface),
                "CardAltBrush",
                StringComparison.Ordinal) &&
            string.Equals(
                MotionBehavior.GetHoverBorderBrushResourceKey(motionSurface),
                "ActiveHoverBrush",
                StringComparison.Ordinal) &&
            string.Equals(
                MotionBehavior.GetCheckedBackgroundResourceKey(motionSurface),
                "MainWorkspaceTabTransparentBrush",
                StringComparison.Ordinal);

        return motionUsesDistinctTokens ||
            (hoverTrigger is not null &&
             checkedTrigger is not null &&
             !SetsBackgroundTo(hoverTrigger, "Surface", "PeachTintBrush") &&
             SetsBackgroundTo(checkedTrigger, "Surface", "PeachTintBrush") &&
             SetsBorderBrushTo(hoverTrigger, "Surface", "ActiveBrush"));
    }

    // #191：悬停必须有可感知的暖色反馈。画布上的按钮使用 CardAltBrush（比常态
    // CanvasBrush 深一档），同时把桃色结构线换成更深的 ActiveHoverBrush；主按钮
    // 和页签可使用各自的同族语义色，但不得继续依赖系统默认蓝色。
    private bool HoverStateContrastIsPerceivable()
    {
        if (Application.Current.FindResource("CanvasBrush") is not Brush normal ||
            Application.Current.FindResource("CardAltBrush") is not Brush cardHover ||
            Application.Current.FindResource("PeachLineBrush") is not Brush peachLine ||
            Application.Current.FindResource("ActiveHoverBrush") is not Brush activeHover ||
            !ApplicationTheme.MeetsContrast(normal, cardHover, 1.04) ||
            !ApplicationTheme.MeetsContrast(peachLine, activeHover, 2.0))
        {
            return false;
        }

        var controls = new Control[]
        {
            window.SaveCountdownButton,
            window.SavePreferencesButton,
            window.SaveNoteButton,
            window.CloseButton,
            window.FilterButton,
            window.CountdownTab,
            window.NotesTab,
            window.CountdownReminderHelp,
            window.CountdownReminderNoRadio
        };

        var failures = controls.Where(control => !TemplateHasHoverFeedback(control))
            .Select(control => control.Name).ToArray();
        if (failures.Length > 0)
        {
            Console.Error.WriteLine("HOVER_FEEDBACK_DIAGNOSTIC " +
                System.Text.Json.JsonSerializer.Serialize(failures));
        }

        return failures.Length == 0;
    }

    private static bool TemplateHasHoverFeedback(Control control)
    {
        control.ApplyTemplate();
        if (control.Template is not { } template)
        {
            return false;
        }

        if (template.FindName("InteractionSurface", control) is FrameworkElement motionSurface &&
            MotionBehavior.GetIsEnabled(motionSurface))
        {
            return true;
        }

        if (template.Triggers is not { } triggers)
        {
            return false;
        }

        return triggers
            .OfType<Trigger>()
            .Where(trigger => trigger.Property == UIElement.IsMouseOverProperty)
            .SelectMany(trigger => trigger.Setters.OfType<Setter>())
            .Any(setter =>
                setter.TargetName is "Surface" or "FocusRing" or "Circle" or "Ring" or "Box" &&
                (setter.Property == Border.BackgroundProperty ||
                    setter.Property == Border.BorderBrushProperty ||
                    (setter.Property == Shape.StrokeProperty &&
                     template.FindName(setter.TargetName, control) is Shape &&
                     MarkupResourceKeyIs(setter.Value, "ActiveHoverBrush")) ||
                    setter.Property == UIElement.OpacityProperty));
    }

    // #191：模板的 IsPressed 触发器只能改变颜色、透明度或 RenderTransform；边厚
    // 与常驻状态环必须固定为 2px。检查真实主窗控件，覆盖全局隐式模板与窗口内模板。
    private bool PressedStateGeometryIsStable()
    {
        var controls = new Control[]
        {
            window.SaveCountdownButton,
            window.SavePreferencesButton,
            window.SaveNoteButton,
            window.CloseButton,
            window.FilterButton,
            window.CountdownTab,
            window.NotesTab,
            window.CountdownReminderHelp,
            window.CountdownReminderNoRadio,
            window.CountdownReminderTimeRadio,
            window.CountdownReminderCustomRadio,
            window.TopmostCheck
        };

        return controls.All(TemplateReservesPressRing);
    }

    private static bool TemplateReservesPressRing(Control control)
    {
        control.ApplyTemplate();
        if (control.Template is not { } template)
        {
            return false;
        }

        var ring = template.FindName("FocusRing", control) as Border ??
            template.FindName("Box", control) as Border;
        if (ring is null)
        {
            return false;
        }

        var constantRing = Application.Current.FindResource("FocusBorderThickness") is Thickness expectedThickness &&
            ring.BorderThickness == expectedThickness;
        var pressedDoesNotResize = template.Triggers
            .OfType<Trigger>()
            .Where(trigger => trigger.Property == ButtonBase.IsPressedProperty)
            .SelectMany(trigger => trigger.Setters.OfType<Setter>())
            .All(setter => setter.Property != Border.BorderThicknessProperty);
        return constantRing && pressedDoesNotResize;
    }

    // Start from a keyboard focus ring, then use the same native pointer seam
    // as the date/combobox probes. Only product input handlers change modality.
    private bool MouseClickDoesNotLeaveFocusRing()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalCompleted = window.CompletedNotesSegment.IsChecked == true;
        var originalName = window.CountdownName.Text;
        var originalMessage = window.CountdownMessage.Text;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            // A required empty name keeps the real save click inside the
            // validation fixture, without creating a countdown as a side effect.
            window.CountdownName.Text = string.Empty;
            var saveWorks = PointerRemovesKeyboardRing(window.SaveCountdownButton);
            var countdownTabWorks = PointerRemovesKeyboardRing(window.CountdownTab);
            var notesTabWorks = PointerRemovesKeyboardRing(window.NotesTab);
            var activeWorks = PointerRemovesKeyboardRing(window.ActiveNotesSegment);
            var completedWorks = PointerRemovesKeyboardRing(window.CompletedNotesSegment);
            if (!(saveWorks && countdownTabWorks && notesTabWorks && activeWorks && completedWorks))
            {
                Console.Error.WriteLine("POINTER_FOCUS_DIAGNOSTIC " +
                    System.Text.Json.JsonSerializer.Serialize(new { saveWorks, countdownTabWorks, notesTabWorks, activeWorks, completedWorks }));
            }

            return saveWorks && countdownTabWorks && notesTabWorks && activeWorks && completedWorks;
        }
        finally
        {
            window.ResetCountdownEditor();
            if (!string.IsNullOrEmpty(originalName))
            {
                window.CountdownName.Text = originalName;
            }
            UiAccessibility.Announce(window.CountdownMessage, originalMessage);
            window.SelectNotesSegment(originalCompleted);
            ShowWorkspace(originalWorkspace);
            Keyboard.Focus(window.CloseButton);
            WindowValidationInput.Pump(window.Dispatcher);
        }

        bool PointerRemovesKeyboardRing(Control control)
        {
            control.BringIntoView();
            Keyboard.Focus(window.CloseButton);
            Keyboard.Focus(control);
            WindowValidationInput.Pump(window.Dispatcher);
            control.ApplyTemplate();
            var ring = control.Template?.FindName("FocusRing", control) as Border;
            var keyboardRingWasVisible = control.IsKeyboardFocused &&
                FocusVisualState.GetIsKeyboardFocusVisible(control) &&
                ring is not null && !IsTransparent(ring.BorderBrush);
            Keyboard.Focus(window.CloseButton);
            WindowValidationInput.Pump(window.Dispatcher);
            var pointerFocused = WindowValidationInput.ClickForFocusValidation(control);
            return keyboardRingWasVisible && pointerFocused &&
                !FocusVisualState.GetIsKeyboardFocusVisible(control) &&
                ring is not null && IsTransparent(ring.BorderBrush);
        }
    }

    private bool KeyboardFocusRingShowsOnTab()
    {
        var originalWorkspace = window.CurrentWorkspace;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            var saveButtonWorks = TabReachesVisibleRing(
                window.CountdownEditorExpandButton, window.SaveCountdownButton, FocusNavigationDirection.Previous, "MainActionFocusBrush");

            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            var completedWorks = TabReachesVisibleRing(
                window.ActiveNotesSegment, window.CompletedNotesSegment, FocusNavigationDirection.Next, "ActiveBrush");
            var activeWorks = TabReachesVisibleRing(
                window.CompletedNotesSegment, window.ActiveNotesSegment, FocusNavigationDirection.Previous, "ActiveBrush");
            return saveButtonWorks && completedWorks && activeWorks;
        }
        finally
        {
            ShowWorkspace(originalWorkspace);
            Keyboard.Focus(window.CloseButton);
            WindowValidationInput.Pump(window.Dispatcher);
        }

        bool TabReachesVisibleRing(UIElement from, Control target, FocusNavigationDirection direction, string resourceKey)
        {
            Keyboard.Focus(from);
            WindowValidationInput.Pump(window.Dispatcher);
            var moved = from.MoveFocus(new TraversalRequest(direction));
            WindowValidationInput.Pump(window.Dispatcher);
            target.ApplyTemplate();
            return moved && target.IsKeyboardFocused &&
                target.Template?.FindName("FocusRing", target) is Border ring &&
                ring.BorderThickness == new Thickness(2) &&
                UsesResourceBrush(target, ring.BorderBrush, resourceKey);
        }
    }

    // #337 后 PinkTint 由独立验证的底层滑动胶囊承载；这里仅保留既有 SemiBold 权重回归。
    private bool SelectedTabWeightDominates()
    {
        var originalWorkspace = window.CurrentWorkspace;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            var countdownDominates = SelectedTabHasWeight(window.CountdownTab, window.NotesTab);
            ShowWorkspace(WorkspaceKind.Notes);
            return countdownDominates && SelectedTabHasWeight(window.NotesTab, window.CountdownTab);
        }
        finally
        {
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private bool SelectedTabHasWeight(ToggleButton selected, ToggleButton unselected)
    {
        return WindowValidationInput.WaitUntil(window.Dispatcher, () =>
            selected.IsChecked == true &&
            unselected.IsChecked == false &&
            selected.FontWeight == FontWeights.SemiBold &&
            unselected.FontWeight == FontWeights.Normal);
    }

    private static bool IsTransparent(Brush? brush) =>
        brush is SolidColorBrush solid && solid.Color.A == 0;

    private static bool UsesResourceBrush(FrameworkElement scope, Brush? brush, string resourceKey) =>
        brush is SolidColorBrush actual &&
        scope.FindResource(resourceKey) is SolidColorBrush expected &&
        actual.Color == expected.Color;

    private static bool SetsBackgroundTo(Trigger trigger, string targetName, string resourceKey) =>
        trigger.Setters.OfType<Setter>().Any(setter =>
            setter.TargetName == targetName &&
            setter.Property == Border.BackgroundProperty &&
            MarkupResourceKeyIs(setter.Value, resourceKey));

    private static bool SetsBorderBrushTo(Trigger trigger, string targetName, string resourceKey) =>
        trigger.Setters.OfType<Setter>().Any(setter =>
            setter.TargetName == targetName &&
            setter.Property == Border.BorderBrushProperty &&
            MarkupResourceKeyIs(setter.Value, resourceKey));

    private static bool MarkupResourceKeyIs(object? value, string resourceKey) =>
        value is System.Windows.DynamicResourceExtension dynamic &&
        dynamic.ResourceKey as string == resourceKey;

    // 按压与键盘焦点同语言：模板存在 IsPressed → 状态环 ActiveBrush 的触发器。
    private static bool TemplateHasPressRingTrigger(Control control, string ringName)
    {
        control.ApplyTemplate();
        if (control.Template?.Triggers is not { } triggers)
        {
            return false;
        }

        return triggers
            .OfType<Trigger>()
            .Where(trigger => trigger.Property == ButtonBase.IsPressedProperty)
            .SelectMany(trigger => trigger.Setters.OfType<Setter>())
            .Any(setter =>
                setter.TargetName == ringName &&
                setter.Property == Border.BorderBrushProperty &&
                MarkupResourceKeyIs(setter.Value, "ActiveBrush"));
    }

    private bool DisabledUses45Opacity(Control control, string partName)
    {
        control.ApplyTemplate();
        if (control.Template?.FindName(partName, control) is not FrameworkElement part)
        {
            return false;
        }

        var original = control.IsEnabled;
        control.IsEnabled = false;
        WindowValidationInput.Pump(window.Dispatcher);
        var disabledOpacity = part.Opacity;
        control.IsEnabled = original;
        WindowValidationInput.Pump(window.Dispatcher);
        return Math.Abs(disabledOpacity - 0.45) <= 0.001;
    }

    // 日期披露按钮由代码构建，模板触发器检查通过窗口内样式资源进行（按压=环 Active、禁用=0.45）。
    private bool DateDisclosureTemplateHasPressAndDisabled()
    {
        if ((Style)window.MainContentProjection.FindResource("MainNoteDateDisclosureButton") is not { } style)
        {
            return false;
        }

        var template = style.Setters
            .OfType<Setter>()
            .Where(setter => setter.Property == Control.TemplateProperty)
            .Select(setter => setter.Value)
            .OfType<ControlTemplate>()
            .FirstOrDefault();
        if (template?.Triggers is not { } triggers)
        {
            return false;
        }

        var hasPressRing = triggers
            .OfType<Trigger>()
            .Where(trigger => trigger.Property == ButtonBase.IsPressedProperty)
            .SelectMany(trigger => trigger.Setters.OfType<Setter>())
            .Any(setter =>
                setter.TargetName == "FocusRing" &&
                setter.Property == Border.BorderBrushProperty &&
                MarkupResourceKeyIs(setter.Value, "ActiveBrush"));
        var probe = new Button { Style = style };
        var hasDisabledOpacity = DisabledUses45Opacity(probe, "InteractionSurface");
        return hasPressRing && hasDisabledOpacity;
    }

    private static bool StyleHeightSetterIs(string styleKey, double expected) =>
        StyleSetterIs(styleKey, FrameworkElement.HeightProperty, expected);

    private static bool StyleSetterIs(string styleKey, DependencyProperty property, double expected) =>
        Application.Current.TryFindResource(styleKey) is Style style &&
        style.Setters.OfType<Setter>()
            .FirstOrDefault(setter => setter.Property == property)?.Value is double value &&
            Math.Abs(value - expected) <= 0.5;

    private bool FilterTagChipGapsMeetCompactSpacing()
    {
        var options = (Panel)window.FindName("FilterTagOptions")!;
        return options.Children
            .OfType<FrameworkElement>()
            .All(child => child.Margin.Right >= 8 && child.Margin.Bottom >= 8);
    }

    private bool RequiredToggleButtonMargin(string name) =>
        window.FindName(name) is FrameworkElement element && element.Margin.Left >= 8;

}
