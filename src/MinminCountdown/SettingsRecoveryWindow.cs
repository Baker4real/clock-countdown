using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

internal sealed class SettingsRecoveryWindow : Window
{
    private SettingsRecoveryDecision _decision = SettingsRecoveryDecision.Exit;
    private readonly Border _dragHeader;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;

    internal SettingsRecoveryDecision DecisionForValidation => _decision;

    private SettingsRecoveryWindow(
        string message,
        bool canRecover,
        IDwmWindowChromeHost? dwmChromeHost = null,
        string? backup = null)
    {
        Title = "设置恢复";
        StartupDialogPresentation.PrepareWindow(this);
        var exit = StartupDialogPresentation.CreateButton(this, canRecover ? "不改设置，退出" : "退出", isPrimary: false);
        exit.IsCancel = true;
        exit.IsDefault = !canRecover;
        exit.Click += (_, _) => DialogResult = false;
        AutomationProperties.SetAutomationId(exit, "SettingsRecoveryExit");
        var commands = StartupDialogPresentation.CreateCommands(this, exit);
        if (canRecover)
        {
            var recover = StartupDialogPresentation.CreateButton(this, "恢复备份并继续", isPrimary: true);
            recover.IsDefault = true;
            recover.Click += (_, _) =>
            {
                _decision = SettingsRecoveryDecision.RecoverBackup;
                DialogResult = true;
            };
            AutomationProperties.SetAutomationId(recover, "SettingsRecoveryRecover");
            commands.Children.Add(recover);
        }

        _dragHeader = StartupDialogPresentation.CreateDragHeader(canRecover ? "设置暂时无法读取" : "设置恢复失败",
            "SettingsRecoveryDragHeader", isError: !canRecover);
        _dragHeader.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;
        Content = StartupDialogPresentation.AttachShell(this, "SettingsRecoveryContentRoot", _dragHeader,
            backup, message, commands, DwmWindowChrome.SettingsRecoveryEvents, dwmChromeHost);
    }

    public static SettingsRecoveryDecision Choose(SettingsRecoveryPrompt prompt)
    {
        var window = new SettingsRecoveryWindow(
            "恢复将用备份替换当前设置。若原文件可读，会先逐字节另存。",
            canRecover: true,
            backup: $"可用备份：{DateDisplay.FullMoment(prompt.BackupLastWriteTimeUtc)}（北京时间）");
        window.ShowDialog();
        return window._decision;
    }

    internal static SettingsRecoveryWindow CreateForValidation(string message, bool canRecover) =>
        new(message, canRecover);

    internal static SettingsRecoveryWindow CreateForValidation(
        string message,
        bool canRecover,
        IDwmWindowChromeHost? dwmChromeHost) =>
        new(message, canRecover, dwmChromeHost);

    internal Border DragHeaderForValidation => _dragHeader;

    internal int NativeWindowDragRequestCountForValidation => _nativeWindowDragRequestCount;

    internal int NativeWindowDragCompletionCountForValidation => _nativeWindowDragCompletionCount;

    public static void ShowFailure(string message)
    {
        var window = new SettingsRecoveryWindow(message, canRecover: false);
        window.ShowDialog();
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        SecondaryWindowChrome.DragFromHeader(
            this,
            eventArgs,
            _dragHeader,
            () => { },
            ref _nativeWindowDragRequestCount,
            ref _nativeWindowDragCompletionCount);
    }
}

internal sealed class InstanceActivationFailureWindow : Window
{
    internal const string PromptTitle = "敏敏子倒计时";
    internal const string PromptHeading = "未能打开已有窗口";
    internal const string Retry = "请从任务栏或托盘打开已有窗口，或关闭此提示后重试。";
    internal const string Restart = "若仍无响应，请保存其他工作并正常重启电脑。";
    internal const string DismissButtonText = "知道了";

    private readonly Border _dragHeader;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;

    private InstanceActivationFailureWindow()
        : this(dwmChromeHost: null)
    {
    }

    private InstanceActivationFailureWindow(IDwmWindowChromeHost? dwmChromeHost)
    {
        Title = PromptTitle;
        StartupDialogPresentation.PrepareWindow(this);
        var dismiss = StartupDialogPresentation.CreateButton(
            this,
            DismissButtonText,
            isPrimary: true);
        dismiss.IsDefault = true;
        dismiss.IsCancel = true;
        dismiss.Click += (_, _) => Close();
        var commands = StartupDialogPresentation.CreateCommands(this, dismiss);
        _dragHeader = StartupDialogPresentation.CreateDragHeader(PromptHeading, "ActivationFailureDragHeader");
        _dragHeader.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;
        Content = StartupDialogPresentation.AttachShell(this, "ActivationFailureContentRoot", _dragHeader,
            Retry, Restart, commands, DwmWindowChrome.InstanceActivationFailureEvents, dwmChromeHost);
    }

    internal static int CompleteSecondaryStartup(InstanceActivationClientOutcome outcome)
    {
        if (outcome == InstanceActivationClientOutcome.Succeeded) return 0;

        new InstanceActivationFailureWindow().ShowDialog();
        return 1;
    }

    internal static InstanceActivationFailureWindow CreateForValidation() => new();

    internal static InstanceActivationFailureWindow CreateForValidation(
        IDwmWindowChromeHost? dwmChromeHost) => new(dwmChromeHost);

    internal Border DragHeaderForValidation => _dragHeader;

    internal int NativeWindowDragRequestCountForValidation => _nativeWindowDragRequestCount;

