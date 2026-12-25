using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using MinminCountdown.WindowVerification;
using WpfPath = System.Windows.Shapes.Path;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown;

// #362：真实管理窗口验收可视 Surface 右轴、筛选状态、显示设置取消、页头几何与接线动效。
// 弹层分别测量 Surface 与透明外槽；动效只观察真实 Rendering 帧，不用源码形状代替行为。
internal static class MainWindowIssue362PolishScenario
{
    internal const string FactName = "MainWindowPopupAxesFilterPreferencesHeaderAndMotion";
    internal const string FactMeaning =
        "管理窗口筛选和标签弹层在两工作区分别测量可视面与 10 DIP 透明外槽，两页右轴均距窗边 30 DIP。" +
        "筛选激活画刷/半粗体往返、日期清除 40 DIP 齐平与重置前 1 DIP 分隔线齐全；显式取消恢复持久化值、清错、关闭并返焦齿轮，" +
        "Esc/窗外轻触保留草稿。便签小屋 16x16、描边 1.5 DIP、标题 x=30、页签 14x14 图标、216 槽、工具区高 44。" +
        "指针切页 110ms、Ctrl+1/2 即时，更多选项两行可中断高度揭示且键盘即时（#362）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            theme => Run(theme, FactMeaning),
            weightMs: 11900,
            profile: FactCostProfile.TimingSensitive)
    ];

    private const double Tolerance = 0.5;
    private static readonly Thickness ExpectedSafetySlot = new(10, 6, 10, 14);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        try
        {
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            DualWindowValidationFixture.Run<bool>("issue-362-main-polish", fixture =>
            {
                fixture.ShowWindows();
                var main = fixture.Main;
                main.Activate();
                Settle(main);

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    theme.Apply();
                    Probe("弹层可视右轴", () => VerifyPopupRightAxes(main, failures), failures);
                    Probe("最小窗口弹层可视右轴", () => VerifyMinimumPopupRightAxes(main, fixture.Workspace, failures), failures);
                    Probe("筛选激活与几何", () => VerifyFilterStateAndGeometry(main, fixture.Workspace, failures), failures);
                    Probe("显示设置取消与脏退出", () => VerifyPreferencesCancelAndDirtyDismiss(main, fixture, failures), failures);
                    Probe("页头与页签几何", () => VerifyHeaderAndTabs(main, failures), failures);
                }

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                {
                    theme.Apply();
                    Probe("指针与键盘切页", () => VerifyWorkspaceMotion(main, failures), failures);
                }

                Probe("更多选项高度揭示", () => VerifyCountdownHeightReveal(main, theme, failures), failures);
                return true;
            });
        }
        catch (Exception exception)
        {
            failures.Add($"#362 场景异常：{exception.Message}");
        }
        finally
        {
            theme.Apply();
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；{string.Join(" | ", failures)}");
    }

    internal static void VerifyMinimumPopupRightAxes(MainWindow main, DesktopWorkspace workspace, ICollection<string> failures)
    {
        var host = Required<ScrollViewer>(main, "MainWindowScrollHost");
        var original = new Size(main.Width, main.Height);
        var originalWorkspace = main.CurrentWorkspace;
        var originalOffset = new Point(host.HorizontalOffset, host.VerticalOffset);
        var originalFocus = Keyboard.FocusedElement;
        var originalTags = workspace.Snapshot.Settings.Tags.Select(tag => tag.Id).ToHashSet();
        try
        {
            main.Width = 720;
            main.Height = 560;
            Settle(main);
            Check(Math.Abs(host.ActualWidth - 720) <= Tolerance && Math.Abs(host.ActualHeight - 560) <= Tolerance &&
                  host.ScrollableWidth <= Tolerance,
                $"最小客户区应为 720x560 且不靠横滚找命令，actual={host.RenderSize}, scrollable={host.ScrollableWidth}", failures);
            VerifyPopupRightAxes(main, failures, host);
            VerifyPopupRightAxes(main, failures, host, scrollToRight: true);

            for (var index = 0; index < 16; index++)
            {
                var name = new string('测', 28) + index.ToString("00", CultureInfo.InvariantCulture);
                Apply(workspace, new CreateTagChange(name, null), main.Dispatcher);
            }
            VerifyPopupRightAxes(main, failures, host, scrollToRight: true, longTags: true);
        }
        finally
        {
            foreach (var tag in workspace.Snapshot.Settings.Tags.Where(tag => !originalTags.Contains(tag.Id)).ToArray())
                Apply(workspace, new DeleteTagChange(tag.Id), main.Dispatcher);
            main.ShowWorkspace(originalWorkspace, immediateIndicator: true);
            main.Width = original.Width;
            main.Height = original.Height;
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            host.ScrollToHorizontalOffset(originalOffset.X);
            host.ScrollToVerticalOffset(originalOffset.Y);
            Settle(main);
        }
    }

    private static void VerifyPopupRightAxes(
        MainWindow main, ICollection<string> failures, ScrollViewer? narrowHost = null, bool scrollToRight = false,
        bool longTags = false)
    {
        var layout = Required<Canvas>(main, "MainLayoutSurface");
        var commandBar = Required<Grid>(main, "MainCommandBarZone");
        var originalWorkspace = main.CurrentWorkspace;
        var originalFocus = Keyboard.FocusedElement;
        try
        {
            VerifyWorkspace(WorkspaceKind.Countdowns, main.ActualWidth - 30);
            VerifyWorkspace(WorkspaceKind.Notes, main.ActualWidth - 30);
        }
        finally
        {
            main.ShowWorkspace(originalWorkspace, immediateIndicator: true);
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            Settle(main);
        }

        void VerifyWorkspace(WorkspaceKind workspace, double expectedRight)
        {
            main.ShowWorkspace(workspace, immediateIndicator: true);
            Settle(main);
            var commandRight = Bounds(commandBar, layout).Right;
            Check(Math.Abs(commandRight - expectedRight) <= Tolerance,
                $"{workspace} 命令栏右轴应为 {expectedRight} DIP，actual={commandRight:0.##}", failures);

            foreach (var (popupName, triggerName) in new[]
                     {
                         ("FilterPopup", "FilterButton"),
                         ("TagManagerPopup", "TagManagerButton")
                     })
            {
                if (longTags && popupName != "FilterPopup") continue;
                var popup = Required<Popup>(main, popupName);
                var trigger = Required<Button>(main, triggerName);
                if (narrowHost is not null)
                {
                    if (scrollToRight) narrowHost.ScrollToRightEnd();
                    else narrowHost.ScrollToLeftEnd();
                    SettleLayout(main);
                    trigger.BringIntoView();
                    SettleLayout(main);
                }
                try
                {
                    OpenPopup(main, popup, trigger);
                    if (popup.Child is not FrameworkElement contentHost)
                    {
                        Check(false, $"{workspace}/{popupName} 缺少 Popup.Child 内容宿主", failures);
                        continue;
                    }

                    var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
                    contentHost.UpdateLayout();
                    surface.UpdateLayout();
                    var outerSlot = OverlaySurfaceMaterial.MeasureOuterSlot(contentHost);
                    Check(contentHost.Margin == ExpectedSafetySlot,
                        $"{workspace}/{popupName} 透明槽应为 10/6/10/14，actual={contentHost.Margin}", failures);
                    Check(Math.Abs(outerSlot.Width - surface.ActualWidth - 20) <= Tolerance &&
                          Math.Abs(outerSlot.Height - surface.ActualHeight - 20) <= Tolerance,
                        $"{workspace}/{popupName} 外槽与可视 Surface 未分别测量：surface={surface.RenderSize}, outer={outerSlot}", failures);

                    var surfaceRight = ScreenRightDip(surface);
                    // 触发器聚焦也可能滚动。打开后再比较同一屏幕坐标系中的可视边，不计透明阴影槽。
                    var commandScreenRightPixels = ScreenRightPixels(commandBar);
                    var surfaceRightPixels = ScreenRightPixels(surface);
                    if (narrowHost is not null)
                    {
                        var left = narrowHost.PointToScreen(new Point()).X;
                        var right = narrowHost.PointToScreen(new Point(narrowHost.ViewportWidth, 0)).X;
                        var surfaceLeft = surface.PointToScreen(new Point()).X;
                        var label = $"720x560/{workspace}/{popupName} 横滚={narrowHost.HorizontalOffset:0.##}";
                        if (longTags) label += " 30 字长标签";
                        Check(narrowHost.HorizontalOffset == 0 && commandScreenRightPixels <= right + 1 &&
                              Math.Abs(surfaceRightPixels - commandScreenRightPixels) <= 1,
                            $"{label} 未覆盖预期右轴位置，滚到底={scrollToRight}, command={commandScreenRightPixels}, viewport={right}", failures);
                        Check(popup.IsOpen && surface.IsVisible && surfaceLeft >= left - 1 &&
                              surfaceRightPixels <= Math.Min(right, commandScreenRightPixels) + 1,
                            $"{label} 可视 Surface 越界，surface={surfaceLeft}..{surfaceRightPixels}, viewport={left}..{right}, command={commandScreenRightPixels}", failures);
                        if (longTags)
                        {
                            var viewer = VisualDescendants<ScrollViewer>(surface).First();
                            var last = Required<WrapPanel>(main, "FilterTagOptions").Children.OfType<ToggleButton>()
                                .Last(option => option.Content is string { Length: 30 });
                            try
                            {
                                last.BringIntoView();
                                SettleLayout(main);
                                var bounds = Bounds(last, viewer);
                                Check(viewer.VerticalOffset > 0 && last.IsVisible && last.IsEnabled &&
                                      bounds.Left >= -Tolerance && bounds.Right <= viewer.ViewportWidth + Tolerance &&
                                      bounds.Top >= -Tolerance && bounds.Bottom <= viewer.ViewportHeight + Tolerance,
                                    $"{label} 末项未能滚入视口，item={bounds}, viewport={viewer.ViewportWidth}x{viewer.ViewportHeight}", failures);
                            }
                            finally
                            {
                                viewer.ScrollToHome();
                                SettleLayout(main);
                            }
                        }
                    }
                    // 原生 Popup 屏幕 HWND 按物理像素取整；150% DPI 下最多允许 1px 的取整差，不放宽 DIP 工作区轴本身。
                    if (narrowHost is null || scrollToRight)
                    {
                        Check(Math.Abs(surfaceRightPixels - commandScreenRightPixels) <= 1,
                            $"{workspace}/{popupName} 可视 Surface 右缘应对齐工作区 {expectedRight} DIP 轴（原生≤1px 取整），actual={surfaceRight:0.##}, expectedScreen={ScreenRightDip(commandBar):0.##}", failures);
                    }

                    if (VisualTreeHelper.GetParent(contentHost) is FrameworkElement popupRoot)
                    {
                        var outerRight = ScreenRightDip(popupRoot);
                        Check(Math.Abs(outerRight - surfaceRight - 10) <= Tolerance,
                            $"{workspace}/{popupName} 透明右槽应为可视右缘之外 10 DIP，surface={surfaceRight:0.##}, outer={outerRight:0.##}", failures);
                    }
                    else
                    {
                        Check(false, $"{workspace}/{popupName} 缺少真实 PopupRoot，无法独立测量透明外槽", failures);
                    }
                }
                finally
                {
                    WindowValidationInput.ClosePopupForCleanup(popup);
                    Settle(main);
                }
            }
        }
    }

    private static void VerifyFilterStateAndGeometry(
        MainWindow main,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        var button = Required<Button>(main, "FilterButton");
        var text = Required<TextBlock>(main, "FilterButtonText");
        var popup = Required<Popup>(main, "FilterPopup");
        var originalFilter = workspace.Snapshot.Filter;
        var originalWorkspace = main.CurrentWorkspace;
        var originalFocus = Keyboard.FocusedElement;
        var interaction = button.Template.FindName("InteractionSurface", button) as FrameworkElement
            ?? throw new InvalidOperationException("筛选按钮缺少 InteractionSurface。");
        try
        {
            // 在切换筛选前固定指针状态，避免 MouseLeave 刷新表面掩盖筛选本身未生效。
            MotionBehavior.SetInputForValidation(interaction, isMouseOver: false, isPressed: false);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            Settle(main);
            VerifyFilterButton(button, text, active: false, "无筛选", failures);

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Active });
            Settle(main);
            VerifyFilterButton(button, text, active: true, "倒计时未到期筛选", failures);
            Check(text.Text == "筛选 · 1", $"筛选摘要应显示 1 项，actual={text.Text}", failures);

            MotionBehavior.SetInputForValidation(interaction, isMouseOver: true, isPressed: false);
            Settle(main);
            VerifyFilterContrast(FilterSurface(button), "激活悬停", failures);
            MotionBehavior.SetInputForValidation(interaction, isMouseOver: false, isPressed: false);
            Settle(main);
            VerifyFilterButton(button, text, active: true, "悬停移出", failures);

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            Settle(main);
            VerifyFilterButton(button, text, active: false, "清除后往返", failures);

            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            Settle(main);
            OpenPopup(main, popup, button);
            var date = Required<DatePicker>(main, "NoteDateFilter");
            var clearDate = Required<Button>(main, "ClearNoteDateFilter");
            var reset = Required<Button>(main, "ClearFilterButton");
            var row = (FrameworkElement)date.Parent;
            var dateBounds = Bounds(date, row);
            var clearBounds = Bounds(clearDate, row);
            Check(Math.Abs(date.ActualHeight - 40) <= Tolerance &&
                  Math.Abs(clearDate.ActualHeight - 40) <= Tolerance &&
                  Math.Abs(dateBounds.Top - clearBounds.Top) <= Tolerance &&
                  Math.Abs(dateBounds.Bottom - clearBounds.Bottom) <= Tolerance,
                $"日期框与清除应同为 40 DIP 且齐平，date={dateBounds}, clear={clearBounds}", failures);

            if (main.FindName("FilterResetSeparator") is not Border separator)
            {
                Check(false, "重置筛选上方缺少 FilterResetSeparator 分隔线", failures);
            }
            else
            {
                Check(Math.Abs(separator.ActualHeight - 1) <= Tolerance &&
                      BrushMatches(separator.Background, RequiredBrush(separator, "PeachLineBrush")),
                    $"重置筛选分隔线应为 1 DIP 暖粉线，height={separator.ActualHeight}, brush={separator.Background}", failures);
                if (separator.Parent == reset.Parent && separator.Parent is StackPanel stack)
                {
                    Check(stack.Children.IndexOf(separator) == stack.Children.IndexOf(reset) - 1,
                        "1 DIP 分隔线必须紧邻重置筛选上方", failures);
                    var line = Bounds(separator, stack);
                    var above = line.Top - Bounds(row, stack).Bottom;
                    var below = Bounds(reset, stack).Top - line.Bottom;
                    var gap = (double)stack.FindResource("SpacingBlockGap");
                    Check(Math.Abs(above - gap) <= Tolerance && Math.Abs(below - gap) <= Tolerance,
                        $"重置筛选分隔线上下应各留 {gap} DIP，actual={above:0.##}/{below:0.##}", failures);
                }
                else
                {
                    Check(false, "分隔线与重置筛选不在同一按钮序列", failures);
                }
            }
        }
        finally
        {
            MotionBehavior.ClearInputForValidation(interaction);
            WindowValidationInput.ClosePopupForCleanup(popup);
            workspace.ApplyFilter(originalFilter);
            main.ShowWorkspace(originalWorkspace, immediateIndicator: true);
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            Settle(main);
        }
    }

    private static Border FilterSurface(Button button) =>
        button.Template.FindName("Surface", button) as Border
        ?? throw new InvalidOperationException("筛选按钮缺少可视 Surface。");

    private static void VerifyFilterContrast(Border surface, string label, ICollection<string> failures) =>
        Check(ApplicationTheme.MeetsContrast(surface.Background, surface.BorderBrush, 3),
            $"{label}：筛选 Surface 与描边对比度应至少为 3:1，actual={surface.Background}/{surface.BorderBrush}", failures);

    private static void VerifyFilterButton(
        Button button,
        TextBlock text,
        bool active,
        string label,
        ICollection<string> failures)
    {
        var backgroundKey = active ? "PeachTintBrush" : "SecondaryCapsuleBrush";
        var borderKey = active ? "PeachRailBrush" : "SecondaryCapsuleBorderBrush";
        Check(BrushMatches(button.Background, RequiredBrush(button, backgroundKey)) &&
              BrushMatches(button.BorderBrush, RequiredBrush(button, borderKey)),
            $"{label}：筛选按钮画刷应为 {backgroundKey}/{borderKey}，actual={button.Background}/{button.BorderBrush}", failures);
        Check((text.FontWeight == FontWeights.SemiBold) == active,
            $"{label}：筛选文字 SemiBold 激活态错误，actual={text.FontWeight}", failures);
        var surface = FilterSurface(button);
        Check(surface.IsVisible && surface.BorderThickness.Left > 0 &&
              BrushMatches(surface.Background, RequiredBrush(button, backgroundKey)) &&
              BrushMatches(surface.BorderBrush, RequiredBrush(button, borderKey)),
            $"{label}：筛选 Surface 应为 {backgroundKey}/{borderKey}，actual={surface.Background}/{surface.BorderBrush}", failures);
        if (active) VerifyFilterContrast(surface, label, failures);
    }

    private static void VerifyPreferencesCancelAndDirtyDismiss(
        MainWindow main,
        DualWindowValidationFixture fixture,
        ICollection<string> failures)
    {
        var workspace = fixture.Workspace;
        Apply(workspace, new SavePreferencesChange(
            "Hour", 4321m, new TimeSpan(8, 30, 0), new TimeSpan(17, 45, 0)), main.Dispatcher);
        var persisted = workspace.Snapshot.Settings.Preferences;
        var trigger = Required<Button>(main, "PreferencesButton");
        var popup = Required<Popup>(main, "PreferencesPopup");
        var save = Required<Button>(main, "SavePreferencesButton");
        var salary = Required<TextBox>(main, "MonthlySalary");
        var start = Required<TextBox>(main, "WorkStart");
        var end = Required<TextBox>(main, "WorkEnd");
        var precision = Required<ComboBox>(main, "DisplayPrecision");

        OpenPopup(main, popup, trigger);
        var cancel = main.FindName("CancelPreferencesButton") as Button;
        if (cancel is null)
        {
            Check(false, "显示设置缺少显式 CancelPreferencesButton", failures);
        }
        else
        {
            Check(cancel.Content as string == "取消" && cancel.IsVisible,
                "显示设置取消按钮应可见且文案为取消", failures);
            Check(cancel.Parent is StackPanel
                {
                    Orientation: Orientation.Horizontal,
                    HorizontalAlignment: HorizontalAlignment.Right
                } actions && ReferenceEquals(actions, save.Parent) &&
                actions.Children.IndexOf(cancel) < actions.Children.IndexOf(save),
                "显示设置底部应为右对齐水平取消/保存按钮组", failures);
            Check(ReferenceEquals(cancel.Style, cancel.TryFindResource("MainSecondarySolidButton")),
                "取消按钮应保持次级暖奶油样式", failures);
        }

        Check(ReferenceEquals(save.Style, save.TryFindResource("MainPrimaryButton")) &&
              BrushMatches(save.Background, RequiredBrush(save, "MainActionGradientBrush")) &&
              BrushMatches(save.Foreground, RequiredBrush(save, "MainActionTextBrush")),
            "保存设置应升级为暖珊瑚玫瑰 MainPrimaryButton 主行动", failures);

        precision.SelectedIndex = persisted.DisplayPrecision == "Second" ? 2 : 3;
        salary.Text = "invalid";
        start.Text = "invalid";
        end.Text = "invalid";
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Settle(main);
        var errors = new[]
        {
            Required<TextBlock>(main, "MonthlySalaryError"),
            Required<TextBlock>(main, "WorkStartError"),
            Required<TextBlock>(main, "WorkEndError")
        };
        Check(errors.All(error => error.IsVisible) &&
              workspace.Snapshot.Settings.Preferences == persisted,
            "取消前置夹具应产生真实字段错误且不写持久化值", failures);

        if (cancel is not null)
        {
            cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var closed = WindowValidationInput.WaitUntil(main.Dispatcher,
                () => !popup.IsOpen && trigger.IsKeyboardFocusWithin, 1000);
            Check(closed, "显式取消应关闭弹层并把焦点归还设置齿轮", failures);
            CheckPreferencesMatchPersisted(main, persisted, failures, "显式取消");
            Check(errors.All(error => !error.IsVisible && string.IsNullOrEmpty(error.Text)) &&
                  new Control[] { salary, start, end }.All(input =>
                      !InputErrorState.GetHasError(input) &&
                      string.IsNullOrEmpty(AutomationProperties.GetHelpText(input))) &&
                  string.IsNullOrEmpty(Required<TextBlock>(main, "StatusText").Text) &&
                  main.DescribeUnsavedExitWork()?.Contains("显示设置", StringComparison.Ordinal) != true,
                "显式取消应清除字段/状态栏错误与显示设置脏态", failures);
            Check(workspace.Snapshot.Settings.Preferences == persisted,
                "显式取消不得写入草稿或错误输入", failures);
        }

        // Esc 仍走既有脏退出：只收起，不回滚草稿。
        OpenPopup(main, popup, trigger);
        salary.Text = "7777";
        start.Text = "07:15";
        end.Text = "18:15";
        WindowValidationInput.RaisePreviewKey(salary, Key.Escape);
        Check(WindowValidationInput.WaitUntil(main.Dispatcher,
                () => !popup.IsOpen && trigger.IsKeyboardFocusWithin, 1000),
            "Esc 应收起显示设置并返焦齿轮", failures);
        OpenPopup(main, popup, trigger);
        Check(salary.Text == "7777" && start.Text == "07:15" && end.Text == "18:15" &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置", StringComparison.Ordinal) == true,
            "Esc 后重开必须保留未保存草稿与脏态", failures);

        // 经既有本机指针/Win32 捕获 seam 点击另一个真实窗口当前已选的便签页签，覆盖窗口外轻触；
        // 该动作只聚焦并重申当前工作区，不打开设置、不输入或改写业务内容。
        var beforeOutside = $"mainActive={main.IsActive}, floatingActive={fixture.Floating.IsActive}, staysOpen={popup.StaysOpen}, transition={PopupMotionBehavior.DescribeTransitionForValidation(popup)}";
        var outsideClick = WindowValidationInput.ClickForFocusValidation(fixture.Floating.FloatingNotesButton);
        var outsideClosed = WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen, 1000);
        Check(outsideClick && outsideClosed,
            $"弹层外轻触应收起 StaysOpen=False 显示设置（click={outsideClick}, closed={outsideClosed}; before={beforeOutside}; after=mainActive:{main.IsActive}, floatingActive:{fixture.Floating.IsActive}, staysOpen:{popup.StaysOpen}, transition:{PopupMotionBehavior.DescribeTransitionForValidation(popup)}）", failures);
        OpenPopup(main, popup, trigger);
        Check(salary.Text == "7777" && start.Text == "07:15" && end.Text == "18:15" &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置", StringComparison.Ordinal) == true,
            "弹层外轻触后重开必须保留同一份未保存草稿", failures);
        WindowValidationInput.ClosePopupForCleanup(popup);
        Settle(main);
    }

    private static void CheckPreferencesMatchPersisted(
        MainWindow main,
        CountdownPreferences persisted,
        ICollection<string> failures,
        string label)
    {
        var expectedPrecision = persisted.DisplayPrecision switch
        {
            "Day" => 0,
            "Hour" => 1,
            "Minute" => 2,
            _ => 3
        };
        Check(Required<ComboBox>(main, "DisplayPrecision").SelectedIndex == expectedPrecision &&
              Required<TextBox>(main, "MonthlySalary").Text == persisted.MonthlySalary.ToString("N2", CultureInfo.CurrentCulture) &&
              Required<TextBox>(main, "WorkStart").Text == CountdownFormatting.FormatWorkTime(persisted.WorkStart) &&
              Required<TextBox>(main, "WorkEnd").Text == CountdownFormatting.FormatWorkTime(persisted.WorkEnd),
            $"{label} 应恢复全部已持久化显示设置", failures);
    }

    private static void VerifyHeaderAndTabs(MainWindow main, ICollection<string> failures)
    {
        var probe = new MainWindowEmptyStateProbe(main);
        var layout = Required<Canvas>(main, "MainLayoutSurface");
        var title = Required<TextBlock>(main, "MainTitleText");
        var motif = Required<WpfPath>(main, "NotesTitleMotif");
        probe.ShowWorkspace(WorkspaceKind.Notes);
        Settle(main);
        Check(Math.Abs(motif.Width - 16) <= Tolerance && Math.Abs(motif.Height - 16) <= Tolerance &&
              motif.StrokeThickness == 1.5 && motif.StrokeStartLineCap == PenLineCap.Round &&
              motif.StrokeEndLineCap == PenLineCap.Round && motif.StrokeLineJoin == PenLineJoin.Round &&
              BrushMatches(motif.Stroke, RequiredBrush(motif, "PlatformIndigoBrush")) &&
              BrushMatches(motif.Fill, RequiredBrush(motif, "PearlBrush")) &&
              ReferenceEquals(motif.Data, motif.TryFindResource("IconTitleHouseGeometry")),
            "便签页标题小屋应为共享 16x16、1.5 DIP 圆头靛蓝描边与珍珠白内填", failures);
        Check(Math.Abs(Bounds(title, layout).Left - 30) <= Tolerance,
            $"便签主标题左缘必须保持 x=30，actual={Bounds(title, layout).Left:0.##}", failures);

        var tabHost = Required<Grid>(main, "MainWorkspaceTabHost");
        var container = (Border)tabHost.Parent;
        var commandBar = Required<Grid>(main, "MainCommandBarZone");
        Check(Math.Abs(container.ActualWidth - 216) <= Tolerance &&
              Math.Abs(commandBar.ActualHeight - 44) <= Tolerance,
            $"工作区页签槽应为 216 DIP 且命令栏总高 44，actual={container.ActualWidth:0.##}/{commandBar.ActualHeight:0.##}", failures);
        VerifyTabIcon(main, "CountdownTab", "IconClockGeometry", "倒计时", failures);
        VerifyTabIcon(main, "NotesTab", "IconStickyNoteGeometry", "便签", failures);
    }

    private static void VerifyTabIcon(
        MainWindow main,
        string tabName,
        string geometryKey,
        string text,
        ICollection<string> failures)
    {
        var tab = Required<ToggleButton>(main, tabName);
        tab.ApplyTemplate();
        tab.UpdateLayout();
        var paths = VisualDescendants<WpfPath>(tab).ToArray();
        var labels = VisualDescendants<TextBlock>(tab).Where(item => item.Text == text).ToArray();
        var path = paths.SingleOrDefault();
        Check(path is not null && labels.Length == 1 &&
              Math.Abs(path.ActualWidth - 14) <= Tolerance &&
              Math.Abs(path.ActualHeight - 14) <= Tolerance &&
              ReferenceEquals(path.Data, tab.TryFindResource(geometryKey)) &&
              !path.IsHitTestVisible,
            $"{tabName} 应含共享 {geometryKey} 14x14 描边图标和可见文字 {text}（paths={paths.Length}, labels={labels.Length}, size={path?.ActualWidth:0.##}x{path?.ActualHeight:0.##}, dataMatch={path is not null && ReferenceEquals(path.Data, tab.TryFindResource(geometryKey))}, hit={path?.IsHitTestVisible}）", failures);
    }

    private static void VerifyWorkspaceMotion(MainWindow main, ICollection<string> failures)
    {
        var notesTab = Required<ToggleButton>(main, "NotesTab");
        var countdownTab = Required<ToggleButton>(main, "CountdownTab");
        var notesPage = Required<FrameworkElement>(main, "NotesWorkspace");
        var countdownPage = Required<FrameworkElement>(main, "CountdownWorkspace");
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        Settle(main);
        var duration = (Duration)main.FindResource("MotionWorkspaceEnterDuration");
        Check(duration == new Duration(TimeSpan.FromMilliseconds(110)),
            $"指针切页 token 应为 110ms，actual={duration}", failures);

        PointerClick(notesTab);
        var entered = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
            notesPage.Opacity > 0.35 && notesPage.Opacity < 1 &&
            Translation(notesPage) is { HasAnimatedProperties: true } move && move.X > 0 && move.X < 4);
        Check(entered.Completed, "管理窗口指针切入便签页没有 110ms Opacity/4 DIP 真实中间帧", failures);

        main.Activate();
        WindowValidationInput.RaisePreviewKey(main, Key.D1, ModifierKeys.Control);
        CheckImmediateWorkspaceFrame(countdownPage, "Ctrl+1", failures);
        WindowValidationInput.RaisePreviewKey(main, Key.D2, ModifierKeys.Control);
        CheckImmediateWorkspaceFrame(notesPage, "Ctrl+2", failures);
        Check(countdownTab.IsChecked == false && notesTab.IsChecked == true,
            "Ctrl+1/2 后工作区选中态应落在便签页", failures);
    }

    private static void CheckImmediateWorkspaceFrame(
        FrameworkElement entering,
        string label,
        ICollection<string> failures)
    {
        var immediate = false;
        _ = WindowValidationInput.PumpRenderedFrames(entering.Dispatcher, 300, () =>
        {
            var move = Translation(entering);
            immediate = entering.Opacity == 1 && move is not null && move.X == 0 &&
                        !entering.HasAnimatedProperties && !move.HasAnimatedProperties;
            return true;
        });
        Check(immediate, $"{label} 切页首个真实帧必须即时到终态且无活动时钟", failures);
    }

    private static void VerifyCountdownHeightReveal(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        var expand = Required<Button>(main, "CountdownEditorExpandButton");
        var first = Required<FrameworkElement>(main, "MainCountdownTimeTagRow");
        var second = Required<FrameworkElement>(main, "MainCountdownActionRow");
        if (first.Visibility == Visibility.Visible)
        {
            main.ResetCountdownEditor();
            Settle(main);
        }

        double firstTarget;
        double secondTarget;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            PointerClick(expand);
            Settle(main);
            firstTarget = first.ActualHeight;
            secondTarget = second.ActualHeight;
            Check(firstTarget > 0 && secondTarget > 0 && double.IsNaN(first.Height) && double.IsNaN(second.Height) &&
                  first.Opacity == 1 && second.Opacity == 1 &&
                  !first.HasAnimatedProperties && !second.HasAnimatedProperties,
                "减弱动画展开应立即到 Auto/1 终态", failures);
            PointerClick(expand);
            Settle(main);
            Check(first.Visibility == Visibility.Collapsed && second.Visibility == Visibility.Collapsed &&
                  !first.HasAnimatedProperties && !second.HasAnimatedProperties,
                "减弱动画收起应立即 Collapsed 且无时钟", failures);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerClick(expand);
            var expanding = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
                IsRevealMidframe(first, firstTarget) && IsRevealMidframe(second, secondTarget));
            if (!expanding.Completed)
            {
                Check(false, "更多选项展开没有两行真实 Height+Opacity 中间帧", failures);
                return;
            }

            PointerClick(expand);
            var collapsing = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
                IsCollapseMidframe(first, firstTarget) && IsCollapseMidframe(second, secondTarget));
            Check(collapsing.Completed, "更多选项中途收起没有从当前高度/透明度反向且仍保持 Visible", failures);

            // 收起途中再次点击必须反向展开；不能用 Visibility 误判目标，因为完成前仍为 Visible。
            PointerClick(expand);
            var reopened = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                IsExpandedFinal(first) && IsExpandedFinal(second), 1000);
            Check(reopened, "更多选项连续展开→收起→展开未以最后一次输入到达展开终态", failures);

            PointerClick(expand);
            var collapsed = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                first.Visibility == Visibility.Collapsed && second.Visibility == Visibility.Collapsed &&
                !first.HasAnimatedProperties && !second.HasAnimatedProperties, 1000);
            Check(collapsed, "更多选项收起完成前不得提前 Collapsed，完成后须清钟", failures);

            // 既有键盘即时契约不因指针高度动效而改变。
            main.Activate();
            Keyboard.Focus(expand);
            WindowValidationInput.RaisePreviewKey(expand, Key.Space);
            WindowValidationInput.RaiseKey(expand, Key.Space);
            var keyboardImmediate = false;
            _ = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
            {
                keyboardImmediate = IsExpandedFinal(first) && IsExpandedFinal(second);
                return true;
            });
            Check(keyboardImmediate, "更多选项键盘 Space 首帧应即时展开且不遗留时钟", failures);
            expand.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
        }
    }

    private static bool IsRevealMidframe(FrameworkElement row, double target) =>
        row.Visibility == Visibility.Visible && row.HasAnimatedProperties &&
        row.ActualHeight > 0 && row.ActualHeight < target && row.Opacity > 0 && row.Opacity < 1;

    private static bool IsCollapseMidframe(FrameworkElement row, double target) =>
        IsRevealMidframe(row, target);

    private static bool IsExpandedFinal(FrameworkElement row) =>
        row.Visibility == Visibility.Visible && double.IsNaN(row.Height) && row.ActualHeight > 0 &&
        row.Opacity == 1 && !row.HasAnimatedProperties;

    private static void OpenPopup(MainWindow main, Popup popup, Button trigger)
    {
        WindowValidationInput.ClosePopupForCleanup(popup);
        main.Activate();
        Keyboard.Focus(trigger);
        Settle(main);
        trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (!WindowValidationInput.WaitUntil(main.Dispatcher, () => popup.IsOpen, 1000))
        {
            throw new InvalidOperationException($"{popup.Name} 未能经真实 {trigger.Name} 按钮打开。");
        }

        Settle(main);
        popup.Child?.UpdateLayout();
    }

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static TranslateTransform? Translation(FrameworkElement element) =>
        element.RenderTransform is TranslateTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<TranslateTransform>().LastOrDefault()
                : null;

    private static double ScreenRightPixels(FrameworkElement element) =>
        element.PointToScreen(new Point(element.ActualWidth, 0)).X;

    private static double ScreenRightDip(FrameworkElement element) =>
        ScreenRightPixels(element) / VisualTreeHelper.GetDpi(element).PixelsPerDip;

    private static void Settle(MainWindow main)
    {
        SettleLayout(main);
        if (main.FindName("FilterPopup") is Popup filter && !filter.IsOpen &&
            main.FindName("TagManagerPopup") is Popup tags && !tags.IsOpen)
        {
            _ = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 500,
                () => main.VisibleSegmentIndicatorsSettledForCapture);
        }
    }

    private static void Probe(string label, Action probe, ICollection<string> failures)
    {
        try
        {
            probe();
        }
        catch (Exception exception)
        {
            failures.Add($"{label} 异常：{exception.Message}");
        }
    }

    private static void Check(bool condition, string message, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }

    private static bool BrushMatches(Brush? actual, Brush? expected)
    {
        if (ReferenceEquals(actual, expected)) return true;
        return actual is SolidColorBrush left && expected is SolidColorBrush right && left.Color == right.Color;
    }

    private static Brush RequiredBrush(FrameworkElement element, string key) =>
        element.FindResource(key) as Brush
        ?? throw new InvalidOperationException($"缺少画刷资源 {key}。");

    private static T Required<T>(MainWindow main, string name) where T : class =>
        main.FindName(name) as T ?? throw new InvalidOperationException($"管理窗口缺少 {name}（{typeof(T).Name}）。");
}
