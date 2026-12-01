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
    private Border _dragHeader = null!;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;

    internal SettingsRecoveryDecision DecisionForValidation => _decision;

    private SettingsRecoveryWindow(string message, bool canRecover)
        : this(message, canRecover, dwmChromeHost: null)
    {
    }

    private SettingsRecoveryWindow(
        string message,
        bool canRecover,
        IDwmWindowChromeHost? dwmChromeHost)
    {
        Title = "设置恢复";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MinHeight = 230;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        // #368：主题前窗口也复用共享语义资源；DWM 不可用时保留唯一圆角内容暖边。
        StartupDialogPresentation.PrepareWindow(this);
        SetResourceReference(Window.FontFamilyProperty, "UiFontFamily");

        var heading = new TextBlock
        {
            Text = "设置恢复",
            FontWeight = FontWeights.SemiBold
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        var messageText = new TextBlock
        {
            Text = message,
            Margin = new Thickness(0, 14, 0, 22),
            LineHeight = 25,
            TextWrapping = TextWrapping.Wrap
        };
        messageText.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        messageText.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowBodyFontSize");

        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (canRecover)
        {
            var recover = CreateButton(this, "恢复备份并继续", isPrimary: true);
            recover.IsDefault = true;
            recover.Click += (_, _) =>
            {
                _decision = SettingsRecoveryDecision.RecoverBackup;
                DialogResult = true;
            };
            AutomationProperties.SetName(recover, "恢复备份并继续");
            AutomationProperties.SetAutomationId(recover, "SettingsRecoveryRecover");
            commands.Children.Add(recover);
        }

        var exit = CreateButton(this, canRecover ? "不改设置，退出" : "退出", isPrimary: false);
        exit.IsCancel = true;
        if (!canRecover)
        {
            exit.IsDefault = true;
        }
        exit.Click += (_, _) =>
        {
            _decision = SettingsRecoveryDecision.Exit;
            DialogResult = false;
        };
        AutomationProperties.SetName(exit, exit.Content.ToString());
        AutomationProperties.SetAutomationId(exit, "SettingsRecoveryExit");
        commands.Children.Add(exit);
        var body = new StackPanel
        {
            Margin = new Thickness(28)
        };
        AutomationProperties.SetAutomationId(body, "SettingsRecoveryContentRoot");
        body.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        _dragHeader = StartupDialogPresentation.CreateDragHeader(
            heading,
            "SettingsRecoveryDragHeader");
        _dragHeader.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;
        body.Children.Add(_dragHeader);
        body.Children.Add(messageText);
        body.Children.Add(commands);
        Content = StartupDialogPresentation.AttachShell(
            this,
            body,
            DwmWindowChrome.SettingsRecoveryEvents,
            dwmChromeHost);
    }

    public static SettingsRecoveryDecision Choose(SettingsRecoveryPrompt prompt)
    {
        var window = new SettingsRecoveryWindow(
            $"当前设置无法打开。找到一份可用备份，生成于北京时间 {DateDisplay.FullMoment(prompt.BackupLastWriteTimeUtc)}。\n\n选择恢复后，将使用这份备份继续运行；若原文件可读，恢复时会先逐字节另存原文件。选择退出不会修改设置。",
            canRecover: true);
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

    private static Button CreateButton(Window window, string text, bool isPrimary) =>
        StartupDialogPresentation.CreateButton(window, text, isPrimary);
}

internal sealed class InstanceActivationFailureWindow : Window
{
    internal const string PromptTitle = "敏敏子倒计时";
    internal const string PromptHeading = "主程序未响应";
    internal const string PromptMessage = "请先从任务栏或系统托盘打开已有窗口，或关闭此提示后重试。若仍无响应，请先保存其他工作，再正常重启电脑。";
    internal const string DismissButtonText = "知道了";

    private Border _dragHeader = null!;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;

    private InstanceActivationFailureWindow()
        : this(dwmChromeHost: null)
    {
    }

    private InstanceActivationFailureWindow(IDwmWindowChromeHost? dwmChromeHost)
    {
        Title = PromptTitle;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MinHeight = 200;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        // #368：主题前窗口也复用共享语义资源；DWM 不可用时保留唯一圆角内容暖边。
        StartupDialogPresentation.PrepareWindow(this);
        SetResourceReference(Window.FontFamilyProperty, "UiFontFamily");

        var heading = new TextBlock
        {
            Text = PromptHeading,
            FontWeight = FontWeights.SemiBold
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        var messageText = new TextBlock
        {
            Text = PromptMessage,
            Margin = new Thickness(0, 14, 0, 22),
            LineHeight = 25,
            TextWrapping = TextWrapping.Wrap
        };
        messageText.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        messageText.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowBodyFontSize");

        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var dismiss = StartupDialogPresentation.CreateButton(
            this,
            DismissButtonText,
            isPrimary: true);
        dismiss.IsDefault = true;
        dismiss.IsCancel = true;
        dismiss.Click += (_, _) => Close();
        AutomationProperties.SetName(dismiss, DismissButtonText);
        commands.Children.Add(dismiss);
        var body = new StackPanel
        {
            Margin = new Thickness(28)
        };
        AutomationProperties.SetAutomationId(body, "ActivationFailureContentRoot");
        body.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        _dragHeader = StartupDialogPresentation.CreateDragHeader(
            heading,
            "ActivationFailureDragHeader");
        _dragHeader.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;
        body.Children.Add(_dragHeader);
        body.Children.Add(messageText);
        body.Children.Add(commands);
        Content = StartupDialogPresentation.AttachShell(
            this,
            body,
            DwmWindowChrome.InstanceActivationFailureEvents,
            dwmChromeHost);
    }

    public static void ShowPrompt() => new InstanceActivationFailureWindow().ShowDialog();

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
        EnsurePalette();
        window.SetResourceReference(Window.BackgroundProperty, "CanvasBrush");
        window.SetResourceReference(Window.ForegroundProperty, "InkBrush");
        DwmWindowChrome.ConfigureOpaqueBorderlessChrome(window);
    }

    internal static Border AttachShell(
        Window window,
        StackPanel body,
        DwmWindowChromeEvents events,
        IDwmWindowChromeHost? dwmChromeHost)
    {
        var shell = new Border { Child = body };
        shell.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
        DwmWindowChrome.AttachSecondaryWindow(
            window,
            shell,
            "PeachLineColor",
            "PeachLineBrush",
            events,
            host: dwmChromeHost,
            fallbackCornerRadius: 8);
        return shell;
    }

    internal static Button CreateButton(Window window, string text, bool isPrimary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 112,
            Height = 44,
            Margin = new Thickness(10, 0, 0, 0),
            Padding = new Thickness(16, 0, 16, 0),
            FontWeight = FontWeights.SemiBold,
            Style = (Style)window.FindResource(isPrimary ? "PrimaryButton" : "SecondaryButton")
        };
        button.SetResourceReference(Control.FontSizeProperty, "SecondaryWindowMinorFontSize");
        return button;
    }

    internal static Border CreateDragHeader(TextBlock heading, string automationId)
    {
        var header = new Border
        {
            Child = heading,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll
        };
        AutomationProperties.SetAutomationId(header, automationId);
        return header;
    }

    private static void EnsurePalette()
    {
        // App 已先写日间色板；若系统高对比在 ApplicationTheme.Apply 之前就需要启动窗，
        // 用既有主题映射补齐同一批语义资源，而不是恢复一套静态高对比色板。
        if (Application.Current is { } application &&
            ApplicationTheme.HighContrastEnabled &&
            application.TryFindResource("SystemContrastEnabled") is not true)
        {
            using var startupTheme = new ApplicationTheme(application.Resources);
            startupTheme.Apply();
        }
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

        showFailure(exception.Message);
        return true;
    }
}