    internal int NativeWindowDragCompletionCountForValidation => _nativeWindowDragCompletionCount;

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        SecondaryWindowChrome.DragFromHeader(
            this,
            eventArgs,
            _dragHeader,
            () => { },
            ref _nativeWindowDragRequestCount,
            ref _nativeWindowDragCompletionCount);
    }
}

internal static class StartupDialogPresentation
{
    internal static void PrepareWindow(Window window)
    {
        window.Width = 520;
        window.SizeToContent = SizeToContent.Height;
        window.ResizeMode = ResizeMode.NoResize;
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        window.SetResourceReference(Window.FontFamilyProperty, "UiFontFamily");
        window.SetResourceReference(Window.BackgroundProperty, "LavenderMistBrush");
        window.SetResourceReference(Window.ForegroundProperty, "DuskInkBrush");
        DwmWindowChrome.ConfigureOpaqueBorderlessChrome(window);

        // 仅在启动窗内映射共享模板的交互状态。系统配色变化时重取整枚冻结画刷。
        void RefreshButtons(object? sender, EventArgs args)
        {
            var resources = window.Resources;
            resources["ActiveBrush"] = resources["MainActionFocusBrush"] = window.FindResource("EnamelBaseBrush");
            resources["MainActionHoverGradientBrush"] = resources["MainActionHoverBrush"] = window.FindResource("EnamelTopBrush");
            resources["MainActionPressedBrush"] = window.FindResource("EnamelBaseBrush");
            resources["SecondaryCapsuleHoverBrush"] = resources["SecondaryCapsulePressedBrush"] = window.FindResource("LavenderMistBrush");
            resources["SecondaryCapsuleHoverBorderBrush"] = window.FindResource("EnamelBaseBrush");
        }
        RefreshButtons(null, EventArgs.Empty);
        ApplicationTheme.PaletteChanged += RefreshButtons;
        window.Closed += (_, _) => ApplicationTheme.PaletteChanged -= RefreshButtons;
    }

    internal static Border AttachShell(
        Window window,
        string automationId,
        Border header,
        string? summary,
        string message,
        StackPanel commands,
        DwmWindowChromeEvents events,
        IDwmWindowChromeHost? dwmChromeHost)
    {
        var body = new StackPanel { Margin = new Thickness(24) };
        AutomationProperties.SetAutomationId(body, automationId);
        body.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        body.Children.Add(header);
        if (summary is not null)
        {
            var lead = new TextBlock
            {
                Text = summary,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 16, 0, 0)
            };
            lead.SetResourceReference(TextBlock.ForegroundProperty, "DuskInkBrush");
            body.Children.Add(lead);
        }
        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 25,
            Margin = new Thickness(0, summary is null ? 16 : 10, 0, 36)
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "PlatformIndigoBrush");
        body.Children.Add(text);
        body.Children.Add(commands);
        var shell = new Border { Child = body };
        shell.SetResourceReference(Border.BackgroundProperty, "LavenderMistBrush");
        DwmWindowChrome.AttachSecondaryWindow(
            window,
            shell,
            "FloatingCoastRuleColor",
            "FloatingCoastRuleBrush",
            events,
            host: dwmChromeHost,
            fallbackCornerRadius: 8);
        return shell;
    }

    internal static StackPanel CreateCommands(Window window, Button first)
    {
        var commands = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        commands.Children.Add(first);
        window.Loaded += (_, _) => first.Focus();
        return commands;
    }

    internal static Button CreateButton(Window window, string text, bool isPrimary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 112,
            Height = 44,
            Margin = new Thickness(12, 0, 0, 0),
            Padding = new Thickness(24, 0, 24, 0),
            FontWeight = FontWeights.SemiBold,
            Style = (Style)window.FindResource(isPrimary ? "PrimaryButton" : "SecondaryButton")
        };
        AutomationProperties.SetName(button, text);
        button.SetResourceReference(Control.FontSizeProperty, "SecondaryWindowBodyFontSize");
        button.SetResourceReference(Control.BackgroundProperty, isPrimary ? "FloatingEnamelBrush" : "PearlBrush");
        button.SetResourceReference(Control.BorderBrushProperty, isPrimary ? "EnamelBaseBrush" : "FloatingCoastRuleBrush");
        button.SetResourceReference(Control.ForegroundProperty, isPrimary ? "MainActionTextBrush" : "PlatformIndigoBrush");
        return button;
    }

    internal static Border CreateDragHeader(string title, string automationId, bool isError = false)
    {
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold };
        heading.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DuskDangerBrush" : "DuskInkBrush");
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        var header = new Border
        {
            Child = heading,
            Padding = new Thickness(0, 0, 0, 14),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll
        };
        header.SetResourceReference(Border.BorderBrushProperty, "FloatingCoastRuleBrush");
        AutomationProperties.SetAutomationId(header, automationId);
        return header;
    }
}

internal static class SettingsRecoveryFailurePresentation
{
    public static bool TryPresent(
        SettingsRecoveryException exception,
        Action<string> showFailure)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(showFailure);
        if (exception is SettingsRecoveryDeclinedException)
        {
            return false;
        }

        // Core 的替换与回读错误共用异常类型。仅改写已知提示，保留其他错误（尤其还原失败）的完整说明。
        showFailure(exception switch
        {
            SettingsRecoveryUnavailableException => "当前设置无法读取，也没有可用备份。应用将退出，不会更改设置。",
            { Message: "备份无法安全替换主设置，应用将退出且不会启动交互宿主。" } =>
                "无法将备份写入设置文件。应用将退出。",
            { Message: "恢复后的主设置未能通过回读校验，已还原原主文件；应用将退出。" } =>
                "恢复后未能通过回读校验。已还原原文件，应用将退出。",
            _ => exception.Message
        });
        return true;
    }
}
