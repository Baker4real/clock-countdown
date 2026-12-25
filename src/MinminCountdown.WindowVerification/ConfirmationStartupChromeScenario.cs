using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using MinminCountdown.Core;
using Windows.Win32.Graphics.Dwm;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #368：独立场景由集成 owner 在 Program/CSharp/CONTEXT 注册，与既有报告预检共同覆盖确认框和启动窗合同。
internal static class ConfirmationStartupChromeScenario
{
    internal const string ConfirmationFactName = "ConfirmationDialogUsesNativeWarmChromeAndSingleSurface";
    internal const string ConfirmationFactMeaning =
        "危险删除/退出与普通完成确认在支持 DWM 时请求系统圆角、柔和阴影与 PeachLine COLORREF 原生 1 DIP 暖边；不支持或仅原生暖边失败时由唯一内容根承担 8 DIP 圆角与 1 DIP 暖边，无框套框；" +
        "危险/完成语义圆标不进入自动化树、正文 24 DIP、取消保持 Enter/Esc 安全默认（#368）";
    internal const string StartupFactName = "StartupDialogsUseNativeWarmChromeStylesAndDrag";
    internal const string StartupFactMeaning =
        "设置恢复与单实例激活失败窗请求 DWM 圆角、阴影与 FloatingCoastRule 原生边框。回退时内容根绘制 8 DIP 圆角与单层 1 DIP 边框。" +
        "靛蓝主按钮与珍珠白次按钮用 9 DIP 圆角，只有标题空白可拖动。恢复窗初始聚焦退出，核对备份读回、失败回滚、恢复播报及已有实例唤起（#368/#406）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            ConfirmationFactName,
            ConfirmationFactMeaning,
            () => RunConfirmationNativeChrome(ConfirmationFactMeaning),
            weightMs: 1500),
        FactDescriptor.Single(
            StartupFactName,
            StartupFactMeaning,
            () => RunStartupNativeChromeAndStyles(StartupFactMeaning),
            weightMs: 23000)
    ];

    internal static (bool Passed, string Explanation) RunConfirmationNativeChrome(string meaning)
    {
        var failures = new List<string>();
        RunConfirmationCase(
            "危险确认-支持 DWM",
            "删除便签",
            "确定删除「发布检查单」吗？删除后 10 秒内可撤销。",
            "确认删除",
            "DangerButton",
            new RecordingDwmHost(isSupportedOperatingSystem: true),
            expectNativeSurface: true,
            failures);
        RunConfirmationCase(
            "完成确认-支持 DWM",
            "完成便签",
            "确定完成「整理周报」吗？完成将清除该便签在提醒中心的全部条目。",
            "确认完成",
            "SecondaryButton",
            new RecordingDwmHost(isSupportedOperatingSystem: true),
            expectNativeSurface: true,
            failures);
        RunConfirmationCase(
            "危险确认-不支持 DWM",
            "删除倒计时",
            "确定删除「发布检查单」吗？删除后 10 秒内可撤销。",
            "确认删除",
            "DangerButton",
            new RecordingDwmHost(isSupportedOperatingSystem: false),
            expectNativeSurface: false,
            failures);
        RunConfirmationCase(
            "危险确认-仅原生暖边失败",
            "退出敏敏子倒计时",
            "退出后不再提醒。确定退出吗？",
            "退出",
            "DangerButton",
            new RecordingDwmHost(
                isSupportedOperatingSystem: true,
                attribute => attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR ? unchecked((int)0x80070057) : 0),
            expectNativeSurface: false,
            failures);
        VerifyConfirmationHighContrastRoundTrip(failures);
        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败：{string.Join(" | ", failures)}");
    }

    internal static (bool Passed, string Explanation) RunStartupNativeChromeAndStyles(string meaning)
    {
        var failures = new List<string>();
        StartupSafetyScenario.Run(failures);
        foreach (var supported in new[] { true, false })
        {
            RunStartupCase(
                "设置恢复",
                new RecordingDwmHost(supported),
                expectNativeSurface: supported,
                failures);
            RunStartupCase(
                "激活失败",
                new RecordingDwmHost(supported),
                expectNativeSurface: supported,
                failures);
        }

        RunStartupCase(
            "设置恢复-仅原生边框失败",
            new RecordingDwmHost(
                isSupportedOperatingSystem: true,
                attribute => attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR ? unchecked((int)0x80070057) : 0),
            expectNativeSurface: false,
            failures);
        RunStartupCase(
            "激活失败-仅原生边框失败",
            new RecordingDwmHost(
                isSupportedOperatingSystem: true,
                attribute => attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR ? unchecked((int)0x80070057) : 0),
            expectNativeSurface: false,
            failures);
        VerifyStartupHighContrastTeardownAndRoundTrip(failures);
        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败：{string.Join(" | ", failures)}");
    }

    private static void RunConfirmationCase(
        string label,
        string title,
        string message,
        string confirmText,
        string confirmStyleKey,
        RecordingDwmHost host,
        bool expectNativeSurface,
        ICollection<string> failures)
    {
        Window? owner = null;
        ConfirmationDialog? dialog = null;
        try
        {
            owner = new Window { Width = 640, Height = 480 };
            PrepareOffscreen(owner);
            owner.Show();
            Settle(owner);
            dialog = new ConfirmationDialog(
                owner,
                title,
                message,
                confirmText,
                confirmStyleKey,
                host);
            PrepareOffscreen(dialog);
            dialog.Show();
            Settle(dialog);

            CheckCommonChrome(dialog, host, expectNativeSurface, label, failures);
            var danger = string.Equals(confirmStyleKey, "DangerButton", StringComparison.Ordinal);
            var icon = FindByAutomationId<Border>(dialog, "ConfirmationSemanticIcon");
            var expectedIconBrush = dialog.FindResource(danger ? "DangerBrush" : "MainActionBrush");
            if (!Equals(icon.Background, expectedIconBrush) ||
                UIElementAutomationPeer.CreatePeerForElement(icon) is not null ||
                dialog.BodyText.LineHeight != 24)
            {
                failures.Add($"{label} 语义圆标、静默自动化或 24 DIP 正文行高不符。");
            }

            if (danger &&
                (VisualDescendants<System.Windows.Shapes.Rectangle>(icon).Count() != 1 ||
                 VisualDescendants<System.Windows.Shapes.Ellipse>(icon).Count() != 1))
            {
                failures.Add($"{label} 危险圆标未使用矢量警示笔画。");
            }

            if (!danger &&
                !VisualDescendants<System.Windows.Shapes.Path>(icon).Any(path =>
                    ReferenceEquals(path.Data, IconGeometries.Resolve(IconGeometries.Checkmark))))
            {
                failures.Add($"{label} 完成圆标未复用共享对勾几何。");
            }

            if (dialog.CancelButton is not { IsDefault: true, IsCancel: true } ||
                dialog.ConfirmButton.IsDefault ||
                dialog.ConfirmButton.IsCancel)
            {
                failures.Add($"{label} Enter/Esc 安全默认退化。");
            }
        }
        catch (Exception exception)
        {
            failures.Add($"{label} 初始化或显示抛异常：{exception.Message}");
        }
        finally
        {
            if (dialog is not null) CloseWindow(dialog);
            if (owner is not null) CloseWindow(owner);
        }
    }

    private static void RunStartupCase(
        string label,
        RecordingDwmHost host,
        bool expectNativeSurface,
        ICollection<string> failures)
    {
        Window? window = null;
        try
        {
            var recovery = label.StartsWith("设置恢复", StringComparison.Ordinal);
            window = recovery
                ? SettingsRecoveryWindow.CreateForValidation("独立启动窗窗铬验证", canRecover: true, host)
                : InstanceActivationFailureWindow.CreateForValidation(host);
            PrepareOffscreen(window);
            window.Show();
            Settle(window);
            CheckCommonChrome(window, host, expectNativeSurface, label, failures);

            var buttons = VisualDescendants<Button>(window).ToArray();
            var primary = (Style)window.FindResource("PrimaryButton");
            var secondary = (Style)window.FindResource("SecondaryButton");
            if (buttons.Length == 0 ||
                buttons.Any(button =>
                    !ReferenceEquals(button.Style, primary) && !ReferenceEquals(button.Style, secondary)) ||
                buttons.Any(button => VisualDescendants<Border>(button)
                    .Where(border => border.Name is "Surface" or "FocusRing")
                    .Any(border => border.CornerRadius != new CornerRadius(8))))
            {
                failures.Add($"{label} 主次按钮共享样式或 8 DIP 真实模板圆角不符。");
            }

            foreach (var button in buttons)
            {
                var borderKey = ReferenceEquals(button.Style, primary) ? "EnamelBaseBrush" : "FloatingCoastRuleBrush";
                var surface = VisualDescendants<Border>(button).SingleOrDefault(border => border.Name == "Surface");
                if (surface?.BorderBrush is not SolidColorBrush actual ||
                    actual.Color != ((SolidColorBrush)window.FindResource(borderKey)).Color ||
                    surface.BorderThickness != new Thickness(1))
                {
                    failures.Add(label + "：" + button.Content + " 的实际模板边框不是 1 DIP " + borderKey + "。");
                }
            }

            var secondaryButton = buttons.SingleOrDefault(button => ReferenceEquals(button.Style, secondary));
            if (secondaryButton is not null &&
                !Equals(secondaryButton.Background, window.FindResource("PearlBrush")))
            {
                failures.Add($"{label} 次级按钮未使用珍珠白填充。");
            }

            var headerId = recovery ? "SettingsRecoveryDragHeader" : "ActivationFailureDragHeader";
            var header = FindByAutomationId<Border>(window, headerId);
            header.RaiseEvent(CreateLeftMouseDown());
            Settle(window);
            var dragRequests = DragRequestCount(window);
            buttons.First().RaiseEvent(CreateLeftMouseDown());
            Settle(window);
            if (dragRequests != 1 || DragRequestCount(window) != 1)
            {
                failures.Add($"{label} 标题空白未发起一次拖动，或按钮命中错误触发拖动。");
            }

            if (recovery)
            {
                var recover = buttons.Single(button =>
                    AutomationProperties.GetAutomationId(button) == "SettingsRecoveryRecover");
                var exit = buttons.Single(button =>
                    AutomationProperties.GetAutomationId(button) == "SettingsRecoveryExit");
                if (!recover.IsDefault || recover.IsCancel || exit.IsDefault || !exit.IsCancel)
                {
                    failures.Add($"{label} 默认/取消按钮契约退化。");
                }
            }
            else if (buttons.Single() is not { IsDefault: true, IsCancel: true })
            {
                failures.Add($"{label} 知道了按钮 Enter/Esc 契约退化。");
            }
        }
        catch (Exception exception)
        {
            failures.Add($"{label} 初始化或显示抛异常：{exception.Message}");
        }
        finally
        {
            if (window is not null) CloseWindow(window);
        }
    }

    private static void CheckCommonChrome(
        Window window,
        RecordingDwmHost host,
        bool expectNativeSurface,
        string label,
        ICollection<string> failures)
    {
        if (window.AllowsTransparency || window.WindowStyle != WindowStyle.None)
        {
            failures.Add($"{label} 仍为透明分层窗或带系统窗口样式。");
        }

        var chrome = WindowChrome.GetWindowChrome(window);
        if (chrome is null ||
            chrome.CaptionHeight != 0 ||
            chrome.CornerRadius != new CornerRadius(0) ||
            chrome.GlassFrameThickness != new Thickness(0))
        {
            failures.Add($"{label} 未复用不透明的共享 WindowChrome。");
        }

        var expectedCalls = host.IsSupportedOperatingSystem ? 3 : 0;
        if (host.Calls.Count != expectedCalls)
        {
            failures.Add($"{label} DWM 调用数错误：actual={host.Calls.Count}, expected={expectedCalls}。");
        }

        var borderCalls = host.Calls
            .Where(call => call.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR)
            .ToArray();
        var lineKey = window is SettingsRecoveryWindow or InstanceActivationFailureWindow
            ? "FloatingCoastRuleBrush" : "PeachLineBrush";
        var expectedColor = DwmWindowChrome.ToColorRef(ApplicationTheme.DayColorFor(lineKey));
        if (borderCalls.Any(call => call.Value != expectedColor))
        {
            failures.Add($"{label} 原生边界 COLORREF 与 {lineKey} 不符。");
        }

        if (window.Content is not Border shell || shell.Child is not Grid and not StackPanel)
        {
            failures.Add($"{label} 缺少唯一内容根 Border/Grid。");
            return;
        }

        var expectedRadius = new CornerRadius(expectNativeSurface ? 0 : 8);
        var expectedBorder = new Thickness(expectNativeSurface ? 0 : 1);
        var expectedPadding = new Thickness(expectNativeSurface ? 1 : 0);
        if ((!expectNativeSurface && !Equals(shell.BorderBrush, window.FindResource(lineKey))) ||
            shell.CornerRadius != expectedRadius ||
            shell.BorderThickness != expectedBorder ||
            shell.Padding != expectedPadding)
        {
            failures.Add(
                $"{label} 内容根回退不符：radius={shell.CornerRadius}, border={shell.BorderThickness}, padding={shell.Padding}。");
        }
    }

    private static readonly ApplicationTheme.SystemContrastPalette ClassicHighContrastBlack = new(
        Window: Colors.Black,
        WindowText: Colors.White,
        Control: Colors.Black,
        ControlText: Colors.White,
        Highlight: Color.FromRgb(0x1A, 0xEB, 0xFF),
        HighlightText: Colors.Black,
        GrayText: Color.FromRgb(0x3F, 0xF2, 0x3F));

    private static readonly ApplicationTheme.SystemContrastPalette CustomDistinctHighContrast = new(
        Window: Color.FromRgb(0x0A, 0x10, 0x1C),
        WindowText: Colors.White,
        Control: Color.FromRgb(0x1E, 0x29, 0x3B),
        ControlText: Colors.White,
        Highlight: Colors.Yellow,
        HighlightText: Colors.Black,
        GrayText: Color.FromRgb(0x94, 0xA3, 0xB8));

    private static readonly string[] StartupLocalPaletteKeys =
    [
        "MainActionGradientBrush",
        "MainActionBrush",
        "SecondaryCapsuleBrush",
        "SecondaryCapsuleBorderBrush",
        "InkBrush",
        "ActiveBrush",
        "MainActionFocusBrush",
        "MainActionHoverGradientBrush",
        "MainActionHoverBrush",
        "MainActionPressedBrush",
        "SecondaryCapsuleHoverBrush",
        "SecondaryCapsulePressedBrush",
        "SecondaryCapsuleHoverBorderBrush"
    ];

    private static void VerifyStartupHighContrastTeardownAndRoundTrip(ICollection<string> failures)
    {
        foreach (var (label, isRecovery) in new[] { ("设置恢复高对比", true), ("激活失败高对比", false) })
        {
            var host = new RecordingDwmHost(isSupportedOperatingSystem: true);
            Window? window = null;
            try
            {
                window = isRecovery
                    ? SettingsRecoveryWindow.CreateForValidation("启动窗高对比卸载验证", canRecover: true, host)
                    : InstanceActivationFailureWindow.CreateForValidation(host);
                PrepareOffscreen(window);
                window.Show();
                Settle(window);

                if (StartupLocalPaletteKeys.Any(key => !window.Resources.Contains(key)))
                {
                    failures.Add($"{label} 日间初始未写入全部启动窗局部色板覆写键。");
                }

                using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    foreach (var (paletteLabel, palette) in new[]
                             {
                                 ("经典高对比黑", ClassicHighContrastBlack),
                                 ("自定义 Window!=Control", CustomDistinctHighContrast)
                             })
                    {
                        contrast.ChangeColors(palette);
                        Settle(window);

                        var leakedKeys = StartupLocalPaletteKeys.Where(window.Resources.Contains).ToArray();
                        if (leakedKeys.Length > 0)
                        {
                            failures.Add($"{label}/{paletteLabel} 未卸载局部色板覆写：{string.Join(",", leakedKeys)}。");
                        }

                        var shell = window.Content as Border;
                        if (shell is null ||
                            !BrushColorIs(window.Background, palette.Window) ||
                            !BrushColorIs(shell.Background, palette.Window) ||
                            !BrushColorIs(window.Foreground, palette.WindowText))
                        {
                            failures.Add($"{label}/{paletteLabel} 窗口背景/前景未匹配系统 Window/WindowText。");
                        }

                        var borderCalls = host.Calls
                            .Where(call => call.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR)
                            .ToArray();
                        var expectedBorder = DwmWindowChrome.ToColorRef(palette.WindowText);
                        if (borderCalls.Length == 0 || borderCalls[^1].Value != expectedBorder)
                        {
                            failures.Add($"{label}/{paletteLabel} DWMWA_BORDER_COLOR 未同步至 WindowText（actual={(borderCalls.Length > 0 ? $"0x{borderCalls[^1].Value:X6}" : "none")}, expected=0x{expectedBorder:X6}）。");
                        }

                        var primary = (Style)window.FindResource("PrimaryButton");
                        var secondary = (Style)window.FindResource("SecondaryButton");
                        foreach (var button in VisualDescendants<Button>(window))
                        {
                            button.ApplyTemplate();
                            var surface = VisualDescendants<Border>(button).SingleOrDefault(b => b.Name == "Surface");
                            var isPrimary = ReferenceEquals(button.Style, primary);
                            var expectedBg = isPrimary ? palette.Highlight : palette.Window;
                            var expectedFg = isPrimary ? palette.HighlightText : palette.WindowText;
                            var expectedBd = isPrimary ? palette.Highlight : palette.WindowText;
                            if (surface is null ||
                                !BrushColorIs(surface.Background, expectedBg) ||
                                !BrushColorIs(button.Foreground, expectedFg) ||
                                !BrushColorIs(surface.BorderBrush, expectedBd))
                            {
                                failures.Add($"{label}/{paletteLabel} 按钮「{button.Content}」前景/背景/边配对错误。");
                            }

                            button.IsEnabled = false;
                            Settle(window);
                            if (!BrushColorIs(surface?.Background, palette.Control) ||
                                !BrushColorIs(surface?.BorderBrush, palette.GrayText) ||
                                !BrushColorIs(button.Foreground, palette.GrayText))
                            {
                                failures.Add($"{label}/{paletteLabel} 禁用按钮「{button.Content}」未映射到 Control/GrayText。");
                            }
                            button.IsEnabled = true;
                            Settle(window);
                        }
                    }
                }

                Settle(window);
                if (StartupLocalPaletteKeys.Any(key => !window.Resources.Contains(key)))
                {
                    failures.Add($"{label} 退出高对比后未恢复启动窗局部色板覆写。");
                }

                var restoredBorderCalls = host.Calls
                    .Where(call => call.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR)
                    .ToArray();
                var expectedDayBorder = DwmWindowChrome.ToColorRef(ApplicationTheme.DayColorFor("FloatingCoastRuleBrush"));
                if (restoredBorderCalls.Length == 0 || restoredBorderCalls[^1].Value != expectedDayBorder)
                {
                    failures.Add($"{label} 退出高对比后 DWMWA_BORDER_COLOR 未恢复为 FloatingCoastRuleBrush。");
                }
            }
            finally
            {
                if (window is not null) CloseWindow(window);
            }
        }
    }

    private static void VerifyConfirmationHighContrastRoundTrip(ICollection<string> failures)
    {
        Window? owner = null;
        ConfirmationDialog? dialog = null;
        var host = new RecordingDwmHost(isSupportedOperatingSystem: true);
        try
        {
            owner = new Window { Width = 640, Height = 480 };
            PrepareOffscreen(owner);
            owner.Show();
            Settle(owner);

            dialog = new ConfirmationDialog(
                owner,
                "高对比确认",
                "核对确认框在经典高对比黑与自定义 Window!=Control 高对比调色板下的前景背景与原生边同步。",
                "确认删除",
                "DangerButton",
                host);
            PrepareOffscreen(dialog);
            dialog.Show();
            Settle(dialog);

            var shell = dialog.Content as Border;
            var icon = FindByAutomationId<Border>(dialog, "ConfirmationSemanticIcon");

            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                foreach (var (paletteLabel, palette) in new[]
                         {
                             ("经典高对比黑", ClassicHighContrastBlack),
                             ("自定义 Window!=Control", CustomDistinctHighContrast)
                         })
                {
                    contrast.ChangeColors(palette);
                    Settle(dialog);

                    if (shell is null ||
                        !BrushColorIs(dialog.Background, palette.Window) ||
                        !BrushColorIs(shell.Background, palette.Window) ||
                        !BrushColorIs(dialog.Foreground, palette.WindowText) ||
                        !BrushColorIs(dialog.BodyText.Foreground, palette.WindowText) ||
                        !BrushColorIs(dialog.Resources["MessageBoxBackground"] as Brush, palette.Window) ||
                        !BrushColorIs(dialog.Resources["MessageBoxForeground"] as Brush, palette.WindowText) ||
                        !BrushColorIs(dialog.Resources["MessageBoxTopOverlay"] as Brush, palette.Window) ||
                        !BrushColorIs(dialog.Resources["MessageBoxSeparatorBorderBrush"] as Brush, palette.WindowText) ||
                        icon.Visibility != Visibility.Collapsed)
                    {
                        failures.Add($"确认框/{paletteLabel} 表面/语义圆标/WPF-UI 别名未同步至系统色。");
                    }

                    dialog.CancelButton.ApplyTemplate();
                    dialog.ConfirmButton.ApplyTemplate();
                    var cancelSurface = dialog.CancelButton.Template?.FindName("Surface", dialog.CancelButton) as Border;
                    var confirmSurface = dialog.ConfirmButton.Template?.FindName("Surface", dialog.ConfirmButton) as Border;
                    if (!BrushColorIs(cancelSurface?.Background, palette.Window) ||
                        !BrushColorIs(dialog.CancelButton.Foreground, palette.WindowText) ||
                        !BrushColorIs(cancelSurface?.BorderBrush, palette.WindowText) ||
                        !BrushColorIs(confirmSurface?.Background, palette.Highlight) ||
                        !BrushColorIs(dialog.ConfirmButton.Foreground, palette.HighlightText))
                    {
                        failures.Add($"确认框/{paletteLabel} 取消/确认按钮前景背景配对不符。");
                    }

                    dialog.CancelButton.IsEnabled = false;
                    Settle(dialog);
                    if (!BrushColorIs(cancelSurface?.Background, palette.Control) ||
                        !BrushColorIs(cancelSurface?.BorderBrush, palette.GrayText) ||
                        !BrushColorIs(dialog.CancelButton.Foreground, palette.GrayText))
                    {
                        failures.Add($"确认框/{paletteLabel} 禁用取消按钮未映射到 Control/GrayText。");
                    }
                    dialog.CancelButton.IsEnabled = true;
                    Settle(dialog);

                    var borderCalls = host.Calls
                        .Where(call => call.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR)
                        .ToArray();
                    var expectedBorder = DwmWindowChrome.ToColorRef(palette.WindowText);
                    if (borderCalls.Length == 0 || borderCalls[^1].Value != expectedBorder)
                    {
                        failures.Add($"确认框/{paletteLabel} DWMWA_BORDER_COLOR 未同步至 WindowText。");
                    }
                }
            }

            Settle(dialog);
            var restoredCalls = host.Calls
                .Where(call => call.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR)
                .ToArray();
            var expectedDayBorder = DwmWindowChrome.ToColorRef(ApplicationTheme.DayColorFor("PeachLineBrush"));
            if (icon.Visibility != Visibility.Visible ||
                !BrushColorIs(dialog.Background, ApplicationTheme.DayColorFor("BackgroundBrush")) ||
                restoredCalls.Length == 0 ||
                restoredCalls[^1].Value != expectedDayBorder)
            {
                failures.Add("确认框退出高对比后未恢复日间表面、语义圆标或 PeachLine 原生边。");
            }

            // #425：验证确认框共享静态字典在再次打开时零额外刷新，在并发双窗与主题切换期间每次仅刷新一次（无双重刷新）。
            var syncCountAfterFirstOpen = ConfirmationDialog.SharedPaletteScope?.SyncCount ?? -1;
            ConfirmationDialog? secondDialog = null;
            try
            {
                secondDialog = new ConfirmationDialog(owner, "第二次打开", "验证共享静态字典不重复刷新。", "确认", "SecondaryButton", new RecordingDwmHost(true));
                PrepareOffscreen(secondDialog);
                secondDialog.Show();
                Settle(secondDialog);

                var syncCountAfterSecondOpen = ConfirmationDialog.SharedPaletteScope?.SyncCount ?? -1;
                if (syncCountAfterFirstOpen <= 0 || syncCountAfterSecondOpen != syncCountAfterFirstOpen)
                {
                    failures.Add($"确认框再次打开时不应重复刷新静态字典：before={syncCountAfterFirstOpen}, after={syncCountAfterSecondOpen}。");
                }

                using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    Settle(dialog);
                    var syncAfterEnable = ConfirmationDialog.SharedPaletteScope?.SyncCount ?? -1;
                    if (syncAfterEnable != syncCountAfterSecondOpen + 1)
                    {
                        failures.Add($"高对比切换时双确认框触发了重复静态字典刷新：before={syncCountAfterSecondOpen}, after={syncAfterEnable}。");
                    }

                    contrast.ChangeColors(CustomDistinctHighContrast);
                    Settle(dialog);
                    var syncAfterCustom = ConfirmationDialog.SharedPaletteScope?.SyncCount ?? -1;
                    if (syncAfterCustom != syncAfterEnable + 1)
                    {
                        failures.Add($"自定义高对比换色时双确认框触发了重复静态字典刷新：before={syncAfterEnable}, after={syncAfterCustom}。");
                    }
                }

                Settle(dialog);
                var syncAfterRestore = ConfirmationDialog.SharedPaletteScope?.SyncCount ?? -1;
                if (syncAfterRestore != syncCountAfterSecondOpen + 3)
                {
                    failures.Add($"退出高对比后确认框静态字典刷新总次数异常：start={syncCountAfterSecondOpen}, end={syncAfterRestore}。");
                }
            }
            finally
            {
                if (secondDialog is not null) CloseWindow(secondDialog);
            }

            // #425：验证声明式 ScopedPalette 恒先于 DwmWindowChrome 边框同步，即使先挂载 DWM 再挂载局部色板也不再依赖构造顺序。
            VerifyScopedPalettePrecedesDwmBorderRegardlessOfOrder(failures);
            // #425 收口加固：验证重附着去重、初始 Sync() 抛错防泄漏与 ApplyDayScopedPalette 高对比键清除。
            VerifyScopedPaletteLifecycleSafetyAndDayCleanup(failures);
        }
        finally
        {
            if (dialog is not null) CloseWindow(dialog);
            if (owner is not null) CloseWindow(owner);
        }
    }

    private static void VerifyScopedPalettePrecedesDwmBorderRegardlessOfOrder(ICollection<string> failures)
    {
        var host = new RecordingDwmHost(isSupportedOperatingSystem: true);
        var scopedCountBefore = ApplicationTheme.ActiveScopedPaletteCount;
        Window? probe = null;
        try
        {
            probe = new Window { Width = 320, Height = 200 };
            PrepareOffscreen(probe);
            DwmWindowChrome.ConfigureOpaqueBorderlessChrome(probe);
            var surface = new Border();
            // 刻意先挂载 DwmWindowChrome，再挂载局部色板作用域，验证不再依赖构造语句先后顺序。
            DwmWindowChrome.AttachSecondaryWindow(
                probe,
                surface,
                "PeachLineColor",
                "PeachLineBrush",
                DwmWindowChrome.ConfirmationDialogEvents,
                host: host);
            _ = ApplicationTheme.AttachScopedPalette(
                probe,
                [
                    new ApplicationTheme.ScopedPaletteMapping("PeachLineColor", "DuskDangerColor"),
                    new ApplicationTheme.ScopedPaletteMapping("PeachLineBrush", "DuskDangerBrush")
                ]);
            probe.Content = surface;
            probe.Show();
            Settle(probe);

            var expectedLocalDayBorder = DwmWindowChrome.ToColorRef(ApplicationTheme.DayColorFor("DuskDangerBrush"));
            var borderCalls = host.Calls.Where(c => c.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR).ToArray();
            if (borderCalls.Length == 0 || borderCalls[^1].Value != expectedLocalDayBorder)
            {
                failures.Add("反向构造顺序下首次原生边未读到局部作用域颜色。");
            }

            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(CustomDistinctHighContrast);
                Settle(probe);
                var expectedHcBorder = DwmWindowChrome.ToColorRef(CustomDistinctHighContrast.WindowText);
                borderCalls = host.Calls.Where(c => c.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR).ToArray();
                if (borderCalls.Length == 0 || borderCalls[^1].Value != expectedHcBorder || probe.Resources.Contains("PeachLineColor"))
                {
                    failures.Add("反向构造顺序下进入高对比时局部色板未先于 DWM 边框同步完成卸载。");
                }
            }

            Settle(probe);
            borderCalls = host.Calls.Where(c => c.Attribute == DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR).ToArray();
            if (borderCalls.Length == 0 || borderCalls[^1].Value != expectedLocalDayBorder || !probe.Resources.Contains("PeachLineColor"))
            {
                failures.Add("反向构造顺序下退出高对比时局部色板未先于 DWM 边框同步恢复。");
            }
        }
        finally
        {
            if (probe is not null) CloseWindow(probe);
        }

        if (ApplicationTheme.ActiveScopedPaletteCount != scopedCountBefore)
        {
            failures.Add($"关闭窗口后泄漏了 ScopedPalette 登记：before={scopedCountBefore}, after={ApplicationTheme.ActiveScopedPaletteCount}。");
        }
    }

    private static void VerifyScopedPaletteLifecycleSafetyAndDayCleanup(ICollection<string> failures)
    {
        var baseCount = ApplicationTheme.ActiveScopedPaletteCount;
        Window? probe = null;
        ApplicationTheme.ScopedPaletteHandle? sharedSecond = null;
        try
        {
            probe = new Window { Width = 240, Height = 160 };
            PrepareOffscreen(probe);
            var localTarget = new ResourceDictionary();

            // 1. 同一 (lifetimeOwner, target) 重复附着必须先释放旧句柄，不叠加静态登记。
            var firstHandle = ApplicationTheme.AttachScopedPalette(
                probe,
                localTarget,
                [new ApplicationTheme.ScopedPaletteMapping("ScopedSafetyKey", "DuskInkBrush")]);
            var secondHandle = ApplicationTheme.AttachScopedPalette(
                probe,
                localTarget,
                [new ApplicationTheme.ScopedPaletteMapping("ScopedSafetyKey", "DuskDangerBrush")]);
            if (!firstHandle.IsDisposed || secondHandle.IsDisposed)
            {
                failures.Add("AttachScopedPalette 重复附着同一目标时未释放旧句柄。");
            }
            if (ApplicationTheme.ActiveScopedPaletteCount != baseCount + 1)
            {
                failures.Add($"AttachScopedPalette 重复附着导致作用域计数叠加：base={baseCount}, actual={ApplicationTheme.ActiveScopedPaletteCount}。");
            }
            if (!BrushColorIs(localTarget["ScopedSafetyKey"] as Brush, ApplicationTheme.DayColorFor("DuskDangerBrush")))
            {
                failures.Add("AttachScopedPalette 重复附着后目标字典未更新为最新映射。");
            }

            // 2. 共享作用域重复登记同一 target 同样去重释放旧句柄。
            var sharedTarget = new ResourceDictionary();
            var sharedFirst = ApplicationTheme.RegisterSharedScopedPalette(
                sharedTarget,
                [new ApplicationTheme.ScopedPaletteMapping("SharedSafetyKey", "DuskInkBrush")]);
            sharedSecond = ApplicationTheme.RegisterSharedScopedPalette(
                sharedTarget,
                [new ApplicationTheme.ScopedPaletteMapping("SharedSafetyKey", "DuskDangerBrush")]);
            if (!sharedFirst.IsDisposed || sharedSecond.IsDisposed)
            {
                failures.Add("RegisterSharedScopedPalette 重复登记同一字典时未释放旧句柄。");
            }
            if (ApplicationTheme.ActiveScopedPaletteCount != baseCount + 2)
            {
                failures.Add($"RegisterSharedScopedPalette 重复登记导致作用域计数叠加：base={baseCount}, actual={ApplicationTheme.ActiveScopedPaletteCount}。");
            }

            // 3. 初始 Sync() 抛异常时必须立即回收句柄并从 ActiveScopedPalettes 移除，不得泄漏静态根或 Closed 订阅。
            var countBeforeThrow = ApplicationTheme.ActiveScopedPaletteCount;
            var attachThrew = false;
            try
            {
                _ = ApplicationTheme.AttachScopedPalette(
                    probe,
                    new ResourceDictionary(),
                    [new ApplicationTheme.ScopedPaletteMapping("BadLocalKey", "MissingScopedPaletteSourceKeyForTest")]);
            }
            catch (ResourceReferenceKeyNotFoundException)
            {
                attachThrew = true;
            }
            if (!attachThrew || ApplicationTheme.ActiveScopedPaletteCount != countBeforeThrow)
            {
                failures.Add($"AttachScopedPalette 初始 Sync() 失败未正确抛出或泄漏作用域：threw={attachThrew}, before={countBeforeThrow}, after={ApplicationTheme.ActiveScopedPaletteCount}。");
            }

            var sharedThrew = false;
            try
            {
                _ = ApplicationTheme.RegisterSharedScopedPalette(
                    new ResourceDictionary(),
                    [new ApplicationTheme.ScopedPaletteMapping("BadSharedKey", "MissingScopedPaletteSourceKeyForTest")]);
            }
            catch (ResourceReferenceKeyNotFoundException)
            {
                sharedThrew = true;
            }
            if (!sharedThrew || ApplicationTheme.ActiveScopedPaletteCount != countBeforeThrow)
            {
                failures.Add($"RegisterSharedScopedPalette 初始 Sync() 失败未正确抛出或泄漏作用域：threw={sharedThrew}, before={countBeforeThrow}, after={ApplicationTheme.ActiveScopedPaletteCount}。");
            }

            // 4. ApplyDayScopedPalette 在高对比模式下必须显式移除先前写入的日间局部键，而非早退留存陈旧画刷。
            var dayTarget = new ResourceDictionary();
            ApplicationTheme.ScopedPaletteMapping[] dayMappings =
            [
                new("DayOnlyBrushA", "DuskInkBrush"),
                new("DayOnlyBrushB", "PeachLineBrush")
            ];
            ApplicationTheme.ApplyDayScopedPalette(dayTarget, dayMappings);
            if (!dayTarget.Contains("DayOnlyBrushA") || !dayTarget.Contains("DayOnlyBrushB"))
            {
                failures.Add("日间模式下 ApplyDayScopedPalette 未写入预期映射键。");
            }

            using (ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                ApplicationTheme.ApplyDayScopedPalette(dayTarget, dayMappings);
                if (dayTarget.Contains("DayOnlyBrushA") || dayTarget.Contains("DayOnlyBrushB"))
                {
                    failures.Add("高对比模式下 ApplyDayScopedPalette 未清除陈旧日间画刷键。");
                }
            }
        }
        finally
        {
            sharedSecond?.Dispose();
            if (probe is not null) CloseWindow(probe);
        }

        if (ApplicationTheme.ActiveScopedPaletteCount != baseCount)
        {
            failures.Add($"ScopedPalette 生命周期自测收尾后作用域计数未归位：base={baseCount}, after={ApplicationTheme.ActiveScopedPaletteCount}。");
        }
    }

    private static bool BrushColorIs(Brush? brush, Color expected) =>
        brush is SolidColorBrush solid && solid.Color == expected;

    private static int DragRequestCount(Window window) => window switch
    {
        SettingsRecoveryWindow recovery => recovery.NativeWindowDragRequestCountForValidation,
        InstanceActivationFailureWindow activation => activation.NativeWindowDragRequestCountForValidation,
        _ => throw new ArgumentOutOfRangeException(nameof(window))
    };

    private static MouseButtonEventArgs CreateLeftMouseDown() =>
        new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        };

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
    }

    private static void Settle(Window window)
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

    private sealed class RecordingDwmHost(
        bool isSupportedOperatingSystem,
        Func<DWMWINDOWATTRIBUTE, int>? resultForAttribute = null) : IDwmWindowChromeHost
    {
        internal List<(IntPtr Handle, DWMWINDOWATTRIBUTE Attribute, uint Value)> Calls { get; } = [];

        public bool IsSupportedOperatingSystem { get; } = isSupportedOperatingSystem;

        public int SetWindowAttribute(IntPtr hwnd, DWMWINDOWATTRIBUTE attribute, uint value)
        {
            Calls.Add((hwnd, attribute, value));
            return resultForAttribute?.Invoke(attribute) ?? 0;
        }
    }
}
