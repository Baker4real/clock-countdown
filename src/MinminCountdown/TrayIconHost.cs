using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using H.NotifyIcon;
using Windows.Win32;

namespace MinminCountdown;

internal interface ITrayIconHost : IDisposable
{
    bool IsVisible { get; }

    void Show();

    void Hide();

    void InvokeRestoreForValidation();

    void InvokeResetPositionForValidation();

    void InvokeExitForValidation();

    void InvokeOpenManagerForValidation();

    void InvokeIconClickForValidation();
}

internal sealed class MemoryTrayIconHost : ITrayIconHost
{
    private readonly Action _restore;
    private readonly Action _exit;
    private readonly Action? _resetPosition;
    private readonly Action? _openManager;
    private bool _visible;
    private bool _disposed;

    public MemoryTrayIconHost(Action restore, Action exit, Action? resetPosition = null, Action? openManager = null)
    {
        _restore = restore;
        _exit = exit;
        _resetPosition = resetPosition;
        _openManager = openManager;
    }

    public bool IsVisible => !_disposed && _visible;

    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _visible = true;
    }

    public void Hide()
    {
        if (!_disposed)
        {
            _visible = false;
        }
    }

    public void InvokeRestoreForValidation() => _restore();

    public void InvokeResetPositionForValidation() => _resetPosition?.Invoke();

    public void InvokeExitForValidation() => _exit();

    public void InvokeOpenManagerForValidation() => _openManager?.Invoke();

    public void InvokeIconClickForValidation() => _restore();

    public void Dispose()
    {
        _visible = false;
        _disposed = true;
    }
}

internal sealed class TrayIconHost : ITrayIconHost
{
    internal static bool IsShellHostAvailable => !PInvoke.FindWindow("Shell_TrayWnd", null).IsNull;

    private readonly Dispatcher _dispatcher;
    private readonly Action _restore;
    private readonly Action _exit;
    private readonly Action? _resetPosition;
    private readonly Action? _openManager;
    private readonly Icon _icon;
    private readonly MenuItem _openManagerItem;
    private readonly MenuItem _restoreItem;
    private readonly MenuItem _resetPositionItem;
    private readonly MenuItem _exitItem;
    private readonly ContextMenu _menu;
    private readonly TaskbarIcon _taskbarIcon;
    private bool _visible;
    private bool _disposed;

    public TrayIconHost(
        string iconPath,
        Dispatcher dispatcher,
        Action restore,
        Action exit,
        Action? resetPosition = null,
        Action? openManager = null,
        double dpiScale = 1.0)
    {
        _dispatcher = dispatcher;
        _restore = restore;
        _exit = exit;
        _resetPosition = resetPosition;
        _openManager = openManager;
        _icon = LoadSmallIcon(iconPath, dpiScale);
        (_menu, _openManagerItem, _restoreItem, _resetPositionItem, _exitItem) = TrayMenuFactory.Create(
            () => Invoke(OpenManager),
            () => Invoke(_restore),
            () => Invoke(ResetPosition),
            () => Invoke(_exit));
        _taskbarIcon = new TaskbarIcon
        {
            ContextMenu = _menu,
            Icon = _icon,
            ToolTipText = "敏敏子倒计时 - 单击打开",
            Visibility = Visibility.Collapsed
        };
        // #213：单击恢复悬浮窗。双击会先产生单击，恢复动作本身可重复。
        _taskbarIcon.TrayLeftMouseUp += (_, _) => Invoke(_restore);
    }

    public bool IsVisible => !_disposed && _visible;

    internal System.Drawing.Size LoadedIconSizeForValidation => _icon.Size;

    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _taskbarIcon.ForceCreate(enablesEfficiencyMode: false);
        _taskbarIcon.TrayIcon.Show();
        _visible = true;
    }

    public void Hide()
    {
        if (!_disposed)
        {
            _taskbarIcon.TrayIcon.Hide();
            _visible = false;
        }
    }

    public void InvokeRestoreForValidation() => _restoreItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    public void InvokeOpenManagerForValidation() => _openManagerItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    public void InvokeIconClickForValidation() => _restore();

    public void InvokeResetPositionForValidation() => _resetPositionItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    public void InvokeExitForValidation() => _exitItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _taskbarIcon.TrayIcon.Hide();
        _taskbarIcon.Dispose();
        _menu.IsOpen = false;
        _icon.Dispose();
        _visible = false;
        _disposed = true;
    }

    private void Invoke(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.Invoke(action);
    }

    private void ResetPosition() => _resetPosition?.Invoke();

    private void OpenManager() => _openManager?.Invoke();

    internal static int ResolveTrayIconPixelSize(double dpiScale) =>
        dpiScale <= 1.125 ? 16 : dpiScale <= 1.75 ? 24 : 32;

    internal static Icon LoadSmallIcon(string iconPath, double dpiScale = 1.0)
    {
        var pixelSize = ResolveTrayIconPixelSize(dpiScale);
        if (File.Exists(iconPath))
        {
            return new Icon(iconPath, pixelSize, pixelSize);
        }

        using var associated = string.IsNullOrWhiteSpace(Environment.ProcessPath)
            ? null
            : Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        return associated is null
            ? (Icon)SystemIcons.Application.Clone()
            : (Icon)associated.Clone();
    }
}

// The production menu is independent of Shell registration so the isolated
// validation harness can render and exercise these same WPF controls.
internal static class TrayMenuFactory
{
    internal static (ContextMenu Menu, MenuItem OpenManager, MenuItem Restore, MenuItem ResetPosition, MenuItem Exit) Create(
        Action openManager,
        Action restore,
        Action resetPosition,
        Action exit)
    {
        var openManagerItem = new MenuItem { Header = "打开管理窗口" };
        var restoreItem = new MenuItem { Header = "打开悬浮窗" };
        // #156：非拖动的窗口复位/贴边入口——悬浮窗被拖出屏幕时，托盘仍可达并把窗夹回工作区。
        var resetPositionItem = new MenuItem { Header = "复位窗口位置" };
        var exitItem = new MenuItem { Header = "退出" };
        var menu = new ContextMenu();
        SharedMenuStyles.Apply(menu);
        SharedMenuStyles.ApplyDangerItemStyle(exitItem, menu);
        menu.Items.Add(openManagerItem);
        menu.Items.Add(restoreItem);
        menu.Items.Add(resetPositionItem);
        // #360：退出属于危险项，前置共享分隔线；不再覆盖托盘专属直角。
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);
        openManagerItem.Click += (_, _) => openManager();
        restoreItem.Click += (_, _) => restore();
        resetPositionItem.Click += (_, _) => resetPosition();
        exitItem.Click += (_, _) => exit();
        return (menu, openManagerItem, restoreItem, resetPositionItem, exitItem);
    }

}
