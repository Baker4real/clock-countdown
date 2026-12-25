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

    private static int DragRequestCount(Window window) => window switch
    {
        SettingsRecoveryWindow recovery => recovery.NativeWindowDragRequestCountForValidation,
        InstanceActivationFailureWindow activation => activation.NativeWindowDragRequestCountForValidation,
        _ => throw new ArgumentOutOfRangeException(nameof(window))
    };

    private static T FindByAutomationId<T>(Window window, string automationId)
        where T : FrameworkElement =>
        VisualDescendants<T>(window).Single(element =>
            string.Equals(AutomationProperties.GetAutomationId(element), automationId, StringComparison.Ordinal));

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
